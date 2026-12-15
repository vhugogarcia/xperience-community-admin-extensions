using CMS.Membership;

using Kentico.Xperience.Admin.Base.UIPages;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(ContentTypesApplication),
    slug: "import",
    uiPageType: typeof(ContentModelImportPage),
    name: "Import",
    templateName: "@xperiencecommunity/admin-extensions/ContentModelImport",
    order: 310)]

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// "Import" page of the Content types application: previews a content model package against this instance and
/// imports it. Only administrators can preview or import.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class ContentModelImportPage : Page<ContentModelImportClientProperties>
{
    private readonly IAuthenticatedUserAccessor authenticatedUserAccessor;
    private readonly IOptions<AdminExtensionsOptions> options;
    private readonly ContentModelPackageService? packageService;

    public ContentModelImportPage(
        IAuthenticatedUserAccessor authenticatedUserAccessor,
        IOptions<AdminExtensionsOptions> options,
        IServiceProvider serviceProvider)
    {
        this.authenticatedUserAccessor = authenticatedUserAccessor;
        this.options = options;

        // Resolved optionally, so a site that hasn't called AddXperienceCommunityAdminExtensions() gets a clear message.
        packageService = serviceProvider.GetService<ContentModelPackageService>();
    }

    public override async Task<ContentModelImportClientProperties> ConfigureTemplateProperties(ContentModelImportClientProperties properties)
    {
        var contentModelOptions = options.Value.ContentModel;
        var user = await authenticatedUserAccessor.Get();

        properties.IsConfigured = packageService is not null;
        properties.ImportEnabled = contentModelOptions.ImportEnabled;
        properties.IsAdministrator = user?.IsAdministrator() ?? false;
        properties.MaxPackageSizeMB = contentModelOptions.MaxPackageSizeMB;
        properties.XperienceVersion = ContentModelPackageService.XperienceVersion;

        return properties;
    }

    [PageCommand(Permission = SystemPermissions.UPDATE)]
    public async Task<ICommandResponse<ContentModelPreview>> Preview(ContentModelImportArguments arguments, CancellationToken cancellationToken)
    {
        string? denied = await GetDeniedReason();
        if (denied is not null)
        {
            return ResponseFrom(new ContentModelPreview { Errors = [denied] }).AddErrorMessage(denied);
        }

        return ResponseFrom(await packageService!.Preview(arguments, cancellationToken));
    }

    [PageCommand(Permission = SystemPermissions.UPDATE)]
    public async Task<ICommandResponse<ContentModelImportResult>> Import(ContentModelImportArguments arguments, CancellationToken cancellationToken)
    {
        string? denied = await GetDeniedReason();
        if (denied is not null)
        {
            return ResponseFrom(new ContentModelImportResult { Errors = [denied] }).AddErrorMessage(denied);
        }

        var user = await authenticatedUserAccessor.Get();
        var result = await packageService!.Import(arguments, user?.UserName, cancellationToken);

        var response = ResponseFrom(result);
        return result.Success
            ? response.AddSuccessMessage("The content model package was imported.")
            : response.AddErrorMessage(result.Errors.FirstOrDefault() ?? "The import failed.");
    }

    private async Task<string?> GetDeniedReason()
    {
        if (packageService is null)
        {
            return ContentModelPageMessages.NOT_REGISTERED;
        }

        if (!options.Value.ContentModel.ImportEnabled)
        {
            return "Import is disabled on this instance.";
        }

        var user = await authenticatedUserAccessor.Get();
        return user?.IsAdministrator() == true ? null : ContentModelPageMessages.NOT_ADMINISTRATOR;
    }
}

/// <summary>Client properties of <see cref="ContentModelImportPage"/>.</summary>
public sealed class ContentModelImportClientProperties : TemplateClientProperties
{
    public bool IsConfigured { get; set; }

    public bool ImportEnabled { get; set; }

    public bool IsAdministrator { get; set; }

    public int MaxPackageSizeMB { get; set; }

    public string? XperienceVersion { get; set; }
}
