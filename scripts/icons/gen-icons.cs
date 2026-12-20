#:package SkiaSharp@3.119.4
#:package SkiaSharp.NativeAssets.Linux@3.119.4

// Builds src/StalkerGamma.Gui/Styles/Icons.axaml from the line drawings below.
//
// Every icon is drawn on a 24x24 grid as centre-line strokes, 2 units wide with round caps and
// joins, kept inside the 2..22 live area. Skia outlines and unions the strokes so each icon ships
// as one filled StreamGeometry that a PathIcon can colour with its Foreground.
//
// Usage (from the repo root):
//   dotnet run scripts/icons/gen-icons.cs                      rewrite Icons.axaml
//   dotnet run scripts/icons/gen-icons.cs -- --sheet out.png   also render a contact sheet
//
// Part syntax: a plain string is an SVG path that gets stroked; "fill:" fills an SVG path as is;
// "dot:x,y" is a filled dot the same weight as the strokes; "rot:deg:" rotates the following
// path about the grid centre before stroking.

using System.Globalization;
using System.Text;
using SkiaSharp;

const float Stroke = 2f;
const float DotRadius = 1.25f;

var icons = new (string Key, string Use, string[] Parts)[]
{
    // Navigation
    ("Home", "Play page", [
        "M4 10 L12 4 L20 10 V19 A1 1 0 0 1 19 20 H5 A1 1 0 0 1 4 19 Z",
        "M10 20 V15 A1 1 0 0 1 11 14 H13 A1 1 0 0 1 14 15 V20",
    ]),
    ("Play", "launch", [
        "M8 5.5 V18.5 L18.5 12 Z",
    ]),
    ("Download", "Install page, download actions", [
        "M12 3.5 V14.5",
        "M7.5 10 L12 14.5 L16.5 10",
        "M4 16 V18 A2 2 0 0 0 6 20 H18 A2 2 0 0 0 20 18 V16",
    ]),
    ("Refresh", "Updates page, check again", [
        "M20 12 A8 8 0 1 1 17.66 6.34",
        "M18 2.5 V6.5 H14",
    ]),
    ("Steam", "Steam page (a gamepad, not the Steam logo)", [
        "M7.5 6.5 H16.5 A4 4 0 0 1 20.4 9.6 L21.6 15.4 A2.5 2.5 0 0 1 17.3 17.6 L15.5 15.5 H8.5 L6.7 17.6 A2.5 2.5 0 0 1 2.4 15.4 L3.6 9.6 A4 4 0 0 1 7.5 6.5 Z",
        "M8 9.5 V13.5",
        "M6 11.5 H10",
        "dot:15.25,12.5",
        "dot:17.25,10.25",
    ]),
    ("Mods", "Mods page", [
        "M10 5 A2 2 0 0 1 14 5 V6 H17 A1 1 0 0 1 18 7 V10 H19 A2 2 0 0 1 19 14 H18 V18 A1 1 0 0 1 17 19 H13.5 V18 A1.5 1.5 0 0 0 10.5 18 V19 H6 A1 1 0 0 1 5 18 V14.5 H6 A2 2 0 0 0 6 10.5 H5 V7 A1 1 0 0 1 6 6 H10 Z",
    ]),
    ("Profiles", "MO2 Profiles page", [
        "M12 3.5 L21 8 L12 12.5 L3 8 Z",
        "M3 12 L12 16.5 L21 12",
        "M3 16 L12 20.5 L21 16",
    ]),
    ("Wrench", "Tools page", [
        "rot:45:M10.5 1.76 V5.5 H13.5 V1.76 A4.5 4.5 0 0 1 13.75 10.15 V19.5 A1.75 1.75 0 0 1 10.25 19.5 V10.15 A4.5 4.5 0 0 1 10.5 1.76 Z",
    ]),
    ("Settings", "Settings page", [
        "M4 6 H12", "M16 6 H20", "M16 6 A2 2 0 1 1 12 6 A2 2 0 1 1 16 6 Z",
        "M4 12 H6", "M10 12 H20", "M10 12 A2 2 0 1 1 6 12 A2 2 0 1 1 10 12 Z",
        "M4 18 H14", "M18 18 H20", "M18 18 A2 2 0 1 1 14 18 A2 2 0 1 1 18 18 Z",
    ]),

    // Status
    ("Check", "success, done", [
        "M5 12.5 L9.5 17 L19 7.5",
    ]),
    ("Close", "failure, dismiss", [
        "M6.5 6.5 L17.5 17.5",
        "M17.5 6.5 L6.5 17.5",
    ]),
    ("Warning", "warning callouts", [
        "M10.27 4.5 L2.94 17.5 A2 2 0 0 0 4.67 20.5 H19.33 A2 2 0 0 0 21.06 17.5 L13.73 4.5 A2 2 0 0 0 10.27 4.5 Z",
        "M12 9.5 V13.5",
        "dot:12,16.75",
    ]),
    ("Info", "info callouts", [
        "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 Z",
        "M12 11 V16.5",
        "dot:12,7.75",
    ]),
    ("Circle", "pending step", [
        "M19 12 A7 7 0 1 1 5 12 A7 7 0 1 1 19 12 Z",
    ]),
    ("Spinner", "running step (rotate it)", [
        "M12 5 A7 7 0 1 1 5 12",
    ]),
    ("Minus", "skipped step", [
        "M6 12 H18",
    ]),
    ("Lock", "locked page, cookie storage", [
        "M7 11 H17 A2 2 0 0 1 19 13 V19 A2 2 0 0 1 17 21 H7 A2 2 0 0 1 5 19 V13 A2 2 0 0 1 7 11 Z",
        "M8 11 V7.5 A4 4 0 0 1 16 7.5 V11",
        "M12 15 V17",
    ]),

    // Actions
    ("Plus", "create", [
        "M12 5 V19",
        "M5 12 H19",
    ]),
    ("Search", "filter boxes", [
        "M17 10.5 A6.5 6.5 0 1 1 4 10.5 A6.5 6.5 0 1 1 17 10.5 Z",
        "M15.25 15.25 L20 20",
    ]),
    ("Copy", "copy to clipboard", [
        "M10 8 H18 A2 2 0 0 1 20 10 V18 A2 2 0 0 1 18 20 H10 A2 2 0 0 1 8 18 V10 A2 2 0 0 1 10 8 Z",
        "M16 8 V6 A2 2 0 0 0 14 4 H6 A2 2 0 0 0 4 6 V14 A2 2 0 0 0 6 16 H8",
    ]),
    ("Trash", "delete from disk", [
        "M4 7 H20",
        "M9 7 V5 A1 1 0 0 1 10 4 H14 A1 1 0 0 1 15 5 V7",
        "M6 7 L7 19 A2 2 0 0 0 9 21 H15 A2 2 0 0 0 17 19 L18 7",
        "M10 11 V17",
        "M14 11 V17",
    ]),
    ("Folder", "folder paths", [
        "M3 7 A2 2 0 0 1 5 5 H9.5 L11.5 7.5 H19 A2 2 0 0 1 21 9.5 V17 A2 2 0 0 1 19 19 H5 A2 2 0 0 1 3 17 Z",
    ]),
    ("FolderOpen", "open a folder", [
        "M5 19 A2 2 0 0 1 3 17 V7 A2 2 0 0 1 5 5 H9.5 L11.5 7.5 H17 A2 2 0 0 1 19 9.5 V11",
        "M5 19 L7.6 12.3 A2 2 0 0 1 9.45 11 H20.5 A1 1 0 0 1 21.43 12.37 L19.5 17.73 A2 2 0 0 1 17.6 19 Z",
    ]),
    ("ExternalLink", "opens a web page", [
        "M13.5 4 H20 V10.5",
        "M20 4 L11 13",
        "M18 14 V18 A2 2 0 0 1 16 20 H6 A2 2 0 0 1 4 18 V8 A2 2 0 0 1 6 6 H10",
    ]),
    ("Terminal", "log pane", [
        "M5 4.5 H19 A2 2 0 0 1 21 6.5 V17.5 A2 2 0 0 1 19 19.5 H5 A2 2 0 0 1 3 17.5 V6.5 A2 2 0 0 1 5 4.5 Z",
        "M7 9.5 L9.5 12 L7 14.5",
        "M12.5 14.5 H17",
    ]),

    // Navigation within pages
    ("ChevronDown", "expanders, drop-downs", [
        "M6 9 L12 15 L18 9",
    ]),
    ("ChevronUp", "collapse", [
        "M6 15 L12 9 L18 15",
    ]),
    ("ChevronRight", "drill in", [
        "M9 6 L15 12 L9 18",
    ]),
    ("ArrowRight", "next step, go to page", [
        "M4.5 12 H19",
        "M13 6 L19 12 L13 18",
    ]),

    // Objects
    ("Clock", "last checked, durations", [
        "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 Z",
        "M12 7 V12 L15.5 14",
    ]),
    ("History", "backups and restore", [
        "M4 12 A8 8 0 1 0 6.34 6.34",
        "M6 2.5 V6.5 H10",
        "M12 8 V12 L14.5 14.5",
    ]),
    ("Disk", "disk space", [
        "M3 13 L5.6 5.85 A2 2 0 0 1 7.48 4.5 H16.52 A2 2 0 0 1 18.4 5.85 L21 13",
        "M5 13 H19 A2 2 0 0 1 21 15 V18 A2 2 0 0 1 19 20 H5 A2 2 0 0 1 3 18 V15 A2 2 0 0 1 5 13 Z",
        "dot:7,16.5",
        "dot:10.5,16.5",
    ]),
    ("Archive", "cache archives, offline archive", [
        "M4 4 H20 A1 1 0 0 1 21 5 V8 A1 1 0 0 1 20 9 H4 A1 1 0 0 1 3 8 V5 A1 1 0 0 1 4 4 Z",
        "M5 9 V18 A2 2 0 0 0 7 20 H17 A2 2 0 0 0 19 18 V9",
        "M10 13 H14",
    ]),
    ("Shield", "verify files", [
        "M12 3 L19 5.5 V11 C19 15.5 16 19 12 21 C8 19 5 15.5 5 11 V5.5 Z",
        "M9 12 L11 14 L15 10",
    ]),
    ("Bug", "report a problem", [
        "M9 7.5 V7 A3 3 0 0 1 15 7 V7.5",
        "M12 20 A5 5 0 0 1 7 15 V12 A4.5 4.5 0 0 1 11.5 7.5 H12.5 A4.5 4.5 0 0 1 17 12 V15 A5 5 0 0 1 12 20 Z",
        "M12 12 V20",
        "M7 13 H3.5", "M17 13 H20.5",
        "M7.5 17.5 L4.5 19.5", "M16.5 17.5 L19.5 19.5",
        "M7.5 9.5 L4.5 7.5", "M16.5 9.5 L19.5 7.5",
    ]),
    ("Globe", "network settings", [
        "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 Z",
        "M12 3 C9.6 5.5 8.5 8.6 8.5 12 C8.5 15.4 9.6 18.5 12 21 C14.4 18.5 15.5 15.4 15.5 12 C15.5 8.6 14.4 5.5 12 3 Z",
        "M3 12 H21",
    ]),
    ("Monitor", "display and ultrawide", [
        "M5 4 H19 A2 2 0 0 1 21 6 V15 A2 2 0 0 1 19 17 H5 A2 2 0 0 1 3 15 V6 A2 2 0 0 1 5 4 Z",
        "M12 17 V20.5",
        "M8.5 20.5 H15.5",
    ]),

    // Brand
    ("Radiation", "brand mark and empty states (the trefoil from packaging/icon.svg)", Trefoil()),
};

