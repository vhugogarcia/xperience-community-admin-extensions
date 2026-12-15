using System.Xml.Linq;

namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

[TestClass]
public sealed class RepositoryConfigBuilderTests
{
    private HashSet<string>? allowedTypesSeen;

    private IEnumerable<string> Excluded(HashSet<string> allowed)
    {
        allowedTypesSeen = allowed;
        return ["cms.alternativeform", "cms.query"];
    }

    private XElement Build(IEnumerable<string> names, bool schemas = true, bool channels = true, bool children = true) =>
        XElement.Parse(RepositoryConfigBuilder.Build(names, schemas, channels, children, Excluded));

    private static List<string> IncludedTypes(XElement config) =>
        config.Element("IncludedObjectTypes")!.Elements("ObjectType").Select(e => e.Value).ToList();

    private static string? CodeNames(XElement config, string objectType) =>
        config.Element("ObjectFilters")!.Elements("IncludedCodeNames").FirstOrDefault(e => (string?)e.Attribute("ObjectType") == objectType)?.Value;

    [TestMethod]
    public void Build_UsesVersion2AndCreateUpdate()
    {
        var config = Build(["Generic.Article"]);

        // A lowercase "version" attribute makes Kentico treat the file as a legacy configuration.
        Assert.AreEqual("2", (string?)config.Attribute("Version"));
        Assert.IsNull(config.Attribute("version"));
        Assert.AreEqual("CreateUpdate", config.Element("RestoreMode")?.Value);
    }

    [TestMethod]
    public void Build_StartsWithXmlDeclaration()
    {
        string config = RepositoryConfigBuilder.Build(["Generic.Article"], true, true, true, Excluded);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", config);
    }

    [TestMethod]
    public void Build_NeverIncludesContentItems()
    {
        var config = Build(["Generic.Article", "Generic.Event"]);

        Assert.IsNull(config.Element("IncludedContentItemsOfType"));
        CollectionAssert.DoesNotContain(IncludedTypes(config), "cms.contentitem");
    }

    [TestMethod]
    public void Build_FiltersContentTypesByCodeName()
    {
        var config = Build(["Generic.Article", "Generic.Event"]);

        CollectionAssert.AreEqual(new[] { "cms.contenttype", "cms.class" }, IncludedTypes(config));
        Assert.AreEqual("Generic.Article;Generic.Event", CodeNames(config, "cms.contenttype"));
        Assert.AreEqual("CMS.ContentItemCommonData", CodeNames(config, "cms.class"));
    }

    [TestMethod]
    public void Build_WithoutSchemas_LeavesOutTheCommonDataClass()
    {
        var config = Build(["Generic.Article"], schemas: false);

        CollectionAssert.AreEqual(new[] { "cms.contenttype" }, IncludedTypes(config));
        Assert.IsNull(CodeNames(config, "cms.class"));
    }

    [TestMethod]
    public void Build_SchemasOnly_HasNoContentTypes()
    {
        var config = Build([], schemas: true);

        CollectionAssert.AreEqual(new[] { "cms.class" }, IncludedTypes(config));
        Assert.IsNull(CodeNames(config, "cms.contenttype"));
        Assert.AreEqual("CMS.ContentItemCommonData", CodeNames(config, "cms.class"));
    }

    [TestMethod]
    public void Build_NoContentTypesAndNoSchemas_Throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Build([], schemas: false));
    }

    [TestMethod]
    [DataRow("Generic.%")]
    [DataRow("Generic.Article;CMS.User")]
    [DataRow("Generic Article")]
    [DataRow("Generic..Article")]
    [DataRow(".Article")]
    [DataRow("")]
    public void Build_InvalidCodeName_Throws(string name)
    {
        Assert.ThrowsExactly<ArgumentException>(() => Build([name]));
    }

    [TestMethod]
    [DataRow("Generic.Article")]
    [DataRow("Generic.Hero-Banner")]
    [DataRow("A.B.C_1")]
    [DataRow("SingleName")]
    public void Build_ValidCodeName_IsAccepted(string name)
    {
        Assert.AreEqual(name, CodeNames(Build([name]), "cms.contenttype"));
    }

    [TestMethod]
    public void Build_RemovesDuplicateNames()
    {
        var config = Build(["Generic.Article", "generic.article", "Generic.Event"]);

        Assert.AreEqual("Generic.Article;Generic.Event", CodeNames(config, "cms.contenttype"));
    }

    [TestMethod]
    public void Build_WritesTheExcludedObjectTypes()
    {
        var config = Build(["Generic.Article"]);

        CollectionAssert.AreEqual(
            new[] { "cms.alternativeform", "cms.query" },
            config.Element("ExcludedObjectTypes")!.Elements("ObjectType").Select(e => e.Value).ToList());
    }

    [TestMethod]
    public void Build_AllOptions_AllowsBindings()
    {
        Build(["Generic.Article"], schemas: true, channels: true, children: true);

        CollectionAssert.AreEquivalent(
            new[] { "cms.contenttype", "cms.class", "cms.contenttypechannel", "cms.allowedchildcontenttype" },
            allowedTypesSeen!.ToList());
    }

    [TestMethod]
    public void Build_NoOptions_ExcludesBindings()
    {
        // Types that aren't allowed are passed to the exclusion source, which puts them in ExcludedObjectTypes.
        Build(["Generic.Article"], schemas: false, channels: false, children: false);

        CollectionAssert.AreEquivalent(new[] { "cms.contenttype" }, allowedTypesSeen!.ToList());
    }
}
