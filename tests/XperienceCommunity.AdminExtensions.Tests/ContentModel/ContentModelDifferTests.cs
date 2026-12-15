namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

/// <summary>
/// The preview: a package repository compared with a snapshot of the target repository.
/// Test names follow the scenarios of docs/content-model-import-export-tests.md.
/// </summary>
[TestClass]
public sealed class ContentModelDifferTests
{
    private static readonly TestSchema Meta = new("QAMeta", Guid.Parse("6f1a2b3c-4d5e-4f60-8a7b-9c0d1e2f3a4b"));
    private static readonly TestField MetaTitle = new("QAMetaTitle", Guid.Parse("7a2b3c4d-5e6f-4071-8b8c-9d0e1f2a3b4c"), Caption: "Meta title");

    private RepositoryBuilder package = null!;
    private RepositoryBuilder target = null!;
    private FakeLookup lookup = null!;

    [TestInitialize]
    public void Initialize()
    {
        package = new RepositoryBuilder();
        target = new RepositoryBuilder();
        lookup = new FakeLookup();
        lookup.Channels.Add("simplea");
    }

    [TestCleanup]
    public void Cleanup()
    {
        package.Dispose();
        target.Dispose();
    }

    private ContentModelDiff Compare(ContentModelExportOptions? options = null)
    {
        var targetRepository = target.Load();
        lookup.WithClasses(targetRepository);
        return new ContentModelDiffer(package.Load(), targetRepository, options ?? new ContentModelExportOptions(), lookup).Compare();
    }

    private static ContentModelPreviewItem Item(ContentModelDiff diff, string name) => diff.Preview.Items.Single(i => i.Name == name);

    // ---------- New content types ----------

    [TestMethod]
    public void NewContentType_WithoutSchemas_IsNew()
    {
        var article = TestContentType.Create("QA.Article", "Reusable", TestField.Text("Title"), TestField.Text("Summary", 500));
        package.ContentType(article);

        var diff = Compare();

        var item = Item(diff, "QA.Article");
        Assert.AreEqual(ContentModelItemStatus.NEW, item.Status);
        Assert.AreEqual("Reusable", item.ContentTypeType);
        CollectionAssert.AreEqual(new[] { "Title (Title)", "Summary (Summary)" }, item.Changes.Select(c => c.Name).ToList(), "System fields are not listed.");
        Assert.IsTrue(item.Changes.All(c => c.Kind == ContentModelChangeKind.ADDED && !c.DataLoss));
        Assert.AreEqual("text (500)", item.Changes[1].Detail);
        Assert.IsTrue(diff.Preview.CanApply);
        Assert.AreEqual(1, diff.Preview.NewCount);
        Assert.IsEmpty(diff.Preview.Errors);
    }

    [TestMethod]
    public void NewContentType_UsingSchemaInPackage_IsNew()
    {
        var common = new TestCommonData().WithSchema(Meta, MetaTitle);
        package.CommonData(common).ContentType(TestContentType.Create("QA.Article", "Website", TestField.Text("Title")) with { Schemas = [Meta.Guid] });
        target.CommonData(new TestCommonData());

        var diff = Compare();

        Assert.IsEmpty(diff.Preview.Errors);
        Assert.AreEqual(ContentModelItemStatus.CHANGED, Item(diff, ContentModelConstants.KIND_SCHEMAS).Status);
        var item = Item(diff, "QA.Article");
        Assert.AreEqual(ContentModelItemStatus.NEW, item.Status);
        Assert.IsTrue(item.Changes.Any(c => c.Target == "Schema usage" && c.Name == "QAMeta"));
    }

