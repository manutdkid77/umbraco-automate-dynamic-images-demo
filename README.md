# Umbraco Automate and Dynamic Images demo

Checks a page's social share image before it goes out, and asks a person to approve it only when
something looks wrong.

This is the demo site for the 24 Days in Umbraco 2026 article
"Checking social images before they go out with Umbraco Automate". The article has the full
walkthrough, so start there.

![The Share image pre-flight automation on the Automate canvas](docs/images/automation-canvas.png)

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The site uses SQLite, so there
is nothing else to install.

```
dotnet run --project AutomateDynamicImages.Blog --launch-profile Umbraco.Web.UI
```

The first launch installs Umbraco and seeds the demo data. Then open
https://localhost:44343/umbraco and sign in with `admin@example.com` and `1234567890`. These are
demo credentials for a local site only.

To see it work, publish the article "Moving the North Pole Gift Tracker to Umbraco 17: Lessons From
Six Weeks", then look in the **Automation** section under **Approvals**.

Built with Umbraco 17.7.0 and Umbraco Automate 17.6.0.

## Credits

- [`Umbraco.Community.DynamicImages`](https://github.com/prjseal/Umbraco.Community.DynamicImages)
  by Paul Seal.
- The site is built on the Clean Starter Kit.
- Photos from Unsplash by Shamblen Studios and Vitaly Gariev.
