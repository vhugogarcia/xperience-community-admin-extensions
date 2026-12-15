using System.Reflection;
using System.Security.Cryptography;

using CMS.Base;
using CMS.ContinuousIntegration;
using CMS.Core;
using CMS.DataEngine;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

using static XperienceCommunity.AdminExtensions.ContentModelConstants;

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Exports content types to a package and imports packages, using Kentico's Continuous Deployment engine
/// (<see cref="FileSystemCDRepositoryManager"/>) with a configuration limited to the content model.
/// Imports always use the <c>CreateUpdate</c> restore mode and never restore content items.
/// </summary>
public sealed class ContentModelPackageService
{
    // Kentico's store/restore jobs are global, and a preview must not run during an import: one operation at a time.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly IOptions<AdminExtensionsOptions> options;
    private readonly IEventLogService eventLogService;
    private readonly IInfoProvider<ChannelInfo> channelInfoProvider;
    private readonly IInfoProvider<TaxonomyInfo> taxonomyInfoProvider;
    private readonly IHttpContextAccessor httpContextAccessor;

    public ContentModelPackageService(
        IOptions<AdminExtensionsOptions> options,
        IEventLogService eventLogService,
        IInfoProvider<ChannelInfo> channelInfoProvider,
        IInfoProvider<TaxonomyInfo> taxonomyInfoProvider,
        IHttpContextAccessor httpContextAccessor)
    {
        this.options = options;
        this.eventLogService = eventLogService;
        this.channelInfoProvider = channelInfoProvider;
        this.taxonomyInfoProvider = taxonomyInfoProvider;
        this.httpContextAccessor = httpContextAccessor;
    }

    /// <summary>Xperience version of this instance (major.minor.patch).</summary>
    public static string XperienceVersion => CMSVersion.Version.ToString(3);

