namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

/// <summary>The Results step: what happened to each object, from the comparison made again after the import.</summary>
[TestClass]
public sealed class ImportOutcomeTests
{
    private const string TYPE = "Content type";

    private static ContentModelPreview Preview(params (string Name, string Status)[] items) => new()
    {
        Items = [.. items.Select(i => new ContentModelPreviewItem
        {
            Kind = TYPE,
            Name = i.Name,
            Status = i.Status,
            Changes = i.Status == ContentModelItemStatus.UNCHANGED ? [] : [new ContentModelChange { Kind = ContentModelChangeKind.ADDED, Target = "Field", Name = "F" }],
        })],
    };

    private static string Outcome(List<ContentModelImportItemResult> results, string name) => results.Single(r => r.Name == name).Outcome;

    [TestMethod]
    public void MatchingObjects_AreCreatedOrUpdated_AndUnchangedOnesSkipped()
    {
        var before = Preview(("A.New", ContentModelItemStatus.NEW), ("A.Changed", ContentModelItemStatus.CHANGED), ("A.Same", ContentModelItemStatus.UNCHANGED));
        var after = Preview(("A.New", ContentModelItemStatus.UNCHANGED), ("A.Changed", ContentModelItemStatus.UNCHANGED), ("A.Same", ContentModelItemStatus.UNCHANGED));

        var results = ContentModelPackageService.GetOutcomes(before, after);

        Assert.AreEqual(ContentModelImportOutcome.CREATED, Outcome(results, "A.New"));
        Assert.AreEqual(ContentModelImportOutcome.UPDATED, Outcome(results, "A.Changed"));
        Assert.AreEqual(ContentModelImportOutcome.SKIPPED, Outcome(results, "A.Same"));
    }

    [TestMethod]
    public void AnObjectThatStillDiffers_Failed_WhileTheOthersAreImported()
    {
        // A failed restore rolls back only the object that failed (E-21).
        var before = Preview(("A.Bad", ContentModelItemStatus.CHANGED), ("A.Good", ContentModelItemStatus.NEW));
        var after = Preview(("A.Bad", ContentModelItemStatus.CHANGED), ("A.Good", ContentModelItemStatus.UNCHANGED));

        var results = ContentModelPackageService.GetOutcomes(before, after);

        Assert.AreEqual(ContentModelImportOutcome.FAILED, Outcome(results, "A.Bad"));
        Assert.AreEqual(ContentModelImportOutcome.CREATED, Outcome(results, "A.Good"));
    }

    [TestMethod]
    public void WithoutASecondComparison_ObjectsAreNotVerified()
    {
        var results = ContentModelPackageService.GetOutcomes(Preview(("A.New", ContentModelItemStatus.NEW), ("A.Same", ContentModelItemStatus.UNCHANGED)), null);

        Assert.AreEqual(ContentModelImportOutcome.NOT_VERIFIED, Outcome(results, "A.New"));
        Assert.AreEqual(ContentModelImportOutcome.SKIPPED, Outcome(results, "A.Same"));
    }

    [TestMethod]
    public void KeepsThePlanAndTheNumberOfChanges()
    {
        var results = ContentModelPackageService.GetOutcomes(Preview(("A.New", ContentModelItemStatus.NEW)), Preview(("A.New", ContentModelItemStatus.UNCHANGED)));

        Assert.AreEqual(ContentModelItemStatus.NEW, results[0].Planned);
        Assert.AreEqual(1, results[0].ChangeCount);
        Assert.AreEqual(TYPE, results[0].Kind);
    }
}
