using System.Text.RegularExpressions;
using System.Xml.Linq;

using CMS.DataEngine;

using static XperienceCommunity.AdminExtensions.ContentModelConstants;

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Builds the Continuous Deployment <c>repository.config</c> used for every store and restore of a content model package.
/// This is the single place that decides which object types can be part of a package.
/// </summary>
internal static partial class RepositoryConfigBuilder
{
    /// <summary>
    /// Builds the configuration.
    /// </summary>
    /// <param name="contentTypeNames">Code names of the content types in scope.</param>
    /// <param name="includeSchemas">Include <c>CMS.ContentItemCommonData</c>, which holds every reusable field schema.</param>
    /// <param name="includeChannelBindings">Include the channels each content type is allowed in.</param>
    /// <param name="includeAllowedChildTypes">Include allowed child content types.</param>
    public static string Build(
        IEnumerable<string> contentTypeNames,
        bool includeSchemas,
        bool includeChannelBindings,
        bool includeAllowedChildTypes) =>
        Build(contentTypeNames, includeSchemas, includeChannelBindings, includeAllowedChildTypes, GetExcludedObjectTypes);

    /// <summary>
    /// Builds the configuration with a custom source of excluded object types (used by tests, which run without Kentico).
    /// </summary>
    internal static string Build(
        IEnumerable<string> contentTypeNames,
        bool includeSchemas,
        bool includeChannelBindings,
        bool includeAllowedChildTypes,
        Func<HashSet<string>, IEnumerable<string>> excludedObjectTypes)
    {
        var names = contentTypeNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0 && !includeSchemas)
        {
            throw new ArgumentException("At least one content type, or the reusable field schemas, is required.", nameof(contentTypeNames));
        }

        var invalid = names.FirstOrDefault(n => !CodeNameRegex().IsMatch(n));
        if (invalid is not null)
        {
            throw new ArgumentException($"'{invalid}' is not a valid content type code name.", nameof(contentTypeNames));
        }

        var allowedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { OBJECT_TYPE_CONTENT_TYPE };
        if (includeSchemas)
        {
            allowedTypes.Add(OBJECT_TYPE_CLASS);
        }
        if (includeChannelBindings)
        {
            allowedTypes.Add(OBJECT_TYPE_CONTENT_TYPE_CHANNEL);
        }
        if (includeAllowedChildTypes)
        {
            allowedTypes.Add(OBJECT_TYPE_ALLOWED_CHILD_CONTENT_TYPE);
        }

        // A package with only the reusable field schemas has no content types in scope at all.
        var included = new XElement("IncludedObjectTypes");
        var filters = new XElement("ObjectFilters");
        if (names.Count > 0)
        {
            included.Add(new XElement("ObjectType", OBJECT_TYPE_CONTENT_TYPE));
            filters.Add(new XElement("IncludedCodeNames", new XAttribute("ObjectType", OBJECT_TYPE_CONTENT_TYPE), string.Join(";", names)));
        }
        if (includeSchemas)
        {
            included.Add(new XElement("ObjectType", OBJECT_TYPE_CLASS));
            filters.Add(new XElement("IncludedCodeNames", new XAttribute("ObjectType", OBJECT_TYPE_CLASS), COMMON_DATA_CLASS_NAME));
        }

        // No <IncludedContentItemsOfType>: without it, Continuous Deployment stores and restores no content items.
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("RepositoryConfiguration",
                new XAttribute("Version", "2"),
                new XElement("RestoreMode", "CreateUpdate"),
                included,
                new XElement("ExcludedObjectTypes", excludedObjectTypes(allowedTypes).Select(t => new XElement("ObjectType", t))),
                filters));

        return document.Declaration + Environment.NewLine + document.Root;
    }

    /// <summary>
    /// Every child or binding object type connected to content types or classes, except the allowed ones.
    /// </summary>
    /// <remarks>
    /// Child and binding types follow their parent into the repository, and a binding is included when any of its
    /// related objects is. Content types and classes are related to many of them: class queries and alternative forms,
    /// web page scopes, allowed email templates, and third-party module bindings such as Tag Manager's
    /// <c>kenticotagmanager.channelcodesnippetitemcontenttype</c>, which even makes the store fail. They are found
    /// at run time, so the package stays limited to the content model whatever modules the instance has.
    /// Unrelated types are left out: some (for example <c>cms.contentitemcommondata</c>) can't be listed in
    /// <c>ExcludedObjectTypes</c>, and they aren't stored anyway because only content types and classes are included.
    /// </remarks>
    private static IEnumerable<string> GetExcludedObjectTypes(HashSet<string> allowedTypes) =>
        ObjectTypeManager.AllObjectTypes
            .Select(objectType => ObjectTypeManager.GetTypeInfo(objectType, false))
            .Where(typeInfo => typeInfo is not null
                && typeInfo.ContinuousIntegrationSettings.Enabled
                // Bindings can be registered as main objects (Tag Manager's is), so check both.
                && (typeInfo.IsBinding || !typeInfo.IsMainObject)
                && !allowedTypes.Contains(typeInfo.ObjectType)
                && IsConnectedToClasses(typeInfo))
            .Select(typeInfo => typeInfo.ObjectType)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ClassObjectTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        OBJECT_TYPE_CONTENT_TYPE,
        OBJECT_TYPE_CLASS,
    };

    private static bool IsConnectedToClasses(ObjectTypeInfo typeInfo) =>
        ClassObjectTypes.Contains(typeInfo.ParentObjectType ?? string.Empty)
        || (typeInfo.DependsOn ?? []).Any(d => ClassObjectTypes.Contains(d.DependencyObjectType ?? string.Empty));

    // Content type code names: namespace.name. No wildcards (%) or separators (;) that would change the filter.
    [GeneratedRegex(@"^[A-Za-z0-9_\-]+(\.[A-Za-z0-9_\-]+)*$")]
    private static partial Regex CodeNameRegex();
}
