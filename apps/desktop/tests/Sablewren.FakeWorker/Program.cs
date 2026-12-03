using System.Text.Json;

var mode = args[0];
var seq = 0;
void Emit(string type, object data) => Console.WriteLine(JsonSerializer.Serialize(new { protocol = "worker/1", job_id = "test", seq = seq++, type, stage = "decode", data }));
if (mode == "child") { await Task.Delay(Timeout.Infinite); return 0; }
if (mode == "badjob") return 3;
Emit("started", new { worker_version = "fake/1" });
Console.Error.WriteLine("fake stderr");
if (mode is "cancel" or "hang" or "tree")
{
    if (mode == "tree")
    {
        var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "child") { UseShellExecute = false, CreateNoWindow = true });
        Console.Error.WriteLine($"child={child!.Id}");
    }
    var line = await Console.In.ReadLineAsync();
    var eof = await Console.In.ReadLineAsync();
    Console.Error.WriteLine($"cancel={line};eof={eof is null}");
    if (mode is "hang" or "tree") await Task.Delay(Timeout.Infinite);
    Emit("cancelled", new { });
    return 2;
}
if (mode == "gap") seq++;
if (mode == "malformed") Console.WriteLine("this is not json");
Emit("future_event", new { value = 5 });
Emit("progress", new { fraction = .5, message = "Working" });
if (mode == "error") { Emit("error", new { code = "FAKE", message = "Failure", recoverable = false }); return 1; }
// Holding stdin open is required: premature EOF must fail the normal-run test.
var input = Task.Run(() => Console.ReadLine());
if (await Task.WhenAny(input, Task.Delay(80)) == input) return 1;
Emit("completed", new { manifest_path = "manifest.json" });
return mode == "mismatch" ? 1 : 0;
