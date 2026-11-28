using Umbraco.Community.DynamicImages.Core.Models;
using Umbraco.Community.DynamicImages.Core.Services;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>
/// Picks the template both actions use. The returned instance may be the shared cached one:
/// read it, or <see cref="TemplatePatch"/> it, but never change it.
/// </summary>
internal static class TemplateResolver
{
    /// <summary>
    /// With no alias, the first enabled template for the document type (what the package's own
    /// regeneration uses). With an alias, that template, provided it is enabled and targets the
    /// document type.
    /// </summary>
    public static (Template? Template, string? Reason) Resolve(
        ITemplateService templateService,
        ITemplateCache templateCache,
        string contentTypeAlias,
        string? templateAlias)
    {
        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            var first = templateCache.GetForDocType(contentTypeAlias).FirstOrDefault();
            return first is null
                ? (null, $"No enabled Dynamic Images template targets '{contentTypeAlias}'.")
                : (first, null);
        }

        var named = templateService.GetByAlias(templateAlias.Trim());
        if (named is null)
        {
            return (null, $"There is no Dynamic Images template with the alias '{templateAlias}'.");
        }

        if (!named.IsEnabled)
        {
            return (null, $"The Dynamic Images template '{named.Alias}' is disabled.");
        }

        if (!named.DocTypeAliases.Contains(contentTypeAlias, StringComparer.OrdinalIgnoreCase))
        {
            return (null, $"The Dynamic Images template '{named.Alias}' does not target '{contentTypeAlias}'.");
        }

        return (named, null);
    }
}
