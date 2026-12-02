using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;

/// <summary>Launcher-only shutdown deadline, matching the fixed upstream five-second grace.</summary>
/// <remarks>The timer begins at the first exit request, including requests made during activation.
/// It bounds cooperative plugin cleanup without imposing a timeout on ordinary startup.</remarks>
internal sealed class ApplicationShutdown : IHostLifetime, IDisposable
{
    private readonly object gate = new();
    private readonly TaskCompletionSource<int> request = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Timer? deadline;
    private int exitCode;
    private bool interrupted;
    private bool disposed;

    private readonly PosixSignalRegistration interrupt;
    private readonly PosixSignalRegistration terminate;
    private readonly PosixSignalRegistration quit;

    internal ApplicationShutdown()
    {
        interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
        terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
        quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, OnSignal);
    }

    // The CLI owns process signals from before activation until the session finishes disposal.
    // The Generic Host continues to own its hosted services and StopAsync.
    Task IHostLifetime.WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    Task IHostLifetime.StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void OnSignal(PosixSignalContext signal)
    {
        var code = signal.Signal == PosixSignal.SIGINT ? 130 : 0;
        lock (gate)
        {
            if (disposed)
                return;
            signal.Cancel = true;
            if (!request.Task.IsCompleted)
            {
                interrupted = true;
                Start(code);
                return;
            }
        }

        Environment.Exit(code);
    }

    internal Task<int> Requested => request.Task;

    internal void Request(int code)
    {
        lock (gate)
        {
            if (disposed || request.Task.IsCompleted)
                return;
            Start(code);
        }
    }

    private void Start(int code)
    {
        exitCode = code;
        deadline = new Timer(
            _ =>
            {
                Console.Error.WriteLine("Application shutdown exceeded its five-second grace; forcing process exit.");
                Environment.Exit(Volatile.Read(ref exitCode));
            },
            null,
            TimeSpan.FromSeconds(5),
            Timeout.InfiniteTimeSpan);
        request.TrySetResult(code);
    }

    internal bool Interrupted
    {
        get
        {
            lock (gate)
                return interrupted;
        }
    }

    internal int Fail()
    {
        lock (gate)
        {
            if (!interrupted)
                exitCode = 1;
            return exitCode;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            deadline?.Dispose();
        }

        interrupt.Dispose();
        terminate.Dispose();
        quit.Dispose();
    }
}
