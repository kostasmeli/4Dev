using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TMap.Data;

namespace TMap.Server.Map;

public sealed record CharacterSaveSnapshot(CharSaveData Character, List<QuestSaveRow> Quests,
    List<InvenSaveData>? Inventory, List<ItemSaveData>? Items, List<HotkeySaveRow> Hotkeys,
    List<PetRow> Pets, List<CompanionRow> Companions, byte CompanionSlot, uint Medals,
    List<SkillSaveRow> Skills, List<QuestPostIntent>? QuestPostRequests = null,
    List<Guid>? QuestPostReceipts = null, List<QuestChildIntent>? QuestChildIntents = null);
public sealed record DirectItemSave(uint CharId, ItemSaveData Item);
public sealed record SaveQueueEntry(int Version, CharacterSaveSnapshot? Character,
    List<DirectItemSave>? Upserts, List<long>? Deletes, List<OperatorPostIntent>? OperatorPosts = null,
    List<CharacterSaveSnapshot>? Exchange = null, PostOperation? Post = null, List<uint>? DeleteOwners = null)
{
    /// <summary>The character each item in <see cref="Deletes"/> belongs to, in the same order, so the fence covers a delete too.</summary>
    public SaveQueueEntry WithDeleteOwners(IEnumerable<uint> owners) => this with { DeleteOwners = owners.ToList() };

    public static SaveQueueEntry Full(CharacterSaveSnapshot snapshot, List<DirectItemSave>? upserts = null, List<long>? deletes = null) => new(
        snapshot.QuestPostRequests is not null || snapshot.QuestPostReceipts is not null || snapshot.QuestChildIntents is { Count: > 0 } || upserts is not null ? 2 : 1, snapshot, upserts, deletes);
    public static SaveQueueEntry Direct(List<DirectItemSave> upserts, List<long> deletes) => new(1, null, upserts, deletes);
    public static SaveQueueEntry ServerPosts(List<OperatorPostIntent> posts) => new(3, null, null, null, posts);
    public static SaveQueueEntry PlayerExchange(List<CharacterSaveSnapshot> characters,
        List<DirectItemSave> upserts, List<long> deletes) => new(4, null, upserts, deletes, Exchange: characters);
    /// <summary>One character's complete snapshot, its pending item operations and one mail operation (issue #63).</summary>
    public static SaveQueueEntry CharacterPost(CharacterSaveSnapshot snapshot, PostOperation post,
        List<DirectItemSave> upserts, List<long> deletes) => new(5, snapshot, upserts, deletes, Post: post);
    /// <summary>One operation that changes no character (an auction cancelled or ended: the item and money travel by
    /// letter), applied with its receipt and nothing else (issue #13).</summary>
    public static SaveQueueEntry Operation(PostOperation post) => new(6, null, null, null, Post: post);

    /// <summary>Every character whose stored row this record will change: the SQL fence (migration 077) keeps another Map server from
    /// reading any of them until the record is applied.</summary>
    public IReadOnlyCollection<uint> FencedCharacters() => new[] { Character?.Character.CharId }
        .Concat((Exchange ?? []).Select(s => (uint?)s.Character.CharId))
        .Concat((Upserts ?? []).Select(u => (uint?)u.CharId))
        .Concat((DeleteOwners ?? []).Select(c => (uint?)c))
        .Append(Post?.CharId)
        .OfType<uint>().Distinct().ToArray();
}

