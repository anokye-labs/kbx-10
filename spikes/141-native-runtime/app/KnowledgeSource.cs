using System.Text.Json;
namespace Kbx10Spike;

public sealed record Item(string Id, string Title, string Cluster, string? Icon, int Links)
{
    /// <summary>How it relates to the topic on screen, in words.</summary>
    public string Kind { get; init; } = "";
    public override string ToString() => Title;
    public Microsoft.UI.Xaml.Media.Brush Tint => Look.Tint(Cluster);
}
public sealed record Relation(string From, string To, string Kind);
public sealed record Cluster(string Id, string Name, string Color);
public sealed record Opened(string Start, string? AsOf, int Nodes, int Relationships, string? Engine, int LoadMs, int ProcessId, IReadOnlyList<Cluster> Clusters);
/// <summary>Total counts every item in the neighborhood, including those left out by the limit.</summary>
public sealed record Around(IReadOnlyList<Item> Items, IReadOnlyList<Relation> Relations, int Total);
public sealed record Document(Item Item, string Markdown, IReadOnlyList<Item> Related);
public sealed class ItemMissingException(string message) : Exception(message);

/// <summary>
/// Reading knowledge. The spike has one source, a local Engine; a remote reader could be another.
/// It cannot carry a live session, which also needs commands, ordered changes and participants. That belongs beside it.
/// Calls throw IOException or TimeoutException when the source is lost, which also raises Lost once.
/// </summary>
public interface IKnowledgeSource : IDisposable
{
    event Action<string>? Lost;
    Task<Opened> OpenAsync();
    Task<Around> AroundAsync(string id, int limit);
    Task<Document> ReadAsync(string id);
    /// <summary>Test only: "exit" or "hang".</summary>
    Task BreakAsync(string how);
}

public sealed class LocalEngineSource(string folder, string set, bool faults) : IKnowledgeSource
{
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5), Slow = TimeSpan.FromSeconds(60);
    private readonly EngineClient _engine = new(folder, faults);
    public event Action<string>? Lost { add => _engine.Stopped += value; remove => _engine.Stopped -= value; }

    public async Task<Opened> OpenAsync()
    {
        var hello = await _engine.CallAsync("initialize", new { protocolVersions = new[] { "0.1" } }, Slow);
        var kb = await _engine.CallAsync("kb.open", File.Exists(Config) ? new { manifestPath = Path.Combine(folder, set + ".json"), configPath = Config } : new { manifestPath = Path.Combine(folder, set + ".json") } as object, Slow);
        return new(kb.GetProperty("start").GetString()!, kb.GetProperty("generatedAt").GetString()?[..10], kb.GetProperty("nodes").GetInt32(),
            kb.GetProperty("relationships").GetInt32(), hello.GetProperty("engine").GetProperty("version").GetString(), kb.GetProperty("loadMs").GetInt32(), hello.GetProperty("pid").GetInt32(),
            kb.GetProperty("clusters").EnumerateArray().Select(c => new Cluster(c.GetProperty("id").GetString()!, c.GetProperty("name").GetString()!, c.GetProperty("color").GetString()!)).ToList());
    }
    private string Config => Path.Combine(folder, set + ".config.json");
    private static Item ToItem(JsonElement n) => new(n.GetProperty("id").GetString()!, n.GetProperty("title").GetString()!, n.GetProperty("cluster").GetString() ?? "", n.GetProperty("icon").GetString(), n.GetProperty("links").GetInt32());

    public async Task<Around> AroundAsync(string id, int limit)
    {
        var view = await Ask("graph.neighborhood", new { id, maxNodes = limit });
        return new(view.GetProperty("nodes").EnumerateArray().Select(ToItem).DistinctBy(n => n.Id).ToList(), // two items can share an id, and only the first can be opened
            view.GetProperty("relationships").EnumerateArray().Select(r => new Relation(r.GetProperty("from").GetString()!, r.GetProperty("to").GetString()!, r.GetProperty("kind").GetString()!)).ToList(), view.GetProperty("totalNodes").GetInt32());
    }

    public async Task<Document> ReadAsync(string id)
    {
        var node = await Ask("graph.node", new { id });
        return new(ToItem(node), node.TryGetProperty("markdown", out var text) ? text.GetString() ?? "" : "", node.GetProperty("related").EnumerateArray().Select(ToItem).ToList());
    }
    public Task BreakAsync(string how) => _engine.CallAsync("test." + how, null, Quick);
    public void Dispose() => _engine.Dispose();

    private async Task<JsonElement> Ask(string method, object args)
    {
        try { return await _engine.CallAsync(method, args, Quick); }
        catch (EngineException error) when (error.Code == -32013) { throw new ItemMissingException(error.Message); }
        catch (EngineException error) { throw new IOException(error.Message, error); }
    }
}
