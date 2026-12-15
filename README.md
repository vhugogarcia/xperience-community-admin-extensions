# Xperience Community: Admin Extensions

[![Nuget](https://img.shields.io/nuget/v/XperienceCommunity.AdminExtensions)](https://www.nuget.org/packages/XperienceCommunity.AdminExtensions)

## Description

This package provides useful extensions to the Kentico Xperience administration interface. The extensions are automatically registered once the package is installed, enhancing the admin experience with additional functionality and improved workflows.

## Library Version Matrix

| Xperience Version | Library Version |
|-------------------|-----------------|
| >= 31.11.0        | >= 1.8.0        |
| >= 31.11.0        | >= 1.7.0        |
| >= 31.7.2         | >= 1.5.0        |
| >= 31.5.3         | >= 1.4.0        |
| >= 30.6.0         | >= 1.0.0        |

> **Note:** The latest version that has been tested is 31.11.0

## ⚙️ Package Installation

Add the package to your application using the .NET CLI

```bash
dotnet add package XperienceCommunity.AdminExtensions
```

## 🚀 Quick Start

Register the package in your `Program.cs`:

```csharp
builder.Services.AddXperienceCommunityAdminExtensions();
```

The **Documentation Tab** feature also requires:

```csharp
builder.Services.AddLocalization();
builder.Services.AddXperienceCommunityLocalization();
```

## ⚙️ Configuration

Configuration is done in code, in `Program.cs`. Every option is optional:

```csharp
builder.Services.AddXperienceCommunityAdminExtensions(options =>
{
    options.ContentHubListPageSize = 100;

    options.ContentModel.ExportEnabled = true;
    options.ContentModel.ImportEnabled = true;   // e.g. false on an instance that must never receive imports
    options.ContentModel.MaxPackageSizeMB = 10;
});
```

### Configuration Options

| Option | Description | Default Value |
|---------|-------------|---------------|
| `ContentHubListPageSize` | Number of items displayed per page in the Content Hub list | `50` |
| `ContentModel.ExportEnabled` | Enables the content model **Export** page | `true` |
| `ContentModel.ImportEnabled` | Enables the content model **Import** page (administrators only) | `true` |
| `ContentModel.MaxPackageSizeMB` | Largest package (.zip) the import accepts | `10` |

### ⚠️ Breaking changes in 1.8.0

- The `XperienceCommunityAdminExtensions` section of `appsettings.json` is **no longer read**. Move its values to `AddXperienceCommunityAdminExtensions(options => ...)` in `Program.cs` and delete the section.
- `builder.Services.AddXperienceCommunityAdminExtensions()` must be called. Without it, the content model Export and Import pages show a setup message, and the other extensions use their default values.

## ✨ Features

### Event Log Enhancements

**Clear Event Log Button**: Adds a convenient "Clear" button to the Event Log page header, allowing administrators to quickly clear all event log entries with a single click.

### Content Hub Enhancements

**Custom Page Size**: Allows configuration of the number of items displayed per page in the Content Hub list. This helps administrators manage large content repositories more efficiently by customizing the page size to their preference.

### Content Type List Enhancements

**Content Type Filtering**: Adds advanced filtering capabilities to the Content Type list page, allowing administrators to filter content types by their usage:
- **Website** - Content types used for website pages
- **Reusable** - Content types used for reusable content items
- **Email** - Content types used for email campaigns
- **Headless** - Content types used for headless/API content delivery

The filter supports multi-selection, enabling administrators to view content types across multiple usage categories simultaneously.

### Content Model Export / Import

Adds **Export** and **Import** items to the left menu of the **Content types** application. It moves content type definitions between instances (for example from a local instance to stage and production) without touching any content.

**Export**
- Select the content types to export (filter by name or type, grouped by Website / Reusable / Headless / Email).
- Select no content type to export **only the reusable field schemas**.
- Optionally include the **reusable field schemas**, the **channel bindings**, and the **allowed child content types** (only bindings between the selected types are exported). Kentico stores every reusable field schema in one object, so they are exported together.
- Downloads a `.zip` package with a `manifest.json` (source, user, date, Xperience version, content types) and the objects serialized by Kentico's Continuous Deployment engine.
- Warns about references to objects that aren't in the package (content types allowed in reference fields, taxonomies, schemas).

**Import** (administrators only): a three-step wizard. Nothing is written before the last click of step 2.
1. **Package**: choose or drop the `.zip`. It is validated (size, zip with a manifest, package format, same Xperience version, only content model objects, contents match the manifest) and compared with this instance. Each check is listed with its result, with a summary of the package (source, user, date, content types, schemas, SHA-256). **Next** is available when the package could be compared.
2. **Review**: summary cards (new, to change, no changes, conflicts) and a grid of every object of the package with its status, type and the number of added, modified and removed fields, expandable to a field-by-field table (change, what, name, details, impact: safe, may fail or data loss). An **All changes** view lists every change of every object, filtered by kind (added, modified, removed, renamed) or by impact. **Import** runs the import.
3. **Results**: whether the import completed and was verified, cards with the created, updated, skipped and failed objects, an **Expected and imported** table (what each object was expected to do and what happened, from a comparison made again after the import), the errors and warnings, and the full log (the import steps and Kentico's restore messages) filtered by level and downloadable as a text file.

Every content type is **New**, **Changed** (with a field-by-field diff), **Unchanged**, or in **Conflict**:
- Changes that delete or change data are shown in red and must be confirmed before the import: removed fields and schemas, a content type that stops using a schema, renamed columns, and data type changes that change values (for example decimal → integer cuts 4.75 to 4, date and time → date drops the time).
- Data type and size changes that keep the values are classified as SQL Server applies them (in place, with `ALTER COLUMN`): **compatible** changes (integer → long integer, text → long text, number → text, ...) are listed normally; changes that **may fail** (text → number or date, a smaller text size, long integer → integer, ...) are shown in amber: if an existing value doesn't fit, the import of that content type fails and nothing is changed.
- Blocking errors: a different Xperience version (both instances must run the same version), a content type or field that exists on both instances with different GUIDs (created separately on each), channels or child types that don't exist here, schemas that are missing.
- Applies only the new and changed objects, with the `CreateUpdate` restore mode (objects missing from the package are never deleted), verifies that the instance matches the package afterwards, and writes an Event log entry (source `ContentModelImportExport`).

**What a package can contain:** `cms.contenttype`, `cms.class` (only `CMS.ContentItemCommonData`, i.e. the reusable field schemas), `cms.contenttypechannel` and `cms.allowedchildcontenttype`. A package with any other file (content items, pages, settings, users, third-party module objects, ...) is rejected. Bindings of other modules to content types (for example Tag Manager snippets) are excluded automatically.

See [docs/content-model-import-export-tests.md](docs/content-model-import-export-tests.md) for the test plan and the latest results.

> **Note:** Rebuild your search indexes after an import that changes indexed fields, and regenerate your content type classes (`--kxp-codegen`) in the source project.
>
> The first import also makes Kentico create its default `App_Data/CIRepository/repository.config` in the web project. Add that folder to your `.gitignore`.

### Contact Management Enhancements

**Delete All Contacts Button**: Adds a "Delete all contacts" button to the header of the **Contact management > Contacts** page, allowing administrators to remove every contact in one action.

- A confirmation dialog is shown before anything is deleted, displaying the **total number of contacts** that will be removed.
- The confirmation explains that all **activities, recalculation queues, and contact group memberships** related to those contacts will also be deleted, and that the action cannot be undone.
- Deletion uses Kentico's official `IContactsBulkDeletionService`, which removes contacts in batches and cleans up the related data.
- Once deletion completes, a success notification is shown asking you to refresh the page to see the updated list.

### Member Management Enhancements

**New Member Button**: Adds a "New member" button to the header of the **Members** application list, so administrators can register a member from the administration instead of through a form on the live site.

- The form asks for a **user name**, **email address**, **password**, **password confirmation**, and whether the member is **enabled**.
- All fields are validated: required values, email format, maximum lengths, and matching passwords. The password is checked against the site's **ASP.NET Identity password options** (`IdentityOptions.Password`), since that is the policy members sign in under.
- **Duplicates are rejected**: a member cannot be created with an email address or user name that another member already uses. A user name also cannot match another member's email address, or vice versa.
- An enabled member can sign in right away. No email is sent to the member.
- After saving, the member's edit page opens, where any custom member fields can be filled in.
- The page requires the **Create** permission for the Members application.

> **Note:** The password is hashed with the default ASP.NET Identity `PasswordHasher`. A site that registers a custom `IPasswordHasher<TUser>` for its members is not supported by this page.

### License Enhancements

**License Information Callout**: Adds a callout to the **Settings > System > License** page, just below the built-in license synchronization tip, so administrators can see the key details of the current license at a glance:

- **Status** - Valid, In grace period, Expired, or Not valid
- **Key type** - Production, Development, Trial, or Non-production
- **Expiration** - The key's expiration date (UTC) and the number of days left
- **Channels** and **Microchannels** - The channel limits allowed by the license

The callout switches to a warning style when:

- the license is not valid or is in its grace period,
- the license has expired (the callout also gets a "License expired" headline, because the admin UI has no error callout style), or
- a Development key, or a license token, expires within 30 days.

For license keys other than Development keys, the callout also includes a note explaining that the expiration date is the key's current validity (typically up to one month), which is refreshed automatically during license synchronization and doesn't mean the subscription ends earlier. Because that date is always close, these keys don't get the 30-day warning. See [Subscription expiration and renewal](https://docs.kentico.com/documentation/developers-and-admins/installation/licenses#subscription-expiration-and-renewal) in the Kentico documentation.

- Only data exposed by Kentico's public licensing API is shown. The license tier, issue date, and owner account are not displayed.
- The callout is hidden when no license is set.
- If the license data can't be read (for example, on a SaaS instance that returns it in a different shape), the callout is hidden and a warning is written once to the **Event log** (source `LicenseSettingsExtender`, event code `LICENSE_DETAILS_CALLOUT`). The rest of the License page works as usual.

### Documentation Tab

**Content Type Documentation**: Adds a "Documentation" tab to content items in the admin interface, displaying content type-specific documentation written in Markdown format. This feature helps content editors understand how to use each content type effectively.

![Documentation Tab](images/documentation-tab.png)

#### Key Features
- **Markdown Support**: Write documentation in Markdown format with full syntax support
- **Automatic Parsing**: Markdown is automatically converted to beautifully styled HTML
- **Content Type Specific**: Each content type can have its own documentation
- **Localization Integration**: Uses the [XperienceCommunity.Localization](https://github.com/xperience-community/xperience-community-localization) package for managing documentation
- **Clean UI**: Integrated seamlessly into the Xperience admin interface

#### Setup Instructions

This feature depends on the `XperienceCommunity.Localization` package (already included as a dependency). See [Quick Start](#-quick-start) for the required `Program.cs` registration.

To add documentation for your content types:

1. **Add Localization Keys**: Add localization keys following the pattern:
   ```
   XperienceCommunity.AdminExtensions.DocumentationTab.[CONTENT_TYPE_NAME]
   ```

2. **Example Keys**:
   - `XperienceCommunity.AdminExtensions.DocumentationTab.Generic.Home`
   - `XperienceCommunity.AdminExtensions.DocumentationTab.Article`
   - `XperienceCommunity.AdminExtensions.DocumentationTab.BlogPost`
   - `XperienceCommunity.AdminExtensions.DocumentationTab.Product`

3. **Add Markdown Content**: The documentation content should be added in Markdown format. Once the localization key is added, the extension will automatically find it and render it in the Documentation tab.

#### Example Markdown Documentation

```markdown
# Home Page Documentation

## Overview
This content type is used for the website home page.

## Fields

### Page Title
- **Type**: Text
- **Required**: Yes
- **Description**: The main title displayed on the home page
- **Guidelines**: Keep it concise and engaging (recommended: 50-60 characters)

### Hero Image
- **Type**: Asset
- **Required**: Yes
- **Description**: The main hero image displayed at the top of the page
- **Guidelines**: Use high-quality images with 1920x1080 resolution

## Best Practices
1. Keep the page title SEO-friendly
2. Use descriptive alt text for all images
3. Optimize images for web performance
```

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request.

## 📄 License

This project is licensed under the MIT License.