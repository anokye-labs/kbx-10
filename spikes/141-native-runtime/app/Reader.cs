using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Block = Markdig.Syntax.Block;
using Inline = Microsoft.UI.Xaml.Documents.Inline;

namespace Kbx10Spike;

/// <summary>
/// Turns Markdown into native text controls. Nothing is run or fetched: HTML is dropped, and pictures and diagrams are
/// named but not drawn. GAP: the Engine publishes safe HTML, which a native app cannot use, so this parses the raw text.
/// </summary>
public sealed class Reader(IReadOnlySet<string> known, Action<string> follow)
{
    private const double Body = 32;
    private const int First = 8;
    private static readonly MarkdownPipeline Rules = new MarkdownPipelineBuilder().UsePipeTables().UseEmphasisExtras().UseTaskLists().Build();
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    /// <summary>Known items that the text links to, in reading order.</summary>
    public List<string> Links { get; } = [];
    public int Blocks { get; private set; }

    public void Fill(StackPanel page, string markdown, string title)
    {
        page.Children.Clear();
        var whole = Markdown.Parse(markdown, Rules); var blocks = whole.ToList();
        // The title is already the heading of the screen.
        if (blocks.FirstOrDefault() is HeadingBlock { Level: 1 } first && Plain(first.Inline).Trim() == title) blocks.RemoveAt(0);
        // A long page took over a second to build in one go. Show the first screen, then add the rest between frames.
        foreach (var block in blocks.Take(First)) Add(page, block);
        Later(page, blocks, First);
        if (blocks.Count == 0) page.Children.Add(new TextBlock { Text = "This item has no text of its own.", FontSize = Body, Foreground = Look.Brush("#C3CCD6") });
        foreach (var link in whole.Descendants<LinkInline>()) if (!link.IsImage && Target(link) is { } id && known.Contains(id) && !Links.Contains(id)) Links.Add(id);
        Blocks = blocks.Count;
    }

