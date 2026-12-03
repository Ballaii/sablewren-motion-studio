using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Sablewren.Core.Contracts;

namespace Sablewren.Core.Worker;

public enum WorkerExitCode { Completed = 0, Error = 1, Cancelled = 2, BadJob = 3 }
public sealed record WorkerResult(int ExitCode, WorkerEvent? TerminalEvent, string[] StandardError, string[] ProtocolIssues, bool Killed)
{
    public bool Succeeded => ExitCode == 0 && TerminalEvent?.Type == "completed" && ProtocolIssues.Length == 0;
}
public sealed class WorkerClient : IAsyncDisposable
{
    private readonly JobObject process;
    private readonly string jobId;
    private readonly TimeSpan cancelTimeout;
    private readonly Channel<WorkerEvent> events = Channel.CreateUnbounded<WorkerEvent>();
    private readonly ConcurrentQueue<string> errors = new();
    private readonly ConcurrentQueue<string> issues = new();
    private readonly SemaphoreSlim inputGate = new(1, 1);
    private int cancelRequested;
    private bool killed;
    private WorkerEvent? terminal;
    public Task<WorkerResult> Completion { get; }
    private WorkerClient(WorkerCommand command, string jobId, TimeSpan? cancelTimeout)
    {
        this.jobId = jobId;
        this.cancelTimeout = cancelTimeout ?? TimeSpan.FromSeconds(10);
        process = JobObject.Start(command);
        Completion = ObserveAsync();
    }
    public static WorkerClient Start(WorkerCommand command, string jobId, TimeSpan? cancelTimeout = null) => new(command, jobId, cancelTimeout);
    public async IAsyncEnumerable<WorkerEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in events.Reader.ReadAllAsync(cancellationToken)) yield return item;
    }
    private async Task ReadOutputAsync()
    {
        var expected = 0;
        while (await process.Output.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            try
            {
                var item = WorkerEvent.Parse(line);
                if (item.JobId != jobId) issues.Enqueue($"Unexpected job_id: {item.JobId}");
                if (item.Seq != expected) issues.Enqueue($"Sequence gap: expected {expected}, received {item.Seq}.");
                expected = item.Seq + 1;
                if (terminal is not null) issues.Enqueue("Event after terminal event.");
                if (item.IsTerminal) terminal = item;
                await events.Writer.WriteAsync(item).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
            { issues.Enqueue($"Invalid NDJSON: {ex.Message}: {line}"); }
        }
    }
    private async Task ReadErrorAsync()
    {
        while (await process.Error.ReadLineAsync().ConfigureAwait(false) is { } line) errors.Enqueue(line);
    }
    // Live diagnostics also include unknown event types via ReadEventsAsync.
    public string[] StandardError => errors.ToArray();
    public string[] ProtocolIssues => issues.ToArray();
    private async Task<WorkerResult> ObserveAsync()
    {
        try
        {
            var stdout = ReadOutputAsync();
            var stderr = ReadErrorAsync();
            var code = await process.WaitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            if (terminal is null && code != 3) issues.Enqueue("Worker exited without a terminal event.");
            if (terminal is not null)
            {
                var expected = terminal.Type switch { "completed" => 0, "cancelled" => 2, _ => 1 };
                if (code != expected) issues.Enqueue($"Exit code {code} disagrees with terminal {terminal.Type}.");
            }
            return new(code, terminal, errors.ToArray(), issues.ToArray(), killed);
        }
        finally { events.Writer.TryComplete(); }
    }
    public async Task CancelAsync()
    {
        if (Interlocked.Exchange(ref cancelRequested, 1) != 0) { await Completion.ConfigureAwait(false); return; }
        await inputGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Completion.IsCompleted)
            {
                try { await process.Input.WriteLineAsync("{\"type\":\"cancel\"}").ConfigureAwait(false); }
                catch (IOException) { /* Worker may have just exited. */ }
                finally { process.Input.Close(); }
            }
        }
        finally { inputGate.Release(); }
        if (await Task.WhenAny(Completion, Task.Delay(cancelTimeout)).ConfigureAwait(false) != Completion)
        {
            // Even a terminal event cannot excuse a worker/descendant that never exits.
            killed = true;
            process.Kill();
        }
        await Completion.ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync()
    {
        try { if (!Completion.IsCompleted) await CancelAsync().ConfigureAwait(false); }
        finally { process.Dispose(); inputGate.Dispose(); }
    }
}
