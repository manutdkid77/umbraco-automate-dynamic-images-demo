// Seeds the demo automations on start: imports each Seed/Automations/*.automate.json that is not in
// the database yet, then publishes it. Content, media, fonts and templates come from uSync instead.

using System.Text.Json;
using Umbraco.Automate.Core.Automations;
using Umbraco.Automate.Core.Automations.Transfer;
using Umbraco.Automate.Core.Workspaces;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;

namespace AutomateDynamicImages.Blog.Seed;

public class AutomateSeedComposer : IComposer
{
    public void Compose(IUmbracoBuilder builder)
        => builder.AddNotificationAsyncHandler<UmbracoApplicationStartedNotification, AutomateSeedHandler>();
}

public class AutomateSeedHandler(
    IAutomationService automations,
    IWorkspaceService workspaces,
    IUserService users,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<AutomateSeedHandler> logger)
    : INotificationAsyncHandler<UmbracoApplicationStartedNotification>
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task HandleAsync(UmbracoApplicationStartedNotification notification, CancellationToken cancellationToken)
    {
        try
        {
            var folder = Path.Combine(environment.ContentRootPath, "Seed", "Automations");
            if (!Directory.Exists(folder))
            {
                return;
            }

            var userKey = Constants.Security.SuperUserKey;

            var workspace = (await workspaces.GetAllWorkspacesAsync(cancellationToken)).FirstOrDefault()
                ?? await CreateWorkspaceAsync(userKey, cancellationToken);
            if (workspace is null)
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*.automate.json"))
            {
                var model = JsonSerializer.Deserialize<AutomationExportModel>(
                    await File.ReadAllTextAsync(file, cancellationToken), Json);
                if (model?.Automation is null)
                {
                    logger.LogWarning("Automate seed: {File} is not a valid export.", Path.GetFileName(file));
                    continue;
                }

                if (await automations.GetAutomationByAliasAsync(model.Automation.Alias, cancellationToken) is not null)
                {
                    continue;
                }

                var result = await automations.ImportAutomationAsync(model, workspace.Id, null, userKey, cancellationToken);
                if (!result.Success || result.AutomationId is null)
                {
                    logger.LogWarning("Automate seed: could not import {Alias}: {Errors}",
                        model.Automation.Alias, string.Join("; ", result.Errors));
                    continue;
                }

                await automations.PublishAutomationAsync(result.AutomationId.Value, userKey, cancellationToken);
                logger.LogInformation("Automate seed: imported and published {Alias}.", model.Automation.Alias);
            }
        }
        catch (Exception ex)
        {
            // Seed data is optional, so never block startup.
            logger.LogWarning(ex, "Automate seed: could not seed the automations.");
        }
    }

    /// <summary>
    /// A fresh site has no workspace, and the imports need one. It runs as the API user that
    /// appsettings creates for uSync, and the Administrators group can open it.
    /// </summary>
    private async Task<Workspace?> CreateWorkspaceAsync(Guid userKey, CancellationToken cancellationToken)
    {
        var email = configuration["uSync:Command:Email"];
        var serviceAccount = string.IsNullOrWhiteSpace(email) ? null : users.GetByEmail(email);
        if (serviceAccount is null)
        {
            logger.LogWarning("Automate seed: no API user to run the workspace as, skipping the automations.");
            return null;
        }

        var workspace = new Workspace
        {
            Id = Guid.NewGuid(),
            Alias = "default",
            Name = "Default",
            ServiceAccountKey = serviceAccount.Key,
            UserGroups = [Constants.Security.AdminGroupKey],
        };
        await workspaces.CreateWorkspaceAsync(workspace, userKey, cancellationToken);
        logger.LogInformation("Automate seed: created the Default workspace.");
        return workspace;
    }
}
