using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Security;
using Umbraco.Automate.Core.Settings;
using Umbraco.Automate.Core.StepTypes;
using Umbraco.Cms.Core.Services;
using Umbraco.Community.DynamicImages.Core.Services;
using ITemplateService = Umbraco.Community.DynamicImages.Core.Services.ITemplateService;

namespace AutomateDynamicImages.Blog.Automate;

/// <summary>One row of the Text overrides editor: a text layer's name and the text it should show.</summary>
public sealed class TextOverride
{
    public string Key { get; set; } = string.Empty;

    public string? Value { get; set; }
}

public sealed class GenerateDynamicImageSettings
{
    [Field(Label = "Content", Description = "The key of the page to generate the image for.", SupportsBindings = true)]
    public string ContentKey { get; set; } = string.Empty;

    [Field(Label = "Template alias",
        Description = "Optional. Leave empty to use the first enabled template for the page's document type.",
        SortOrder = 1)]
    public string? TemplateAlias { get; set; }

    [Field(Label = "Publish",
        Description = "Publish the page with its new image. Off saves the image to the draft. A page with unpublished edits is never published either way.",
        SortOrder = 2,
        EditorUiAlias = "Umb.PropertyEditorUi.Toggle")]
    public bool Publish { get; set; } = true;

    [Field(Label = "Text overrides",
        Description = "Optional. One row per text layer: the layer's name, and the text to show instead of its usual binding.",
        SortOrder = 3,
        SupportsBindings = true,
        EditorUiAlias = "UmbracoAutomate.PropertyEditorUi.KeyValueEditor")]
    public List<TextOverride> TextOverrides { get; set; } = [];

    [Field(Label = "Background colour",
        Description = "Optional. #RRGGBB or #RRGGBBAA. Replaces the template's background colour and gradient for this image.",
        SortOrder = 4,
        SupportsBindings = true)]
    public string? BackgroundColour { get; set; }
}

public sealed class GenerateDynamicImageOutput
{
    public Guid? MediaKey { get; set; }

    /// <summary>The package's <c>RegenerationOutcome</c>, as text.</summary>
    public string Outcome { get; set; } = string.Empty;

    public string? Message { get; set; }
}

/// <summary>
/// Draws the page's share image with Dynamic Images, attaches it to the template's target
/// property, and (optionally) publishes. The only place an image is produced in these flows.
/// </summary>
[Action(ActionAlias, "Generate Dynamic Image",
    Description = "Generates a page's share image with Dynamic Images, optionally with fixed text or a different background colour.",
    Group = "Dynamic Images",
    Icon = "icon-picture",
    RequiredSections = ["content", "media"],
    RequiredPermissions = ["Umb.Document.Update", "Umb.Document.Publish"])]
