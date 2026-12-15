using System.Xml.Linq;

using static XperienceCommunity.AdminExtensions.ContentModelConstants;

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// The content model objects of a Continuous Deployment repository folder, parsed from its XML files.
/// Used to compare a package with the target instance (both serialized by Kentico the same way).
/// </summary>
internal sealed class ContentModelRepository
{
    public List<RepositoryContentType> ContentTypes { get; } = [];

    public RepositoryCommonData? CommonData { get; private set; }

    public List<RepositoryBinding> ChannelBindings { get; } = [];

    public List<RepositoryBinding> AllowedChildBindings { get; } = [];

    /// <summary>Files the repository contains that aren't part of a content model (should be none).</summary>
    public List<string> UnexpectedFiles { get; } = [];

    public RepositoryContentType? FindContentType(string className) =>
        ContentTypes.Find(t => string.Equals(t.ClassName, className, StringComparison.OrdinalIgnoreCase));

    public RepositoryBinding? FindChannelBinding(string parentCodeName) =>
        ChannelBindings.Find(b => string.Equals(b.ParentCodeName, parentCodeName, StringComparison.OrdinalIgnoreCase));

    public RepositoryBinding? FindAllowedChildBinding(string parentCodeName) =>
        AllowedChildBindings.Find(b => string.Equals(b.ParentCodeName, parentCodeName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads every object file under <c>@global</c> in <paramref name="repositoryPath"/>.
    /// </summary>
    public static ContentModelRepository Load(string repositoryPath)
    {
        var repository = new ContentModelRepository();
        string globalPath = Path.Combine(repositoryPath, GLOBAL_FOLDER);

        foreach (string file in Directory.EnumerateFiles(repositoryPath, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(repositoryPath, file).Replace('\\', '/');
            if (relative.Equals(CONFIG_FILE, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(LOCK_FOLDER + "/", StringComparison.Ordinal))
            {
                continue;
            }

            string? objectType = Path.GetDirectoryName(file) is { } directory
                && string.Equals(Path.GetDirectoryName(directory), globalPath, StringComparison.Ordinal)
                    ? Path.GetFileName(directory)
                    : null;

            switch (objectType?.ToLowerInvariant())
            {
                case OBJECT_TYPE_CONTENT_TYPE:
                    repository.ContentTypes.Add(RepositoryContentType.Load(file, relative));
                    break;

                case OBJECT_TYPE_CLASS:
                    var commonData = RepositoryCommonData.TryLoad(file, relative);
                    if (commonData is null || repository.CommonData is not null)
                    {
                        repository.UnexpectedFiles.Add(relative);
                    }
                    else
                    {
                        repository.CommonData = commonData;
                    }
                    break;

                case OBJECT_TYPE_CONTENT_TYPE_CHANNEL:
                    repository.ChannelBindings.Add(RepositoryBinding.Load(file, relative));
                    break;

                case OBJECT_TYPE_ALLOWED_CHILD_CONTENT_TYPE:
                    repository.AllowedChildBindings.Add(RepositoryBinding.Load(file, relative));
                    break;

                default:
                    repository.UnexpectedFiles.Add(relative);
                    break;
            }
        }

        return repository;
    }

    internal static XDocument LoadXml(string file) => XDocument.Load(file, LoadOptions.None);

    /// <summary>
    /// A whitespace- and attribute-order-independent representation of an element, used to detect changes.
    /// </summary>
    internal static string Canonicalize(XElement element)
    {
        var copy = new XElement(element);
        Normalize(copy);
        return copy.ToString(SaveOptions.DisableFormatting);

        static void Normalize(XElement e)
        {
            var attributes = e.Attributes().OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).ToList();
            e.RemoveAttributes();
            e.Add(attributes);

            foreach (var text in e.Nodes().OfType<XText>().ToList())
            {
                if (string.IsNullOrWhiteSpace(text.Value))
                {
                    text.Remove();
                }
                else
                {
                    text.ReplaceWith(new XText(text.Value.Trim()));
                }
            }

            foreach (var child in e.Elements())
            {
                Normalize(child);
            }
        }
    }

    internal static string? Value(XElement parent, string name) => parent.Element(name)?.Value.Trim();
}

/// <summary>A <c>cms.contenttype</c> object.</summary>
internal sealed class RepositoryContentType
{
    public required string RelativePath { get; init; }

    public required string ClassName { get; init; }

    public Guid Guid { get; init; }

    public string? DisplayName { get; init; }

    public string? ContentTypeType { get; init; }

    /// <summary>Every top-level value except the form definition (ClassDisplayName, ClassIconClass, ...).</summary>
    public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);

    public List<RepositoryField> Fields { get; } = [];

    /// <summary>Reusable field schemas used by the content type.</summary>
    public List<Guid> SchemaReferences { get; } = [];

    public required string Canonical { get; init; }

    public static RepositoryContentType Load(string file, string relativePath)
    {
        var root = ContentModelRepository.LoadXml(file).Root
            ?? throw new InvalidDataException($"'{relativePath}' is empty.");

        var contentType = new RepositoryContentType
        {
            RelativePath = relativePath,
            ClassName = ContentModelRepository.Value(root, "ClassName")
                ?? throw new InvalidDataException($"'{relativePath}' has no ClassName."),
            Guid = Guid.TryParse(ContentModelRepository.Value(root, "ClassGUID"), out var guid) ? guid : Guid.Empty,
            DisplayName = ContentModelRepository.Value(root, "ClassDisplayName"),
            ContentTypeType = ContentModelRepository.Value(root, "ClassContentTypeType"),
            Canonical = ContentModelRepository.Canonicalize(root),
        };

        foreach (var element in root.Elements().Where(e => e.Name.LocalName != "ClassFormDefinition"))
        {
            contentType.Properties[element.Name.LocalName] = element.HasElements
                ? ContentModelRepository.Canonicalize(element)
                : element.Value.Trim();
        }

        var form = root.Element("ClassFormDefinition")?.Element("form");
        if (form is not null)
        {
            contentType.Fields.AddRange(form.Elements("field").Select(RepositoryField.FromElement));
            contentType.SchemaReferences.AddRange(form.Elements("schema")
                .Select(s => Guid.TryParse(s.Attribute("guid")?.Value, out var schemaGuid) ? schemaGuid : Guid.Empty)
                .Where(g => g != Guid.Empty));
        }

        return contentType;
    }
}

/// <summary>The <c>CMS.ContentItemCommonData</c> class: every reusable field schema and its fields.</summary>
internal sealed class RepositoryCommonData
{
    public required string RelativePath { get; init; }

    public Guid Guid { get; init; }

    public List<RepositorySchema> Schemas { get; } = [];

    /// <summary>All fields: system fields of the class and the fields of every schema.</summary>
    public List<RepositoryField> Fields { get; } = [];

    public required string Canonical { get; init; }

    public RepositorySchema? FindSchema(Guid guid) => Schemas.Find(s => s.Guid == guid);

    /// <summary>Names of the schemas in a <c>CMS.ContentItemCommonData</c> form definition.</summary>
    public static List<string> ReadSchemaNames(string? formDefinition)
    {
        if (string.IsNullOrWhiteSpace(formDefinition))
        {
            return [];
        }

        try
        {
            return XElement.Parse(formDefinition).Elements("schema")
                .Select(s => s.Attribute("name")?.Value ?? string.Empty)
                .Where(n => n.Length > 0)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }

    public static RepositoryCommonData? TryLoad(string file, string relativePath)
    {
        var root = ContentModelRepository.LoadXml(file).Root;
        if (root is null
            || !string.Equals(ContentModelRepository.Value(root, "ClassName"), COMMON_DATA_CLASS_NAME, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var commonData = new RepositoryCommonData
        {
            RelativePath = relativePath,
            Guid = Guid.TryParse(ContentModelRepository.Value(root, "ClassGUID"), out var guid) ? guid : Guid.Empty,
            Canonical = ContentModelRepository.Canonicalize(root),
        };

        var form = root.Element("ClassFormDefinition")?.Element("form");
        if (form is not null)
        {
            commonData.Fields.AddRange(form.Elements("field").Select(RepositoryField.FromElement));
            commonData.Schemas.AddRange(form.Elements("schema").Select(RepositorySchema.FromElement));
        }

        return commonData;
    }
}

/// <summary>A reusable field schema (a <c>schema</c> element of <c>CMS.ContentItemCommonData</c>).</summary>
internal sealed class RepositorySchema
{
    public Guid Guid { get; init; }

    public required string Name { get; init; }

    public required string Canonical { get; init; }

    public Dictionary<string, string> Values { get; init; } = [];

    public static RepositorySchema FromElement(XElement element) => new()
    {
        Guid = Guid.TryParse(element.Attribute("guid")?.Value, out var guid) ? guid : Guid.Empty,
        Name = element.Attribute("name")?.Value ?? string.Empty,
        Canonical = ContentModelRepository.Canonicalize(element),
        Values = RepositoryField.Flatten(element),
    };
}

/// <summary>A <c>field</c> element of a form definition.</summary>
internal sealed class RepositoryField
{
    public Guid Guid { get; init; }

    public required string Column { get; init; }

    public string? ColumnType { get; init; }

    public string? ColumnSize { get; init; }

    /// <summary>Decimal places (the <c>columnprecision</c> attribute).</summary>
    public string? ColumnPrecision { get; init; }

    public bool IsSystem { get; init; }

    public string? Caption { get; init; }

    /// <summary>The reusable field schema the field belongs to (only in <c>CMS.ContentItemCommonData</c>).</summary>
    public Guid? SchemaGuid { get; init; }

    /// <summary>Attributes (<c>@name</c>) and nested values (<c>properties.name</c>, <c>settings.name</c>).</summary>
    public Dictionary<string, string> Values { get; init; } = [];

    public required string Canonical { get; init; }

    public string Label => string.IsNullOrWhiteSpace(Caption) ? Column : $"{Column} ({Caption})";

    public static RepositoryField FromElement(XElement element)
    {
        var values = Flatten(element);
        values.TryGetValue("properties.kxp_schema_identifier", out string? schema);

        return new RepositoryField
        {
            Guid = Guid.TryParse(element.Attribute("guid")?.Value, out var guid) ? guid : Guid.Empty,
            Column = element.Attribute("column")?.Value ?? string.Empty,
            ColumnType = element.Attribute("columntype")?.Value,
            ColumnSize = element.Attribute("columnsize")?.Value,
            ColumnPrecision = element.Attribute("columnprecision")?.Value,
            IsSystem = string.Equals(element.Attribute("system")?.Value, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(element.Attribute("isPK")?.Value, "true", StringComparison.OrdinalIgnoreCase),
            Caption = values.GetValueOrDefault("properties.fieldcaption"),
            SchemaGuid = Guid.TryParse(schema, out var schemaGuid) ? schemaGuid : null,
            Values = values,
            Canonical = ContentModelRepository.Canonicalize(element),
        };
    }

    /// <summary>
    /// Flattens an element into <c>@attribute</c> and <c>child.grandchild</c> keys, so two versions can be compared key by key.
    /// </summary>
    public static Dictionary<string, string> Flatten(XElement element)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in element.Attributes())
        {
            values["@" + attribute.Name.LocalName] = attribute.Value;
        }

        foreach (var child in element.Elements())
        {
            Add(child, child.Name.LocalName);
        }

        return values;

        void Add(XElement e, string path)
        {
            if (!e.HasElements)
            {
                values[path] = e.Value.Trim();
                return;
            }

            foreach (var child in e.Elements())
            {
                Add(child, path + "." + child.Name.LocalName);
            }
        }
    }
}

/// <summary>
/// A binding file (<c>cms.contenttypechannel</c> or <c>cms.allowedchildcontenttype</c>): all bindings of one content type.
/// </summary>
internal sealed class RepositoryBinding
{
    public required string RelativePath { get; init; }

    public required string ParentCodeName { get; init; }

    public Guid ParentGuid { get; init; }

    /// <summary>The bound objects (channels or child content types).</summary>
    public List<RepositoryReference> Targets { get; } = [];

    public required string Canonical { get; init; }

    public static RepositoryBinding Load(string file, string relativePath)
    {
        var root = ContentModelRepository.LoadXml(file).Root
            ?? throw new InvalidDataException($"'{relativePath}' is empty.");
        var parent = root.Element("Parent");

        var binding = new RepositoryBinding
        {
            RelativePath = relativePath,
            ParentCodeName = parent is null ? string.Empty : ContentModelRepository.Value(parent, "CodeName") ?? string.Empty,
            ParentGuid = parent is not null && Guid.TryParse(ContentModelRepository.Value(parent, "GUID"), out var guid) ? guid : Guid.Empty,
            Canonical = ContentModelRepository.Canonicalize(root),
        };

        foreach (var reference in root.Element("Bindings")?.Elements("Binding").SelectMany(b => b.Elements()) ?? [])
        {
            binding.Targets.Add(new RepositoryReference(
                ContentModelRepository.Value(reference, "CodeName") ?? string.Empty,
                Guid.TryParse(ContentModelRepository.Value(reference, "GUID"), out var targetGuid) ? targetGuid : Guid.Empty,
                ContentModelRepository.Value(reference, "ObjectType") ?? string.Empty));
        }

        return binding;
    }
}

/// <summary>A reference to another object in a binding file.</summary>
internal sealed record RepositoryReference(string CodeName, Guid Guid, string ObjectType);
