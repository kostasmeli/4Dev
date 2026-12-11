using TMap.Data;

namespace TMap.Server.Tests;

/// <summary>The fence rows of migration 077 across every Map server's queue (the shared SQL table): (owner, sequence, character).</summary>
internal sealed class MemoryFenceBoard
{
    public readonly List<(string Owner, long Sequence, uint CharId)> Rows = new();
}

// Test double only. Production always constructs CharacterSaveQueueStore backed by SQL Server.
internal sealed class MemorySaveQueueState
{
    public readonly SortedDictionary<long, StoredCharacterSave> Rows = new();
    public long Sequence;
    public string? Identity;
    public bool Owned;
    /// <summary>The queue owner key; servers sharing a <see cref="MemoryFenceBoard"/> use distinct ones.</summary>
    public string Owner = "owner";
}
internal sealed class MemorySaveQueueStore(MemorySaveQueueState? state = null, MemoryFenceBoard? board = null) : ICharacterSaveQueueStore
{
    public MemorySaveQueueState State { get; } = state ?? new();
    public MemoryFenceBoard Board { get; } = board ?? new();
    public bool FailAppend;
    public bool LoseLease;
    private bool _owned;
    public void Open(string identity)
    {
        if (State.Owned) throw new IOException("SQL ownership conflict");
        if (State.Identity is not null && State.Identity != identity) throw new InvalidDataException("SQL database identity mismatch");
        if (State.Identity is null && State.Rows.Count != 0) throw new InvalidDataException("Missing SQL owner identity");
        State.Identity = identity; State.Owned = true; _owned = true;
    }
    public void AssertLease() { if (!_owned || LoseLease) throw new IOException("SQL lease lost"); }
    public long Boundary { get { lock (Board) { AssertLease(); return State.Rows.Count == 0 ? 0 : State.Rows.Keys.Max(); } } }
    public int Count { get { lock (Board) { AssertLease(); return State.Rows.Count; } } }
    public long Append(Guid id, string checksum, string payload, IReadOnlyCollection<uint> chars)
    {
        lock (Board)
        {
            AssertLease(); if (FailAppend) throw new IOException("SQL enqueue unavailable");
            long seq = ++State.Sequence; State.Rows.Add(seq, new(seq, checksum, payload));
            foreach (uint charId in chars) Board.Rows.Add((State.Owner, seq, charId));   // the same batch as the queue row
            return seq;
        }
    }
    public bool IsFencedByOther(uint charId) { lock (Board) { AssertLease(); return Board.Rows.Any(f => f.CharId == charId && f.Owner != State.Owner); } }
    public IReadOnlyList<StoredCharacterSave> Read(long boundary)
    { lock (Board) { AssertLease(); return State.Rows.Values.Where(r => r.Sequence <= boundary).ToArray(); } }
    public void Acknowledge(long sequence) { lock (Board) { AssertLease(); State.Rows.Remove(sequence); Board.Rows.RemoveAll(f => f.Owner == State.Owner && f.Sequence == sequence); } }   // ON DELETE CASCADE
    public void Dispose() { if (_owned) State.Owned = false; _owned = false; }
}
