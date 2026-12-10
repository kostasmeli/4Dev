using Microsoft.Extensions.Logging;

namespace TControl.Server;

/// <summary>
/// Operator audit trail of the Control server: one structured event per GM command that was authorized and relayed.
/// Written to the <see cref="Category"/> logger through the normal Serilog pipeline, so operators mute or reroute it with
/// <c>Serilog:MinimumLevel:Override:Audit</c> (docs/setup/troubleshooting.md). Refused commands emit nothing.
/// </summary>
public static class AuditEvents
{
    public const string Category = "Audit";

    public static readonly EventId Announcement = new(9101, nameof(Announcement));
    public static readonly EventId Kick = new(9102, nameof(Kick));
    public static readonly EventId Move = new(9103, nameof(Move));
    public static readonly EventId Ban = new(9104, nameof(Ban));
    public static readonly EventId ChatBan = new(9105, nameof(ChatBan));
}