var repo = FindRepoRoot();
var outPath = Path.Join(repo, "src", "StalkerGamma.Gui", "Styles", "Icons.axaml");
string? sheet = null;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--sheet" && i + 1 < args.Length)
    {
        sheet = args[++i];
    }
}

var built = icons.Select(i => (i.Key, i.Use, Data: Serialize(Build(i.Parts)))).ToList();

var xaml = new StringBuilder();
xaml.Append(
    """
    <!--
      ICONS. One StreamGeometry per icon, keyed Icon.<Name>. Generated by scripts/icons/gen-icons.cs from
      the line drawings in that file; edit the drawings and re-run it rather than editing paths here.
      Original artwork for this project, GPL-3.0 like the rest of the app.

      Every icon is drawn on the same 24x24 grid with 2-unit strokes, so they share one optical size and
      weight. The PathIcon theme in Controls.axaml keeps that grid when scaling, so an icon never
      stretches to its own bounds. Use them through PathIcon, which paints them with its Foreground:

        <PathIcon Data="{StaticResource Icon.Check}" Classes="success"/>

      Sizes: 16 inline and in buttons (the default), 18 in callouts (Classes="callout"),
      24 for standalone marks (Classes="large"), 48 in empty states (Classes="hero").
    -->
    <ResourceDictionary xmlns="https://github.com/avaloniaui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

    """);
