namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Describes a content model package. Stored as <c>manifest.json</c> in the package (.zip).
/// </summary>
public sealed class ContentModelManifest
{
    /// <summary>Version of the package layout.</summary>
    public int PackageFormat { get; set; }

    /// <summary>When the package was exported (UTC).</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>User name of the administration user who exported the package.</summary>
    public string? CreatedBy { get; set; }

    /// <summary>Host name of the instance the package was exported from.</summary>
    public string? SourceHost { get; set; }

    /// <summary>Xperience version of the source instance (major.minor.patch). Imports require the same version.</summary>
    public string XperienceVersion { get; set; } = string.Empty;

    /// <summary>Version of the admin extensions package that created the package.</summary>
    public string? ExtensionVersion { get; set; }

    /// <summary>Content types in the package.</summary>
    public List<ContentModelManifestContentType> ContentTypes { get; set; } = [];

    /// <summary>Reusable field schemas in the package (empty when they weren't exported).</summary>
    public List<ContentModelManifestSchema> ReusableFieldSchemas { get; set; } = [];

    /// <summary>What was exported along with the content types.</summary>
    public ContentModelExportOptions Options { get; set; } = new();
}

/// <summary>A content type listed in the manifest.</summary>
public sealed class ContentModelManifestContentType
{
    public string CodeName { get; set; } = string.Empty;

    public Guid Guid { get; set; }

    public string? DisplayName { get; set; }

    public string? Type { get; set; }

    public int FieldCount { get; set; }
}

/// <summary>A reusable field schema listed in the manifest.</summary>
public sealed class ContentModelManifestSchema
{
    public string Name { get; set; } = string.Empty;

    public Guid Guid { get; set; }
}

/// <summary>What an export includes besides the content type definitions.</summary>
public sealed class ContentModelExportOptions
{
    /// <summary>All reusable field schemas (they are stored together in Kentico).</summary>
    public bool ReusableFieldSchemas { get; set; } = true;

    /// <summary>Channels each content type is allowed in.</summary>
    public bool ChannelBindings { get; set; } = true;

    /// <summary>Allowed child content types (website content types). Only bindings between exported types are included.</summary>
    public bool AllowedChildTypes { get; set; } = true;
}

/// <summary>Arguments of the Export command.</summary>
public sealed class ContentModelExportArguments
{
    public List<string> ContentTypes { get; set; } = [];

    public ContentModelExportOptions Options { get; set; } = new();
}

/// <summary>Result of the Export command.</summary>
public sealed class ContentModelExportResult
{
    public bool Success { get; set; }

    public string? FileName { get; set; }

    public string? PackageBase64 { get; set; }

    public ContentModelManifest? Manifest { get; set; }

    public List<string> Errors { get; set; } = [];

    public List<string> Warnings { get; set; } = [];
}

/// <summary>Arguments of the Preview and Import commands.</summary>
public sealed class ContentModelImportArguments
{
    public string? FileName { get; set; }

    public string PackageBase64 { get; set; } = string.Empty;

    /// <summary>
    /// Data-loss keys (<see cref="ContentModelChange.DataLossKey"/>) the user confirmed in the preview.
    /// The import is refused when the package would cause a data loss that isn't in this list.
    /// </summary>
    public List<string> AcknowledgedDataLoss { get; set; } = [];
}

/// <summary>Status of an object in the import preview.</summary>
public static class ContentModelItemStatus
{
    public const string NEW = "New";
    public const string CHANGED = "Changed";
    public const string UNCHANGED = "Unchanged";
    public const string CONFLICT = "Conflict";
}

/// <summary>Kind of a change in the import preview.</summary>
public static class ContentModelChangeKind
{
    public const string ADDED = "Added";
    public const string REMOVED = "Removed";
    public const string MODIFIED = "Modified";
    public const string RENAMED = "Renamed";
}

/// <summary>Outcome of a validation check of the package.</summary>
public static class ContentModelCheckStatus
{
    public const string PASSED = "Passed";
    public const string WARNING = "Warning";
    public const string FAILED = "Failed";

    /// <summary>The check didn't run because an earlier one failed.</summary>
    public const string NOT_RUN = "NotRun";
}

/// <summary>A validation check of the package, shown in the first step of the import.</summary>
public sealed class ContentModelCheck
{
    public string Name { get; set; } = string.Empty;

    /// <summary>One of <see cref="ContentModelCheckStatus"/>.</summary>
    public string Status { get; set; } = ContentModelCheckStatus.NOT_RUN;

    public string? Detail { get; set; }
}

/// <summary>Result of the Preview command.</summary>
public sealed class ContentModelPreview
{
    /// <summary>True when there are no blocking errors and at least one object to import.</summary>
    public bool CanApply { get; set; }

