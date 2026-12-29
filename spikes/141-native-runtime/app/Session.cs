using System.Text.Json;
namespace Kbx10Spike;

/// <summary>App-local presentation state and an unpublished idea draft. It never writes to a knowledge source.</summary>
public sealed class Session
{
    public string? Center { get; set; }
    public string? Focus { get; set; }
    public List<string> Trail { get; set; } = [];
    public List<string> Ideas { get; set; } = [];
    /// <summary>Text in the idea box that has not been added yet.</summary>
    public string Typed { get; set; } = "";
    public DateTimeOffset? SavedAt { get; set; }

    public static (Session Session, string? Problem) Load(string path)
    {
        if (!File.Exists(path)) return (new(), null);
        try { return (JsonSerializer.Deserialize<Session>(File.ReadAllText(path)) ?? new(), null); }
        catch (Exception error) when (error is JsonException or IOException)
        {
            File.Copy(path, path + ".unreadable", true); // keep the evidence, never overwrite it silently
            return (new(), "The last draft could not be read. A copy was kept.");
        }
    }

    public void Save(string path)
    {
        SavedAt = DateTimeOffset.Now;
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create)) { JsonSerializer.Serialize(stream, this); stream.Flush(true); }
        File.Move(temp, path, true); // a crash leaves the old draft or the new one, not half of one
    }
}
