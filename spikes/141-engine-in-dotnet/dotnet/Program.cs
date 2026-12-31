// Throwaway checks: runs the published Engine inside a .NET process, without Node.
// Usage: EngineInDotnet <check> <work folder>
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.ClearScript;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;

var (check, work) = (args[0], Path.GetFullPath(args[1]));
var requests = 0;
string Read(string name) => File.ReadAllText(Path.Combine(work, name));
var timer = new Stopwatch();

switch (check)
{
    case "same":
        foreach (var set in new[] { "content", "content-by-engine-0.1.1", "fixture" })
        {
            using var js = Start();
            await Compare(js, set);
        }
        break;

    case "wikipedia":
        using (var js = Start(network: true)) await Compare(js, "content-with-wikipedia");
        break;

    case "neighbors-engine":
        using (var js = Start())
        {
            await Build(js, "fixture");
            var ids = JsonDocument.Parse(Read("fixture.near.json")).RootElement.EnumerateObject().Select(item => item.Name).ToList();
            foreach (var (name, find) in new (string, Action<string>)[] { ("alone", id => js.Script.KB.nearOnly(id)), ("with the answer as JSON", id => js.Script.KB.near(id)) })
            {
                var times = ids.Select(id => { timer.Restart(); find(id); return timer.Elapsed.TotalMilliseconds; }).Order().ToList();
                Console.WriteLine($"fixture: the Engine's subgraph() {name}, {times.Count} items, p50 {At(times, .5):F1} ms, p95 {At(times, .95):F1} ms, longest {times[^1]:F1} ms");
            }
        }
        break;

    case "neighbors-app":
        foreach (var set in new[] { "content", "fixture" }) ReadFinishedGraph(set);
        break;

    case "custom-provider":
        using (var js = Start())
        {
            js.DocumentSettings.AccessFlags = DocumentAccessFlags.EnableFileLoading;
            var graph = await Text(js.Script.KB.manifest(Read("content.manifest.json"), Read("content.config.json"), """[{"type":"x","module":"./custom-provider.mjs"}]"""));
            Console.WriteLine($"custom provider's item is in the graph: {Ids(graph).Contains("custom-1")}");
        }
        break;

    case "github":
        using (var js = Start(network: true))
        {
            timer.Restart();
            var graph = await Text(js.Script.KB.github("anokye-labs", "kbx-10"));
            Console.WriteLine($"live GitHub, not signed in: {Ids(graph).Count} items, {requests} requests, {timer.ElapsedMilliseconds} ms");
        }
        break;

    case "stuck":
        using (var js = Start())
        {
            _ = Task.Delay(500).ContinueWith(_ => { timer.Restart(); js.Interrupt(); });
            try { js.Execute("for (;;);"); }
            catch (ScriptInterruptedException) { Console.WriteLine($"an endless script stopped {timer.ElapsedMilliseconds} ms after the request, and the runtime still works: {js.Evaluate("1 + 1")}"); }
        }
        break;

    case "memory-limit":
        using (var js = Start())
        {
            js.MaxRuntimeHeapSize = 200u << 20;
            js.RuntimeHeapSizeSampleInterval = TimeSpan.FromMilliseconds(50);
            try { js.Execute(FillMemory()); }
            catch (ScriptEngineException e) { Console.WriteLine($"limit set by the app: the app is still running ({e.Message})"); }
        }
        break;

    case "memory-crash": // V8's own limit ends the whole process. A non-zero exit code is the expected result.
        using (var js = Start(new V8RuntimeConstraints { MaxOldSpaceSize = 100 })) js.Execute(FillMemory());
        break;

    default: throw new ArgumentException($"Unknown check {check}");
}

static string FillMemory() => "const all = []; for (;;) all.push(new Array(1000).fill(Math.random()));";
static double At(List<double> sorted, double part) => sorted[(int)(sorted.Count * part)];
static async Task<string> Text(object promise) => (string)await (Task<object>)promise;
static HashSet<string> Ids(string graph) => JsonDocument.Parse(graph).RootElement.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").ToString()).ToHashSet();

V8ScriptEngine Start(V8RuntimeConstraints limits = null, bool network = false)
{
    var js = new V8ScriptEngine(limits, V8ScriptEngineFlags.EnableTaskPromiseConversion | V8ScriptEngineFlags.EnableDynamicModuleImports);
    js.AddHostObject("hostWarn", new Action<string>(text => Console.WriteLine($"  Engine message: {text[..Math.Min(200, text.Length)]}")));
    js.Execute("globalThis.console = { log() {}, info() {}, debug() {}, warn(...a) { hostWarn(a.join(' ')); }, error(...a) { hostWarn(a.join(' ')); } };");
    if (network) AddNetwork(js);
    var bundle = Path.Combine(work, "engine.js");
    js.Execute(new DocumentInfo(new Uri(bundle)), File.ReadAllText(bundle));
    return js;
}

