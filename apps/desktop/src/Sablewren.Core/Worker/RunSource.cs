namespace Sablewren.Core.Worker;

public static class RunSource
{
    public static string? Resolve(string sourcePath, string runDirectory, string? workerDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return null;
        if (Path.IsPathFullyQualified(sourcePath))
            return File.Exists(sourcePath) ? Path.GetFullPath(sourcePath) : null;
        // Historical CLI jobs interpret paths against the worker's working directory.
        foreach (var root in new[] { workerDirectory, runDirectory }.Where(p => p is not null))
        {
            var candidate = Path.GetFullPath(sourcePath, root!);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
