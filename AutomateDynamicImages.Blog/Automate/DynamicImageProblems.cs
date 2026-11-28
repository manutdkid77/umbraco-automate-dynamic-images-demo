using Umbraco.Community.DynamicImages.Core.Models;
using Umbraco.Community.DynamicImages.Core.Models.Layers;
using Umbraco.Community.DynamicImages.Core.Rendering;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>
/// Turns a measured layout into the list of things an editor should look at before the image is
/// generated. Pure: no Umbraco services, so it is unit-tested with a hand-built template and layout.
/// </summary>
public static class DynamicImageProblems
{
    // Skips the designer asked for. A hidden or fully transparent layer, or one whose visibility
    // rule said "not this time", is the template working as designed, not a problem.
    private static readonly HashSet<string> DesignedSkips =
    [
        LayerSkipReasons.Hidden,
        LayerSkipReasons.Transparent,
        LayerSkipReasons.VisibilityRule,
    ];

    /// <summary>
    /// Every problem in <paramref name="layout"/>, in the template's layer order:
    /// a layer whose text was cut (or hit the Shrink floor), and a layer that always should be
    /// drawn but was skipped for a reason the designer did not choose.
    /// </summary>
    public static IReadOnlyList<string> Find(Template template, LayoutResult layout)
    {
        var boundsByKey = layout.Bounds.ToDictionary(b => b.LayerKey);
        var skipsByKey = layout.Skips
            .GroupBy(s => s.LayerKey)
            .ToDictionary(g => g.Key, g => g.First());

        var problems = new List<string>();

        foreach (var layer in template.Layers)
        {
            if (boundsByKey.TryGetValue(layer.Key, out var bounds) && bounds.Truncated)
            {
                problems.Add(DescribeTruncation(layer, bounds));
            }

            if (skipsByKey.TryGetValue(layer.Key, out var skip) && IsUnexpected(layer, skip))
            {
                problems.Add($"{NameOf(layer)} was not drawn: {skip.Reason}");
            }
        }

        return problems;
    }

    private static bool IsUnexpected(LayerBase layer, LayerSkip skip)
        // A "when not empty" or "when property truthy" layer is optional: being left out is fine.
        => !DesignedSkips.Contains(skip.Reason) && layer.Visibility.Rule == VisibilityRuleKind.Always;

    // Names the layer only: the text itself is long, and the editor already has it on screen.
    private static string DescribeTruncation(LayerBase layer, LayerBounds bounds)
        => $"{NameOf(layer)} was cut to {(bounds.Lines == 1 ? "1 line" : $"{bounds.Lines} lines")}";

    private static string NameOf(LayerBase layer)
        => string.IsNullOrWhiteSpace(layer.Name) ? $"The unnamed {layer.TypeAlias} layer" : layer.Name;
}
