using Microsoft.Extensions.Logging;
using TMap.Data;

namespace TMap.Server.Map;

public sealed partial class MapService
{
    // Generic (non-SendPost) ExecChildren activations staged before execution and frozen
    // into character snapshots (issue #55). A mid-flow checkpoint (e.g. a SendPost sibling's
    // journal commit) can capture the parent's completion before later siblings fire; the
    // staged intents in that snapshot let entry recovery replay exactly the missing ones.
    private readonly Dictionary<Character, List<QuestChildIntent>> _questChildRequests = new();
    private readonly Dictionary<uint, List<QuestChildIntent>> _recoveredChildIntents = new();
    private bool _recordingChildIntents;

    private QuestChildIntent? StageChildIntent(ClientSession s, Character ch, uint parentQuestId, uint childQuestId,
        uint target, float x, float y, float z)
    {
        if (_gameDb is null || !s.IsMain || !ch.DbLoaded || ch.TournamentBackup is not null) return null;
        var intent = new QuestChildIntent(Guid.NewGuid(), parentQuestId, childQuestId, ch.CharId, target, x, y, z);
        intent.Validate();
        if (!_questChildRequests.TryGetValue(ch, out var list))
            _questChildRequests[ch] = list = new();
        list.Add(intent);
        return intent;
    }

    private void UnstageChildIntent(Character ch, QuestChildIntent intent)
    {
        if (!_questChildRequests.TryGetValue(ch, out var list)) return;
        list.RemoveAll(i => i.OperationId == intent.OperationId);
        if (list.Count == 0) _questChildRequests.Remove(ch);
    }

    private List<QuestChildIntent>? PendingChildIntents(Character ch)
        => _questChildRequests.TryGetValue(ch, out var list) && list.Count > 0 ? list.ToList() : null;

    /// <summary>Keeps the latest applied snapshot's unexecuted child intents per character for
    /// entry replay. Replace (not union) semantics: a snapshot lists exactly the intents that
    /// were staged-but-unexecuted at its capture, and its quest log already reflects every
    /// executed child, so the newest snapshot per character is authoritative. Recording runs
    /// only inside recovery drains (flag set by RecoverPendingSavesAsync), and entry replay
    /// consumes the map before post-continuation snapshots can replace it.</summary>
    private void RecordRecoveredChildIntents(CharacterSaveSnapshot snapshot)
    {
        if (!_recordingChildIntents) return;
        if (snapshot.QuestChildIntents is { Count: > 0 } intents)
            _recoveredChildIntents[snapshot.Character.CharId] = intents.ToList();
        else
            _recoveredChildIntents.Remove(snapshot.Character.CharId);
    }

    /// <summary>After post continuations at entry: replay generic child activations that a
    /// crash-window snapshot journaled but the loaded quest log does not yet show. Children
    /// already fired (present in the log with a trigger) are skipped, so a checkpoint taken
    /// after their execution never replays them twice.</summary>
    public async Task RecoverQuestChildContinuationsAsync(ClientSession s)
    {
        if (_gameDb is null || !s.IsMain || s.Char is not { DbLoaded: true, TournamentBackup: null } ch) return;
        if (!_recoveredChildIntents.TryGetValue(ch.CharId, out var intents) || intents.Count == 0) return;
        _recoveredChildIntents.Remove(ch.CharId);
        using var responses = s.DeferResponses();
        try
        {
            int processed = 0;
            foreach (var intent in intents)
            {
                if (++processed > 1024) throw new InvalidDataException("Quest child continuation limit exceeded.");
                intent.Validate();
                if (intent.CharId != ch.CharId) throw new InvalidDataException("Quest child intent owner mismatch.");
                if (_templates.Quest(intent.ChildQuestId) is not { } child)
                {
                    // The chart changed since journaling: skip the activation rather than deny entry.
                    _log.LogWarning("Journaled quest child {Child} of {Parent} for {Character} has no chart row; skipped.",
                        intent.ChildQuestId, intent.ParentQuestId, ch.CharId);
                    continue;
                }
                if (ch.FindQuest(intent.ChildQuestId) is { TriggerCount: not 0 }) continue; // already fired
                if (CanRunQuest(ch, child, out _) != QctNone) continue;
                ExecQuest(s, ch, child, intent.Target, intent.X, intent.Y, intent.Z);
            }
            await QueueCharacterSave(s);
            await RecoverPendingSavesAsync();
        }
        catch
        {
            responses.Discard();
            QuarantinePersistence(s);
            throw;
        }
    }
}