foreach (var (key, use, data) in built)
{
    xaml.Append($"    <!-- {key}: {use} -->\n");
    xaml.Append($"    <StreamGeometry x:Key=\"Icon.{key}\">{data}</StreamGeometry>\n");
}
xaml.Append("</ResourceDictionary>\n");
File.WriteAllText(outPath, xaml.ToString());
Console.WriteLine($"wrote {built.Count} icons to {Path.GetRelativePath(repo, outPath)}");

if (sheet is not null)
{
    RenderSheet(built.Select(b => (b.Key, b.Data)).ToList(), sheet);
    Console.WriteLine($"wrote contact sheet {sheet}");
}

static SKPath Build(string[] parts)
{
    var result = new SKPath();
    using var pen = new SKPaint
    {
        Style = SKPaintStyle.Stroke,
        StrokeWidth = Stroke,
        StrokeCap = SKStrokeCap.Round,
        StrokeJoin = SKStrokeJoin.Round,
        IsAntialias = true,
    };
    foreach (var part in parts)
    {
        SKPath shape;
        if (part.StartsWith("fill:", StringComparison.Ordinal))
        {
            shape = Parse(part["fill:".Length..]);
        }
        else if (part.StartsWith("dot:", StringComparison.Ordinal))
        {
            var xy = part["dot:".Length..].Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            shape = new SKPath();
            shape.AddCircle(xy[0], xy[1], DotRadius);
        }
        else
        {
            var source = part;
            var matrix = SKMatrix.Identity;
            if (part.StartsWith("rot:", StringComparison.Ordinal))
            {
                var rest = part["rot:".Length..];
                var colon = rest.IndexOf(':');
                matrix = SKMatrix.CreateRotationDegrees(float.Parse(rest[..colon], CultureInfo.InvariantCulture), 12, 12);
                source = rest[(colon + 1)..];
            }
            var line = Parse(source);
            line.Transform(matrix);
            // A resolution scale of 4 keeps round caps smooth up to the 48px empty-state size.
            shape = pen.GetFillPath(line, 4f);
        }
        result = result.Op(shape, SKPathOp.Union) ?? throw new InvalidOperationException($"union failed: {part}");
    }
    return result.Simplify() ?? result;
}

