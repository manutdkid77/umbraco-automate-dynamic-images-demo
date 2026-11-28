using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Security;
using Umbraco.Automate.Core.Settings;
using Umbraco.Automate.Core.StepTypes;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Web;
using Umbraco.Community.DynamicImages.Core.Fonts;
using Umbraco.Community.DynamicImages.Core.Rendering;
using Umbraco.Community.DynamicImages.Core.Services;
using ITemplateService = Umbraco.Community.DynamicImages.Core.Services.ITemplateService;

namespace AutomateDynamicImages.Blog.Automate;

public sealed class CheckDynamicImageSettings
{
    [Field(Label = "Content", Description = "The key of the page to check.", SupportsBindings = true)]
    public string ContentKey { get; set; } = string.Empty;

    [Field(Label = "Template alias",
        Description = "Optional. Leave empty to use the first enabled template for the page's document type.",
        SortOrder = 1)]
    public string? TemplateAlias { get; set; }

    [Field(Label = "Check overlaps",
        Description = "Report text that overlaps other text, an image or a badge row, or runs off the edge of the image.",
        SortOrder = 2,
        EditorUiAlias = "Umb.PropertyEditorUi.Toggle")]
    public bool CheckOverlaps { get; set; } = true;

    [Field(Label = "Allowed overlaps",
        Description = "Optional. Pairs of layer names that overlap on purpose, such as a caption over a photo. One row per pair.",
        SortOrder = 3,
        EditorUiAlias = "UmbracoAutomate.PropertyEditorUi.KeyValueEditor")]
    public List<LayerPair> AllowedOverlaps { get; set; } = [];
}

/// <summary>One row of Allowed overlaps: two layer names, in either order.</summary>
public sealed class LayerPair
{
    public string Key { get; set; } = string.Empty;

    public string? Value { get; set; }
}

public sealed class CheckDynamicImageOutput
{
    /// <summary>
    /// Every problem found, separated by "; " so it reads in one line inside a toast or an
    /// approval prompt. Empty when the check is clean.
    /// </summary>
    public string Problems { get; set; } = string.Empty;

    /// <summary>
    /// The same problems, one per line. Umbraco's toast keeps line breaks in its message, so this
    /// is the one to bind in Notify Editor; the approval dialog does not, so it takes <see cref="Problems"/>.
    /// </summary>
    public string ProblemLines { get; set; } = string.Empty;

    public int ProblemCount { get; set; }

    /// <summary>Where the page sits in the content tree, e.g. "Home / Blog / My article".</summary>
    public string ContentPath { get; set; } = string.Empty;

    /// <summary>The page's URL, or "#" when it has none.</summary>
    public string? ContentUrl { get; set; }

    public string? TemplateAlias { get; set; }
}

/// <summary>
/// Lays out the share image the page would get, without drawing or saving anything, and says
/// whether an editor should look at it first: a title cut short, text overlapping other content
/// or running off the image, or a layer that should always appear but would not.
/// </summary>
[Action(ActionAlias, "Check Dynamic Image",
    Description = "Measures the share image a page would get, without generating it, and reports text that would be cut, overlap other content, or layers that would be missing.",
    Group = "Dynamic Images",
    Icon = "icon-picture",
    RequiredSections = ["content"],
    RequiredPermissions = ["Umb.Document.Read"])]
public sealed class CheckDynamicImageAction : ActionBase<CheckDynamicImageSettings, CheckDynamicImageOutput>
{
    public const string ActionAlias = "dynamicImages.check";

    public const string OutcomeClean = "clean";
    public const string OutcomeNeedsReview = "needsReview";
    public const string OutcomeNoTemplate = "noTemplate";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IContentService _contentService;
    private readonly ITemplateCache _templateCache;
    private readonly IDynamicImageRenderer _renderer;
    private readonly IUmbracoContextFactory _umbracoContextFactory;
    private readonly IAutomationActionAuthorizer _authorizer;
    private readonly IFontRegistry _fonts;
    private readonly IPublishedUrlProvider _urlProvider;

