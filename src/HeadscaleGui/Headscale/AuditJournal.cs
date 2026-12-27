using System.Text.Json;

namespace HeadscaleGui.Headscale;

public sealed record AuditEvent(DateTimeOffset At, string Action);

public sealed class AuditJournal(IWebHostEnvironment environment, IConfiguration settings)
{
    private readonly string path = Path.Combine(
        settings["Panel:DataDirectory"] ?? Path.Combine(environment.ContentRootPath, "data"), "audit.jsonl");
    private readonly SemaphoreSlim gate = new(1);

    public async Task Record(string action)
    {
        await gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var line = JsonSerializer.Serialize(new AuditEvent(DateTimeOffset.UtcNow, action));
            await File.AppendAllTextAsync(path, line + Environment.NewLine);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<AuditEvent[]> Recent(int count = 200)
    {
        await gate.WaitAsync();
        try
        {
            if (!File.Exists(path))
                return [];

            return File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(count).Reverse().Select(line =>
                {
                    try { return JsonSerializer.Deserialize<AuditEvent>(line); }
                    catch (JsonException) { return null; }
                }).OfType<AuditEvent>().ToArray();
        }
        finally
        {
            gate.Release();
        }
    }
}
