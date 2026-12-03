using Sablewren.Core.Worker;
using Xunit;

namespace Sablewren.Core.Tests;

public sealed class RunSourceTests
{
    [Fact]
    public void TrimmedPreviewOffsetUsesSourcePtsInsteadOfRebasedTime()
    {
        var path = Path.Combine(Path.GetTempPath(), "sablewren-offset-" + Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, """{"source":{"time_base":"1/30000"},"frames":[{"pts":240240,"time_s":0}]}""");
            Assert.Equal(8.008, RunSource.FirstSourceTime(path, 8), 6);
            File.WriteAllText(path, """{"frames":[]}""");
            Assert.Equal(38, RunSource.FirstSourceTime(path, 38));
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void ResolvesAbsoluteWorkerRelativeAndRunRelativeSources()
    {
        var root = Path.Combine(Path.GetTempPath(), "sablewren-source-" + Guid.NewGuid());
        var worker = Path.Combine(root, "python");
        var run = Path.Combine(root, "run");
        Directory.CreateDirectory(worker);
        Directory.CreateDirectory(run);
        try
        {
            var source = Path.Combine(root, "video.mp4");
            File.WriteAllText(source, "test");
            Assert.Equal(source, RunSource.Resolve(source, run, worker));
            Assert.Equal(source, RunSource.Resolve("../video.mp4", run, worker));
            var local = Path.Combine(run, "local.mp4");
            File.WriteAllText(local, "test");
            Assert.Equal(local, RunSource.Resolve("local.mp4", run, worker));
            File.WriteAllText(Path.Combine(worker, "local.mp4"), "worker takes precedence");
            Assert.Equal(Path.Combine(worker, "local.mp4"), RunSource.Resolve("local.mp4", run, worker));
            Assert.Equal(local, RunSource.Resolve("local.mp4", run, null));
            Assert.Null(RunSource.Resolve("missing.mp4", run, worker));
            Assert.Null(RunSource.Resolve(Path.Combine(root, "missing.mp4"), run, worker));
        }
        finally { Directory.Delete(root, true); }
    }
}
