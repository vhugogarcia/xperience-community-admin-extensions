namespace XperienceCommunity.AdminExtensions;

internal static class ContentModelConstants
{
    public const int PACKAGE_FORMAT = 1;

    public const string OBJECT_TYPE_CONTENT_TYPE = "cms.contenttype";
    public const string OBJECT_TYPE_CLASS = "cms.class";
    public const string OBJECT_TYPE_CONTENT_TYPE_CHANNEL = "cms.contenttypechannel";
    public const string OBJECT_TYPE_ALLOWED_CHILD_CONTENT_TYPE = "cms.allowedchildcontenttype";

    /// <summary>The class whose form definition holds every reusable field schema.</summary>
    public const string COMMON_DATA_CLASS_NAME = "CMS.ContentItemCommonData";

    public const string GLOBAL_FOLDER = "@global";
    public const string REPOSITORY_FOLDER = "repository";
    public const string MANIFEST_FILE = "manifest.json";
    public const string CONFIG_FILE = "repository.config";
    public const string LOCK_FOLDER = ".lock";

    public const string KIND_CONTENT_TYPE = "Content type";
    public const string KIND_SCHEMAS = "Reusable field schemas";

    public const string EVENT_SOURCE = "ContentModelImportExport";

    /// <summary>
    /// The only object type folders a package may contain. Everything else (content items, pages, users, settings,
    /// third-party module objects, ...) is rejected, so a package can never carry content.
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedObjectTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OBJECT_TYPE_CONTENT_TYPE,
        OBJECT_TYPE_CLASS,
        OBJECT_TYPE_CONTENT_TYPE_CHANNEL,
        OBJECT_TYPE_ALLOWED_CHILD_CONTENT_TYPE,
    };
}