static SKPath Parse(string d) =>
    SKPath.ParseSvgPathData(d) ?? throw new FormatException($"bad path: {d}");

static string[] Trefoil()
{
    // packaging/icon.svg: blades 60 degrees wide between radii 38 and 69, hub radius 17, scaled so
    // the blades reach radius 10 on the 24 grid.
    const double scale = 10.0 / 69.0;
    double outer = 69 * scale, inner = 38 * scale, hub = 17 * scale;
    var parts = new List<string>();
    foreach (var centre in new[] { -90.0, 30.0, 150.0 })
    {
        var a0 = (centre - 30) * Math.PI / 180;
        var a1 = (centre + 30) * Math.PI / 180;
        string P(double r, double a) => $"{F(12 + r * Math.Cos(a))} {F(12 + r * Math.Sin(a))}";
        parts.Add($"fill:M{P(outer, a0)} A{F(outer)} {F(outer)} 0 0 1 {P(outer, a1)} L{P(inner, a1)} A{F(inner)} {F(inner)} 0 0 0 {P(inner, a0)} Z");
    }
    parts.Add($"fill:M{F(12 + hub)} 12 A{F(hub)} {F(hub)} 0 1 1 {F(12 - hub)} 12 A{F(hub)} {F(hub)} 0 1 1 {F(12 + hub)} 12 Z");
    return [.. parts];

    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}

