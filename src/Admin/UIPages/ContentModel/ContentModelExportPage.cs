using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base.UIPages;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(ContentTypesApplication),
    slug: "export",
    uiPageType: typeof(ContentModelExportPage),
    name: "Export",
    templateName: "@xperiencecommunity/admin-extensions/ContentModelExport",
    order: 300)]

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// "Export" page of the Content types application: exports content types and/or the reusable field schemas
/// to a package that can be imported into another instance. Only definitions are exported, never content.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public sealed class ContentModelExportPage : Page<ContentModelExportClientProperties>
{
    private readonly IAuthenticatedUserAccessor authenticatedUserAccessor;
    private readonly IOptions<AdminExtensionsOptions> options;
    private readonly ContentModelPackageService? packageService;

    public ContentModelExportPage(
        IAuthenticatedUserAccessor authenticatedUserAccessor,
        IOptions<AdminExtensionsOptions> options,
        IServiceProvider serviceProvider)
    {
        this.authenticatedUserAccessor = authenticatedUserAccessor;
        this.options = options;

        // Resolved optionally, so a site that hasn't called AddXperienceCommunityAdminExtensions() gets a clear message.
        packageService = serviceProvider.GetService<ContentModelPackageService>();
    }

    public override async Task<ContentModelExportClientProperties> ConfigureTemplateProperties(ContentModelExportClientProperties properties)
    {
        properties.IsConfigured = packageService is not null;
        properties.ExportEnabled = options.Value.ContentModel.ExportEnabled;
        properties.XperienceVersion = ContentModelPackageService.XperienceVersion;

        var contentTypes = await DataClassInfoProvider.GetClasses()
            .WhereEquals(nameof(DataClassInfo.ClassType), ClassType.CONTENT_TYPE)
            .Columns(
                nameof(DataClassInfo.ClassName),
                nameof(DataClassInfo.ClassDisplayName),
                nameof(DataClassInfo.ClassContentTypeType),
                nameof(DataClassInfo.ClassFormDefinition))
            .OrderBy(nameof(DataClassInfo.ClassDisplayName))
            .GetEnumerableTypedResultAsync();

        properties.ContentTypes = contentTypes
            .Select(c => new ContentModelContentTypeItem
            {
                Name = c.ClassName,
                DisplayName = c.ClassDisplayName,
                Type = c.ClassContentTypeType,
                UsesSchemas = c.ClassFormDefinition?.Contains("<schema ", StringComparison.Ordinal) ?? false,
            })
            .ToList();

        var commonData = DataClassInfoProvider.GetDataClassInfo(ContentModelConstants.COMMON_DATA_CLASS_NAME);
        properties.ReusableFieldSchemas = commonData is null
            ? []
            : RepositoryCommonData.ReadSchemaNames(commonData.ClassFormDefinition);

        return properties;
    }

    [PageCommand(Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<ContentModelExportResult>> Export(ContentModelExportArguments arguments, CancellationToken cancellationToken)
    {
        if (packageService is null)
        {
            return ResponseFrom(new ContentModelExportResult { Errors = [ContentModelPageMessages.NOT_REGISTERED] })
                .AddErrorMessage(ContentModelPageMessages.NOT_REGISTERED);
        }

        var user = await authenticatedUserAccessor.Get();
        var result = await packageService.Export(arguments, user?.UserName, cancellationToken);

        var response = ResponseFrom(result);
        if (!result.Success)
        {
            return response.AddErrorMessage(result.Errors.FirstOrDefault() ?? "The export failed.");
        }

        int count = result.Manifest?.ContentTypes.Count ?? 0;
        string plural = count == 1 ? string.Empty : "s";
        return response.AddSuccessMessage(count == 0
            ? "Exported the reusable field schemas."
            : $"Exported {count} content type{plural}.");
    }
}

/// <summary>Client properties of <see cref="ContentModelExportPage"/>.</summary>
public sealed class ContentModelExportClientProperties : TemplateClientProperties
{
    public bool IsConfigured { get; set; }

    public bool ExportEnabled { get; set; }

    public string? XperienceVersion { get; set; }

    public List<ContentModelContentTypeItem> ContentTypes { get; set; } = [];

    /// <summary>Names of the reusable field schemas of this instance.</summary>
    public List<string> ReusableFieldSchemas { get; set; } = [];
}

/// <summary>A content type offered for export.</summary>
public sealed class ContentModelContentTypeItem
{
    public string Name { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string? Type { get; set; }

    public bool UsesSchemas { get; set; }
}

internal static class ContentModelPageMessages
{
    public const string NOT_REGISTERED =
        "The content model Export and Import pages aren't set up. Call builder.Services.AddXperienceCommunityAdminExtensions() in Program.cs.";

    public const string NOT_ADMINISTRATOR = "Only administrators can import content model packages.";
}