    [TestMethod]
    public void NewContentType_UsingSchemaAlreadyOnTarget_NeedsNoSchemasInPackage()
    {
        package.ContentType(TestContentType.Create("QA.Article", "Website") with { Schemas = [Meta.Guid] });
        target.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle));

        var diff = Compare(new ContentModelExportOptions { ReusableFieldSchemas = false });

        Assert.IsEmpty(diff.Preview.Errors);
        Assert.AreEqual(ContentModelItemStatus.NEW, Item(diff, "QA.Article").Status);
    }

    [TestMethod]
    public void NewContentType_UsingSchemaMissingEverywhere_IsAnError()
    {
        package.ContentType(TestContentType.Create("QA.Article", "Website") with { Schemas = [Meta.Guid] });
        target.CommonData(new TestCommonData());

        var diff = Compare(new ContentModelExportOptions { ReusableFieldSchemas = false });

        StringAssert.Contains(diff.Preview.Errors.Single(), "doesn't exist on this instance");
        Assert.IsFalse(diff.Preview.CanApply);
    }

    [TestMethod]
    public void NewContentType_UsingSchemaMissingFromPackageSchemas_IsAnError()
    {
        package.CommonData(new TestCommonData())
            .ContentType(TestContentType.Create("QA.Article", "Website") with { Schemas = [Meta.Guid] });
        target.CommonData(new TestCommonData());

        var diff = Compare();

        StringAssert.Contains(diff.Preview.Errors.Single(), "isn't in the package's schemas");
    }

    // ---------- Unchanged ----------

    [TestMethod]
    public void IdenticalContentType_IsUnchangedAndSkipped()
    {
        var article = TestContentType.Create("QA.Article", "Website", TestField.Text("Title"));
        package.ContentType(article);
        target.ContentType(article);

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.UNCHANGED, Item(diff, "QA.Article").Status);
        Assert.Contains("@global/cms.contenttype/qa.article.xml", diff.UnchangedFiles);
        Assert.IsFalse(diff.Preview.CanApply);
        StringAssert.Contains(diff.Preview.Warnings.Single(), "Nothing to import");
    }

    [TestMethod]
    public void IdenticalSchemas_AreUnchangedAndSkipped()
    {
        var common = new TestCommonData().WithSchema(Meta, MetaTitle);
        package.CommonData(common);
        target.CommonData(common);

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.UNCHANGED, Item(diff, ContentModelConstants.KIND_SCHEMAS).Status);
        Assert.Contains("@global/cms.class/cms.contentitemcommondata.xml", diff.UnchangedFiles);
    }

    [TestMethod]
    public void Schemas_DifferingOnlyOutsideTheSchemas_AreUnchangedAndSkipped()
    {
        // The class GUID of CMS.ContentItemCommonData differs between instances; that must never cause an update.
        var common = new TestCommonData().WithSchema(Meta, MetaTitle);
        package.CommonData(common);
        target.CommonData(common with { Guid = Guid.NewGuid() });

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.UNCHANGED, Item(diff, ContentModelConstants.KIND_SCHEMAS).Status);
        Assert.Contains("@global/cms.class/cms.contentitemcommondata.xml", diff.UnchangedFiles);
    }

    // ---------- Changed content types ----------

    [TestMethod]
    public void AddedFields_AreChangesWithoutDataLoss()
    {
        var title = TestField.Text("Title");
        var before = TestContentType.Create("QA.Article", "Website", title);
        var after = before with { Fields = [.. before.Fields, TestField.Text("Subtitle"), new("Rating", Guid.NewGuid(), "integer", null, "Rating")] };
        target.ContentType(before);
        package.ContentType(after);

        var diff = Compare();

        var item = Item(diff, "QA.Article");
        Assert.AreEqual(ContentModelItemStatus.CHANGED, item.Status);
        Assert.HasCount(2, item.Changes);
        Assert.IsTrue(item.Changes.All(c => c.Kind == ContentModelChangeKind.ADDED));
        Assert.IsEmpty(diff.Preview.DataLoss);
        Assert.IsTrue(diff.Preview.CanApply);
        Assert.DoesNotContain("@global/cms.contenttype/qa.article.xml", diff.UnchangedFiles);
    }

    [TestMethod]
    public void RemovedField_IsDataLoss()
    {
        var summary = TestField.Text("Summary");
        var before = TestContentType.Create("QA.Article", "Website", TestField.Text("Title"), summary);
        target.ContentType(before);
        package.ContentType(before with { Fields = before.Fields.Where(f => f != summary).ToList() });

        var diff = Compare();

        var change = diff.Preview.DataLoss.Single();
        Assert.AreEqual(ContentModelChangeKind.REMOVED, change.Kind);
        Assert.AreEqual($"QA.Article|field|{summary.Guid}", change.DataLossKey);
        Assert.AreEqual("QA.Article", change.Owner);
    }

    [TestMethod]
    public void RemovedSystemField_IsNotDataLoss()
    {
        var before = TestContentType.Create("QA.Article", "Website");
        target.ContentType(before);
        package.ContentType(before with { Fields = before.Fields.Skip(1).ToList() });

        var diff = Compare();

        Assert.AreEqual(ContentModelChangeKind.REMOVED, Item(diff, "QA.Article").Changes.Single().Kind);
        Assert.IsEmpty(diff.Preview.DataLoss);
    }

    [TestMethod]
    public void RenamedColumn_IsDataLoss()
    {
        var title = TestField.Text("Title");
        var before = TestContentType.Create("QA.Article", "Website", title);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), title with { Column = "Heading" }] });

        var diff = Compare();

        var change = diff.Preview.DataLoss.Single();
        Assert.AreEqual(ContentModelChangeKind.RENAMED, change.Kind);
        Assert.AreEqual("Title → Heading", change.Name);
        Assert.AreEqual($"QA.Article|rename|{title.Guid}", change.DataLossKey);
    }

    [TestMethod]
    public void TextToInteger_MayFail_IsAWarningNotDataLoss()
    {
        // Verified on SQL Server: values are converted in place; a non-numeric value makes the import fail and nothing changes.
        var rating = new TestField("Rating", Guid.NewGuid(), "text", 10, "Rating");
        var before = TestContentType.Create("QA.Article", "Website", rating);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), rating with { ColumnType = "integer", ColumnSize = null }] });

        var diff = Compare();

        var change = Item(diff, "QA.Article").Changes.Single();
        Assert.IsTrue(change.MayFail);
        Assert.IsFalse(change.DataLoss);
        Assert.IsEmpty(diff.Preview.DataLoss);
        StringAssert.Contains(change.Detail, "from text to integer number");
        StringAssert.Contains(diff.Preview.Warnings.Single(), "Field 'Rating' of 'QA.Article'");
        Assert.IsTrue(diff.Preview.CanApply);
    }

    [TestMethod]
    public void DecimalToInteger_IsDataLoss()
    {
        // Verified on SQL Server: 4.75 becomes 4 and the import succeeds.
        var price = new TestField("Price", Guid.NewGuid(), "decimal", 19, "Price");
        var before = TestContentType.Create("QA.Article", "Website", price);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), price with { ColumnType = "integer", ColumnSize = null }] });

        var diff = Compare();

        var change = diff.Preview.DataLoss.Single();
        Assert.AreEqual($"QA.Article|type|{price.Guid}", change.DataLossKey);
        StringAssert.Contains(change.Detail, "cut off");
    }

    [TestMethod]
    public void WideningTypeChange_IsNeitherDataLossNorWarning()
    {
        var count = new TestField("Count", Guid.NewGuid(), "integer", null, "Count");
        var before = TestContentType.Create("QA.Article", "Website", count);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), count with { ColumnType = "longinteger" }] });

        var diff = Compare();

        var change = Item(diff, "QA.Article").Changes.Single();
        Assert.IsFalse(change.DataLoss);
        Assert.IsFalse(change.MayFail);
        StringAssert.Contains(change.Detail, "Existing values are kept");
        Assert.IsEmpty(diff.Preview.Warnings);
    }

    [TestMethod]
    public void SmallerSize_MayFail()
    {
        // Verified on SQL Server: values are never cut; a too long value makes the import fail and nothing changes.
        var title = TestField.Text("Title", 200);
        var before = TestContentType.Create("QA.Article", "Website", title);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), title with { ColumnSize = 100 }] });

        var diff = Compare();

        var change = Item(diff, "QA.Article").Changes.Single();
        Assert.IsTrue(change.MayFail);
        Assert.IsEmpty(diff.Preview.DataLoss);
        StringAssert.Contains(change.Detail, "from 200 to 100 characters");
    }

    [TestMethod]
    public void LargerSizeOrNewCaption_IsNotDataLoss()
    {
        var title = TestField.Text("Title", 200);
        var before = TestContentType.Create("QA.Article", "Website", title);
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), title with { ColumnSize = 400, Caption = "Headline" }] });

        var diff = Compare();

        var change = Item(diff, "QA.Article").Changes.Single();
        Assert.AreEqual(ContentModelChangeKind.MODIFIED, change.Kind);
        StringAssert.Contains(change.Detail, "fieldcaption: 'Title' → 'Headline'");
        Assert.DoesNotContain("columnsize", change.Detail, "Size and type changes are described by their effect, not as raw attributes.");
        Assert.IsFalse(change.MayFail);
        Assert.IsEmpty(diff.Preview.DataLoss);
    }

    [TestMethod]
    public void ChangedProperty_IsListed()
    {
        var before = TestContentType.Create("QA.Article", "Website");
        target.ContentType(before);
        package.ContentType(before with { Icon = "xp-doc", DisplayName = "QA article" });

        var diff = Compare();

        var names = Item(diff, "QA.Article").Changes.Where(c => c.Target == "Property").Select(c => c.Name).ToList();
        CollectionAssert.AreEquivalent(new[] { "ClassDisplayName", "ClassIconClass" }, names);
    }

    [TestMethod]
    public void AddedSchemaUsage_IsNotDataLoss_RemovedSchemaUsage_IsDataLoss()
    {
        var other = new TestSchema("QAOther", Guid.NewGuid());
        var common = new TestCommonData().WithSchema(Meta, MetaTitle).WithSchema(other, TestField.Text("QAOtherNote"));
        target.CommonData(common);
        var before = TestContentType.Create("QA.Article", "Website") with { Schemas = [Meta.Guid] };
        target.ContentType(before);
        package.ContentType(before with { Schemas = [other.Guid] });

        var diff = Compare(new ContentModelExportOptions { ReusableFieldSchemas = false });

        var changes = Item(diff, "QA.Article").Changes;
        Assert.IsTrue(changes.Any(c => c.Kind == ContentModelChangeKind.ADDED && c.Name == "QAOther" && !c.DataLoss));
        Assert.AreEqual($"QA.Article|schemausage|{Meta.Guid}", diff.Preview.DataLoss.Single().DataLossKey);
    }

    // ---------- GUID conflicts (Content Sync needs identical GUIDs) ----------

    [TestMethod]
    public void SameName_DifferentGuid_IsAConflict()
    {
        target.ContentType(TestContentType.Create("QA.Article", "Website"));
        package.ContentType(TestContentType.Create("QA.Article", "Website"));

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, "QA.Article").Status);
        StringAssert.Contains(diff.Preview.Errors.Single(), "different GUID");
        Assert.IsFalse(diff.Preview.CanApply);
    }

    [TestMethod]
    public void SameGuid_DifferentName_IsAConflict()
    {
        var original = TestContentType.Create("QA.Article", "Website");
        target.ContentType(original);
        package.ContentType(original with { ClassName = "QA.Story" });

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, "QA.Story").Status);
        StringAssert.Contains(diff.Preview.Errors.Single(), "same GUID as 'QA.Article'");
    }

    [TestMethod]
    public void SameColumn_DifferentFieldGuid_IsAConflict()
    {
        var before = TestContentType.Create("QA.Article", "Website", TestField.Text("Title"));
        target.ContentType(before);
        package.ContentType(before with { Fields = [.. before.Fields.Take(3), TestField.Text("Title")] });

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, "QA.Article").Status);
        StringAssert.Contains(diff.Preview.Errors.Single(), "Field 'Title'");
    }

    [TestMethod]
    public void SameSchemaName_DifferentGuid_IsAConflict()
    {
        target.CommonData(new TestCommonData().WithSchema(new TestSchema("QAMeta", Guid.NewGuid()), TestField.Text("QAMetaTitle")));
        package.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle));

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, ContentModelConstants.KIND_SCHEMAS).Status);
        Assert.IsTrue(diff.Preview.Errors.Exists(e => e.Contains("Reusable field schema 'QAMeta'")));
        Assert.IsFalse(diff.Preview.CanApply);
    }

    // ---------- Schemas ----------

    [TestMethod]
    public void SchemasOnlyPackage_NewSchema_IsChanged()
    {
        package.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle));
        target.CommonData(new TestCommonData());

        var diff = Compare();

        var item = diff.Preview.Items.Single();
        Assert.AreEqual(ContentModelItemStatus.CHANGED, item.Status);
        Assert.IsTrue(item.Changes.Any(c => c.Target == "Schema" && c.Kind == ContentModelChangeKind.ADDED && c.Name == "QAMeta"));
        Assert.IsTrue(item.Changes.Any(c => c.Target == "Field" && c.Name == "QAMeta › QAMetaTitle (Meta title)"));
        Assert.IsTrue(diff.Preview.CanApply);
    }

    [TestMethod]
    public void SchemaField_Added_IsNotDataLoss()
    {
        var common = new TestCommonData().WithSchema(Meta, MetaTitle);
        target.CommonData(common);
        package.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle, TestField.Text("QAMetaKeywords")));

        var diff = Compare();

        var item = Item(diff, ContentModelConstants.KIND_SCHEMAS);
        Assert.AreEqual(ContentModelItemStatus.CHANGED, item.Status);
        Assert.AreEqual("QAMeta › QAMetaKeywords (QAMetaKeywords)", item.Changes.Single().Name);
        Assert.IsEmpty(diff.Preview.DataLoss);
    }

    [TestMethod]
    public void SchemaRemoved_IsDataLoss()
    {
        target.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle));
        package.CommonData(new TestCommonData());

        var diff = Compare();

        var keys = diff.Preview.DataLoss.Select(d => d.DataLossKey).ToList();
        CollectionAssert.Contains(keys, $"{ContentModelConstants.KIND_SCHEMAS}|schema|{Meta.Guid}");
        CollectionAssert.Contains(keys, $"{ContentModelConstants.KIND_SCHEMAS}|field|{MetaTitle.Guid}");
    }

    [TestMethod]
    public void SchemaDescriptionChanged_IsModified()
    {
        target.CommonData(new TestCommonData().WithSchema(Meta, MetaTitle));
        package.CommonData(new TestCommonData().WithSchema(Meta with { Description = "SEO fields" }, MetaTitle));

        var diff = Compare();

        var change = Item(diff, ContentModelConstants.KIND_SCHEMAS).Changes.Single();
        Assert.AreEqual(ContentModelChangeKind.MODIFIED, change.Kind);
        Assert.AreEqual("Schema", change.Target);
    }

    // ---------- Channel and allowed child bindings ----------

    [TestMethod]
    public void ChannelBinding_ToExistingChannel_IsAdded()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        package.ContentType(landing).ChannelBinding(landing, "simplea");

        var diff = Compare();

        Assert.IsTrue(Item(diff, "QA.Landing").Changes.Any(c => c.Target == "Channel" && c.Name == "simplea"));
        Assert.IsEmpty(diff.Preview.Errors);
    }

    [TestMethod]
    public void ChannelBinding_ToMissingChannel_IsAConflict()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        package.ContentType(landing).ChannelBinding(landing, "missing");

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, "QA.Landing").Status);
        StringAssert.Contains(diff.Preview.Errors.Single(), "channel 'missing'");
    }

    [TestMethod]
    public void ChannelBinding_Ignored_WhenOptionIsOff()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        package.ContentType(landing).ChannelBinding(landing, "missing");

        var diff = Compare(new ContentModelExportOptions { ChannelBindings = false });

        Assert.IsEmpty(diff.Preview.Errors);
    }

    [TestMethod]
    public void IdenticalChannelBinding_IsSkipped()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        package.ContentType(landing).ChannelBinding(landing, "simplea");
        target.ContentType(landing).ChannelBinding(landing, "simplea");

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.UNCHANGED, Item(diff, "QA.Landing").Status);
        Assert.Contains("@global/cms.contenttypechannel/qa.landing.xml", diff.UnchangedFiles);
    }

    [TestMethod]
    public void AllowedChild_InPackage_IsAdded()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        var article = TestContentType.Create("QA.Article", "Website");
        package.ContentType(landing).ContentType(article).AllowedChildBinding(landing, article);

        var diff = Compare();

        Assert.IsEmpty(diff.Preview.Errors);
        Assert.IsTrue(Item(diff, "QA.Landing").Changes.Any(c => c.Target == "Allowed child type" && c.Name == "QA.Article"));
    }

    [TestMethod]
    public void AllowedChild_MissingEverywhere_IsAConflict()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        var article = TestContentType.Create("QA.Article", "Website");
        package.ContentType(landing).AllowedChildBinding(landing, article);

        var diff = Compare();

        Assert.AreEqual(ContentModelItemStatus.CONFLICT, Item(diff, "QA.Landing").Status);
        StringAssert.Contains(diff.Preview.Errors.Single(), "child content type 'QA.Article'");
    }

    [TestMethod]
    public void AllowedChild_AlreadyOnTarget_IsAccepted()
    {
        var landing = TestContentType.Create("QA.Landing", "Website");
        var article = TestContentType.Create("QA.Article", "Website");
        target.ContentType(article);
        package.ContentType(landing).AllowedChildBinding(landing, article);

        var diff = Compare();

        Assert.IsEmpty(diff.Preview.Errors);
    }

    // ---------- Field references ----------

    [TestMethod]
    public void ReferenceToUnknownContentType_IsAWarning()
    {
        var unknown = Guid.NewGuid();
        var related = new TestField("Related", Guid.NewGuid(), "contentitemreference", null, "Related",
            Settings: new Dictionary<string, string> { ["AllowedContentItemTypeIdentifiers"] = $"[\"{unknown}\"]" });
        package.ContentType(TestContentType.Create("QA.Article", "Website", related));

        var diff = Compare();

        StringAssert.Contains(diff.Preview.Warnings.Single(), $"allows a content type ({unknown})");
        Assert.IsTrue(diff.Preview.CanApply);
    }

    [TestMethod]
    public void ReferenceToContentTypeInPackageOrTarget_IsNoWarning()
    {
        var author = TestContentType.Create("QA.Author");
        var category = TestContentType.Create("QA.Category");
        var related = new TestField("Related", Guid.NewGuid(), "contentitemreference", null, "Related",
            Settings: new Dictionary<string, string> { ["AllowedContentItemTypeIdentifiers"] = $"[\"{author.Guid}\",\"{category.Guid}\"]" });
        target.ContentType(category);
        package.ContentType(author).ContentType(TestContentType.Create("QA.Article", "Website", related));

        var diff = Compare();

        Assert.IsEmpty(diff.Preview.Warnings);
    }

    [TestMethod]
    public void UnknownTaxonomy_IsAWarning()
    {
        var taxonomy = Guid.NewGuid();
        var tags = new TestField("Tags", Guid.NewGuid(), "taxonomy", null, "Tags",
            Settings: new Dictionary<string, string> { ["TaxonomyGroup"] = $"[\"{taxonomy}\"]" });
        package.ContentType(TestContentType.Create("QA.Article", "Website", tags));

        Assert.AreEqual(1, Compare().Preview.Warnings.Count(w => w.Contains("uses a taxonomy")));

        lookup.Taxonomies.Add(taxonomy);
        Assert.IsEmpty(Compare().Preview.Warnings);
    }

    [TestMethod]
    public void ReadGuids_IgnoresInvalidValues()
    {
        var field = RepositoryField.FromElement(new TestField("X", Guid.NewGuid(),
            Settings: new Dictionary<string, string> { ["AllowedContentItemTypeIdentifiers"] = "not json" }).ToXml());

        Assert.IsEmpty(ContentModelDiffer.ReadGuids(field, "settings.AllowedContentItemTypeIdentifiers"));
    }

    // ---------- Totals ----------

    [TestMethod]
    public void Counts_AndDataLossList_CoverEveryItem()
    {
        var unchanged = TestContentType.Create("QA.Unchanged");
        var summary = TestField.Text("Summary");
        var changed = TestContentType.Create("QA.Changed", "Reusable", summary);
        target.ContentType(unchanged).ContentType(changed);
        package.ContentType(unchanged)
            .ContentType(changed with { Fields = changed.Fields.Take(3).ToList() })
            .ContentType(TestContentType.Create("QA.New"));

        var preview = Compare().Preview;

        Assert.AreEqual(1, preview.NewCount);
        Assert.AreEqual(1, preview.ChangedCount);
        Assert.AreEqual(1, preview.UnchangedCount);
        Assert.AreEqual("QA.Changed", preview.DataLoss.Single().Owner);
        Assert.IsTrue(preview.CanApply);
    }
}
