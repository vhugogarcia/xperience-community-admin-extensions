namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Options of the Xperience Community admin extensions. Configure them with
/// <c>services.AddXperienceCommunityAdminExtensions(options => ...)</c> in <c>Program.cs</c>.
/// </summary>
public sealed class AdminExtensionsOptions
{
    /// <summary>
    /// Number of items per page in the Content hub list. Default: 50.
    /// </summary>
    public int ContentHubListPageSize { get; set; } = 50;

    /// <summary>
    /// Options of the content model Export and Import pages (Content types application).
    /// </summary>
    public ContentModelOptions ContentModel { get; } = new();
}

/// <summary>
/// Options of the content model Export and Import pages.
/// </summary>
public sealed class ContentModelOptions
{
    /// <summary>
    /// Whether content types can be exported to a package. Default: <c>true</c>.
    /// </summary>
    public bool ExportEnabled { get; set; } = true;

    /// <summary>
    /// Whether packages can be imported into this instance. Only administrators can import, even when enabled.
    /// Default: <c>true</c>.
    /// </summary>
    public bool ImportEnabled { get; set; } = true;

    /// <summary>
    /// Largest package (.zip) accepted by the import, in megabytes. Default: 10.
    /// </summary>
    public int MaxPackageSizeMB { get; set; } = 10;
}