/// <summary>Immutable snapshots committed to SQL before acknowledging gameplay. The failed head
/// remains in SQL and prevents later records from overtaking it. No filesystem storage or fallback.</summary>
public sealed class SqlSaveQueue : IDisposable
{
    public static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private readonly ICharacterSaveQueueStore _store;
    private readonly SemaphoreSlim _drain = new(1, 1);
    private readonly object _gate = new();
    private long _boundary;
    public long Boundary { get { lock (_gate) return _boundary; } }
    public int PendingCount => _store.Count;
    /// <summary>Another server's queue still holds an unapplied record of the character (migration 077).</summary>
    public bool IsFencedByOther(uint charId) => _store.IsFencedByOther(charId);
    public SqlSaveQueue(ICharacterSaveQueueStore store, string identity)
    {
        _store = store;
        try
        {
            store.Open(identity);
            _boundary = store.Boundary;
            foreach (var row in store.Read(_boundary)) Decode(row); // Validate before applying ANY saved state.
        }
        catch { store.Dispose(); throw; }
    }
    private static void Validate(SaveQueueEntry entry)
    {
        if (entry.DeleteOwners is { } owners && owners.Count != (entry.Deletes?.Count ?? 0))
            throw new InvalidDataException("Item delete owners do not match the deletes.");
        if (entry.Post is not null && entry.Version is not (5 or 6)) throw new InvalidDataException("Mail operation requires SQL save version 5 or 6.");
        if (entry.Version == 6)
        {
            if (entry.Character is not null || entry.Upserts is not null || entry.Deletes is not null || entry.OperatorPosts is not null
                || entry.Exchange is not null || entry.Post is not { NeedsNoSnapshot: true } lot)
                throw new InvalidDataException("Incomplete snapshot-free operation SQL save entry.");
            lot.Validate();
            return;
        }
        if (entry.Version == 5)
        {
            if (entry.Character is not { Inventory: not null, Items: not null } character || entry.Upserts is null || entry.Deletes is null
                || entry.OperatorPosts is not null || entry.Exchange is not null || entry.Post is not { } post)
                throw new InvalidDataException("Incomplete mail operation SQL save entry.");
            post.Validate();
            if (post.NeedsNoSnapshot) throw new InvalidDataException("An operation without a character snapshot requires SQL save version 6.");
            if (post.CharId != character.Character.CharId) throw new InvalidDataException("Mail operation owner mismatch.");
            Validate(SaveQueueEntry.Full(character, entry.Upserts, entry.Deletes)); // the version-2 snapshot/receipt contract
            return;
        }
        if (entry.Version == 4)
        {
            if (entry.Character is not null || entry.OperatorPosts is not null || entry.Upserts is null || entry.Deletes is null
                || entry.Exchange is not { Count: 2 } exchange || exchange.Any(s => s is null)
                || exchange.Select(s => s.Character.CharId).Distinct().Count() != 2)
                throw new InvalidDataException("Incomplete two-player exchange SQL save entry.");
            foreach (var exchangeSnapshot in exchange)
            {
                // Reuse the version-2 snapshot/receipt contract; exchanges must include both inventories.
                Validate(SaveQueueEntry.Full(exchangeSnapshot with { QuestPostRequests = exchangeSnapshot.QuestPostRequests ?? [] }));
                if (exchangeSnapshot.Inventory is null || exchangeSnapshot.Items is null)
                    throw new InvalidDataException("Player exchange requires complete inventories.");
            }
            var items = exchange.SelectMany(s => s.Items!).ToList();
            if (items.Any(i => i.DlId <= 0) || items.Select(i => i.DlId).Distinct().Count() != items.Count)
                throw new InvalidDataException("Player exchange has invalid or shared inventory item identities.");
            return;
        }
        if (entry.Exchange is not null) throw new InvalidDataException("Exchange metadata requires SQL save version 4.");
        if (entry.Version == 3)
        {
            if (entry.Character is not null || entry.Upserts is not null || entry.Deletes is not null ||
                entry.OperatorPosts is not { Count: > 0 } posts || posts.Any(p => p is null) || posts.Select(p => p.OperationId).Distinct().Count() != posts.Count)
                throw new InvalidDataException("Incomplete server reward SQL save entry.");
            foreach (var post in posts) post.Validate();
            return;
        }
        bool full = entry.Character is not null && (entry.Upserts is null) == (entry.Deletes is null);
        bool direct = entry.Character is null && entry.Upserts is not null && entry.Deletes is not null;
        if (entry.Version is not (1 or 2) || entry.OperatorPosts is not null || (!full && !direct) || (entry.Version == 2 && !full))
            throw new InvalidDataException("Unsupported or incomplete SQL save entry.");
        if (entry.Character is { } s && (s.Character.CharId == 0 || s.Quests is null || s.Hotkeys is null ||
            s.Pets is null || s.Companions is null || s.Skills is null || (s.Inventory is null) != (s.Items is null)))
            throw new InvalidDataException("Incomplete character save snapshot.");
        if (entry.Character is { } snapshot)
        {
            if (entry.Version == 1 && (snapshot.QuestPostRequests is not null || snapshot.QuestPostReceipts is not null || entry.Upserts is not null))
                throw new InvalidDataException("Quest post metadata requires SQL save version 2.");
            if (entry.Version == 1 && snapshot.QuestChildIntents is { Count: > 0 })
                throw new InvalidDataException("Quest child metadata requires SQL save version 2.");
            foreach (var childIntent in snapshot.QuestChildIntents ?? [])
            {
                childIntent.Validate();
                if (childIntent.CharId != snapshot.Character.CharId)
                    throw new InvalidDataException("Quest child owner mismatch.");
            }
            foreach (var request in snapshot.QuestPostRequests ?? [])
            {
                request.Validate();
                if (request.CharId != snapshot.Character.CharId) throw new InvalidDataException("Quest post owner mismatch.");
            }
            if (snapshot.QuestPostReceipts is { } receipts &&
                (receipts.Contains(Guid.Empty) || receipts.Distinct().Count() != receipts.Count))
                throw new InvalidDataException("Invalid quest post receipts.");
        }
    }
    private static SaveQueueEntry Decode(StoredCharacterSave row)
    {
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Payload))) != row.Checksum)
            throw new InvalidDataException("SQL save checksum mismatch.");
        var entry = JsonSerializer.Deserialize<SaveQueueEntry>(row.Payload, Json)
            ?? throw new InvalidDataException("Empty SQL save payload.");
        Validate(entry);
        return entry;
    }
    public IReadOnlyList<SaveQueueEntry> ReadPending() => _store.Read(Boundary).Select(Decode).ToList();
    public long Append(SaveQueueEntry entry)
    {
        Validate(entry);
        var payload = JsonSerializer.Serialize(entry, Json); // Freeze every array before committing to SQL.
        var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        lock (_gate)
        {
            long sequence = _store.Append(Guid.NewGuid(), checksum, payload, entry.FencedCharacters());
            _boundary = Math.Max(_boundary, sequence);
            return sequence;
        }
    }
    public async Task DrainAsync(long boundary, Func<SaveQueueEntry, Task> apply)
    {
        await _drain.WaitAsync();
        try
        {
            var rows = _store.Read(boundary);
            var entries = rows.Select(Decode).ToList(); // Corruption cannot produce partial recovery.
            for (int i = 0; i < rows.Count; i++)
            {
                _store.AssertLease();
                await apply(entries[i]);
                _store.Acknowledge(rows[i].Sequence); // Includes a lease check; failed/ambiguous application stays queued.
            }
        }
        finally { _drain.Release(); }
    }
    public void Dispose() => _store.Dispose();
}
