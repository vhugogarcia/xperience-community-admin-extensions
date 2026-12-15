using XperienceCommunity.AdminExtensions;

// Same namespace as IServiceCollection, so the method is available in Program.cs without a using directive.
namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registration of the Xperience Community admin extensions.
/// </summary>
public static class AdminExtensionsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the services and options of the Xperience Community admin extensions.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional configuration of <see cref="AdminExtensionsOptions"/>.</param>
    /// <example>
    /// <code>
    /// builder.Services.AddXperienceCommunityAdminExtensions(options =>
    /// {
    ///     options.ContentHubListPageSize = 100;
    ///     options.ContentModel.ImportEnabled = true;
    /// });
    /// </code>
    /// </example>
    public static IServiceCollection AddXperienceCommunityAdminExtensions(
        this IServiceCollection services,
        Action<AdminExtensionsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var optionsBuilder = services.AddOptions<AdminExtensionsOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        optionsBuilder
            .Validate(o => o.ContentHubListPageSize > 0, $"{nameof(AdminExtensionsOptions.ContentHubListPageSize)} must be greater than 0.")
            .Validate(o => o.ContentModel.MaxPackageSizeMB > 0, $"{nameof(ContentModelOptions.MaxPackageSizeMB)} must be greater than 0.");

        services.AddHttpContextAccessor();
        services.AddTransient<ContentModelPackageService>();

        return services;
    }
}
