using System.Xml.Linq;

namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

/// <summary>
/// Writes Continuous Deployment repository folders with the same layout and XML shape Kentico produces
/// (<c>@global/&lt;object type&gt;/&lt;name&gt;.xml</c>), so the parser and the differ can be tested without a database.
/// </summary>
internal sealed class RepositoryBuilder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "admin-extensions-tests", Guid.NewGuid().ToString("N"));

    public RepositoryBuilder() => Directory.CreateDirectory(Path);

    public ContentModelRepository Load() => ContentModelRepository.Load(Path);

    public RepositoryBuilder ContentType(TestContentType contentType)
    {
        Write("cms.contenttype", contentType.ClassName.ToLowerInvariant(), contentType.ToXml());
        return this;
    }

    public RepositoryBuilder CommonData(TestCommonData commonData)
    {
        Write("cms.class", "cms.contentitemcommondata", commonData.ToXml());
        return this;
    }

    public RepositoryBuilder ChannelBinding(TestContentType contentType, params string[] channels)
    {
        Write("cms.contenttypechannel", contentType.ClassName.ToLowerInvariant(), BindingXml("cms.contenttypechannel", contentType,
            channels.Select(c => ("ContentTypeChannelChannelID", c, Guid.Empty, "cms.channel"))));
        return this;
    }

    public RepositoryBuilder AllowedChildBinding(TestContentType contentType, params TestContentType[] children)
    {
        Write("cms.allowedchildcontenttype", contentType.ClassName.ToLowerInvariant(), BindingXml("cms.allowedchildcontenttype", contentType,
            children.Select(c => ("AllowedChildContentTypeChildID", c.ClassName, c.Guid, "cms.contenttype"))));
        return this;
    }

    public RepositoryBuilder RawFile(string relativePath, string content)
    {
        string file = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return this;
    }

    private void Write(string objectType, string fileName, XElement root)
    {
        string folder = System.IO.Path.Combine(Path, "@global", objectType);
        Directory.CreateDirectory(folder);
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(System.IO.Path.Combine(folder, fileName + ".xml"));
    }

    private static XElement BindingXml(string objectType, TestContentType parent, IEnumerable<(string Column, string CodeName, Guid Guid, string ObjectType)> targets) =>
        new(objectType,
            new XElement("Parent",
                new XElement("CodeName", parent.ClassName),
                new XElement("GUID", parent.Guid),
                new XElement("ObjectType", "cms.contenttype")),
            new XElement("Bindings", targets.Select(t =>
                new XElement("Binding",
                    new XElement(t.Column,
                        new XElement("CodeName", t.CodeName),
                        new XElement("GUID", t.Guid == Guid.Empty ? DeterministicGuid(t.CodeName) : t.Guid),
                        new XElement("ObjectType", t.ObjectType))))));

    /// <summary>A stable GUID per name, so the same channel has the same GUID in every fixture.</summary>
    public static Guid DeterministicGuid(string name)
    {
        byte[] hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name));
        return new Guid(hash);
    }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

/// <summary>A form field.</summary>
internal sealed record TestField(
    string Column,
    Guid Guid,
    string ColumnType = "text",
    int? ColumnSize = 200,
    string? Caption = null,
    bool System = false,
    Guid? SchemaGuid = null,
    IReadOnlyDictionary<string, string>? Settings = null)
{
    public static TestField Text(string column, int size = 200) => new(column, Guid.NewGuid(), "text", size, column);

    public XElement ToXml()
    {
        var element = new XElement("field",
            new XAttribute("column", Column),
            new XAttribute("columntype", ColumnType),
            new XAttribute("enabled", "true"),
            new XAttribute("guid", Guid));

        if (ColumnSize is not null)
        {
            element.Add(new XAttribute("columnsize", ColumnSize));
        }

        if (System)
        {
            element.Add(new XAttribute("system", "true"));
        }

        var properties = new XElement("properties");
        if (Caption is not null)
        {
            properties.Add(new XElement("fieldcaption", Caption));
        }

        if (SchemaGuid is not null)
        {
            properties.Add(new XElement("kxp_schema_identifier", SchemaGuid));
        }

        if (properties.HasElements)
        {
            element.Add(properties);
        }

        if (Settings is not null)
        {
            element.Add(new XElement("settings", Settings.Select(s => new XElement(s.Key, s.Value))));
        }

        return element;
    }
}

/// <summary>A reusable field schema.</summary>
internal sealed record TestSchema(string Name, Guid Guid, string? Description = null)
{
    public XElement ToXml()
    {
        var element = new XElement("schema", new XAttribute("guid", Guid), new XAttribute("name", Name));
        if (Description is not null)
        {
            element.Add(new XElement("properties", new XElement("fielddescription", Description)));
        }

        return element;
    }
}

