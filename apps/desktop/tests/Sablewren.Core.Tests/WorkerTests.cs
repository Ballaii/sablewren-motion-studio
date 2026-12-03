using System.Diagnostics;
using Sablewren.Core.Contracts;
using Sablewren.Core.Worker;
using Xunit;
namespace Sablewren.Core.Tests;
public sealed class WorkerTests
{
    [Theory]
    [InlineData("{\"protocol\":\"worker/1\",\"job_id\":\"test\",\"type\":\"cancelled\",\"data\":{}}")]
    [InlineData("{\"protocol\":\"worker/1\",\"job_id\":\"test\",\"seq\":0,\"type\":\"error\",\"data\":{}}")]
    [InlineData("{\"protocol\":\"worker/1\",\"job_id\":\"test\",\"seq\":0,\"type\":\"progress\",\"data\":{\"fraction\":2,\"message\":\"bad\"}}")]
    public void InvalidEventPayloadIsRejected(string json) => Assert.Throws<InvalidDataException>(() => WorkerEvent.Parse(json));
    private static WorkerClient Start(string mode, TimeSpan? timeout = null) => WorkerClient.Start(new(
        Path.Combine(AppContext.BaseDirectory, "fake-worker", "Sablewren.FakeWorker.exe"), [mode], AppContext.BaseDirectory), "test", timeout);
    [Theory]
    [InlineData("normal", 0, true)] [InlineData("error", 1, false)] [InlineData("badjob", 3, false)]
    public async Task EventsStderrAndExitCodes(string mode, int code, bool success)
    {
        await using var worker = Start(mode);
        var events = new List<WorkerEvent>();
        await foreach (var item in worker.ReadEventsAsync()) events.Add(item);
        var result = await worker.Completion.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(code, result.ExitCode); Assert.Equal(success, result.Succeeded);
        Assert.Empty(result.ProtocolIssues);
        if (mode == "badjob") Assert.Empty(events);
        else { Assert.Contains("fake stderr", result.StandardError); Assert.Equal("started", events[0].Type); Assert.Contains(events, e => !e.IsKnown); }
        if (success) Assert.Equal(.5, events.First(e => e.Type == "progress").Payload<ProgressData>().Fraction);
    }
    [Theory] [InlineData("gap", "Sequence gap")] [InlineData("malformed", "Invalid NDJSON")] [InlineData("mismatch", "disagrees")]
    public async Task ProtocolFailuresAreReported(string mode, string issue)
    {
        await using var worker = Start(mode);
        var result = await worker.Completion.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(result.Succeeded); Assert.Contains(result.ProtocolIssues, value => value.Contains(issue));
    }
    [Fact] public async Task CancelSendsLineThenClosesStdin()
    {
        await using var worker = Start("cancel");
        await foreach (var item in worker.ReadEventsAsync()) { Assert.Equal("started", item.Type); break; }
        Assert.False(worker.Completion.IsCompleted);
        await worker.CancelAsync().WaitAsync(TimeSpan.FromSeconds(15));
        var result = await worker.Completion;
        Assert.Equal(2, result.ExitCode); Assert.Equal("cancelled", result.TerminalEvent?.Type);
        Assert.Contains("cancel={\"type\":\"cancel\"};eof=True", result.StandardError);
        Assert.False(result.Killed); Assert.Empty(result.ProtocolIssues);
    }
    [Theory] [InlineData("hang")] [InlineData("tree")]
    public async Task TimeoutKillsWorkerAndDescendants(string mode)
    {
        await using var worker = Start(mode, TimeSpan.FromMilliseconds(300));
        await foreach (var item in worker.ReadEventsAsync()) { Assert.Equal("started", item.Type); break; }
        await worker.CancelAsync().WaitAsync(TimeSpan.FromSeconds(15));
        var result = await worker.Completion;
        Assert.True(result.Killed); Assert.NotEqual(0, result.ExitCode);
        if (mode == "tree")
        {
            var pid = int.Parse(Assert.Single(result.StandardError, s => s.StartsWith("child="))[6..]);
            try { using var child = Process.GetProcessById(pid); Assert.True(child.HasExited); }
            catch (ArgumentException) { /* Already reaped. */ }
        }
    }
}
