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
        try
        {
            var read = JsonSerializer.Deserialize<Session>(File.ReadAllText(path));
            // JSON can be valid and still not be a draft, for example with no list of ideas.
            if (read is not { Ideas: not null, Trail: not null, Typed: not null } || read.Ideas.Contains(null!) || read.Trail.Any(t => t?.Split('\n') is not [{ Length: > 0 }, _])) throw new JsonException("Not a draft");
            if (read.Center == "") read.Center = null; // start at the beginning, not at an item without a name
            return (read, null);
        }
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
