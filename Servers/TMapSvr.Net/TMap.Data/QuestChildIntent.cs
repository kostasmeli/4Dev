namespace TMap.Data;

/// <summary>
/// One generic quest-child activation (an ExecChildren child that is not a SendPost mail
/// continuation) frozen into a character save snapshot before it executes, so a crash
/// between a mid-flow journal append and the next checkpoint can replay it (issue #55).
/// SendPost children are excluded: their mail effects already have the durable post
/// operation journal (QuestPostIntent).
/// </summary>
public sealed record QuestChildIntent(Guid OperationId, uint ParentQuestId, uint ChildQuestId, uint CharId,
    uint Target, float X, float Y, float Z, int Version = 1)
{
    public void Validate()
    {
        if (Version != 1 || OperationId == Guid.Empty || CharId == 0 || ParentQuestId == 0 || ChildQuestId == 0 ||
            !float.IsFinite(X) || !float.IsFinite(Y) || !float.IsFinite(Z))
            throw new InvalidDataException("Invalid quest child operation.");
    }
}