public sealed class GenerateDynamicImageAction
    : ActionBase<GenerateDynamicImageSettings, GenerateDynamicImageOutput>, ICmsAction
{
    public const string ActionAlias = "dynamicImages.generate";

    public const string OutcomeGenerated = "generated";
    public const string OutcomeSavedToDraft = "savedToDraft";
    public const string OutcomeNoTemplate = "noTemplate";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IContentService _contentService;
    private readonly ITemplateCache _templateCache;
    private readonly IUserIdKeyResolver _userIdKeyResolver;
    private readonly IAutomationActionAuthorizer _authorizer;

    public GenerateDynamicImageAction(
        ActionInfrastructure infrastructure,
        IServiceScopeFactory scopeFactory,
        IContentService contentService,
        ITemplateCache templateCache,
        IUserIdKeyResolver userIdKeyResolver,
        IAutomationActionAuthorizer authorizer)
        : base(infrastructure)
    {
        _scopeFactory = scopeFactory;
        _contentService = contentService;
        _templateCache = templateCache;
        _userIdKeyResolver = userIdKeyResolver;
        _authorizer = authorizer;
    }

    public override IReadOnlyList<StepOutcome> GetOutcomes() =>
    [
        new(OutcomeGenerated, "Generated") { IsDefault = true, Description = "The image is on the page." },
        new(OutcomeSavedToDraft, "Saved to draft") { Description = "The image is on the draft; the page needs publishing to show it." },
        new(OutcomeNoTemplate, "No template") { Description = "No Dynamic Images template applies to this page." },
    ];

    public override async Task<ActionResult> ExecuteAsync(ActionContext context, CancellationToken cancellationToken)
    {
        var settings = context.GetSettings<GenerateDynamicImageSettings>();
        if (!Guid.TryParse(settings.ContentKey, out var contentKey))
        {
            return ActionResult.Failed(
                new ArgumentException($"Invalid or missing content key: '{settings.ContentKey}'."),
                StepRunErrorCategory.Validation);
        }

        // Checked before anything is drawn: the package's colour parser falls back silently, and a
        // typo would otherwise come out as a page with the wrong background.
        if (!string.IsNullOrWhiteSpace(settings.BackgroundColour) && !TemplatePatch.IsValidColour(settings.BackgroundColour))
        {
            return ActionResult.Failed(
                new ArgumentException($"'{settings.BackgroundColour}' is not a colour. Use #RRGGBB or #RRGGBBAA."),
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
        var regeneration = scope.ServiceProvider.GetRequiredService<IRegenerationService>();

        var (template, reason) = TemplateResolver.Resolve(
            templateService, _templateCache, content.ContentType.Alias, settings.TemplateAlias);
        if (template is null)
        {
            context.LogInfo(reason!);
            return SuccessWithOutcome(OutcomeNoTemplate, new GenerateDynamicImageOutput
            {
                Outcome = nameof(RegenerationOutcome.NoTemplate),
                Message = reason,
            });
        }

        var overrides = settings.TextOverrides
            .Select(o => new KeyValuePair<string, string?>(o.Key, o.Value))
            .Where(o => !string.IsNullOrWhiteSpace(o.Key) && !string.IsNullOrEmpty(o.Value))
            .ToList();

        if (overrides.Count > 0 || !string.IsNullOrWhiteSpace(settings.BackgroundColour))
        {
            var patch = TemplatePatch.Apply(template, overrides, settings.BackgroundColour);
            foreach (var layerName in patch.UnknownLayers)
            {
                context.LogWarning($"Template '{template.Alias}' has no text layer called '{layerName}', so that override was ignored.");
            }

            template = patch.Template;
        }

        // Saves and publishes as the workspace's service account, so the page's history says who.
        int? userId = context.ExecutionContext is { } execution
            ? await _userIdKeyResolver.GetAsync(execution.ServiceAccountKey)
            : null;

        var result = await regeneration.RegenerateDocumentAsync(
            contentKey, template, force: true, userId: userId, allowPublish: settings.Publish, cancellationToken);

        var output = new GenerateDynamicImageOutput
        {
            MediaKey = result.MediaKey,
            Outcome = result.Outcome.ToString(),
            Message = result.Message,
        };

        switch (result.Outcome)
        {
            case RegenerationOutcome.Generated:
                context.LogInfo($"Generated the share image for '{content.Name}' from '{template.Alias}' (media {result.MediaKey}).");
                return SuccessWithOutcome(OutcomeGenerated, output);

            case RegenerationOutcome.GeneratedDraft:
                context.LogWarning(result.Message ?? $"The share image for '{content.Name}' was saved to the draft only.");
                return SuccessWithOutcome(OutcomeSavedToDraft, output);

            case RegenerationOutcome.NoTemplate:
                context.LogInfo(result.Message ?? "No template applies to this page.");
                return SuccessWithOutcome(OutcomeNoTemplate, output);

            default:
                // NotFound, Failed, and SkippedExisting (which force: true should rule out).
                return ActionResult.Failed(new InvalidOperationException(
                    result.Message ?? $"Dynamic Images could not generate the image: {result.Outcome}."));
        }
    }
}
