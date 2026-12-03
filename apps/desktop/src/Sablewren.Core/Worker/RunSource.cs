namespace Sablewren.Core.Worker;

public static class RunSource
{
    public static double FirstSourceTime(string rawPath, double fallback)
    {
        using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rawPath));
        var root = data.RootElement;
        if (!root.TryGetProperty("frames", out var frames) || frames.GetArrayLength() == 0) return fallback;
        var first = frames[0];
        if (root.TryGetProperty("source", out var source) && source.TryGetProperty("time_base", out var timeBase) &&
            first.TryGetProperty("pts", out var pts))
        {
            var parts = timeBase.GetString()?.Split('/');
            if (parts?.Length == 2 && double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var numerator) &&
                double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var denominator) && denominator > 0)
            {
                var seconds = pts.GetDouble() * numerator / denominator;
                if (double.IsFinite(seconds)) return seconds;
            }
        }
        return fallback;
    }
}
