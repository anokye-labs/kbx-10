using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Path = System.IO.Path;

namespace Kbx10Spike;

public sealed partial class MainWindow : Window
{
    private readonly bool _test = Environment.GetCommandLineArgs().Contains("--test");
    private readonly string _data = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
    private readonly string _engineFolder = Path.Combine(AppContext.BaseDirectory, "engine");
    private List<Item> _items = [];
    // "fixture" is the generated 10,000 item set the checks use. "showcase" is kbexplorer's own public content.
    private readonly string _set = Environment.GetCommandLineArgs() is var args && Array.IndexOf(args, "--set") is var at and > 0 && at + 1 < args.Length && args[at + 1] == "fixture" ? "fixture" : "showcase";
    private readonly List<Document> _reading = []; // items opened from one another; Escape goes back through them
    private Reader? _reader;
    private double _scrollTo, _returnTo;
    private readonly List<double> _left = []; // how far each item in _reading was scrolled when the next one opened
    private const int Offered = 12;
    private int _opening; // the request that is opening an item, or 0
    private Item? _topic;
    private readonly List<double> _rebuild = [];
    private readonly Session _session;
    private readonly string? _sessionProblem;
    private IKnowledgeSource? _source;
    private Opened? _opened;
    private int _restarts, _request, _total;
    private bool _saved = true;
    private double _readyMs;
    private string _state = "starting";
    private string? _problem;

