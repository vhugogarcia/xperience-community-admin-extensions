using System.Text.Json;

using static XperienceCommunity.AdminExtensions.ContentModelConstants;

namespace XperienceCommunity.AdminExtensions;

/// <summary>Looks up objects on the target instance that a package refers to.</summary>
internal interface IContentModelLookup
{
    /// <summary>Code name of the class (content type, form, ...) with the given GUID, or null.</summary>
    string? GetClassNameByGuid(Guid guid);

    bool ChannelExists(string channelName);

    bool TaxonomyExists(Guid guid);
}

/// <summary>Result of comparing a package with the target instance.</summary>
internal sealed class ContentModelDiff
{
    public required ContentModelPreview Preview { get; init; }

    /// <summary>Package files (relative paths) whose object is identical on the target. They are not restored.</summary>
    public required HashSet<string> UnchangedFiles { get; init; }
}

/// <summary>
/// Compares a package with a snapshot of the target instance. Both are Continuous Deployment repositories stored
/// by Kentico with the same configuration, so identical objects produce identical XML.
/// </summary>
internal sealed class ContentModelDiffer
{
    private const string SETTING_ALLOWED_CONTENT_TYPES = "settings.AllowedContentItemTypeIdentifiers";
    private const string SETTING_TAXONOMIES = "settings.TaxonomyGroup";
    private const string SETTING_ALLOWED_SCHEMAS = "settings.AllowedSchemaIdentifiers";
    private const int MAX_DETAIL_VALUES = 6;

    private readonly ContentModelRepository package;
    private readonly ContentModelRepository target;
    private readonly ContentModelExportOptions options;
    private readonly IContentModelLookup lookup;

    private readonly ContentModelPreview preview = new();
    private readonly HashSet<string> unchangedFiles = new(StringComparer.OrdinalIgnoreCase);

    public ContentModelDiffer(
        ContentModelRepository package,
        ContentModelRepository target,
        ContentModelExportOptions options,
        IContentModelLookup lookup)
    {
        this.package = package;
        this.target = target;
        this.options = options;
        this.lookup = lookup;
    }

    /// <summary>The schemas that will exist after the import: the package's when it has them, otherwise the target's.</summary>
    private RepositoryCommonData? EffectiveSchemas => package.CommonData ?? target.CommonData;

    public ContentModelDiff Compare()
    {
        if (package.CommonData is not null)
        {
            CompareCommonData(package.CommonData);
        }

        foreach (var contentType in package.ContentTypes.OrderBy(t => t.DisplayName ?? t.ClassName, StringComparer.OrdinalIgnoreCase))
        {
            CompareContentType(contentType);
        }

        CheckFieldReferences();

        foreach (var item in preview.Items)
        {
            foreach (var change in item.Changes)
            {
                change.Owner = item.Name;
            }
        }

        preview.DataLoss = preview.Items.SelectMany(i => i.Changes).Where(c => c.DataLoss).ToList();
        preview.NewCount = preview.Items.Count(i => i.Status == ContentModelItemStatus.NEW);
        preview.ChangedCount = preview.Items.Count(i => i.Status == ContentModelItemStatus.CHANGED);
        preview.UnchangedCount = preview.Items.Count(i => i.Status == ContentModelItemStatus.UNCHANGED);

        if (preview.Errors.Count == 0 && preview.NewCount + preview.ChangedCount == 0)
        {
            preview.Warnings.Add("Nothing to import: this instance already matches the package.");
        }

        preview.CanApply = preview.Errors.Count == 0 && preview.NewCount + preview.ChangedCount > 0;

        return new ContentModelDiff { Preview = preview, UnchangedFiles = unchangedFiles };
    }