    /// <summary>The validation checks of the package, in order.</summary>
    public List<ContentModelCheck> Checks { get; set; } = [];

    public ContentModelManifest? Manifest { get; set; }

    /// <summary>Xperience version of this (target) instance.</summary>
    public string TargetXperienceVersion { get; set; } = string.Empty;

    /// <summary>SHA-256 of the package, so the user can match it with the file in source control.</summary>
    public string? PackageHash { get; set; }

    /// <summary>Blocking problems. The package can't be imported while there are any.</summary>
    public List<string> Errors { get; set; } = [];

    /// <summary>Non-blocking problems (for example references to objects that don't exist on this instance).</summary>
    public List<string> Warnings { get; set; } = [];

    public List<ContentModelPreviewItem> Items { get; set; } = [];

    /// <summary>Changes that delete data. Each one must be confirmed before the import.</summary>
    public List<ContentModelChange> DataLoss { get; set; } = [];

    public int NewCount { get; set; }

    public int ChangedCount { get; set; }

    public int UnchangedCount { get; set; }
}

/// <summary>A content type (or the reusable field schemas) in the import preview.</summary>
public sealed class ContentModelPreviewItem
{
    /// <summary>"Content type" or "Reusable field schemas".</summary>
    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string? ContentTypeType { get; set; }

    /// <summary>One of <see cref="ContentModelItemStatus"/>.</summary>
    public string Status { get; set; } = ContentModelItemStatus.UNCHANGED;

    public List<ContentModelChange> Changes { get; set; } = [];
}

/// <summary>A single change in the import preview.</summary>
public sealed class ContentModelChange
{
    /// <summary>One of <see cref="ContentModelChangeKind"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>What changes: Field, Schema, Schema field, Schema usage, Property, Channel, Allowed child type.</summary>
    public string Target { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Detail { get; set; }

    /// <summary>
    /// The change keeps existing values, but the import of the content type fails (and changes nothing) if a value
    /// doesn't fit the new data type or size.
    /// </summary>
    public bool MayFail { get; set; }

    public bool DataLoss { get; set; }

    /// <summary>Stable identifier of a data-loss change, sent back with the import to confirm it.</summary>
    public string? DataLossKey { get; set; }

    /// <summary>The content type (or "Reusable field schemas") the change belongs to.</summary>
    public string? Owner { get; set; }
}

/// <summary>Result of the Import command.</summary>
public sealed class ContentModelImportResult
{
    public bool Success { get; set; }

    /// <summary>The preview computed right before the import.</summary>
    public ContentModelPreview? Preview { get; set; }

    /// <summary>True when the instance matches the package after the import.</summary>
    public bool Verified { get; set; }

    /// <summary>What happened to each object of the package, compared again with this instance after the import.</summary>
    public List<ContentModelImportItemResult> Items { get; set; } = [];

    /// <summary>When the import started (UTC).</summary>
    public DateTime? StartedUtc { get; set; }

    /// <summary>How long the import took, verification included.</summary>
    public long DurationMs { get; set; }

    /// <summary>Everything that happened, in order: the steps of the import and the messages of Kentico's restore.</summary>
    public List<ContentModelLogEntry> Log { get; set; } = [];

    public List<string> Errors { get; set; } = [];

    public List<string> Warnings { get; set; } = [];
}

/// <summary>Outcome of an object of the package after the import.</summary>
public static class ContentModelImportOutcome
{
    public const string CREATED = "Created";
    public const string UPDATED = "Updated";
    public const string SKIPPED = "Skipped";
    public const string FAILED = "Failed";

    /// <summary>The object couldn't be compared again after the import.</summary>
    public const string NOT_VERIFIED = "NotVerified";
}

/// <summary>An object of the package in the import result.</summary>
public sealed class ContentModelImportItemResult
{
    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    public string? ContentTypeType { get; set; }

    /// <summary>Status in the preview (<see cref="ContentModelItemStatus"/>): what the import was expected to do.</summary>
    public string Planned { get; set; } = string.Empty;

    /// <summary>One of <see cref="ContentModelImportOutcome"/>.</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>Number of changes the preview listed for the object.</summary>
    public int ChangeCount { get; set; }
}

/// <summary>Level of a log entry.</summary>
public static class ContentModelLogLevel
{
    public const string INFO = "Info";
    public const string WARNING = "Warning";
    public const string ERROR = "Error";
}

/// <summary>A line of the import log.</summary>
public sealed class ContentModelLogEntry
{
    /// <summary>One of <see cref="ContentModelLogLevel"/>.</summary>
    public string Level { get; set; } = ContentModelLogLevel.INFO;

    public string Message { get; set; } = string.Empty;
}
