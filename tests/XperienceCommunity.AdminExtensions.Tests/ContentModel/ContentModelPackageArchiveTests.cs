using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace XperienceCommunity.AdminExtensions.Tests.ContentModel;

[TestClass]
public sealed class ContentModelPackageArchiveTests
{
    private const long MAX_SIZE = 10 * 1024 * 1024;

    private readonly List<string> temporaryFolders = [];

    [TestCleanup]
    public void Cleanup()
    {
        foreach (string folder in temporaryFolders.Where(Directory.Exists))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private string NewFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "admin-extensions-tests", Guid.NewGuid().ToString("N"));
        temporaryFolders.Add(folder);
        return folder;
    }

    private static ContentModelManifest Manifest() => new()
    {
        PackageFormat = 1,
        CreatedUtc = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc),
        CreatedBy = "tester",
        XperienceVersion = "31.11.0",
        ContentTypes = [new() { CodeName = "QA.Article", Guid = Guid.NewGuid(), DisplayName = "Article", Type = "Website", FieldCount = 2 }],
        ReusableFieldSchemas = [new() { Name = "QAMeta", Guid = Guid.NewGuid() }],
    };

    /// <summary>Builds a zip from (entry name, content) pairs.</summary>
    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static string ManifestJson() => JsonSerializer.Serialize(Manifest(), ContentModelPackageArchive.JsonOptions);

    private ContentModelManifest? Extract(byte[] package, List<string> errors, long max = MAX_SIZE) =>
        ContentModelPackageArchive.Extract(package, NewFolder(), max, errors);

    [TestMethod]
    public void CreateAndExtract_RoundTripsTheRepository()
    {
        var contentType = TestContentType.Create("QA.Article", "Website", TestField.Text("Title"));
        using var source = new RepositoryBuilder()
            .RawFile("repository.config", "<RepositoryConfiguration Version=\"2\" />")
            .RawFile(".lock/repository.lock", "lock")
            .ContentType(contentType)
            .CommonData(new TestCommonData());

        byte[] package = ContentModelPackageArchive.Create(Manifest(), source.Path);

        string destination = NewFolder();
        var errors = new List<string>();
        var manifest = ContentModelPackageArchive.Extract(package, destination, MAX_SIZE, errors);

        Assert.IsEmpty(errors);
        Assert.IsNotNull(manifest);
        Assert.AreEqual("31.11.0", manifest.XperienceVersion);
        Assert.AreEqual("QA.Article", manifest.ContentTypes.Single().CodeName);
        Assert.IsTrue(File.Exists(Path.Combine(destination, "repository.config")));
        Assert.IsTrue(File.Exists(Path.Combine(destination, "@global", "cms.contenttype", "qa.article.xml")));
        Assert.IsTrue(File.Exists(Path.Combine(destination, "@global", "cms.class", "cms.contentitemcommondata.xml")));
        Assert.IsFalse(Directory.Exists(Path.Combine(destination, ".lock")));

        var loaded = ContentModelRepository.Load(destination);
        Assert.AreEqual(contentType.Guid, loaded.FindContentType("QA.Article")?.Guid);
    }

    [TestMethod]
    public void Create_WritesCamelCaseManifest()
    {
        using var source = new RepositoryBuilder();
        byte[] package = ContentModelPackageArchive.Create(Manifest(), source.Path);

        using var archive = new ZipArchive(new MemoryStream(package));
        using var reader = new StreamReader(archive.GetEntry("manifest.json")!.Open());
        string json = reader.ReadToEnd();

        StringAssert.Contains(json, "\"xperienceVersion\": \"31.11.0\"");
        StringAssert.Contains(json, "\"reusableFieldSchemas\"");
    }

    [TestMethod]
    public void Extract_NotAZip_IsRejected()
    {
        var errors = new List<string>();

        Assert.IsNull(Extract(Encoding.UTF8.GetBytes("not a zip"), errors));
        StringAssert.Contains(errors.Single(), "isn't a valid .zip");
    }

    [TestMethod]
    [DataRow("repository/@global/cms.contentitem/qa.item.xml")]
    [DataRow("repository/@global/cms.webpageitem/home.xml")]
    [DataRow("repository/@global/cms.user/administrator.xml")]
    [DataRow("repository/@global/cms.contenttype/qa.article.dll")]
    [DataRow("repository/@global/cms.contenttype/nested/qa.article.xml")]
    [DataRow("repository/site/cms.contenttype/qa.article.xml")]
    [DataRow("repository/@global/cms.contenttype/../../../evil.xml")]
    [DataRow("repository/@global/cms.contenttype/..evil.xml")]
    [DataRow("../evil.xml")]
    [DataRow("/etc/evil.xml")]
    [DataRow("repository\\@global\\cms.contenttype\\qa.xml")]
    [DataRow("web.config")]
    public void Extract_EntryOutsideTheContentModel_IsRejected(string entry)
    {
        var errors = new List<string>();

        var manifest = Extract(Zip(("manifest.json", ManifestJson()), (entry, "<x />")), errors);

        Assert.IsNull(manifest);
        StringAssert.Contains(errors.Single(), "aren't part of a content model");
    }

    [TestMethod]
    [DataRow("repository/@global/cms.contenttype/qa.article.xml")]
    [DataRow("repository/@global/cms.class/cms.contentitemcommondata.xml")]
    [DataRow("repository/@global/cms.contenttypechannel/qa.article.xml")]
    [DataRow("repository/@global/cms.allowedchildcontenttype/qa.article.xml")]
    [DataRow("repository/repository.config")]
    public void Extract_ContentModelEntry_IsAccepted(string entry)
    {
        var errors = new List<string>();

        var manifest = Extract(Zip(("manifest.json", ManifestJson()), (entry, "<x />")), errors);

        Assert.IsEmpty(errors);
        Assert.IsNotNull(manifest);
    }

    [TestMethod]
    public void Extract_WithoutManifest_IsRejected()
    {
        var errors = new List<string>();

        Assert.IsNull(Extract(Zip(("repository/@global/cms.contenttype/qa.article.xml", "<x />")), errors));
        StringAssert.Contains(errors.Single(), "no manifest.json");
    }

    [TestMethod]
    public void Extract_InvalidManifest_IsRejected()
    {
        var errors = new List<string>();

        Assert.IsNull(Extract(Zip(("manifest.json", "{ not json")), errors));
        StringAssert.Contains(errors.Single(), "can't be read");
    }

    [TestMethod]
    public void Extract_TooLargeOnceUncompressed_IsRejected()
    {
        var errors = new List<string>();
        string big = new('a', 4096);

        Assert.IsNull(Extract(Zip(("manifest.json", ManifestJson()), ("repository/@global/cms.contenttype/qa.xml", big)), errors, max: 1024));
        StringAssert.Contains(errors.Single(), "too large");
    }

    [TestMethod]
    public void Extract_TooManyEntries_IsRejected()
    {
        var entries = Enumerable.Range(0, 5001).Select(i => ($"repository/@global/cms.contenttype/t{i}.xml", "<x />")).ToArray();
        var errors = new List<string>();

        Assert.IsNull(Extract(Zip([("manifest.json", ManifestJson()), .. entries]), errors));
        StringAssert.Contains(errors.Single(), "more than 5000 files");
    }
}
