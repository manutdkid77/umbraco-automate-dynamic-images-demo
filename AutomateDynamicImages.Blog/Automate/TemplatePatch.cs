using System.Text.Json;
using System.Text.RegularExpressions;
using Umbraco.Community.DynamicImages.Core.Json;
using Umbraco.Community.DynamicImages.Core.Models;
using Umbraco.Community.DynamicImages.Core.Models.Layers;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>The patched copy, and the override names that matched no text layer.</summary>
public sealed record TemplatePatchResult(Template Template, IReadOnlyList<string> UnknownLayers);

/// <summary>
/// Makes a one-off copy of a template with some text layers pinned to fixed text and, optionally,
/// a different canvas background. The original is never touched: templates from
/// <c>ITemplateCache</c> are shared across the whole site.
/// </summary>
public static partial class TemplatePatch
{
    [GeneratedRegex("^#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex ColourPattern();

    /// <summary>
    /// <c>#RRGGBB</c> or <c>#RRGGBBAA</c>: the two forms the package's template validator accepts
    /// for a canvas background. Checked here because the renderer falls back silently on anything else.
    /// </summary>
    public static bool IsValidColour(string? value) => value is not null && ColourPattern().IsMatch(value.Trim());

    /// <summary>A deep copy, by a JSON round trip with the package's own serializer options.</summary>
    public static Template Clone(Template template)
    {
        var json = JsonSerializer.Serialize(template, DynamicImagesJsonOptions.Default);
        var clone = JsonSerializer.Deserialize<Template>(json, DynamicImagesJsonOptions.Default)
            ?? throw new InvalidOperationException($"Template '{template.Alias}' could not be copied.");

        // Not serialized ([JsonIgnore]), so carried across by hand.
        clone.SortOrder = template.SortOrder;
        return clone;
    }

    /// <summary>
    /// Copies <paramref name="template"/> and applies the overrides to the copy. Each override names
    /// a text layer (case-insensitive) and the text it should show; a row with no name or no text is
    /// ignored. A colour, when given, replaces the canvas background and clears any gradient.
    /// </summary>
    /// <exception cref="ArgumentException">The colour is not <c>#RRGGBB</c> or <c>#RRGGBBAA</c>.</exception>
    public static TemplatePatchResult Apply(
        Template template,
        IEnumerable<KeyValuePair<string, string?>>? textOverrides,
        string? backgroundColour)
    {
        var colour = string.IsNullOrWhiteSpace(backgroundColour) ? null : backgroundColour.Trim();
        if (colour is not null && !IsValidColour(colour))
        {
            throw new ArgumentException(
                $"'{backgroundColour}' is not a colour. Use #RRGGBB or #RRGGBBAA.", nameof(backgroundColour));
        }

        var overrides = (textOverrides ?? [])
            .Where(o => !string.IsNullOrWhiteSpace(o.Key) && !string.IsNullOrEmpty(o.Value))
            .ToList();

        var clone = Clone(template);
        var unknown = new List<string>();

        foreach (var (layerName, text) in overrides)
        {
            var layers = clone.Layers
                .OfType<TextLayer>()
                .Where(l => string.Equals(l.Name, layerName.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (layers.Count == 0)
            {
                unknown.Add(layerName);
                continue;
            }

            foreach (var layer in layers)
            {
                layer.Binding = new TextBinding { Kind = TextBindingKind.Static, Text = text };
            }
        }

        if (colour is not null)
        {
            clone.Canvas.Background = colour;
            clone.Canvas.BackgroundGradient = null;
        }

        return new TemplatePatchResult(clone, unknown);
    }
}
