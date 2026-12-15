using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;

using Microsoft.Extensions.Options;

using XperienceCommunity.AdminExtensions;

[assembly: PageExtender(typeof(ContentHubListExtender))]
namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Extends the <see cref="ContentHubList"/> page to customize its configuration.
/// </summary>
public class ContentHubListExtender : PageExtender<ContentHubList>
{
    private readonly IOptions<AdminExtensionsOptions> options;

    public ContentHubListExtender(IOptions<AdminExtensionsOptions> options) => this.options = options;

    /// <summary>
    /// Configures the page to set the available page size options to n items per page
    /// (<see cref="AdminExtensionsOptions.ContentHubListPageSize"/>).
    /// </summary>
    public override Task ConfigurePage()
    {
        Page.PageConfiguration.PageSizes = [options.Value.ContentHubListPageSize];
        return base.ConfigurePage();
    }
}
