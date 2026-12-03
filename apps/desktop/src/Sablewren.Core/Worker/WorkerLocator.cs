using Sablewren.Core.Settings;

namespace Sablewren.Core.Worker;

public sealed record WorkerCommand(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory);
public static class WorkerLocator
{
    public static string FindRepository(string? configured = null)
        => FindRepository(configured, AppContext.BaseDirectory);
    internal static string FindRepository(string? configured, string baseDirectory)
    {
        var bundled = Path.Combine(baseDirectory, "worker");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (Directory.Exists(Path.Combine(configured, "contracts"))) return Path.GetFullPath(configured);
            if (Directory.Exists(Path.Combine(bundled, "contracts"))) return Path.GetFullPath(bundled);
            throw new DirectoryNotFoundException("Configured repository does not contain contracts/.");
        }
        if (Directory.Exists(Path.Combine(bundled, "contracts"))) return Path.GetFullPath(bundled);
        foreach (var start in new[] { Environment.CurrentDirectory, baseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "contracts"))) return dir.FullName;
        throw new DirectoryNotFoundException("Select the Sablewren repository in Settings.");
    }
    public static WorkerCommand Locate(AppSettings settings, string jobPath)
        => LocateCommand(settings, ["run", "--job", Path.GetFullPath(jobPath)]);
    public static WorkerCommand LocateClipExport(AppSettings settings, string runPath, string clipsPath)
        => LocateCommand(settings, ["export-clips", "--run", Path.GetFullPath(runPath), "--clips", Path.GetFullPath(clipsPath)]);
    private static WorkerCommand LocateCommand(AppSettings settings, string[] arguments)
    {
        var python = Path.Combine(FindRepository(settings.RepoPath), "python");
        var worker = string.IsNullOrWhiteSpace(settings.WorkerPath) ? Path.Combine(python, ".venv", "Scripts", "sablewren-worker.exe") : settings.WorkerPath;
        if (File.Exists(worker)) return new(Path.GetFullPath(worker), arguments, python);
        if (!string.IsNullOrWhiteSpace(settings.WorkerPath)) throw new FileNotFoundException("Configured worker not found.", worker);
        var runtimePython = Path.Combine(python, "runtime", "python.exe");
        if (File.Exists(runtimePython)) return new(runtimePython, ["-m", "sablewren.worker.cli", .. arguments], python);
        return new("uv", ["run", "sablewren-worker", .. arguments], python);
    }
}