// Avalonia path markup: F0 is even-odd, F1 is non-zero.
static string Serialize(SKPath path)
{
    var sb = new StringBuilder(path.FillType == SKPathFillType.EvenOdd ? "F0 " : "F1 ");
    using var it = path.CreateRawIterator();
    var pts = new SKPoint[4];
    SKPathVerb verb;
    while ((verb = it.Next(pts)) != SKPathVerb.Done)
    {
        switch (verb)
        {
            case SKPathVerb.Move:
                sb.Append('M').Append(N(pts[0]));
                break;
            case SKPathVerb.Line:
                sb.Append('L').Append(N(pts[1]));
                break;
            case SKPathVerb.Quad:
                sb.Append('Q').Append(N(pts[1])).Append(' ').Append(N(pts[2]));
                break;
            case SKPathVerb.Conic:
                var quads = SKPath.ConvertConicToQuads(pts[0], pts[1], pts[2], it.ConicWeight(), 1);
                for (var q = 1; q + 1 < quads.Length; q += 2)
                {
                    sb.Append('Q').Append(N(quads[q])).Append(' ').Append(N(quads[q + 1]));
                }
                break;
            case SKPathVerb.Cubic:
                sb.Append('C').Append(N(pts[1])).Append(' ').Append(N(pts[2])).Append(' ').Append(N(pts[3]));
                break;
            case SKPathVerb.Close:
                sb.Append('Z');
                break;
        }
    }
    return sb.ToString();

    static string N(SKPoint p) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(p.X, 2):0.##} {Math.Round(p.Y, 2):0.##}");
}

// Renders the serialized paths (not the in-memory ones) so the sheet shows exactly what ships.
static void RenderSheet(List<(string Key, string Data)> icons, string file)
{
    int[] sizes = [16, 20, 24, 48];
    const int rowH = 60, labelW = 110, cols = 3;
    var colW = labelW + sizes.Sum() + sizes.Length * 14;
    var rows = (icons.Count + cols - 1) / cols;
    using var surface = SKSurface.Create(new SKImageInfo(colW * cols + 20, rows * rowH + 20));
    var canvas = surface.Canvas;
    canvas.Clear(new SKColor(0x1C, 0x24, 0x20));
    using var fill = new SKPaint { Color = new SKColor(0xD6, 0xDC, 0xCE), IsAntialias = true };
    using var frame = new SKPaint { Color = new SKColor(0x2C, 0x36, 0x2E), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
    using var font = new SKFont(SKTypeface.Default, 12);
    using var label = new SKPaint { Color = new SKColor(0x8A, 0x94, 0x84), IsAntialias = true };
    for (var i = 0; i < icons.Count; i++)
    {
        var x0 = 10 + (i % cols) * colW;
        var y0 = 10 + (i / cols) * rowH;
        canvas.DrawText(icons[i].Key, x0, y0 + 34, font, label);
        using var path = Parse(icons[i].Data[3..]);
        path.FillType = icons[i].Data.StartsWith("F0", StringComparison.Ordinal) ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        var x = x0 + labelW;
        foreach (var s in sizes)
        {
            var y = y0 + (rowH - s) / 2;
            canvas.DrawRect(x - 0.5f, y - 0.5f, s + 1, s + 1, frame);
            canvas.Save();
            canvas.Translate(x, y);
            canvas.Scale(s / 24f);
            canvas.DrawPath(path, fill);
            canvas.Restore();
            x += s + 14;
        }
    }
    using var img = surface.Snapshot();
    using var data = img.Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(file, data.ToArray());
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Join(dir.FullName, "StalkerGamma.Gui.slnx")))
    {
        dir = dir.Parent;
    }
    return dir?.FullName ?? throw new InvalidOperationException("Run this from inside the repository.");
}
