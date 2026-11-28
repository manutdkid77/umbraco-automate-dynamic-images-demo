using SixLabors.Fonts;
using Umbraco.Community.DynamicImages.Core.Fonts;
using Umbraco.Community.DynamicImages.Core.Models;
using Umbraco.Community.DynamicImages.Core.Models.Layers;
using Umbraco.Community.DynamicImages.Core.Rendering;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>
/// Turns a measured layout into the pixels each layer actually covers, for
/// <see cref="LayerOverlaps"/>. A layer's layout box is too coarse for that: a text layer with a
/// fixed width of 960 is 960 wide even when it says "Paul Seal", so text is measured glyph by
/// glyph, laid out exactly as the package's text renderer lays it out.
/// </summary>
public static class LayerShapes
{
    public static async Task<IReadOnlyList<LayerShape>> MeasureAsync(
        Template template, LayoutResult layout, IFontRegistry fonts, CancellationToken cancellationToken)
    {
        var boundsByKey = layout.Bounds.ToDictionary(b => b.LayerKey);
        var shapes = new List<LayerShape>();

        foreach (var layer in template.Layers)
        {
            if (!boundsByKey.TryGetValue(layer.Key, out var bounds)) continue;

            switch (layer)
            {
                case TextLayer text:
                    var glyphs = await GlyphBoxesAsync(text, bounds, fonts, cancellationToken);
                    shapes.Add(new LayerShape(layer, glyphs ?? [BoxOf(bounds)]));
                    break;

                case ImageLayer image:
                    // A rotated image is approximated by the box around it, corners and all.
                    var radius = bounds.Rotation == 0 ? image.CornerRadius : 0;
                    shapes.Add(new LayerShape(layer, [BoxOf(bounds)], radius));
                    break;

                default:
                    shapes.Add(new LayerShape(layer, [BoxOf(bounds)]));
                    break;
            }
        }

        return shapes;
    }

    /// <summary>One box per visible glyph, or null when the text cannot be measured that way.</summary>
    private static async Task<IReadOnlyList<Box>?> GlyphBoxesAsync(
        TextLayer text, LayerBounds bounds, IFontRegistry fonts, CancellationToken cancellationToken)
    {
        // Rotated text is left to its box: the glyph boxes below are unrotated.
        if (bounds.Rotation != 0 || string.IsNullOrEmpty(bounds.ResolvedText) || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return null;
        }

        var size = Math.Clamp(text.Style.FontSize, 1f, RenderLimits.MaxFontSize);
        var font = await fonts.GetFontAsync(text.Style.FontKey, size, text.Style.FontStyle, cancellationToken);
        if (font is null) return null;

        // ResolvedText is what was drawn, already trimmed. Fitting it again lands on the size it
        // was drawn at: the same text at the same starting size shrinks the same way.
        var fitted = TextFitting.Fit(bounds.ResolvedText, font, text.Style, text.Size.Width);
        if (Math.Abs(fitted.FontSize - font.Size) >= 0.01f)
        {
            font = new Font(font.Family, fitted.FontSize, TextFitting.StyleOf(font));
        }

        // The anchor the renderer used, recovered from where the anchor point sits in the box.
        // For a layer positioned relative to another this differs from text.Position.Anchor.
        var anchor = AnchorMath.Compose(
            (bounds.PivotX - bounds.X) / bounds.Width,
            (bounds.PivotY - bounds.Y) / bounds.Height);

        var options = new TextOptions(font)
        {
            Origin = new System.Numerics.Vector2(bounds.PivotX, bounds.PivotY),
            WrappingLength = text.Size.Width ?? -1,
            HorizontalAlignment = AnchorMath.ToHorizontalAlignment(anchor),
            VerticalAlignment = AnchorMath.ToVerticalAlignment(anchor),
            TextAlignment = AnchorMath.ToTextAlignment(text.Style.TextAlign),
            LineSpacing = text.Style.LineSpacing <= 0 ? 1f : text.Style.LineSpacing,
        };

        if (!TextMeasurer.TryMeasureCharacterBounds(fitted.Text, options, out var glyphs)) return null;

        var boxes = new List<Box>(glyphs.Length);
        foreach (var glyph in glyphs)
        {
            // A space still gets a box (its advance), but draws nothing, so it cannot overlap.
            if (SixLabors.Fonts.Unicode.CodePoint.IsWhiteSpace(glyph.Codepoint)) continue;

            var box = new Box(glyph.Bounds.Left, glyph.Bounds.Top, glyph.Bounds.Right, glyph.Bounds.Bottom);
            if (!box.IsEmpty) boxes.Add(box);
        }

        return boxes;
    }

    private static Box BoxOf(LayerBounds bounds)
    {
        var (x, y, width, height) = bounds.Extent();
        return new Box(x, y, x + width, y + height);
    }
}
