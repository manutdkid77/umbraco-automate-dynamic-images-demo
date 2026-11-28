using Umbraco.Community.DynamicImages.Core.Models;
using Umbraco.Community.DynamicImages.Core.Models.Layers;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>An axis-aligned box in canvas pixels.</summary>
public readonly record struct Box(float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;

    public float Height => Bottom - Top;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public Box Deflate(float by) => new(Left + by, Top + by, Right - by, Bottom - by);
}

/// <summary>
/// Where a layer actually puts pixels: one box per glyph for text, or a single box (with a
/// corner radius) for an image or badge row.
/// </summary>
public sealed record LayerShape(LayerBase Layer, IReadOnlyList<Box> Parts, float CornerRadius = 0);

/// <summary>
/// Finds text that collides with other content or runs off the canvas. Pure: the shapes are
/// measured elsewhere (<see cref="LayerShapes"/>), so this is unit-tested with hand-built boxes.
/// </summary>
public static class LayerOverlaps
{
    /// <summary>Overlaps smaller than this in either direction are glyphs touching, not a collision.</summary>
    public const float DefaultTolerance = 2f;

    /// <summary>
    /// Every collision involving a text layer, in the template's layer order: text over text,
    /// text over an image or badge row, and text past the edge of the canvas. Shapes (rect
    /// layers) are backgrounds by design and are never reported; neither is image over image.
    /// </summary>
    /// <param name="allowed">Layer-name pairs the designer overlaps on purpose, either way round.</param>
    public static IReadOnlyList<string> Find(
        Template template,
        IReadOnlyList<LayerShape> shapes,
        IEnumerable<(string A, string B)>? allowed = null,
        float tolerance = DefaultTolerance)
    {
        var allowedPairs = (allowed ?? [])
            .Select(p => Key(p.A, p.B))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var order = template.Layers.Select((layer, index) => (layer.Key, index)).ToDictionary(x => x.Key, x => x.index);
        var ordered = shapes
            .Where(s => s.Layer is not RectLayer && s.Parts.Count > 0)
            .OrderBy(s => order.GetValueOrDefault(s.Layer.Key, int.MaxValue))
            .ToList();

        var problems = new List<string>();
        var canvas = new Box(0, 0, template.Canvas.Width, template.Canvas.Height);

        foreach (var text in ordered.Where(s => s.Layer is TextLayer))
        {
            if (text.Parts.Any(part => RunsOff(part, canvas, tolerance)))
            {
                problems.Add($"{NameOf(text.Layer)} runs off the edge of the image");
            }
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            for (var j = i + 1; j < ordered.Count; j++)
            {
                var a = ordered[i];
                var b = ordered[j];

                if (a.Layer is not TextLayer && b.Layer is not TextLayer) continue;
                if (allowedPairs.Contains(Key(a.Layer.Name, b.Layer.Name))) continue;

                if (Collide(a, b, tolerance))
                {
                    problems.Add($"{NameOf(a.Layer)} overlaps {NameOf(b.Layer)}");
                }
            }
        }

        return problems;
    }

    private static bool RunsOff(Box part, Box canvas, float tolerance)
        => part.Left < canvas.Left - tolerance
           || part.Top < canvas.Top - tolerance
           || part.Right > canvas.Right + tolerance
           || part.Bottom > canvas.Bottom + tolerance;

    private static bool Collide(LayerShape a, LayerShape b, float tolerance)
    {
        foreach (var pa in a.Parts)
        {
            foreach (var pb in b.Parts)
            {
                if (Intersect(pa, a.CornerRadius, pb, b.CornerRadius, tolerance)) return true;
            }
        }

        return false;
    }

    private static bool Intersect(Box a, float radiusA, Box b, float radiusB, float tolerance)
    {
        // Text parts are glyphs and have no radius; at most one side is rounded in practice.
        if (radiusA > 0 && radiusB <= 0) return IntersectsRounded(b.Deflate(tolerance / 2), a, radiusA);
        if (radiusB > 0 && radiusA <= 0) return IntersectsRounded(a.Deflate(tolerance / 2), b, radiusB);

        var width = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return width > tolerance && height > tolerance;
    }

    /// <summary>
    /// Whether <paramref name="rect"/> touches a rounded rectangle: the rounded shape is the
    /// union of two inset rectangles (a cross) and a circle in each corner.
    /// </summary>
    public static bool IntersectsRounded(Box rect, Box rounded, float radius)
    {
        if (rect.IsEmpty || !Overlap(rect, rounded)) return false;

        var r = Math.Min(radius, Math.Min(rounded.Width, rounded.Height) / 2f);
        if (r <= 0) return true;

        var across = new Box(rounded.Left, rounded.Top + r, rounded.Right, rounded.Bottom - r);
        var down = new Box(rounded.Left + r, rounded.Top, rounded.Right - r, rounded.Bottom);
        if (Overlap(rect, across) || Overlap(rect, down)) return true;

        return CircleTouches(rect, rounded.Left + r, rounded.Top + r, r)
               || CircleTouches(rect, rounded.Right - r, rounded.Top + r, r)
               || CircleTouches(rect, rounded.Left + r, rounded.Bottom - r, r)
               || CircleTouches(rect, rounded.Right - r, rounded.Bottom - r, r);
    }

    private static bool Overlap(Box a, Box b)
        => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static bool CircleTouches(Box rect, float cx, float cy, float r)
    {
        var nearestX = Math.Clamp(cx, rect.Left, rect.Right);
        var nearestY = Math.Clamp(cy, rect.Top, rect.Bottom);
        var dx = cx - nearestX;
        var dy = cy - nearestY;
        return dx * dx + dy * dy < r * r;
    }

    private static string Key(string a, string b)
    {
        var (x, y) = (a.Trim(), b.Trim());
        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase) <= 0 ? $"{x}|{y}" : $"{y}|{x}";
    }

    private static string NameOf(LayerBase layer)
        => string.IsNullOrWhiteSpace(layer.Name) ? $"The unnamed {layer.TypeAlias} layer" : layer.Name;
}
