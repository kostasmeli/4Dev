/// <summary>The server group whose topology the checks load: the Map configuration's, else the options default.</summary>
internal static class CheckGroup
{
    public static readonly byte Id = byte.Parse(Environment.GetEnvironmentVariable("Map__GroupId") ?? new TMap.Server.MapServerOptions().GroupId.ToString());
}
