using System.Text.Json;

namespace Sablewren.Core.Contracts;

public sealed record StartedData(string WorkerVersion);
public sealed record ProgressData(double Fraction, string Message);
public sealed record WarningData(string Code, string Message);
public sealed record ErrorData(string Code, string Message, bool Recoverable, int? BlenderExitCode);
public sealed record CompletedData(string ManifestPath);

public sealed record WorkerEvent(string Protocol, string JobId, int Seq, string Type, string? Stage, JsonElement Data)
{
    public T Payload<T>() => Data.Deserialize<T>(ContractJson.Options) ?? throw new InvalidDataException("Missing event payload.");
    public bool IsTerminal => Type is "completed" or "cancelled" || Type == "error" && !Payload<ErrorData>().Recoverable;
    public bool IsKnown => Type is "started" or "progress" or "warning" or "error" or "completed" or "cancelled";
    public static WorkerEvent Parse(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("seq", out var sequence) || !sequence.TryGetInt32(out _) ||
            !root.TryGetProperty("protocol", out _) || !root.TryGetProperty("job_id", out _) || !root.TryGetProperty("type", out _))
            throw new InvalidDataException("Missing worker event envelope fields.");
        var value = JsonSerializer.Deserialize<WorkerEvent>(line, ContractJson.Options)
            ?? throw new InvalidDataException("Empty event.");
        if (value.Protocol != "worker/1" || string.IsNullOrWhiteSpace(value.JobId) || value.Seq < 0 ||
            string.IsNullOrWhiteSpace(value.Type) || value.Data.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid worker event envelope.");
        void Require(string name, params JsonValueKind[] kinds)
        {
            if (!value.Data.TryGetProperty(name, out var property) || !kinds.Contains(property.ValueKind))
                throw new InvalidDataException($"Invalid {value.Type} payload field: {name}");
        }
        switch (value.Type)
        {
            case "started": Require("worker_version", JsonValueKind.String); break;
            case "progress":
                Require("fraction", JsonValueKind.Number); Require("message", JsonValueKind.String);
                var fraction = value.Data.GetProperty("fraction").GetDouble();
                if (!double.IsFinite(fraction) || fraction < 0 || fraction > 1) throw new InvalidDataException("Invalid progress fraction.");
                break;
            case "warning": Require("code", JsonValueKind.String); Require("message", JsonValueKind.String); break;
            case "error":
                Require("code", JsonValueKind.String); Require("message", JsonValueKind.String);
                Require("recoverable", JsonValueKind.True, JsonValueKind.False); break;
            case "completed": Require("manifest_path", JsonValueKind.String); break;
        }
        return value;
    }
}
