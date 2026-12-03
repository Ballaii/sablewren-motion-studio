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
}