    private static string ExtensionVersion =>
        typeof(ContentModelPackageService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(ContentModelPackageService).Assembly.GetName().Version?.ToString(3)
        ?? string.Empty;

    /// <summary>
    /// Exports the selected content types (and, optionally, the reusable field schemas and bindings) to a package.
    /// </summary>
    public async Task<ContentModelExportResult> Export(ContentModelExportArguments arguments, string? userName, CancellationToken cancellationToken)
    {
        var result = new ContentModelExportResult();
        if (!options.Value.ContentModel.ExportEnabled)
        {
            result.Errors.Add("Export is disabled on this instance.");
            return result;
        }

        var selected = arguments.ContentTypes.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (selected.Count == 0 && !arguments.Options.ReusableFieldSchemas)
        {
            result.Errors.Add("Select at least one content type, or include the reusable field schemas.");
            return result;
        }

        var existing = (await DataClassInfoProvider.GetClasses()
                .WhereEquals(nameof(DataClassInfo.ClassType), ClassType.CONTENT_TYPE)
                .WhereIn(nameof(DataClassInfo.ClassName), selected)
                .Columns(nameof(DataClassInfo.ClassName))
                .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken))
            .Select(c => c.ClassName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = selected.Where(n => !existing.Contains(n)).ToList();
        if (unknown.Count > 0)
        {
            result.Errors.Add($"These content types don't exist: {string.Join(", ", unknown)}.");
            return result;
        }

        if (!await Gate.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            result.Errors.Add("Another content model export or import is running. Try again in a moment.");
            return result;
        }

        string workFolder = CreateWorkFolder();
        try
        {
            string repositoryPath = Path.Combine(workFolder, REPOSITORY_FOLDER);
            var exportOptions = arguments.Options;

            // The schemas are always stored so they can be named in warnings, and dropped afterwards when not exported.
            var store = Store(repositoryPath, RepositoryConfigBuilder.Build(selected, includeSchemas: true,
                exportOptions.ChannelBindings, exportOptions.AllowedChildTypes), cancellationToken);
            if (!store.Success)
            {
                result.Errors.AddRange(store.Errors.DefaultIfEmpty("The content types couldn't be stored. See the event log."));
                return result;
            }

            var repository = ContentModelRepository.Load(repositoryPath);
            RemoveOutOfScopeFiles(repositoryPath, repository, selected, exportOptions.ReusableFieldSchemas);

            var missing = selected.Where(n => repository.FindContentType(n) is null).ToList();
            if (missing.Count > 0)
            {
                result.Errors.Add($"These content types weren't exported: {string.Join(", ", missing)}.");
                return result;
            }

            if (exportOptions.ReusableFieldSchemas && repository.CommonData is null)
            {
                result.Errors.Add("The reusable field schemas couldn't be exported.");
                return result;
            }

            result.Warnings.AddRange(store.Warnings);
            result.Warnings.AddRange(GetExportWarnings(repository, exportOptions));

            var manifest = new ContentModelManifest
            {
                PackageFormat = PACKAGE_FORMAT,
                CreatedUtc = DateTime.UtcNow,
                CreatedBy = userName,
                SourceHost = httpContextAccessor.HttpContext?.Request.Host.Host,
                XperienceVersion = XperienceVersion,
                ExtensionVersion = ExtensionVersion,
                Options = exportOptions,
                ContentTypes = repository.ContentTypes
                    .OrderBy(t => t.ClassName, StringComparer.OrdinalIgnoreCase)
                    .Select(t => new ContentModelManifestContentType
                    {
                        CodeName = t.ClassName,
                        Guid = t.Guid,
                        DisplayName = t.DisplayName,
                        Type = t.ContentTypeType,
                        FieldCount = t.Fields.Count(f => !f.IsSystem),
                    })
                    .ToList(),
                ReusableFieldSchemas = exportOptions.ReusableFieldSchemas && repository.CommonData is not null
                    ? repository.CommonData.Schemas.Select(s => new ContentModelManifestSchema { Name = s.Name, Guid = s.Guid }).ToList()
                    : [],
            };

            result.PackageBase64 = Convert.ToBase64String(ContentModelPackageArchive.Create(manifest, repositoryPath));
            result.FileName = manifest.ContentTypes.Count == 0
                ? $"content-model-{manifest.CreatedUtc:yyyyMMdd-HHmm}-schemas.zip"
                : $"content-model-{manifest.CreatedUtc:yyyyMMdd-HHmm}-{manifest.ContentTypes.Count}-types.zip";
            result.Manifest = manifest;
            result.Success = true;

            string schemas = string.Join(", ", manifest.ReusableFieldSchemas.Select(s => s.Name));
            string exported = manifest.ContentTypes.Count == 0
                ? $"the reusable field schemas ({schemas})"
                : string.Join(", ", manifest.ContentTypes.Select(t => t.CodeName));
            if (manifest.ContentTypes.Count > 0 && manifest.ReusableFieldSchemas.Count > 0)
            {
                exported += $" with the reusable field schemas ({schemas})";
            }

            eventLogService.LogInformation(EVENT_SOURCE, "EXPORT", $"{userName} exported {exported}.");

            return result;
        }
        finally
        {
            DeleteWorkFolder(workFolder);
            Gate.Release();
        }
    }

    /// <summary>
    /// Compares a package with this instance without changing anything.
    /// </summary>
    public async Task<ContentModelPreview> Preview(ContentModelImportArguments arguments, CancellationToken cancellationToken)
    {
        if (!await Gate.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            return Failed("Another content model export or import is running. Try again in a moment.");
        }

        string workFolder = CreateWorkFolder();
        try
        {
            return Prepare(arguments, workFolder, cancellationToken).Preview;
        }
        finally
        {
            DeleteWorkFolder(workFolder);
            Gate.Release();
        }
    }

    /// <summary>
    /// Imports a package: compares it with this instance again, checks that every data loss was confirmed,
    /// restores only the new and changed objects with the <c>CreateUpdate</c> mode, and verifies the result.
    /// </summary>
    public async Task<ContentModelImportResult> Import(ContentModelImportArguments arguments, string? userName, CancellationToken cancellationToken)
    {
        var result = new ContentModelImportResult { StartedUtc = DateTime.UtcNow };
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        void Log(string level, string message) => result.Log.Add(new ContentModelLogEntry { Level = level, Message = message });

        if (!await Gate.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            result.Errors.Add("Another content model export or import is running. Try again in a moment.");
            return result;
        }

        string workFolder = CreateWorkFolder();
        try
        {
            Log(ContentModelLogLevel.INFO, $"Import of {(string.IsNullOrEmpty(arguments.FileName) ? "a package" : arguments.FileName)} started" +
                (string.IsNullOrEmpty(userName) ? "." : $" by {userName}."));

            var prepared = Prepare(arguments, workFolder, cancellationToken);
            var preview = prepared.Preview;
            result.Preview = preview;

            if (!preview.CanApply || prepared.Package is null || prepared.Diff is null || prepared.Manifest is null)
            {
                result.Errors.AddRange(preview.Errors.DefaultIfEmpty("There is nothing to import."));
                result.Errors.ForEach(e => Log(ContentModelLogLevel.ERROR, e));
                return result;
            }

            Log(ContentModelLogLevel.INFO, $"Package SHA-256 {preview.PackageHash}, exported {prepared.Manifest.CreatedUtc:u} from Xperience {prepared.Manifest.XperienceVersion}.");
            Log(ContentModelLogLevel.INFO, $"Compared with this instance: {preview.NewCount} new, {preview.ChangedCount} changed, {preview.UnchangedCount} unchanged (skipped).");
            preview.Warnings.ForEach(w => Log(ContentModelLogLevel.WARNING, w));

            var acknowledged = arguments.AcknowledgedDataLoss.ToHashSet(StringComparer.Ordinal);
            var unconfirmed = preview.DataLoss.Where(c => c.DataLossKey is null || !acknowledged.Contains(c.DataLossKey)).ToList();
            if (unconfirmed.Count > 0)
            {
                result.Errors.Add("The import deletes data that wasn't confirmed (this instance may have changed since the preview). " +
                    "Preview the package again and confirm the data loss.");
                Log(ContentModelLogLevel.ERROR, result.Errors[^1]);
                return result;
            }

            if (preview.DataLoss.Count > 0)
            {
                Log(ContentModelLogLevel.WARNING, $"Data loss confirmed for {preview.DataLoss.Count} change(s): " +
                    string.Join("; ", preview.DataLoss.Select(d => $"{d.Owner}: {d.Target} {d.Name}")) + ".");
            }

            // Only new and changed objects are restored; identical ones are never touched.
            string restorePath = Path.Combine(workFolder, "restore");
            int fileCount = CopyRepository(prepared.PackagePath, restorePath, prepared.Diff.UnchangedFiles);
            Log(ContentModelLogLevel.INFO, $"Restoring {fileCount} file(s) with the CreateUpdate mode ({prepared.Diff.UnchangedFiles.Count} unchanged file(s) skipped).");

            var manifestOptions = prepared.Manifest.Options;
            var restore = Restore(restorePath, RepositoryConfigBuilder.Build(
                prepared.Package.ContentTypes.Select(t => t.ClassName),
                includeSchemas: prepared.Package.CommonData is not null,
                manifestOptions.ChannelBindings,
                manifestOptions.AllowedChildTypes), cancellationToken);

            result.Log.AddRange(restore.Log);
            result.Warnings.AddRange(restore.Warnings);
            result.Errors.AddRange(restore.Errors.Select(RestoreErrorFormatter.Summarize));
            result.Success = restore.Success;
            restore.Warnings.ForEach(w => Log(ContentModelLogLevel.WARNING, w));
            result.Errors.ForEach(e => Log(ContentModelLogLevel.ERROR, e));
            Log(result.Success ? ContentModelLogLevel.INFO : ContentModelLogLevel.ERROR,
                result.Success ? "Restore finished." : "Restore failed. The full error is in the Event log.");

            // Verify: compare again, also after a failure, to tell which objects were imported.
            Log(ContentModelLogLevel.INFO, "Comparing this instance with the package again.");
            var after = Compare(prepared.Package, prepared.Manifest, Path.Combine(workFolder, "verify"), cancellationToken);
            result.Items = GetOutcomes(preview, after?.Preview);
            var pending = after?.Preview.Items.Where(i => i.Status != ContentModelItemStatus.UNCHANGED).ToList();
            result.Verified = result.Success && pending is { Count: 0 };
            if (result.Success && !result.Verified)
            {
                result.Warnings.Add(pending is null
                    ? "The result couldn't be verified."
                    : "After the import these objects still differ from the package: " + string.Join(", ", pending.Select(i => i.Name)) + ".");
                Log(ContentModelLogLevel.WARNING, result.Warnings[^1]);
            }
            else if (result.Verified)
            {
                Log(ContentModelLogLevel.INFO, "Verified: this instance matches the package.");
            }

            foreach (var item in result.Items.Where(i => i.Outcome != ContentModelImportOutcome.SKIPPED))
            {
                Log(item.Outcome == ContentModelImportOutcome.FAILED ? ContentModelLogLevel.ERROR : ContentModelLogLevel.INFO,
                    $"{item.Kind} '{item.Name}': {OutcomeText(item.Outcome)}.");
            }

            string summary = Summarize(preview, prepared.Manifest, userName, result.Success);
            if (result.Success)
            {
                eventLogService.LogInformation(EVENT_SOURCE, "IMPORT", summary);
            }
            else
            {
                // The full restore errors (with stack traces) go to the Event log; the page shows a summary.
                eventLogService.LogError(EVENT_SOURCE, "IMPORT", summary + Environment.NewLine + string.Join(Environment.NewLine, restore.Errors));
            }

            return result;
        }
        catch (Exception ex)
        {
            eventLogService.LogException(EVENT_SOURCE, "IMPORT", ex);
            result.Success = false;
            result.Errors.Add($"The import failed: {ex.Message}");
            Log(ContentModelLogLevel.ERROR, result.Errors[^1]);
            return result;
        }
        finally
        {
            DeleteWorkFolder(workFolder);
            Gate.Release();
            result.DurationMs = stopwatch.ElapsedMilliseconds;
            Log(ContentModelLogLevel.INFO, $"Finished in {stopwatch.Elapsed.TotalSeconds:0.0} s.");
        }
    }

    /// <summary>
    /// What happened to each object: an object the import had to create or change is imported when it matches the package afterwards.
    /// </summary>
    internal static List<ContentModelImportItemResult> GetOutcomes(ContentModelPreview before, ContentModelPreview? after)
    {
        var afterStatus = after?.Items.ToDictionary(i => $"{i.Kind}|{i.Name}", i => i.Status, StringComparer.OrdinalIgnoreCase);

        return [.. before.Items.Select(item =>
        {
            string outcome;
            if (item.Status == ContentModelItemStatus.UNCHANGED)
            {
                outcome = ContentModelImportOutcome.SKIPPED;
            }
            else if (afterStatus is null || !afterStatus.TryGetValue($"{item.Kind}|{item.Name}", out string? status))
            {
                outcome = ContentModelImportOutcome.NOT_VERIFIED;
            }
            else if (status == ContentModelItemStatus.UNCHANGED)
            {
                outcome = item.Status == ContentModelItemStatus.NEW ? ContentModelImportOutcome.CREATED : ContentModelImportOutcome.UPDATED;
            }
            else
            {
                outcome = ContentModelImportOutcome.FAILED;
            }

            return new ContentModelImportItemResult
            {
                Kind = item.Kind,
                Name = item.Name,
                DisplayName = item.DisplayName,
                ContentTypeType = item.ContentTypeType,
                Planned = item.Status,
                Outcome = outcome,
                ChangeCount = item.Changes.Count,
            };
        })];
    }

    private static string OutcomeText(string outcome) => outcome switch
    {
        ContentModelImportOutcome.CREATED => "created",
        ContentModelImportOutcome.UPDATED => "updated",
        ContentModelImportOutcome.FAILED => "not imported",
        ContentModelImportOutcome.NOT_VERIFIED => "imported, not verified",
        _ => "skipped (unchanged)",
    };

    private sealed record PreparedImport(
        ContentModelPreview Preview,
        ContentModelManifest? Manifest = null,
        ContentModelRepository? Package = null,
        string PackagePath = "",
        ContentModelDiff? Diff = null);

    // The validation checks of a package, in the order they run.
    private const string CHECK_FILE = "Readable file within the size limit";
    private const string CHECK_ARCHIVE = "Zip package with a manifest";
    private const string CHECK_FORMAT = "Supported package format";
    private const string CHECK_VERSION = "Same Xperience version as this instance";
    private const string CHECK_CONTENTS = "Only content types and reusable field schemas";
    private const string CHECK_MANIFEST = "Contents match the manifest";
    private const string CHECK_COMPARISON = "Compared with this instance";

    private static readonly string[] CheckNames =
        [CHECK_FILE, CHECK_ARCHIVE, CHECK_FORMAT, CHECK_VERSION, CHECK_CONTENTS, CHECK_MANIFEST, CHECK_COMPARISON];

    /// <summary>Validates and extracts the package, then compares it with a snapshot of this instance.</summary>
    private PreparedImport Prepare(ContentModelImportArguments arguments, string workFolder, CancellationToken cancellationToken)
    {
        var checks = CheckNames.Select(name => new ContentModelCheck { Name = name }).ToList();
        void Mark(string name, string status, string? detail = null)
        {
            var check = checks.First(c => c.Name == name);
            check.Status = status;
            check.Detail = detail;
        }

        PreparedImport Stop(ContentModelPreview stopped, string check)
        {
            Mark(check, ContentModelCheckStatus.FAILED, string.Join(" ", stopped.Errors));
            stopped.Checks = checks;
            return new(stopped);
        }

        var contentModelOptions = options.Value.ContentModel;
        if (!contentModelOptions.ImportEnabled)
        {
            return new(Failed("Import is disabled on this instance."));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(arguments.PackageBase64 ?? string.Empty);
        }
        catch (FormatException)
        {
            return Stop(Failed("The package couldn't be read."), CHECK_FILE);
        }

        long maxBytes = contentModelOptions.MaxPackageSizeMB * 1024L * 1024L;
        if (bytes.Length == 0 || bytes.Length > maxBytes)
        {
            return Stop(Failed(bytes.Length == 0
                ? "The package is empty."
                : $"The package is larger than {contentModelOptions.MaxPackageSizeMB} MB."), CHECK_FILE);
        }

        Mark(CHECK_FILE, ContentModelCheckStatus.PASSED, $"{FormatSize(bytes.Length)} of {contentModelOptions.MaxPackageSizeMB} MB.");

        var errors = new List<string>();
        string packagePath = Path.Combine(workFolder, "package");
        Directory.CreateDirectory(packagePath);
        var manifest = ContentModelPackageArchive.Extract(bytes, packagePath, maxBytes * 20, errors);
        if (manifest is null)
        {
            return Stop(Failed([.. errors]), CHECK_ARCHIVE);
        }

        Mark(CHECK_ARCHIVE, ContentModelCheckStatus.PASSED,
            $"Exported {manifest.CreatedUtc:yyyy-MM-dd HH:mm} UTC" +
            (string.IsNullOrEmpty(manifest.CreatedBy) ? string.Empty : $" by {manifest.CreatedBy}") +
            (string.IsNullOrEmpty(manifest.SourceHost) ? string.Empty : $" on {manifest.SourceHost}") + ".");

        var preview = new ContentModelPreview
        {
            Manifest = manifest,
            TargetXperienceVersion = XperienceVersion,
            PackageHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
        };

        if (manifest.PackageFormat != PACKAGE_FORMAT)
        {
            preview.Errors.Add($"Unsupported package format {manifest.PackageFormat}. Update the admin extensions package on this instance.");
            return Stop(preview, CHECK_FORMAT);
        }

        Mark(CHECK_FORMAT, ContentModelCheckStatus.PASSED, $"Format {manifest.PackageFormat}" +
            (string.IsNullOrEmpty(manifest.ExtensionVersion) ? "." : $", created by admin extensions {manifest.ExtensionVersion}."));

        if (!string.Equals(manifest.XperienceVersion, XperienceVersion, StringComparison.Ordinal))
        {
            preview.Errors.Add($"The package was exported from Xperience {manifest.XperienceVersion}, but this instance runs {XperienceVersion}. " +
                "Both instances must run the same version: update the older one and export the package again.");
            return Stop(preview, CHECK_VERSION);
        }

        Mark(CHECK_VERSION, ContentModelCheckStatus.PASSED, $"Xperience {XperienceVersion}.");

        var package = ContentModelRepository.Load(packagePath);
        if (package.UnexpectedFiles.Count > 0)
        {
            preview.Errors.Add("The package contains objects that aren't part of a content model: " + string.Join(", ", package.UnexpectedFiles) + ".");
            return Stop(preview, CHECK_CONTENTS);
        }

        if (package.ContentTypes.Count == 0 && package.CommonData is null)
        {
            preview.Errors.Add("The package contains no content types and no reusable field schemas.");
            return Stop(preview, CHECK_CONTENTS);
        }

        Mark(CHECK_CONTENTS, ContentModelCheckStatus.PASSED,
            $"{package.ContentTypes.Count} content type(s)" + (package.CommonData is null ? ", no reusable field schemas." : ", reusable field schemas."));

        var listed = manifest.ContentTypes.Select(t => t.CodeName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (listed.SetEquals(package.ContentTypes.Select(t => t.ClassName)))
        {
            Mark(CHECK_MANIFEST, ContentModelCheckStatus.PASSED);
        }
        else
        {
            const string MISMATCH = "The content types in the package don't match its manifest. The package may have been edited by hand.";
            preview.Warnings.Add(MISMATCH);
            Mark(CHECK_MANIFEST, ContentModelCheckStatus.WARNING, MISMATCH);
        }

        var diff = Compare(package, manifest, Path.Combine(workFolder, "target"), cancellationToken);
        if (diff is null)
        {
            preview.Errors.Add("This instance's content model couldn't be read for the comparison. See the event log.");
            return Stop(preview, CHECK_COMPARISON);
        }

        diff.Preview.Manifest = manifest;
        diff.Preview.TargetXperienceVersion = preview.TargetXperienceVersion;
        diff.Preview.PackageHash = preview.PackageHash;
        diff.Preview.Warnings.InsertRange(0, preview.Warnings);
        diff.Preview.CanApply = diff.Preview.CanApply && diff.Preview.Errors.Count == 0;

        int blocking = diff.Preview.Errors.Count;
        Mark(CHECK_COMPARISON,
            blocking > 0 ? ContentModelCheckStatus.FAILED : ContentModelCheckStatus.PASSED,
            $"{diff.Preview.NewCount} new, {diff.Preview.ChangedCount} changed, {diff.Preview.UnchangedCount} unchanged." +
            (blocking > 0 ? $" {blocking} problem(s) block the import: see the review." : string.Empty));
        diff.Preview.Checks = checks;

        return new(diff.Preview, manifest, package, packagePath, diff);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.#} MB",
    };

    /// <summary>Stores the package's scope from this instance and compares it with the package.</summary>
    private ContentModelDiff? Compare(ContentModelRepository package, ContentModelManifest manifest, string targetPath, CancellationToken cancellationToken)
    {
        // The schemas are always stored from the target, so schema names and references can be resolved.
        var store = Store(targetPath, RepositoryConfigBuilder.Build(
            package.ContentTypes.Select(t => t.ClassName),
            includeSchemas: true,
            manifest.Options.ChannelBindings,
            manifest.Options.AllowedChildTypes), cancellationToken);
        if (!store.Success)
        {
            eventLogService.LogError(EVENT_SOURCE, "COMPARE", string.Join(Environment.NewLine, store.Errors.Concat(store.Log.Select(l => l.Message))));
            return null;
        }

        var target = ContentModelRepository.Load(targetPath);
        return new ContentModelDiffer(package, target, manifest.Options, new DatabaseLookup(channelInfoProvider, taxonomyInfoProvider)).Compare();
    }

    private IEnumerable<string> GetExportWarnings(ContentModelRepository repository, ContentModelExportOptions exportOptions)
    {
        var selectedGuids = repository.ContentTypes.Select(t => t.Guid).ToHashSet();

        if (!exportOptions.ReusableFieldSchemas)
        {
            var schemaNames = repository.ContentTypes.SelectMany(t => t.SchemaReferences).Distinct()
                .Select(g => repository.CommonData?.FindSchema(g)?.Name ?? g.ToString())
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (schemaNames.Count > 0)
            {
                yield return $"The selected content types use reusable field schemas ({string.Join(", ", schemaNames)}) that aren't in the package. " +
                    "They must already exist, identical, on the target instance.";
            }
        }

        var referencedTypes = repository.ContentTypes
            .SelectMany(t => t.Fields.SelectMany(f => ContentModelDiffer.ReadGuids(f, "settings.AllowedContentItemTypeIdentifiers")))
            .Where(g => !selectedGuids.Contains(g))
            .Distinct()
            .Select(g => DataClassInfoProvider.GetDataClassInfo(g)?.ClassName ?? g.ToString())
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (referencedTypes.Count > 0)
        {
            yield return $"Reference fields allow content types that aren't in the package ({string.Join(", ", referencedTypes)}). " +
                "They must already exist on the target instance.";
        }

        var taxonomyGuids = repository.ContentTypes
            .SelectMany(t => t.Fields.SelectMany(f => ContentModelDiffer.ReadGuids(f, "settings.TaxonomyGroup")))
            .Distinct()
            .ToList();
        if (taxonomyGuids.Count > 0)
        {
            var taxonomies = taxonomyInfoProvider.Get()
                .WhereIn(nameof(TaxonomyInfo.TaxonomyGUID), taxonomyGuids)
                .Columns(nameof(TaxonomyInfo.TaxonomyName))
                .GetEnumerableTypedResult()
                .Select(t => t.TaxonomyName)
                .Order(StringComparer.OrdinalIgnoreCase);
            yield return $"Taxonomy fields use taxonomies ({string.Join(", ", taxonomies)}) that aren't exported. They must already exist on the target instance.";
        }

        if (exportOptions.AllowedChildTypes && repository.ContentTypes.Exists(t => t.ContentTypeType == ClassContentTypeType.WEBSITE))
        {
            yield return "Allowed child content types are exported only between the selected content types.";
        }
    }

    /// <summary>
    /// Deletes files the store produced outside the selection (a code name filter is a pattern, so it can match more),
    /// and the schemas when they aren't exported.
    /// </summary>
    private static void RemoveOutOfScopeFiles(string repositoryPath, ContentModelRepository repository, List<string> selected, bool keepSchemas)
    {
        var scope = selected.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var contentType in repository.ContentTypes.Where(t => !scope.Contains(t.ClassName)).ToList())
        {
            File.Delete(Path.Combine(repositoryPath, contentType.RelativePath));
            repository.ContentTypes.Remove(contentType);
        }

        foreach (var bindings in new[] { repository.ChannelBindings, repository.AllowedChildBindings })
        {
            foreach (var binding in bindings.Where(b => !scope.Contains(b.ParentCodeName)).ToList())
            {
                File.Delete(Path.Combine(repositoryPath, binding.RelativePath));
                bindings.Remove(binding);
            }
        }

        if (!keepSchemas && repository.CommonData is not null)
        {
            File.Delete(Path.Combine(repositoryPath, repository.CommonData.RelativePath));
        }

        foreach (string file in repository.UnexpectedFiles)
        {
            File.Delete(Path.Combine(repositoryPath, file));
        }

        string lockFolder = Path.Combine(repositoryPath, LOCK_FOLDER);
        if (Directory.Exists(lockFolder))
        {
            Directory.Delete(lockFolder, recursive: true);
        }
    }

    private static int CopyRepository(string source, string destination, HashSet<string> skip)
    {
        int count = 0;
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (skip.Contains(relative) || relative.Equals(CONFIG_FILE, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string path = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
            count++;
        }

        return count;
    }

    private sealed record RepositoryRun(bool Success, List<string> Errors, List<string> Warnings, List<ContentModelLogEntry> Log);

    private static RepositoryRun Store(string repositoryPath, string configuration, CancellationToken cancellationToken) =>
        Run(repositoryPath, configuration, (path, log) => FileSystemCDRepositoryManager.StoreAll(path, log, cancellationToken));

    private static RepositoryRun Restore(string repositoryPath, string configuration, CancellationToken cancellationToken) =>
        Run(repositoryPath, configuration, (path, log) => FileSystemCDRepositoryManager.Restore(path, log, cancellationToken));

    private static RepositoryRun Run(string repositoryPath, string configuration, Func<string, Action<LogItem>, RepositoryActionResult> action)
    {
        // The repository.config must be in the repository root before Kentico reads it.
        Directory.CreateDirectory(repositoryPath);
        File.WriteAllText(Path.Combine(repositoryPath, CONFIG_FILE), configuration);

        var log = new List<ContentModelLogEntry>();
        try
        {
            var result = action(repositoryPath, item => log.Add(new ContentModelLogEntry
            {
                Level = item.Type switch
                {
                    LogItemTypeEnum.Error => ContentModelLogLevel.ERROR,
                    LogItemTypeEnum.Warning => ContentModelLogLevel.WARNING,
                    _ => ContentModelLogLevel.INFO,
                },
                Message = item.Message,
            }));

            return new RepositoryRun(
                result.Success,
                result.Errors?.ToList() ?? [],
                result.Warnings?.ToList() ?? [],
                log);
        }
        catch (Exception ex) when (ex is RepositoryConfigurationException or IOException or InvalidOperationException)
        {
            return new RepositoryRun(false, [ex.Message], [], log);
        }
    }

    private static string Summarize(ContentModelPreview preview, ContentModelManifest manifest, string? userName, bool success)
    {
        var changed = preview.Items.Where(i => i.Status is ContentModelItemStatus.NEW or ContentModelItemStatus.CHANGED)
            .Select(i => $"{i.Name} ({i.Status.ToLowerInvariant()})");
        return $"{userName} {(success ? "imported" : "failed to import")} a content model package " +
            $"(exported {manifest.CreatedUtc:u} by {manifest.CreatedBy} on {manifest.SourceHost}, SHA-256 {preview.PackageHash}). " +
            $"Objects: {string.Join(", ", changed)}. Confirmed data loss: {preview.DataLoss.Count}.";
    }

    private static ContentModelPreview Failed(params string[] errors) => new()
    {
        TargetXperienceVersion = XperienceVersion,
        Errors = [.. errors],
    };

    private static string CreateWorkFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "xperiencecommunity-content-model", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void DeleteWorkFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp folder is harmless.
        }
        catch (UnauthorizedAccessException)
        {
            // A leftover temp folder is harmless.
        }
    }

    private sealed class DatabaseLookup : IContentModelLookup
    {
        private readonly IInfoProvider<ChannelInfo> channelInfoProvider;
        private readonly IInfoProvider<TaxonomyInfo> taxonomyInfoProvider;

        public DatabaseLookup(IInfoProvider<ChannelInfo> channelInfoProvider, IInfoProvider<TaxonomyInfo> taxonomyInfoProvider)
        {
            this.channelInfoProvider = channelInfoProvider;
            this.taxonomyInfoProvider = taxonomyInfoProvider;
        }

        public string? GetClassNameByGuid(Guid guid) => DataClassInfoProvider.GetDataClassInfo(guid)?.ClassName;

        public bool ChannelExists(string channelName) =>
            channelInfoProvider.Get().WhereEquals(nameof(ChannelInfo.ChannelName), channelName).TopN(1).GetEnumerableTypedResult().Any();

        public bool TaxonomyExists(Guid guid) =>
            taxonomyInfoProvider.Get().WhereEquals(nameof(TaxonomyInfo.TaxonomyGUID), guid).TopN(1).GetEnumerableTypedResult().Any();
    }
}
