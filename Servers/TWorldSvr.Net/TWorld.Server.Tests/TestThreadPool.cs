using System.Runtime.CompilerServices;

namespace TWorld.Server.Tests;

/// <summary>
/// The fixtures block threads on purpose (<see cref="TcpTestClient"/> connects and reads synchronously) while every parallel
/// test class also runs a real <see cref="WorldTestHost"/> server. At the default minimum (one thread per core) the pool
/// starves at the start of a run and the server's accept/read continuations wait seconds for a thread, which is longer
/// than the 5 s receive deadlines: a connected client gets no answer. Measured: connect-to-accept lag up to 4.3 s,
/// 3 of 25 full runs failed; with the minimum raised it was 0.2 s at most over 40 runs.
/// </summary>
internal static class TestThreadPool
{
    private const int MinThreads = 256;

    [ModuleInitializer]
    internal static void Provision() => ThreadPool.SetMinThreads(MinThreads, MinThreads);
}
