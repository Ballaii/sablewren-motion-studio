using Sablewren.Core.Settings;
using Sablewren.Core.Worker;
using Xunit;

namespace Sablewren.Core.Tests;

public sealed class PortableWorkerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "sablewren-portable-" + Guid.NewGuid().ToString("N"));

    private string CreateFile(params string[] parts)
    {
        var path = Path.Combine(new[] { directory }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("stale-repository")]
    public void BundledWorkerIsPreferredOverParentSearchAndStaleConfiguration(string? configured)
    {
        Directory.CreateDirectory(Path.Combine(directory, "contracts"));
        var app = Path.Combine(directory, "app");
        var bundled = Path.Combine(app, "worker");
        Directory.CreateDirectory(Path.Combine(bundled, "contracts"));
        Assert.Equal(bundled, WorkerLocator.FindRepository(configured is null or "" or " " ? configured : Path.Combine(directory, configured), app));
    }

    [Fact]
    public void ValidConfiguredRepositoryWinsAndMissingConfigurationStillThrowsWithoutBundle()
    {
        var repository = Path.Combine(directory, "repository");
        Directory.CreateDirectory(Path.Combine(repository, "contracts"));
        Directory.CreateDirectory(Path.Combine(directory, "worker", "contracts"));
        Assert.Equal(repository, WorkerLocator.FindRepository(repository, directory));
        Assert.Throws<DirectoryNotFoundException>(() => WorkerLocator.FindRepository(Path.Combine(directory, "missing"), repository));
    }

    [Fact]
    public void RuntimePythonPreservesRunAndClipExportArgumentsAndWorkingDirectory()
    {
        Directory.CreateDirectory(Path.Combine(directory, "contracts"));
        var runtime = CreateFile("python", "runtime", "python.exe");
        var settings = new AppSettings { RepoPath = directory };
        var job = Path.Combine(directory, "job with spaces.json");
        var run = Path.Combine(directory, "run with spaces");
        var clips = Path.Combine(run, "clips.json");
        var command = WorkerLocator.Locate(settings, job);
        Assert.Equal(runtime, command.FileName);
        Assert.Equal(Path.Combine(directory, "python"), command.WorkingDirectory);
        Assert.Equal(new[] { "-m", "sablewren.worker.cli", "run", "--job", job }, command.Arguments);
        var export = WorkerLocator.LocateClipExport(settings, run, clips);
        Assert.Equal(runtime, export.FileName);
        Assert.Equal(command.WorkingDirectory, export.WorkingDirectory);
        Assert.Equal(new[] { "-m", "sablewren.worker.cli", "export-clips", "--run", run, "--clips", clips }, export.Arguments);

        var venv = CreateFile("python", ".venv", "Scripts", "sablewren-worker.exe");
        Assert.Equal(venv, WorkerLocator.Locate(settings, job).FileName);
        settings.WorkerPath = CreateFile("custom-worker.exe");
        Assert.Equal(settings.WorkerPath, WorkerLocator.Locate(settings, job).FileName);
        settings.WorkerPath = Path.Combine(directory, "missing-worker.exe");
        Assert.Throws<FileNotFoundException>(() => WorkerLocator.Locate(settings, job));
    }

    [Fact]
    public void UvRemainsTheLastFallback()
    {
        Directory.CreateDirectory(Path.Combine(directory, "contracts"));
        var job = Path.Combine(directory, "job.json");
        var command = WorkerLocator.Locate(new AppSettings { RepoPath = directory }, job);
        Assert.Equal("uv", command.FileName);
        Assert.Equal(new[] { "run", "sablewren-worker", "run", "--job", job }, command.Arguments);
    }

    [Fact]
    public void BlenderDefaultUsesNewestExistingNumericVersionWithinMajorFive()
    {
        Assert.Null(AppSettings.FindDefaultBlender(directory));
        CreateFile("Blender 5.2", "blender.exe");
        CreateFile("Blender 5.9", "blender.exe");
        var newest = CreateFile("Blender 5.10.1", "blender.exe");
        CreateFile("Blender 6.0", "blender.exe");
        CreateFile("Blender 5.invalid", "blender.exe");
        Directory.CreateDirectory(Path.Combine(directory, "Blender 5.11"));
        Assert.Equal(newest, AppSettings.FindDefaultBlender(directory));
    }

    [Fact]
    public void LoadedMissingBlenderPathIsPreserved()
    {
        var missing = Path.Combine(directory, "missing-blender.exe");
        var path = Path.Combine(directory, "settings.json");
        new AppSettings { BlenderPath = missing }.Save(path);
        Assert.Equal(missing, AppSettings.Load(path).BlenderPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
