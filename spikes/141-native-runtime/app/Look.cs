using System.Text.Json;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Kbx10Spike;

/// <summary>Colors, relation styles and icons. The values follow the web version so the two can be compared.</summary>
public static class Look
{
    public readonly record struct Line(string Color, double Width, double[]? Dash, string Label);

    // GAP: the Engine publishes relation names but not how to draw them. The web version keeps this table to itself.
    private static readonly Dictionary<string, Line> Lines = new()
    {
        ["contains"] = new("#A0ADB8", 2.5, null, "Contains"), ["derived_from"] = new("#E8A854", 2.5, null, "Derived from"), ["imports"] = new("#A78BFA", 2, null, "Imports"),
        ["references"] = new("#79C0FF", 2, null, "References"), ["frontmatter"] = new("#7EE787", 2, [6, 4], "Frontmatter"), ["cross_references"] = new("#F9A8D4", 2, null, "Cross-ref"),
        ["modifies"] = new("#E3B341", 2, [4, 4], "Modifies"), ["closes"] = new("#56D364", 2.5, null, "Closes"), ["mentions"] = new("#B1BAC4", 1.5, [3, 4], "Mentions"),
        ["related"] = new("#8B949E", 1.5, [3, 3], "Related"), ["leads"] = new("#F0883E", 3, null, "Leads"), ["staffs"] = new("#3FB950", 2, null, "Staffs"), ["reports-to"] = new("#A371F7", 2, null, "Reports to"),
        ["structural"] = new("#A0ADB8", 2.5, null, "Structural"), ["derived"] = new("#E8A854", 2, [6, 4], "Derived"), ["deprecated"] = new("#8B949E", 1.5, [2, 3], "Deprecated"),
        ["owns"] = new("#4A9CC8", 2.5, null, "Owns"), ["has-priority"] = new("#E8A838", 2, [4, 3], "Has priority"), ["tracked-in"] = new("#A371F7", 2, [6, 3], "Tracked in"),
        ["assigned-to"] = new("#56D364", 2, null, "Assigned to"), ["authored"] = new("#79C0FF", 2, [4, 3], "Authored"), ["member-of"] = new("#F0883E", 2, null, "Member of"),
    };
    private static readonly Dictionary<string, SolidColorBrush> Brushes = [];
    private static Dictionary<string, Cluster> _clusters = [];
    private static Dictionary<string, string> _icons = [];

    public static readonly Color Ground = Parse("#18202A"), Gold = Parse("#FFD84D");

    public static void Use(IEnumerable<Cluster> clusters, string iconsPath)
    {
        _clusters = clusters.ToDictionary(c => c.Id);
        _icons = File.Exists(iconsPath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(iconsPath)) ?? [] : [];
    }

    public static Line For(string kind) => Lines.TryGetValue(kind, out var known) ? known : new("#79C0FF", 2, [2, 2], char.ToUpperInvariant(kind[0]) + kind[1..].Replace('-', ' ').Replace('_', ' '));
    public static string ClusterName(string id) => _clusters.TryGetValue(id, out var c) ? c.Name : id;
    public static Color ClusterColor(string id) => _clusters.TryGetValue(id, out var c) ? Parse(c.Color) : Parse("#79A8C8");
    public static Brush Tint(string cluster) => Brush(ClusterColor(cluster));
    public static SolidColorBrush Brush(string hex) => Brush(Parse(hex));
    public static SolidColorBrush Brush(Color color) => Brushes.TryGetValue(color.ToString(), out var made) ? made : Brushes[color.ToString()] = new(color);
    public static Color Mix(Color over, double amount) => Color.FromArgb(255, Blend(over.R, Ground.R, amount), Blend(over.G, Ground.G, amount), Blend(over.B, Ground.B, amount));
    /// <summary>A new geometry each time: one cannot belong to two shapes.</summary>
    public static Geometry? Icon(string? name) => name is not null && _icons.TryGetValue(name, out var data) ? (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), data) : null;

    private static byte Blend(byte a, byte b, double amount) => (byte)Math.Round(a * amount + b * (1 - amount));
    private static Color Parse(string hex)
    {
        // Colors come from the knowledge set, so a bad one must not stop the app.
        if (hex.Length != 7 || hex[0] != '#' || !uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)) return Color.FromArgb(255, 121, 168, 200);
        return Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