    // Test-only measurements. Rendering ticks are UI-thread frames, not proof of what the display showed.
    private readonly List<double> _frames = [];
    private readonly Dictionary<string, List<double>> _latency = [];
    private readonly List<(string Name, long Start)> _pending = [];
    private long _lastFrame;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        Items.SelectionChanged += OnFocusChanged;
        Map.Legend = Legend;
        // The topic itself is on the map but not in the list.
        Map.Picked += id => { if (_items.FirstOrDefault(i => i.Id == id) is { } item) { Items.SelectedItem = item; Items.ScrollIntoView(item); } _ = OpenAsync(id); };
        Page.SizeChanged += (_, _) => { if (_returnTo > 0) DispatcherQueue.TryEnqueue(ReturnToPlace); };
        Root.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnKey), true);
        (_session, _sessionProblem) = Session.Load(SessionPath);
        Idea.Text = _session.Typed;
        ShowIdeas();
        Closed += (_, _) => { Save(); _source?.Dispose(); };
        var autosave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        autosave.Tick += (_, _) => Save();
        autosave.Start();
        if (_test) StartMeasuring();
        _ = ConnectAsync();
    }

    private string SessionPath => Path.Combine(_data, _set == "fixture" ? "session.json" : "session.showcase.json");

    private async Task ConnectAsync()
    {
        while (true)
        {
            try
            {
                _source?.Dispose();
                string? lost = null;
                var source = _source = new LocalEngineSource(_engineFolder, _set, _test);
                source.Lost += reason => DispatcherQueue.TryEnqueue(() => { lost = reason; if (ReferenceEquals(source, _source) && _state == "ready") _ = RecoverAsync(reason); });
                _opened = await source.OpenAsync();
                Look.Use(_opened.Clusters, Path.Combine(_engineFolder, _set + ".icons.json"));
                try { await ShowAsync(_session.Center ?? _opened.Start, _session.Focus, _readyMs != 0); }
                catch (ItemMissingException) { await ShowAsync(_opened.Start, null); }
                if (lost is not null) throw new IOException(lost); // it went away while we were still opening it
                _state = "ready"; _problem = _sessionProblem; _restarts = 0;
                if (_readyMs == 0) _readyMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                ShowStatus();
                return;
            }
            catch (Exception error)
            {
                _problem = error.Message;
                if (++_restarts >= 3) { _state = "failed"; Status.Text = $"The knowledge set could not be opened. {(_saved ? "Your ideas are saved." : "Your latest ideas are NOT saved.")} Press F5 to retry."; return; }
                await Task.Delay(500 * _restarts);
            }
        }
    }

    private async Task RecoverAsync(string reason)
    {
        _state = "recovering"; _problem = reason; Recoveries++;
        Status.Text = "Reconnecting. What you see may be out of date.";
        Save();
        await ConnectAsync();
    }
    private int Recoveries { get; set; }
    private bool Typing => ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), Idea);

    /// <param name="recovering">Refresh the data under someone who is typing or reading, without moving them.</param>
    private async Task<bool> ShowAsync(string id, string? focus, bool recovering = false)
    {
        var request = ++_request;
        var t0 = Stopwatch.GetTimestamp(); var gc0 = GC.GetTotalPauseDuration(); var g2 = GC.CollectionCount(2);
        var around = await _source!.AroundAsync(id, 500); var nodes = around.Items; var t1 = Stopwatch.GetTimestamp();
        if (request != _request) return false; // a newer navigation won
        if (recovering) focus = _session.Focus; // the list still answers to keys during a recovery
        var inList = FocusManager.GetFocusedElement(Root.XamlRoot) is ListViewItem;
        var typing = _readyMs != 0 && Typing; // the map may change, but the focus stays
        var keepPlace = recovering && (Detail.Visibility == Visibility.Visible || Typing);
        _total = around.Total - 1;
        var began = Stopwatch.GetTimestamp();
        Items.ItemsSource = _items = Describe(id, around); // one change, not 499
        _session.Center = id;
        _topic = nodes.First(n => n.Id == id); var t2 = Stopwatch.GetTimestamp();
        if (!keepPlace) CloseDetail(false);
        Map.Show(id, around); var t3 = Stopwatch.GetTimestamp();
        ShowHeading();
        var target = _items.FirstOrDefault(i => i.Id == focus) ?? _items.FirstOrDefault();
        Items.SelectedItem = target;
        if (target is null) { ShowStatus(); return true; }
        Items.ScrollIntoView(target);
        Items.UpdateLayout();
        if (_test) _rebuild.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        if ((!keepPlace && !typing) || inList) (Items.ContainerFromItem(target) as Control)?.Focus(FocusState.Keyboard);
        ShowStatus();
        if (!_test) return true;
        var t4 = Stopwatch.GetTimestamp(); _stage = [Ms(t0, t1), Ms(t1, t2), Ms(t2, t3), Ms(t3, t4), Math.Round((GC.GetTotalPauseDuration() - gc0).TotalMilliseconds, 1), GC.CollectionCount(2) - g2, nodes.Count]; _stageFrom = t0; _stageTo = t4;
        return true;
    }

    // Where the time of a followed relationship goes. Read by scripts/guest-follow.ps1.
    private double[] _stage = []; private long _stageFrom, _stageTo; private readonly List<double[]> _follows = [];
    private static double Ms(long a, long b) => Math.Round(Stopwatch.GetElapsedTime(a, b).TotalMilliseconds, 1);

    private static List<Item> Describe(string topic, Around around)
    {
        var kinds = around.Relations.Where(r => r.From == topic || r.To == topic).Select(r => (Id: r.From == topic ? r.To : r.From, r.Kind, Out: r.From == topic)).ToLookup(r => r.Id);
        return around.Items.Where(n => n.Id != topic).Select(n => n with { Kind = string.Join(", ", kinds[n.Id].GroupBy(k => k.Kind).Take(3).Select(Say)) }).ToList();
        // The direction is said the same way for every relation, because names such as "Frontmatter" or "Related" do not turn into sentences.
        static string Say(IGrouping<string, (string Id, string Kind, bool Out)> k) => Look.For(k.Key).Label + (k.All(r => r.Out) ? " (from this topic)" : k.Any(r => r.Out) ? " (both ways)" : " (to this topic)");
    }

    private void ShowHeading()
    {
        if ((_reading.LastOrDefault()?.Item ?? _topic) is not { } item) return;
        Heading.Text = item.Title;
        HeadingIcon.Data = Look.Icon(item.Icon); HeadingIcon.Fill = item.Tint; HeadingIcon.Visibility = HeadingIcon.Data is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnFocusChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Items.SelectedItem is not Item now) return;
        Map.Choose(now.Id);
        _session.Focus = now.Id;
        Acknowledge("focus");
    }

    private void OnItemClick(object sender, ItemClickEventArgs e) { if (e.ClickedItem is Item item) _ = OpenAsync(item.Id); }

    private async Task OpenAsync(string id)
    {
        if (_state != "ready") return; // a read queued behind a slow reopen would time out and kill it
        var request = _opening = ++_request; var typing = Typing;
        try
        {
            var document = await _source!.ReadAsync(id);
            // Someone who started typing meanwhile stays there. The focus event comes too late to rely on, so ask where the focus is.
            if (request != _request || Typing && !typing) return;
            if (_reading.Count > 0) _left.Add(_returnTo > 0 ? _returnTo : _scrollTo);
            _reading.Add(document); Read(document);
            Acknowledge("open");
        }
        catch (Exception error) when (error is IOException or TimeoutException or ItemMissingException) { Report(error); }
        finally { if (_opening == request) _opening = 0; }
    }

    private void Read(Document document, double returnTo = 0)
    {
        if (_reader is not null) _reader.Closed = true;
        _scrollTo = 0; _returnTo = returnTo;
        _reader = new Reader(document.Related.Select(r => r.Id).ToHashSet(), id => _ = OpenAsync(id));
        _reader.Fill(Page, document.Markdown, document.Item.Title);
        // Items the text links to come first, so arrow keys reach them without hunting for a link in the text.
        var order = document.Related.OrderBy(r => _reader.Links.IndexOf(r.Id) is var at and >= 0 ? at : int.MaxValue).Take(Offered); // otherwise in the Engine's own order
        RelatedBar.Children.Clear();
        foreach (var item in order)
        {
            var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            if (Look.Icon(item.Icon) is { } icon) face.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = icon, Fill = item.Tint, Width = 32, Height = 32, Stretch = Stretch.Uniform });
            face.Children.Add(new TextBlock { Text = item.Title, FontSize = 30, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis });
            var go = new Button { Content = face, Padding = new(20, 12, 20, 12), FocusVisualPrimaryThickness = new(5), FocusVisualPrimaryBrush = Look.Brush(Look.Gold) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(go, item.Title);
            go.Click += (_, _) => _ = OpenAsync(item.Id);
            RelatedBar.Children.Add(go);
        }
        Detail.Visibility = Visibility.Visible;
        DetailScroll.ViewChanged -= OnScrolled; DetailScroll.ViewChanged += OnScrolled;
        DetailScroll.ChangeView(null, 0, null, true); RelatedScroll.ChangeView(0, null, null, true);
        Explore.Tag = document.Item.Id;
        ShowHeading(); if (_state == "ready") ShowStatus();
        Items.IsEnabled = false; // it is behind the text, so Tab must not reach it
        Explore.Focus(FocusState.Keyboard);
    }

    /// <summary>The text arrives in parts, so wait until there is enough of it.</summary>
    private void ReturnToPlace()
    {
        if (_returnTo <= 0 || DetailScroll.ScrollableHeight < _returnTo) return;
        (_scrollTo, _returnTo) = (_returnTo, 0);
        DetailScroll.ChangeView(null, _scrollTo, null, true);
    }

    // A wheel, a touch or a focused link can also move the page. Follow it once it stops.
    private void OnScrolled(object? sender, ScrollViewerViewChangedEventArgs e) { if (!e.IsIntermediate) _scrollTo = DetailScroll.VerticalOffset; }

    /// <summary>Left and right along the row under the text.</summary>
    private void Along(int step)
    {
        var row = new List<Control> { Explore }; row.AddRange(RelatedBar.Children.OfType<Control>());
        var at = row.IndexOf((FocusManager.GetFocusedElement(Root.XamlRoot) as Control)!);
        row[Math.Clamp(at + step, 0, row.Count - 1)].Focus(FocusState.Keyboard);
    }

    private void OnExplore(object sender, RoutedEventArgs e)
    {
        if (Explore.Tag is not string id || _state != "ready") return;
        var here = _session.Center + "\n" + _session.Focus;
        _ = GoAsync(id, null, () => _session.Trail.Add(here));
    }

    private async Task GoAsync(string id, string? focus, Action arrived, Action? gone = null)
    {
        try { if (await ShowAsync(id, focus)) { arrived(); Acknowledge("explore"); } }
        catch (ItemMissingException error) when (gone is not null) { gone(); Report(error); }
        catch (Exception error) when (error is IOException or TimeoutException or ItemMissingException) { Report(error); }
    }

    private void Report(Exception error) { _problem = error.Message; if (_state == "ready") Status.Text = "That did not open. Try again."; }

    private void CloseDetail(bool refocus)
    {
        Detail.Visibility = Visibility.Collapsed; _reading.Clear(); _left.Clear(); _returnTo = 0; if (_reader is not null) _reader.Closed = true; _reader = null; Items.IsEnabled = true; ShowHeading(); if (_state == "ready") ShowStatus();
        if (refocus && Items.SelectedItem is { } item) { (Items.ContainerFromItem(item) as Control)?.Focus(FocusState.Keyboard); Acknowledge("close"); }
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        var name = e.Key switch { VirtualKey.Up or VirtualKey.Down => "focus", VirtualKey.Escape when Detail.Visibility == Visibility.Visible => "close",
            VirtualKey.Enter when e.OriginalSource is ListViewItem => "open", VirtualKey.Enter when ReferenceEquals(e.OriginalSource, Explore) => "explore",
            VirtualKey.Enter when ReferenceEquals(e.OriginalSource, Idea) => "idea", _ => null };
        if (_test && name is not null && !e.KeyStatus.WasKeyDown) _pending.Add((name, Stopwatch.GetTimestamp()));
        // Someone who has moved on must not be pulled back by an item that is still opening. During recovery the number belongs to the refresh.
        if (_state == "ready" && e.Key == VirtualKey.Escape && Detail.Visibility == Visibility.Visible) _request++;
        switch (e.Key)
        {
            // Escape right after Enter means "not that one". It used to go back a whole topic.
            case VirtualKey.Escape when _opening != 0 && _state == "ready": _request++; _opening = 0; e.Handled = true; break;
            case VirtualKey.Escape when _reading.Count > 1: _reading.RemoveAt(_reading.Count - 1); var left = _left[^1]; _left.RemoveAt(_left.Count - 1); Read(_reading[^1], left); e.Handled = true; break;
            case VirtualKey.Escape when Detail.Visibility == Visibility.Visible: CloseDetail(true); e.Handled = true; break;
            case VirtualKey.Escape when _session.Trail.Count > 0 && _state == "ready":
                var place = _session.Trail[^1]; var back = place.Split('\n');
                void Drop() { if (_session.Trail.LastOrDefault() == place) _session.Trail.RemoveAt(_session.Trail.Count - 1); }
                _ = GoAsync(back[0], back[1], Drop, Drop); e.Handled = true; break;
            case VirtualKey.Up or VirtualKey.Down when Detail.Visibility == Visibility.Visible && !ReferenceEquals(e.OriginalSource, Idea):
                // Count from where the last press was going, not from where the animation has got to, or quick presses are lost.
                _returnTo = 0; _scrollTo = Math.Clamp(_scrollTo + (e.Key == VirtualKey.Up ? -200 : 200), 0, DetailScroll.ScrollableHeight);
                DetailScroll.ChangeView(null, _scrollTo, null); e.Handled = true; break;
            case VirtualKey.Left or VirtualKey.Right when Detail.Visibility == Visibility.Visible && !ReferenceEquals(e.OriginalSource, Idea): Along(e.Key == VirtualKey.Left ? -1 : 1); e.Handled = true; break;
            case VirtualKey.F5 when _state == "failed": _restarts = 0; _state = "starting"; _ = ConnectAsync(); e.Handled = true; break;
            case VirtualKey.F6 when Typing:
                if (_opening != 0 && _state == "ready") { _request++; _opening = 0; } // back to the list, so an item still opening must not appear
                CloseDetail(true); e.Handled = true; break;
            case VirtualKey.F6: Idea.Focus(FocusState.Keyboard); e.Handled = true; break;
            case VirtualKey.F9 when _test: _frames.Clear(); _rebuild.Clear(); _lastFrame = 0; break; // start of a measured segment
            case VirtualKey.F11 when _test: _ = Fault("exit"); break;
            case VirtualKey.F12 when _test: _ = Fault("hang"); break;
        }
    }

    private async Task Fault(string how) { try { await _source!.BreakAsync(how); } catch (Exception e) when (e is IOException or TimeoutException) { } }

    private void OnIdeaKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || string.IsNullOrWhiteSpace(Idea.Text)) return;
        if (!_session.CanSave) { IdeaStatus.Text = "Not added, because it cannot be saved"; e.Handled = true; return; } // leave the words in the box
        _session.Ideas.Add(Idea.Text.Trim()); Idea.Text = ""; Save(); Acknowledge("idea"); e.Handled = true;
    }

    private void Save()
    {
        _session.Typed = Idea.Text;
        try { _session.Save(SessionPath); _saved = true; ShowIdeas(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _saved = false; IdeaStatus.Text = "Draft not saved"; _problem = error.Message; }
    }
    private void ShowIdeas() => IdeaStatus.Text = $"{_session.Ideas.Count} {(_session.Ideas.Count == 1 ? "idea" : "ideas")}, draft {(_session.SavedAt is { } at ? $"saved {at:HH:mm:ss}" : "not saved yet")}";
    private void ShowStatus() => Status.Text = _reading.LastOrDefault() is { } open ? $"{Look.ClusterName(open.Item.Cluster)}. {(open.Related.Count > Offered ? $"{Offered} of {open.Related.Count} related items below{(open.Related.All(r => Map.Shows(r.Id)) ? ", all of them on the map" : "")}" : $"{open.Related.Count} related items below")}. Up and Down scroll, Left and Right choose." : (_sessionProblem is null ? "" : _sessionProblem + " ") + $"{(_total > _items.Count ? $"{_items.Count} of {_total}" : _items.Count)} related items. Local copy from {_opened?.AsOf}";

    private void Acknowledge(string name)
    {
        var at = _pending.FindIndex(p => p.Name == name);
        if (!_test || at < 0) return;
        var start = _pending[at].Start; _pending.RemoveRange(0, at + 1);
        void Rendered(object? s, RenderedEventArgs e)
        {
            CompositionTarget.Rendered -= Rendered;
            if (!_latency.TryGetValue(name, out var list)) _latency[name] = list = [];
            list.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (name == "explore") { var end = Stopwatch.GetTimestamp(); _follows.Add([Ms(start, end), Ms(start, _stageFrom), .. _stage, Ms(_stageTo, end)]); }
        }
        CompositionTarget.Rendered += Rendered;
    }

    private void StartMeasuring()
    {
        CompositionTarget.Rendering += (_, _) => { var now = Stopwatch.GetTimestamp(); if (_lastFrame != 0) _frames.Add(Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds); _lastFrame = now; };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => WriteContext();
        timer.Start();
    }

    /// <summary>What an authorized test agent may see. Written only with --test, to the app's private folder.</summary>
    private void WriteContext()
    {
        static double P(List<double> v, double p) => v.Count == 0 ? 0 : Math.Round(v.Order().ElementAt((int)Math.Ceiling(p * v.Count) - 1), 1); // nearest rank
        var focused = Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as FrameworkElement : null;
        var context = new
        {
            follows = _follows.TakeLast(400), writtenAt = DateTimeOffset.Now, state = _state, problem = _problem, recoveries = Recoveries, readyMs = Math.Round(_readyMs),
            view = Detail.Visibility == Visibility.Visible ? "detail" : "items", center = _session.Center, focusItem = _session.Focus,
            focusedControl = focused is ListViewItem ? "Items" : focused?.Name, set = _set, listItems = _items.Count, totalRelated = _total, marks = Map.Marks, map = new { names = Map.Names, icons = Map.Icons, lines = Map.LinesDrawn, lineStyles = Map.LineStyles, width = Map.ActualWidth, height = Map.ActualHeight },
            reading = _reading.Select(r => r.Item.Id), relatedToOpen = _reading.LastOrDefault()?.Related.Count ?? 0, blocks = _reader?.Blocks ?? 0, blocksShown = _reader is null ? 0 : Page.Children.Count, pageComplete = _reader?.Complete ?? false, textLinks = _reader?.Links.Count ?? 0, relatedShown = RelatedBar.Children.Count, scrolled = DetailScroll.VerticalOffset, scrollable = DetailScroll.ScrollableHeight, rebuildMs = new { count = _rebuild.Count, p50 = P(_rebuild, .5), max = P(_rebuild, 1) },
            ideas = _session.Ideas.Count, typed = Idea.Text, status = Status.Text, savedAt = _session.SavedAt, enginePid = _opened?.ProcessId ?? 0,
            engine = _opened?.Engine, nodes = _opened?.Nodes ?? 0, relationships = _opened?.Relationships ?? 0, engineLoadMs = _opened?.LoadMs ?? 0,
            width = Root.ActualWidth, height = Root.ActualHeight, scale = Root.XamlRoot?.RasterizationScale,
            frames = new { count = _frames.Count, p50 = P(_frames, .5), p95 = P(_frames, .95), p99 = P(_frames, .99), max = P(_frames, 1), over100 = _frames.Count(f => f > 100) },
            latency = _latency.ToDictionary(p => p.Key, p => new { count = p.Value.Count, p50 = P(p.Value, .5), p95 = P(p.Value, .95), max = Math.Round(p.Value.Max(), 1) }),
        };
        try { var path = Path.Combine(_data, "context.json"); File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(context)); File.Move(path + ".tmp", path, true); }
        // Replacing a file that a test has open is "access denied", not an IOException. The next tick writes it again.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