    public CheckDynamicImageAction(
        ActionInfrastructure infrastructure,
        IServiceScopeFactory scopeFactory,
        IContentService contentService,
        ITemplateCache templateCache,
        IDynamicImageRenderer renderer,
        IUmbracoContextFactory umbracoContextFactory,
        IAutomationActionAuthorizer authorizer,
        IFontRegistry fonts,
        IPublishedUrlProvider urlProvider)
        : base(infrastructure)
    {
        _urlProvider = urlProvider;
        _scopeFactory = scopeFactory;
        _contentService = contentService;
        _templateCache = templateCache;
        _renderer = renderer;
        _umbracoContextFactory = umbracoContextFactory;
        _authorizer = authorizer;
        _fonts = fonts;
    }

    public override IReadOnlyList<StepOutcome> GetOutcomes() =>
    [
        new(OutcomeClean, "Clean") { IsDefault = true, Description = "The image would come out as designed." },
        new(OutcomeNeedsReview, "Needs review") { Description = "Text would be cut, overlap something, or a layer would be missing." },
        new(OutcomeNoTemplate, "No template") { Description = "No Dynamic Images template applies to this page." },
    ];

    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        var settings = context.GetSettings<CheckDynamicImageSettings>();
        if (!Guid.TryParse(settings.ContentKey, out var contentKey))
        {
            return ActionResult.Failed(
                new ArgumentException($"Invalid or missing content key: '{settings.ContentKey}'."),
                StepRunErrorCategory.Validation);
        }

        var denied = await _authorizer.AuthorizeContentOrFailAsync(contentKey, RequiredPermissions, cancellationToken);
        if (denied is not null) return denied;

        var content = _contentService.GetById(contentKey);
        if (content is null || content.Trashed)
        {
            return ActionResult.Failed(
                new InvalidOperationException($"Content {contentKey} was not found."),
                StepRunErrorCategory.Validation);
        }

        using var scope = _scopeFactory.CreateScope();
        var templateService = scope.ServiceProvider.GetRequiredService<ITemplateService>();

        var contentPath = PathOf(content);

        var (template, reason) = TemplateResolver.Resolve(
            templateService, _templateCache, content.ContentType.Alias, settings.TemplateAlias);
        if (template is null)
        {
            context.LogInfo(reason!);
            return SuccessWithOutcome(OutcomeNoTemplate, new CheckDynamicImageOutput { ContentPath = contentPath });
        }

        LayoutResult layout;
        string? contentUrl;
        using (var contextRef = _umbracoContextFactory.EnsureUmbracoContext())
        {
            var cache = contextRef.UmbracoContext.Content;
            var values = new ContentRenderValueSource(content, cache?.GetById(contentKey), cache);
            layout = await _renderer.MeasureLayoutAsync(template, values, cancellationToken);
            contentUrl = _urlProvider.GetUrl(contentKey);
        }

        // Overlaps first: they are the problems an editor can see at a glance in the image.
        var problems = new List<string>();

        if (settings.CheckOverlaps)
        {
            var shapes = await LayerShapes.MeasureAsync(template, layout, _fonts, cancellationToken);
            var allowed = settings.AllowedOverlaps
                .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
                .Select(p => (p.Key, p.Value!));
            problems.AddRange(LayerOverlaps.Find(template, shapes, allowed));
        }

        problems.AddRange(DynamicImageProblems.Find(template, layout));

        var output = new CheckDynamicImageOutput
        {
            Problems = string.Join("; ", problems),
            ProblemLines = string.Join("\n", problems),
            ProblemCount = problems.Count,
            TemplateAlias = template.Alias,
            ContentPath = contentPath,
            ContentUrl = contentUrl,
        };

        if (problems.Count == 0)
        {
            context.LogInfo($"'{content.Name}' would get a clean image from '{template.Alias}'.");
            return SuccessWithOutcome(OutcomeClean, output);
        }

        foreach (var problem in problems)
        {
            context.LogWarning(problem);
        }

        return SuccessWithOutcome(OutcomeNeedsReview, output);
    }

    /// <summary>The page and its ancestors by name, root first: "Home / Blog / My article".</summary>
    private string PathOf(IContent content)
    {
        var ids = content.Path
            .Split(',')
            .Select(id => int.TryParse(id, out var value) ? value : -1)
            .Where(id => id > 0)
            .ToArray();

        return string.Join(" / ", _contentService.GetByIds(ids).OrderBy(c => c.Level).Select(c => c.Name));
    }
}
