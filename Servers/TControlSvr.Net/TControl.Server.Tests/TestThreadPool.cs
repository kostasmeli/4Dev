using System.Runtime.CompilerServices;

namespace TControl.Server.Tests;

/// <summary>
/// The fixtures block threads on purpose (<see cref="WireTestClient"/> connects and reads synchronously) while parallel
/// test classes also run real sockets and child processes. At the default minimum (one thread per core) the pool can
/// starve at the start of a run and the server's accept/read continuations wait for a thread past the 5 s receive
/// deadlines. Same fix as the World tests; kept local so the test projects stay independent.
/// </summary>
internal static class TestThreadPool
{
    private const int MinThreads = 256;

    [ModuleInitializer]
    internal static void Provision() => ThreadPool.SetMinThreads(MinThreads, MinThreads);
}