    private void Later(StackPanel page, List<Block> blocks, int from)
    {
        if (from >= blocks.Count) { Complete = true; return; }
        page.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (Closed) return; // someone moved on
            for (var i = from; i < Math.Min(from + 4, blocks.Count); i++) Add(page, blocks[i]);
            Later(page, blocks, from + 4);
        });
    }
    /// <summary>Set when another item is shown, so this one stops adding to the page.</summary>
    public bool Closed { get; set; }
    public bool Complete { get; private set; }
    private static string? Target(LinkInline link) => link.Url?.Split('#')[0];

    private void Add(Panel into, Block block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var text = Words(heading.Inline, heading.Level switch { 1 => 46, 2 => 40, _ => 35 }); text.FontWeight = FontWeights.SemiBold; text.Margin = new(0, into.Children.Count == 0 ? 0 : 28, 0, 0);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(text, heading.Level <= 2 ? Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2 : Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
                into.Children.Add(text); break;
            case ParagraphBlock paragraph: into.Children.Add(Words(paragraph.Inline, Body)); break;
            case ListBlock list:
                var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                foreach (var entry in list.OfType<ListItemBlock>())
                {
                    var row = new Grid { ColumnSpacing = 16, Margin = new(12, 0, 0, 0) }; row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                    row.Children.Add(new TextBlock { Text = list.IsOrdered ? $"{number++}." : "\u2022", FontSize = Body, Foreground = Look.Brush("#79C0FF") });
                    var inside = new StackPanel { Spacing = 10 }; Grid.SetColumn(inside, 1); row.Children.Add(inside);
                    foreach (var child in entry) Add(inside, child);
                    into.Children.Add(row);
                }
                break;
            case QuoteBlock quote:
                var said = new StackPanel { Spacing = 12 }; foreach (var child in quote) Add(said, child);
                into.Children.Add(new Border { BorderBrush = Look.Brush("#4A9CC8"), BorderThickness = new(5, 0, 0, 0), Padding = new(24, 4, 0, 4), Child = said }); break;
            case CodeBlock code:
                var language = (code as FencedCodeBlock)?.Info;
                var lines = new TextBlock { Text = code.Lines.ToString().TrimEnd(), FontFamily = Mono, FontSize = 26, TextWrapping = TextWrapping.Wrap, LineHeight = 38 };
                var box = new StackPanel { Spacing = 10 };
                if (language == "mermaid") box.Children.Add(new TextBlock { Text = "Diagram source. This spike does not draw diagrams.", FontSize = 26, Foreground = Look.Brush("#E8A838") });
                box.Children.Add(lines);
                into.Children.Add(new Border { Background = Look.Brush("#0B0F14"), BorderBrush = Look.Brush("#3A4654"), BorderThickness = new(1.5), CornerRadius = new(10), Padding = new(28, 20, 28, 20), Child = box }); break;
            case Table table: into.Children.Add(Rows(table)); break;
            case ThematicBreakBlock: into.Children.Add(new Border { Height = 2, Background = Look.Brush("#3A4654"), Margin = new(0, 12, 0, 12) }); break;
            case LinkReferenceDefinitionGroup or HtmlBlock: break;
            case ContainerBlock other: foreach (var child in other) Add(into, child); break;
        }
    }

    private Border Rows(Table table)
    {
        var grid = new Grid();
        var columns = table.OfType<TableRow>().Select(r => r.Count).DefaultIfEmpty(1).Max();
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        foreach (var row in table.OfType<TableRow>())
        {
            var at = grid.RowDefinitions.Count; grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (var c = 0; c < row.Count; c++)
            {
                var inside = new StackPanel(); foreach (var child in (TableCell)row[c]) if (child is ParagraphBlock p) { var t = Words(p.Inline, 28); if (row.IsHeader) t.FontWeight = FontWeights.SemiBold; inside.Children.Add(t); }
                var cell = new Border { Child = inside, Padding = new(16, 10, 16, 12), BorderBrush = Look.Brush("#3A4654"), BorderThickness = new(0, 0, 0, 1.5), Background = row.IsHeader ? Look.Brush("#222C38") : null };
                Grid.SetRow(cell, at); Grid.SetColumn(cell, c); grid.Children.Add(cell);
            }
        }
        return new() { Child = grid, BorderBrush = Look.Brush("#3A4654"), BorderThickness = new(1.5, 1.5, 1.5, 0), CornerRadius = new(6) };
    }

    private TextBlock Words(ContainerInline? from, double size)
    {
        var text = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.45 };
        var code = new TextHighlighter { Background = Look.Brush("#0B0F14"), Foreground = Look.Brush("#FFD9A0") }; var length = 0;
        if (from is not null) foreach (var inline in from) Put(text.Inlines, inline, code, ref length, false);
        if (code.Ranges.Count > 0) text.TextHighlighters.Add(code);
        return text;
    }

    private void Put(InlineCollection into, Markdig.Syntax.Inlines.Inline inline, TextHighlighter code, ref int length, bool linked)
    {
        void Say(string text, ref int at, FontFamily? font = null) { var run = new Run { Text = text }; if (font is not null) run.FontFamily = font; into.Add(run); at += text.Length; }
        switch (inline)
        {
            case LiteralInline literal: Say(literal.Content.ToString(), ref length); break;
            case CodeInline mono: code.Ranges.Add(new() { StartIndex = length, Length = mono.Content.Length + 2 }); Say("\u202F", ref length); Say(mono.Content, ref length, Mono); Say("\u202F", ref length); break;
            case LineBreakInline line: Say(line.IsHard ? "\n" : " ", ref length); break;
            case HtmlEntityInline entity: Say(entity.Transcoded.ToString(), ref length); break;
            case TaskList task: Say(task.Checked ? "\u2611 " : "\u2610 ", ref length); break;
            case AutolinkInline auto: Say(auto.Url, ref length); break;
            case LinkInline { IsImage: true } picture: Say($"[Picture: {Plain(picture)}]", ref length); break;
            case LinkInline link:
                if (!linked && Target(link) is { } target && known.Contains(target))
                {
                    var go = new Hyperlink { Foreground = Look.Brush("#79C0FF") }; go.Click += (_, _) => follow(target); into.Add(go);
                    foreach (var child in link) Put(go.Inlines, child, code, ref length, true);
                }
                else { var plain = new Underline { Foreground = Look.Brush("#C3CCD6") }; into.Add(plain); foreach (var child in link) Put(plain.Inlines, child, code, ref length, true); }
                break;
            case EmphasisInline emphasis:
                Span span = emphasis.DelimiterChar == '~' ? new() { TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough } : emphasis.DelimiterCount > 1 ? new Bold() : new Italic();
                into.Add(span); foreach (var child in emphasis) Put(span.Inlines, child, code, ref length, linked); break;
            case ContainerInline other: foreach (var child in other) Put(into, child, code, ref length, linked); break;
        }
    }

    private static string Plain(ContainerInline? from) => from is null ? "" : string.Concat(from.Descendants().Select(i => i switch { LiteralInline l => l.Content.ToString(), CodeInline c => c.Content, _ => "" }));
}
