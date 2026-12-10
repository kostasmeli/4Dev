using Microsoft.Extensions.Logging;

namespace TMap.Server.Map;

/// <summary>
/// Operator audit trail of the Map server: one structured event per completed player-facing transfer of items or gold.
/// Written to the <see cref="Category"/> logger through the normal Serilog pipeline, so operators mute or reroute it with
/// <c>Serilog:MinimumLevel:Override:Audit</c> (docs/setup/troubleshooting.md). Events are emitted only after the action
/// succeeded, never for a refused one.
/// </summary>
public static class AuditEvents
{
    public const string Category = "Audit";

    public static readonly EventId DealCompleted = new(9001, nameof(DealCompleted));
    public static readonly EventId AuctionRegistered = new(9010, nameof(AuctionRegistered));
    public static readonly EventId AuctionBid = new(9011, nameof(AuctionBid));
    public static readonly EventId AuctionBought = new(9012, nameof(AuctionBought));
    public static readonly EventId AuctionSettled = new(9013, nameof(AuctionSettled));
    public static readonly EventId StoreBought = new(9020, nameof(StoreBought));
    public static readonly EventId StoreSold = new(9021, nameof(StoreSold));
    public static readonly EventId StoreTraded = new(9022, nameof(StoreTraded));
    public static readonly EventId QuestItemTaken = new(9023, nameof(QuestItemTaken));
    public static readonly EventId ItemDestroyed = new(9030, nameof(ItemDestroyed));
    public static readonly EventId ItemPickedUp = new(9031, nameof(ItemPickedUp));
    public static readonly EventId MailSent = new(9040, nameof(MailSent));
    public static readonly EventId MailTaken = new(9041, nameof(MailTaken));

    /// <summary>One item as <c>templateId x count #uid</c> (uid 0 = not persisted yet).</summary>
    public static string Describe(Item item) => Describe(item.TemplateId, item.Count, item.DlId);

    public static string Describe(ushort templateId, byte count, long uid) => $"{templateId}x{count}#{uid}";
}