// The runtime has no network. The app supplies fetch and the few browser functions that the Engine's GitHub source uses.
void AddNetwork(V8ScriptEngine js)
{
    var http = new HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("dotnet-test/1.0");
    js.AddHostObject("hostFetch", new Func<string, Task<object>>(async url =>
    {
        Interlocked.Increment(ref requests);
        var response = await http.GetAsync(url);
        var headers = response.Headers.Concat(response.Content.Headers).Select(h => $"{h.Key.ToLowerInvariant()}: {string.Join(", ", h.Value)}");
        return new { status = (int)response.StatusCode, body = await response.Content.ReadAsStringAsync(), headers = string.Join('\n', headers) };
    }));
    js.AddHostObject("hostBase64", new Func<string, string>(text => Encoding.Latin1.GetString(Convert.FromBase64String(text.Replace("\n", "")))));
    js.Execute("""
        globalThis.fetch = async (url) => {
          const r = await hostFetch(String(url));
          const headers = new Map(r.headers.split('\n').map((line) => { const i = line.indexOf(': '); return [line.slice(0, i), line.slice(i + 2)]; }));
          return { ok: r.status >= 200 && r.status < 300, status: r.status, headers: { get: (name) => headers.get(name.toLowerCase()) ?? null }, json: async () => JSON.parse(r.body), text: async () => r.body };
        };
        globalThis.atob = (text) => hostBase64(text);
        globalThis.TextDecoder = class { decode(bytes) { return decodeURIComponent(escape(Array.from(bytes, (b) => String.fromCharCode(b)).join(''))); } };
        """);
}

async Task<string> Build(V8ScriptEngine js, string set) => await Text(js.Script.KB.manifest(Read($"{set}.manifest.json"), Read($"{set}.config.json"), null));

async Task Compare(V8ScriptEngine js, string set)
{
    timer.Restart();
    var graph = await Build(js, set);
    var time = timer.ElapsedMilliseconds;
    Console.WriteLine($"{set}: {Ids(graph).Count} items in {time} ms, {requests} requests, identical to the graph from Node: {graph == Read($"{set}.graph.json")}");
}

// The file model: reads a finished graph with no JavaScript runtime, and finds neighbors itself.
void ReadFinishedGraph(string set)
{
    timer.Restart();
    var graph = JsonSerializer.Deserialize<Graph>(Read($"{set}.graph.json"), JsonSerializerOptions.Web);
    var parsed = timer.Elapsed.TotalMilliseconds;
    timer.Restart();
    var items = graph.Nodes.ToLookup(n => n.Id);
    var touching = graph.Edges.SelectMany(e => new[] { e.From, e.To }.Distinct().Select(id => (id, e))).ToLookup(x => x.id, x => x.e);
    var indexed = timer.Elapsed.TotalMilliseconds;

    var (same, times) = (0, new List<double>());
    foreach (var expected in JsonDocument.Parse(Read($"{set}.near.json")).RootElement.EnumerateObject())
    {
        timer.Restart();
        var ids = touching[expected.Name].SelectMany(e => new[] { e.From, e.To }).Append(expected.Name).Where(items.Contains).ToHashSet();
        var links = ids.SelectMany(id => touching[id]).Distinct().Where(e => ids.Contains(e.From) && ids.Contains(e.To)).ToList();
        times.Add(timer.Elapsed.TotalMilliseconds);
        if (Equal(ids, expected.Value[0]) && Equal(links.Select(e => $"{e.From}|{e.To}|{e.Type}|{e.Relation}"), expected.Value[1])) same++;
    }
    times.Sort();
    Console.WriteLine($"{set}: read {parsed:F0} ms, indexed {indexed:F0} ms, neighbors equal to the Engine's subgraph() {same} of {times.Count}, lookup p95 {At(times, .95):F2} ms");
}

static bool Equal(IEnumerable<string> mine, JsonElement theirs) =>
    mine.Order(StringComparer.Ordinal).SequenceEqual(theirs.EnumerateArray().Select(x => x.GetString()).Order(StringComparer.Ordinal));

record Node(string Id, string Title);
record Edge(string From, string To, string Type, string Relation);
record Graph(Node[] Nodes, Edge[] Edges);