    private void CompareContentType(RepositoryContentType contentType)
    {
        var item = new ContentModelPreviewItem
        {
            Kind = KIND_CONTENT_TYPE,
            Name = contentType.ClassName,
            DisplayName = contentType.DisplayName,
            ContentTypeType = contentType.ContentTypeType,
        };
        preview.Items.Add(item);

        var existing = target.FindContentType(contentType.ClassName);
        bool conflict = false;

        if (existing is null)
        {
            string? sameGuidName = lookup.GetClassNameByGuid(contentType.Guid);
            if (sameGuidName is not null)
            {
                conflict = true;
                preview.Errors.Add($"Content type '{contentType.ClassName}' has the same GUID as '{sameGuidName}' on this instance. " +
                    "Was it renamed? Rename it the same way on this instance, or export it again.");
            }
            else
            {
                item.Status = ContentModelItemStatus.NEW;
                item.Changes.AddRange(contentType.Fields.Where(f => !f.IsSystem).Select(f => new ContentModelChange
                {
                    Kind = ContentModelChangeKind.ADDED,
                    Target = "Field",
                    Name = f.Label,
                    Detail = DescribeType(f),
                }));
                item.Changes.AddRange(contentType.SchemaReferences.Select(s => new ContentModelChange
                {
                    Kind = ContentModelChangeKind.ADDED,
                    Target = "Schema usage",
                    Name = SchemaName(s),
                }));
            }
        }
        else if (existing.Guid != contentType.Guid)
        {
            conflict = true;
            preview.Errors.Add($"Content type '{contentType.ClassName}' exists on this instance with a different GUID, so it was created " +
                "separately on each instance and the package can't update it. Keep one of them: delete it here (data is lost) " +
                "or recreate it on the source instance from this one.");
        }
        else if (existing.Canonical == contentType.Canonical)
        {
            unchangedFiles.Add(contentType.RelativePath);
        }
        else
        {
            CompareProperties(item, existing, contentType);
            CompareFields(item, contentType.ClassName, existing.Fields, contentType.Fields, field => field.Label);
            CompareSchemaReferences(item, existing, contentType);
        }

        CheckSchemaReferencesExist(contentType);

        if (options.ChannelBindings)
        {
            CompareChannels(item, contentType);
        }

        if (options.AllowedChildTypes)
        {
            CompareAllowedChildTypes(item, contentType);
        }

        // A conflict can also be found while comparing fields, channels or child types.
        if (conflict || item.Status == ContentModelItemStatus.CONFLICT)
        {
            item.Status = ContentModelItemStatus.CONFLICT;
        }
        else if (item.Status != ContentModelItemStatus.NEW)
        {
            item.Status = item.Changes.Count > 0 ? ContentModelItemStatus.CHANGED : ContentModelItemStatus.UNCHANGED;
        }
    }

