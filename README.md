# Umbraco Automate and Dynamic Images demo

Check a page's social share image before it goes out, and ask a person to approve it only when
something looks wrong.

This is the demo site for the 24 Days in Umbraco 2026 article
"Checking social images before they go out with Umbraco Automate". It pairs Paul Seal's
[`Umbraco.Community.DynamicImages`](https://github.com/prjseal/Umbraco.Community.DynamicImages)
package, which draws the Open Graph image for a page, with Umbraco Automate, which decides when
that image is safe to publish.

![The Share image pre-flight automation on the Automate canvas](docs/images/automation-canvas.png)

## What it does

Publishing an article starts an automation called **Share image pre-flight**:

1. A **Content Published** trigger starts the run.
2. **Check Dynamic Image** lays out the template against the page without drawing anything. It
   looks for text that would be cut short, text running into other text or a photo, and layers
   that would be missing.
3. If the image is clean, **Generate Dynamic Image** draws it, saves it to the page and publishes.
4. If not, **Notify Editor** shows a warning toast to the editor, and **Request Approval** waits in
   **Automation > Approvals** until someone approves or rejects.

```mermaid
flowchart TD
    T([Content Published]) --> C[Check Dynamic Image]
    C -- Clean --> G[Generate Dynamic Image]
    C -- Needs review --> N[Notify Editor]
    N --> A[Request Approval]
    A -- Approved --> G
    A -- Rejected --> R([Run ends, old image kept])
    G --> D([Image saved and page published])
```

The two Dynamic Images steps are custom Automate actions, written for this demo on top of the
package's services. Everything else is Automate out of the box.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The site uses SQLite, so there
is nothing else to install.

```
dotnet run --project AutomateDynamicImages.Blog --launch-profile Umbraco.Web.UI
```

The first launch takes a minute. Umbraco installs itself, then seeds the demo data: the articles,
the three Dynamic Images templates, the fonts, and the **Share image pre-flight** automation in a
**Default** workspace.

Open https://localhost:44343/umbraco and sign in with `admin@example.com` and `1234567890`.
These are demo credentials for a local site only.

## Try it

1. Open **Content > Home > Blog** and open "Moving the North Pole Gift Tracker to Umbraco 17:
   Lessons From Six Weeks".
2. Select **Save and publish**. The title is long enough to be trimmed to three lines, so a warning
   toast appears and an approval is requested.
3. Open **Automation > Approvals** and review the request. Approve it, and the run generates the
   image and publishes the page. Reject it, and the page keeps its old image.
4. Watch the run under **Automation > Runs**.

![The approval request, listing the problems the check found](docs/images/approval-dialog.png)

To see the check catch a worse problem, give that article a long subtitle such as "How we moved
two million wish lists off a spreadsheet in six weeks" and publish again. The subtitle runs under
the author's photo, and the approval lists it.

![A share image with the subtitle running under the author's photo](docs/images/subtitle-overlap.png)

In **Dynamic Images**, open a template and its **Usage** tab to see which pages have an image. One
seeded article has no image, and the tab flags it as Missing.

## The custom actions

The code is in [`AutomateDynamicImages.Blog/Automate`](AutomateDynamicImages.Blog/Automate). Any
class that inherits `ActionBase` and has an `[Action]` attribute turns up in the Automate action
picker, under the **Dynamic Images** group, with no registration.

| Action | Settings | Outcomes |
| --- | --- | --- |
| **Check Dynamic Image** | Content, Template alias, Check overlaps, Allowed overlaps | Clean, Needs review, No template |
| **Generate Dynamic Image** | Content, Template alias, Publish, Text overrides, Background colour | Generated, Saved to draft, No template |

Each outcome becomes its own exit on the canvas, so the automation can take a different path for
each result. Leave **Template alias** empty to use the first enabled template for the page's
document type.

| File | What it does |
| --- | --- |
| `CheckDynamicImageAction.cs` | The Check action |
| `GenerateDynamicImageAction.cs` | The Generate action |
| `DynamicImageProblems.cs` | Turns a measured layout into the list of problems an editor should look at |
| `LayerShapes.cs` | Works out the pixels each layer really covers, measuring text glyph by glyph with the renderer's own font and wrapping |
| `LayerOverlaps.cs` | Finds layers whose covered pixels overlap |
| `TemplateResolver.cs` | Picks the template both actions use |
| `TemplatePatch.cs` | Makes a one-off copy of a template with fixed text or another background |

`Seed/AutomateSeed.cs` creates the workspace and imports the automation on first launch. The
automation itself is `Seed/Automations/share-image-pre-flight.automate.json`. The content, media,
fonts and templates come from `uSync/v17`.

## Templates

| Template | Alias | Notes |
| --- | --- | --- |
| Article OG image | `articleOgImage` | The default design. |
| Christmas article OG image | `christmasArticleOgImage` | A festive background. The automation points at this one. |
| 24days template | `twentyFourDaysOgImage` | The 24 Days dark blue, purple and green. |

All three have **On publish** switched off, so the package does not draw the image by itself and
the automation decides when. Their title trims with an ellipsis after three lines, which is what
lets the check notice a title that was cut. To use another template, set **Template alias** on both
Dynamic Images steps.

## Project layout

| Project | Purpose |
| --- | --- |
| `AutomateDynamicImages.Blog` | The Umbraco 17 site, the custom actions and the seed |
| `AutomateDynamicImages.Core` | Views, components and helpers from the Clean Starter Kit |
| `AutomateDynamicImages.Models` | Models Builder models for the document types |

Built with Umbraco 17.7.0 and Umbraco Automate 17.6.0. Automate 17.6.0 needs Umbraco 17.6.0 or
later and below 18.

## Credits

- [`Umbraco.Community.DynamicImages`](https://github.com/prjseal/Umbraco.Community.DynamicImages)
  by Paul Seal.
- The site is built on the Clean Starter Kit.
- Photos from Unsplash: the baubles background by Shamblen Studios and the photo of Santa by
  Vitaly Gariev.