/// <summary>A <c>cms.contenttype</c> object.</summary>
internal sealed record TestContentType
{
    public required string ClassName { get; init; }

    public Guid Guid { get; init; } = Guid.NewGuid();

    public string DisplayName { get; init; } = "Test";

    public string Type { get; init; } = "Reusable";

    public string Icon { get; init; } = "xp-l-text";

    public List<TestField> Fields { get; init; } = [];

    public List<Guid> Schemas { get; init; } = [];

    /// <summary>The primary key and system fields Kentico adds to every content type.</summary>
    public static List<TestField> SystemFields(string prefix) =>
    [
        new($"{prefix}ID", Guid.NewGuid(), "integer", null, System: true),
        new("ContentItemDataCommonDataID", Guid.NewGuid(), "integer", null, System: true),
        new("ContentItemDataGUID", Guid.NewGuid(), "guid", null, System: true),
    ];

    public static TestContentType Create(string className, string type = "Reusable", params TestField[] fields) => new()
    {
        ClassName = className,
        DisplayName = className[(className.LastIndexOf('.') + 1)..],
        Type = type,
        Fields = [.. SystemFields(className.Replace(".", string.Empty)), .. fields],
    };

    public XElement ToXml() =>
        new("cms.contenttype",
            new XElement("ClassContentTypeType", Type),
            new XElement("ClassDisplayName", DisplayName),
            new XElement("ClassFormDefinition",
                new XElement("form",
                    Fields.Take(3).Select(f => f.ToXml()),
                    Schemas.Select(s => new XElement("schema", new XAttribute("guid", s))),
                    Fields.Skip(3).Select(f => f.ToXml()))),
            new XElement("ClassGUID", Guid),
            new XElement("ClassHasUnmanagedDbSchema", "False"),
            new XElement("ClassIconClass", Icon),
            new XElement("ClassName", ClassName),
            new XElement("ClassTableName", ClassName.Replace(".", "_")),
            new XElement("ClassType", "Content"),
            new XElement("ClassWebPageHasUrl", Type == "Website" ? "True" : "False"));
}

/// <summary>The <c>CMS.ContentItemCommonData</c> class holding every reusable field schema.</summary>
internal sealed record TestCommonData
{
    public Guid Guid { get; init; } = Guid.Parse("8c3c9d7e-7d38-4e4b-a3a4-0d0f2b3a4c5d");

    public List<TestField> SystemFields { get; init; } =
    [
        new("ContentItemCommonDataID", Guid.Parse("0c4b25a1-7a8b-4b8c-9a0d-1e2f3a4b5c6d"), "integer", null, System: true),
        new("ContentItemCommonDataGUID", Guid.Parse("1d5c36b2-8b9c-4c9d-8b1e-2f3a4b5c6d7e"), "guid", null, System: true),
    ];

    public List<(TestSchema Schema, List<TestField> Fields)> Schemas { get; init; } = [];

    public TestCommonData WithSchema(TestSchema schema, params TestField[] fields) =>
        this with { Schemas = [.. Schemas, (schema, fields.Select(f => f with { SchemaGuid = schema.Guid }).ToList())] };

    public XElement ToXml() =>
        new("cms.class",
            new XElement("ClassDisplayName", "Content item common data"),
            new XElement("ClassFormDefinition",
                new XElement("form",
                    SystemFields.Select(f => f.ToXml()),
                    Schemas.SelectMany(s => new[] { s.Schema.ToXml() }.Concat(s.Fields.Select(f => f.ToXml()))))),
            new XElement("ClassGUID", Guid),
            new XElement("ClassName", "CMS.ContentItemCommonData"),
            new XElement("ClassTableName", "CMS_ContentItemCommonData"),
            new XElement("ClassType", "Other"));
}

/// <summary>A target instance lookup backed by in-memory data.</summary>
internal sealed class FakeLookup : IContentModelLookup
{
    public Dictionary<Guid, string> Classes { get; } = [];

    public HashSet<string> Channels { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<Guid> Taxonomies { get; } = [];

    public FakeLookup WithClasses(ContentModelRepository repository)
    {
        foreach (var contentType in repository.ContentTypes)
        {
            Classes[contentType.Guid] = contentType.ClassName;
        }

        return this;
    }

    public string? GetClassNameByGuid(Guid guid) => Classes.GetValueOrDefault(guid);

    public bool ChannelExists(string channelName) => Channels.Contains(channelName);

    public bool TaxonomyExists(Guid guid) => Taxonomies.Contains(guid);
}