    private static void CompareProperties(ContentModelPreviewItem item, RepositoryContentType existing, RepositoryContentType contentType)
    {
        foreach (string key in existing.Properties.Keys.Union(contentType.Properties.Keys).Order(StringComparer.Ordinal))
        {
            existing.Properties.TryGetValue(key, out string? before);
            contentType.Properties.TryGetValue(key, out string? after);
            if (string.Equals(before, after, StringComparison.Ordinal))
            {
                continue;
            }

            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.MODIFIED,
                Target = "Property",
                Name = key,
                Detail = $"{Short(before)} → {Short(after)}",
            });
        }
    }

    /// <summary>
    /// Compares two lists of form fields by GUID. Removed fields, type changes, smaller sizes and renamed columns are data-loss changes.
    /// </summary>
    private void CompareFields(
        ContentModelPreviewItem item,
        string owner,
        IReadOnlyCollection<RepositoryField> before,
        IReadOnlyCollection<RepositoryField> after,
        Func<RepositoryField, string> name)
    {
        var beforeByGuid = before.Where(f => f.Guid != Guid.Empty).ToDictionary(f => f.Guid);
        var afterByGuid = after.Where(f => f.Guid != Guid.Empty).ToDictionary(f => f.Guid);

        foreach (var field in after.Where(f => !beforeByGuid.ContainsKey(f.Guid)))
        {
            var sameColumn = before.FirstOrDefault(f => string.Equals(f.Column, field.Column, StringComparison.OrdinalIgnoreCase));
            if (sameColumn is not null)
            {
                item.Status = ContentModelItemStatus.CONFLICT;
                preview.Errors.Add($"Field '{field.Column}' of '{owner}' exists on this instance with a different GUID, so it was " +
                    "created separately on each instance. Remove it on one of them and recreate it from the other.");
                continue;
            }

            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.ADDED,
                Target = "Field",
                Name = name(field),
                Detail = DescribeType(field),
            });
        }

        foreach (var field in before.Where(f => !afterByGuid.ContainsKey(f.Guid)))
        {
            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.REMOVED,
                Target = "Field",
                Name = name(field),
                Detail = "The field is removed: its database column and all its values are deleted.",
                DataLoss = !field.IsSystem,
                DataLossKey = field.IsSystem ? null : $"{owner}|field|{field.Guid}",
            });
        }

        foreach (var field in after.Where(f => beforeByGuid.ContainsKey(f.Guid)))
        {
            var old = beforeByGuid[field.Guid];
            if (old.Canonical == field.Canonical)
            {
                continue;
            }

            var change = new ContentModelChange
            {
                Kind = ContentModelChangeKind.MODIFIED,
                Target = "Field",
                Name = name(field),
                Detail = DescribeValueChanges(old.Values, field.Values),
            };

            if (!string.Equals(old.Column, field.Column, StringComparison.Ordinal))
            {
                change.Kind = ContentModelChangeKind.RENAMED;
                change.Name = $"{old.Column} → {field.Column}";
                change.DataLoss = true;
                change.DataLossKey = $"{owner}|rename|{field.Guid}";
                change.Detail = $"The column is renamed. Check that its values are kept, and regenerate the code. {change.Detail}";
            }
            else if (HasColumnChange(old, field))
            {
                AssessColumnChange(change, owner, old, field);
            }

            item.Changes.Add(change);
        }
    }

    private static readonly HashSet<string> ColumnKeys = new(StringComparer.Ordinal) { "@columntype", "@columnsize", "@columnprecision" };

    private static bool HasColumnChange(RepositoryField old, RepositoryField field) =>
        !string.Equals(old.ColumnType, field.ColumnType, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(old.ColumnSize, field.ColumnSize, StringComparison.Ordinal)
        || !string.Equals(old.ColumnPrecision, field.ColumnPrecision, StringComparison.Ordinal);

    /// <summary>
    /// Describes a data type or size change by its effect on existing values (see <see cref="ColumnTypeChange"/>):
    /// data loss must be confirmed; a change that may fail is a warning, because a failed change is rolled back.
    /// </summary>
    private void AssessColumnChange(ContentModelChange change, string owner, RepositoryField old, RepositoryField field)
    {
        var assessment = ColumnTypeChange.Assess(old.ColumnType, old.ColumnSize, old.ColumnPrecision, field.ColumnType, field.ColumnSize, field.ColumnPrecision);
        string other = DescribeValueChanges(old.Values, field.Values, ColumnKeys);
        change.Detail = string.Join(" ", new[] { assessment.Message, other }.Where(s => !string.IsNullOrEmpty(s)));

        bool typeChanged = !string.Equals(old.ColumnType, field.ColumnType, StringComparison.OrdinalIgnoreCase);
        switch (assessment.Impact)
        {
            case ColumnChangeImpact.DataLoss:
                change.DataLoss = true;
                change.DataLossKey = $"{owner}|{(typeChanged ? "type" : "size")}|{field.Guid}";
                break;

            case ColumnChangeImpact.MayFail:
                change.MayFail = true;
                preview.Warnings.Add($"Field '{field.Column}' of '{owner}': {assessment.Message}");
                break;
        }
    }

    private void CompareSchemaReferences(ContentModelPreviewItem item, RepositoryContentType existing, RepositoryContentType contentType)
    {
        foreach (var schema in contentType.SchemaReferences.Except(existing.SchemaReferences))
        {
            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.ADDED,
                Target = "Schema usage",
                Name = SchemaName(schema),
            });
        }

        foreach (var schema in existing.SchemaReferences.Except(contentType.SchemaReferences))
        {
            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.REMOVED,
                Target = "Schema usage",
                Name = SchemaName(schema),
                Detail = "The content type stops using the schema: the values of the schema's fields in items of this type are deleted.",
                DataLoss = true,
                DataLossKey = $"{contentType.ClassName}|schemausage|{schema}",
            });
        }
    }

    private void CheckSchemaReferencesExist(RepositoryContentType contentType)
    {
        foreach (var schema in contentType.SchemaReferences.Where(s => EffectiveSchemas?.FindSchema(s) is null))
        {
            preview.Errors.Add(package.CommonData is null
                ? $"'{contentType.ClassName}' uses a reusable field schema ({schema}) that doesn't exist on this instance. Export the package again with reusable field schemas."
                : $"'{contentType.ClassName}' uses a reusable field schema ({schema}) that isn't in the package's schemas.");
        }
    }

    private void CompareChannels(ContentModelPreviewItem item, RepositoryContentType contentType)
    {
        var binding = package.FindChannelBinding(contentType.ClassName);
        if (binding is null)
        {
            return;
        }

        foreach (var channel in binding.Targets.Where(c => !lookup.ChannelExists(c.CodeName)))
        {
            item.Status = ContentModelItemStatus.CONFLICT;
            preview.Errors.Add($"'{contentType.ClassName}' is allowed in channel '{channel.CodeName}', which doesn't exist on this instance. " +
                "Create the channel first, or export again without channel bindings.");
        }

        CompareBinding(item, binding, target.FindChannelBinding(contentType.ClassName), "Channel");
    }

    private void CompareAllowedChildTypes(ContentModelPreviewItem item, RepositoryContentType contentType)
    {
        var binding = package.FindAllowedChildBinding(contentType.ClassName);
        if (binding is null)
        {
            return;
        }

        foreach (var child in binding.Targets.Where(c => package.FindContentType(c.CodeName) is null && lookup.GetClassNameByGuid(c.Guid) is null))
        {
            item.Status = ContentModelItemStatus.CONFLICT;
            preview.Errors.Add($"'{contentType.ClassName}' allows child content type '{child.CodeName}', which doesn't exist on this instance " +
                "and isn't in the package.");
        }

        CompareBinding(item, binding, target.FindAllowedChildBinding(contentType.ClassName), "Allowed child type");
    }

    private void CompareBinding(ContentModelPreviewItem item, RepositoryBinding binding, RepositoryBinding? existing, string targetName)
    {
        if (existing is not null && existing.Canonical == binding.Canonical)
        {
            unchangedFiles.Add(binding.RelativePath);
            return;
        }

        var before = existing?.Targets.Select(t => t.CodeName).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var after = binding.Targets.Select(t => t.CodeName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        item.Changes.AddRange(after.Except(before).Order().Select(name => new ContentModelChange
        {
            Kind = ContentModelChangeKind.ADDED,
            Target = targetName,
            Name = name,
        }));
        item.Changes.AddRange(before.Except(after).Order().Select(name => new ContentModelChange
        {
            Kind = ContentModelChangeKind.REMOVED,
            Target = targetName,
            Name = name,
        }));

        if (before.SetEquals(after))
        {
            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.MODIFIED,
                Target = targetName,
                Name = string.Join(", ", after.Order()),
            });
        }
    }

    private void CompareCommonData(RepositoryCommonData commonData)
    {
        var item = new ContentModelPreviewItem
        {
            Kind = KIND_SCHEMAS,
            Name = KIND_SCHEMAS,
            DisplayName = string.Join(", ", commonData.Schemas.Select(s => s.Name).Order(StringComparer.OrdinalIgnoreCase)),
        };
        preview.Items.Add(item);

        var existing = target.CommonData;
        if (existing is null)
        {
            preview.Errors.Add($"'{COMMON_DATA_CLASS_NAME}' couldn't be read from this instance.");
            item.Status = ContentModelItemStatus.CONFLICT;
            return;
        }

        if (existing.Canonical != commonData.Canonical)
        {
            CompareSchemas(item, existing, commonData);
            CompareFields(item, KIND_SCHEMAS, existing.Fields, commonData.Fields, field => SchemaFieldName(field, existing, commonData));
        }

        if (item.Status == ContentModelItemStatus.CONFLICT)
        {
            return;
        }

        if (item.Changes.Count == 0)
        {
            // Identical schemas (any difference is outside the schemas, e.g. the class GUID): never touch the class.
            unchangedFiles.Add(commonData.RelativePath);
            item.Status = ContentModelItemStatus.UNCHANGED;
        }
        else
        {
            item.Status = ContentModelItemStatus.CHANGED;
        }
    }

    private void CompareSchemas(ContentModelPreviewItem item, RepositoryCommonData existing, RepositoryCommonData commonData)
    {
        foreach (var schema in commonData.Schemas.Where(s => existing.FindSchema(s.Guid) is null))
        {
            if (existing.Schemas.Exists(s => string.Equals(s.Name, schema.Name, StringComparison.OrdinalIgnoreCase)))
            {
                item.Status = ContentModelItemStatus.CONFLICT;
                preview.Errors.Add($"Reusable field schema '{schema.Name}' exists on this instance with a different GUID, so it was created " +
                    "separately on each instance. Remove it on one of them and recreate it from the other.");
                continue;
            }

            item.Changes.Add(new ContentModelChange { Kind = ContentModelChangeKind.ADDED, Target = "Schema", Name = schema.Name });
        }

        foreach (var schema in existing.Schemas.Where(s => commonData.FindSchema(s.Guid) is null))
        {
            item.Changes.Add(new ContentModelChange
            {
                Kind = ContentModelChangeKind.REMOVED,
                Target = "Schema",
                Name = schema.Name,
                Detail = "The schema is removed from every content type that uses it, and the values of its fields are deleted.",
                DataLoss = true,
                DataLossKey = $"{KIND_SCHEMAS}|schema|{schema.Guid}",
            });
        }

        foreach (var schema in commonData.Schemas)
        {
            var old = existing.FindSchema(schema.Guid);
            if (old is not null && old.Canonical != schema.Canonical)
            {
                item.Changes.Add(new ContentModelChange
                {
                    Kind = ContentModelChangeKind.MODIFIED,
                    Target = "Schema",
                    Name = old.Name == schema.Name ? schema.Name : $"{old.Name} → {schema.Name}",
                    Detail = DescribeValueChanges(old.Values, schema.Values),
                });
            }
        }
    }

    /// <summary>
    /// Warns about reference fields, taxonomy fields and schema selectors that point to objects missing on this instance.
    /// </summary>
    private void CheckFieldReferences()
    {
        var packageGuids = package.ContentTypes.Select(t => t.Guid).ToHashSet();
        var fields = package.ContentTypes.SelectMany(t => t.Fields.Select(f => (Owner: t.ClassName, Field: f)))
            .Concat(package.CommonData?.Fields.Where(f => f.SchemaGuid is not null).Select(f => (Owner: KIND_SCHEMAS, Field: f)) ?? []);

        foreach (var (owner, field) in fields)
        {
            foreach (var guid in ReadGuids(field, SETTING_ALLOWED_CONTENT_TYPES)
                .Where(g => !packageGuids.Contains(g) && lookup.GetClassNameByGuid(g) is null))
            {
                preview.Warnings.Add($"Field '{field.Column}' of '{owner}' allows a content type ({guid}) that doesn't exist on this instance. " +
                    "The field won't offer it until that content type is imported.");
            }

            foreach (var guid in ReadGuids(field, SETTING_TAXONOMIES).Where(g => !lookup.TaxonomyExists(g)))
            {
                preview.Warnings.Add($"Field '{field.Column}' of '{owner}' uses a taxonomy ({guid}) that doesn't exist on this instance. Create it first.");
            }

            foreach (var guid in ReadGuids(field, SETTING_ALLOWED_SCHEMAS).Where(g => EffectiveSchemas?.FindSchema(g) is null))
            {
                preview.Warnings.Add($"Field '{field.Column}' of '{owner}' allows a reusable field schema ({guid}) that doesn't exist on this instance.");
            }
        }
    }

    internal static IEnumerable<Guid> ReadGuids(RepositoryField field, string key)
    {
        if (!field.Values.TryGetValue(key, out string? json) || string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json)?
                .Select(v => Guid.TryParse(v, out var guid) ? guid : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private string SchemaName(Guid guid) =>
        EffectiveSchemas?.FindSchema(guid)?.Name
        ?? target.CommonData?.FindSchema(guid)?.Name
        ?? guid.ToString();

    private static string SchemaFieldName(RepositoryField field, RepositoryCommonData existing, RepositoryCommonData commonData)
    {
        if (field.SchemaGuid is not { } schemaGuid)
        {
            return field.Label;
        }

        string schema = commonData.FindSchema(schemaGuid)?.Name ?? existing.FindSchema(schemaGuid)?.Name ?? schemaGuid.ToString();
        return $"{schema} › {field.Label}";
    }

    private static string DescribeType(RepositoryField field) =>
        string.IsNullOrEmpty(field.ColumnSize) ? field.ColumnType ?? string.Empty : $"{field.ColumnType} ({field.ColumnSize})";

    private static string DescribeValueChanges(Dictionary<string, string> before, Dictionary<string, string> after, IReadOnlySet<string>? skip = null)
    {
        var changes = before.Keys.Union(after.Keys)
            .Where(key => skip is null || !skip.Contains(key))
            .Order(StringComparer.Ordinal)
            .Where(key => !string.Equals(before.GetValueOrDefault(key), after.GetValueOrDefault(key), StringComparison.Ordinal))
            .Select(key => $"{Label(key)}: {Short(before.GetValueOrDefault(key))} → {Short(after.GetValueOrDefault(key))}")
            .ToList();

        return changes.Count <= MAX_DETAIL_VALUES
            ? string.Join("; ", changes)
            : string.Join("; ", changes.Take(MAX_DETAIL_VALUES)) + $"; and {changes.Count - MAX_DETAIL_VALUES} more";

        static string Label(string key) => key.TrimStart('@').Replace("properties.", string.Empty, StringComparison.Ordinal);
    }

    private static string Short(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "(none)";
        }

        string singleLine = value.ReplaceLineEndings(" ");
        return singleLine.Length <= 60 ? $"'{singleLine}'" : $"'{singleLine[..57]}...'";
    }
}
