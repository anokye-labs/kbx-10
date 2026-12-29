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
    /// <summary>The draft on disk could be neither read nor copied, so nothing may be saved over it.</summary>
    private bool _keepOld;
    [System.Text.Json.Serialization.JsonIgnore] public bool CanSave => !_keepOld;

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
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            // Each copy gets its own name, so a second bad draft does not replace the first.
            try { File.Copy(path, $"{path}.unreadable-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}"); return (new(), "The last draft could not be read. A copy was kept."); }
            catch (Exception copying) when (copying is IOException or UnauthorizedAccessException) { return (new() { _keepOld = true }, "The last draft could not be read or copied. It is untouched, and new ideas are not being saved."); }
        }
    }

    public void Save(string path)
    {
        if (_keepOld) throw new IOException("The old draft could not be copied, so nothing is saved over it");
        SavedAt = DateTimeOffset.Now;
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create)) { JsonSerializer.Serialize(stream, this); stream.Flush(true); }
        File.Move(temp, path, true); // a crash leaves the old draft or the new one, not half of one
    }
}
