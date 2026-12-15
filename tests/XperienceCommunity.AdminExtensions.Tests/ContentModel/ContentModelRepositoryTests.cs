using System.Xml.Linq;

namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

[TestClass]
public sealed class ContentModelRepositoryTests
{
    [TestMethod]
    public void Load_ReadsContentTypeFieldsAndSchemaReferences()
    {
        var schema = new TestSchema("QAMeta", Guid.NewGuid());
        var title = TestField.Text("Title", 150);
        var contentType = TestContentType.Create("QA.Article", "Website", title) with { Schemas = [schema.Guid] };

        using var repo = new RepositoryBuilder().ContentType(contentType);
        var loaded = repo.Load().FindContentType("qa.article");

        Assert.IsNotNull(loaded);
        Assert.AreEqual(contentType.Guid, loaded.Guid);
        Assert.AreEqual("Website", loaded.ContentTypeType);
        Assert.AreEqual("@global/cms.contenttype/qa.article.xml", loaded.RelativePath);
        Assert.HasCount(4, loaded.Fields);
        Assert.AreEqual(3, loaded.Fields.Count(f => f.IsSystem));

        var field = loaded.Fields.Single(f => f.Column == "Title");
        Assert.AreEqual(title.Guid, field.Guid);
        Assert.AreEqual("text", field.ColumnType);
        Assert.AreEqual("150", field.ColumnSize);
        Assert.AreEqual("Title (Title)", field.Label);

        CollectionAssert.AreEqual(new[] { schema.Guid }, loaded.SchemaReferences);
        Assert.IsFalse(loaded.Properties.ContainsKey("ClassFormDefinition"));
        Assert.AreEqual("xp-l-text", loaded.Properties["ClassIconClass"]);
    }

    [TestMethod]
    public void Load_ReadsSchemasAndTheirFields()
    {
        var schema = new TestSchema("QAMeta", Guid.NewGuid());
        var commonData = new TestCommonData().WithSchema(schema, TestField.Text("QAMetaTitle"), TestField.Text("QAMetaDescription", 500));

        using var repo = new RepositoryBuilder().CommonData(commonData);
        var loaded = repo.Load().CommonData;

        Assert.IsNotNull(loaded);
        Assert.AreEqual("QAMeta", loaded.FindSchema(schema.Guid)?.Name);
        Assert.HasCount(4, loaded.Fields);
        Assert.AreEqual(2, loaded.Fields.Count(f => f.SchemaGuid == schema.Guid));
        Assert.AreEqual(2, loaded.Fields.Count(f => f.IsSystem));
    }

    [TestMethod]
    public void Load_ReadsBindings()
    {
        var parent = TestContentType.Create("QA.Landing", "Website");
        var child = TestContentType.Create("QA.Article", "Website");

        using var repo = new RepositoryBuilder()
            .ChannelBinding(parent, "simplea", "other")
            .AllowedChildBinding(parent, child);
        var loaded = repo.Load();

        var channels = loaded.FindChannelBinding("QA.Landing");
        Assert.IsNotNull(channels);
        Assert.AreEqual(parent.Guid, channels.ParentGuid);
        CollectionAssert.AreEqual(new[] { "simplea", "other" }, channels.Targets.Select(t => t.CodeName).ToList());

        var children = loaded.FindAllowedChildBinding("QA.Landing");
        Assert.IsNotNull(children);
        Assert.AreEqual(child.Guid, children.Targets.Single().Guid);
        Assert.AreEqual("cms.contenttype", children.Targets.Single().ObjectType);
    }

    [TestMethod]
    public void Load_IgnoresConfigAndLockFiles()
    {
        using var repo = new RepositoryBuilder()
            .RawFile("repository.config", "<RepositoryConfiguration Version=\"2\" />")
            .RawFile(".lock/lock.txt", "locked");

        var loaded = repo.Load();

        Assert.IsEmpty(loaded.UnexpectedFiles);
    }

    [TestMethod]
    public void Load_ReportsFilesOutsideTheContentModel()
    {
        using var repo = new RepositoryBuilder()
            .RawFile("@global/cms.contentitem/qa.item.xml", "<cms.contentitem />")
            .RawFile("@global/cms.class/cms.user.xml", "<cms.class><ClassName>CMS.User</ClassName></cms.class>")
            .RawFile("notes.txt", "hello");

        var loaded = repo.Load();

        CollectionAssert.AreEquivalent(
            new[] { "@global/cms.contentitem/qa.item.xml", "@global/cms.class/cms.user.xml", "notes.txt" },
            loaded.UnexpectedFiles);
        Assert.IsNull(loaded.CommonData);
    }

    [TestMethod]
    public void Canonicalize_IgnoresAttributeOrderAndWhitespace()
    {
        var a = XElement.Parse("<field column=\"Title\" guid=\"1\">\n  <properties>\n    <fieldcaption> Title </fieldcaption>\n  </properties>\n</field>");
        var b = XElement.Parse("<field guid=\"1\" column=\"Title\"><properties><fieldcaption>Title</fieldcaption></properties></field>");

        Assert.AreEqual(ContentModelRepository.Canonicalize(a), ContentModelRepository.Canonicalize(b));
    }

    [TestMethod]
    public void Canonicalize_DetectsValueChanges()
    {
        var a = XElement.Parse("<field column=\"Title\" columnsize=\"200\" />");
        var b = XElement.Parse("<field column=\"Title\" columnsize=\"100\" />");

        Assert.AreNotEqual(ContentModelRepository.Canonicalize(a), ContentModelRepository.Canonicalize(b));
    }

    [TestMethod]
    public void Flatten_UsesAttributeAndPathKeys()
    {
        var values = RepositoryField.Flatten(XElement.Parse(
            "<field column=\"Title\"><properties><fieldcaption>Title</fieldcaption></properties><settings><a><b>1</b></a></settings></field>"));

        Assert.AreEqual("Title", values["@column"]);
        Assert.AreEqual("Title", values["properties.fieldcaption"]);
        Assert.AreEqual("1", values["settings.a.b"]);
    }

    [TestMethod]
    public void ReadSchemaNames_ReturnsSortedNames()
    {
        string form = "<form><field column=\"ID\" /><schema guid=\"" + Guid.NewGuid() + "\" name=\"Seo\" /><schema guid=\"" + Guid.NewGuid() + "\" name=\"Authors\" /></form>";

        CollectionAssert.AreEqual(new[] { "Authors", "Seo" }, RepositoryCommonData.ReadSchemaNames(form));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("<form><broken")]
    public void ReadSchemaNames_InvalidInput_ReturnsEmpty(string? form)
    {
        Assert.IsEmpty(RepositoryCommonData.ReadSchemaNames(form));
    }
}
