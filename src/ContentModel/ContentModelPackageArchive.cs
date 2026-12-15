using System.IO.Compression;
using System.Text.Json;

using static XperienceCommunity.AdminExtensions.ContentModelConstants;

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Writes and safely reads content model packages:
/// <code>
/// manifest.json
/// repository/repository.config
/// repository/@global/&lt;object type&gt;/&lt;object&gt;.xml
/// </code>
/// </summary>
internal static class ContentModelPackageArchive
{
    private const int MAX_ENTRIES = 5000;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Zips the manifest and the repository folder (without lock files).</summary>
    public static byte[] Create(ContentModelManifest manifest, string repositoryPath)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = archive.CreateEntry(MANIFEST_FILE, CompressionLevel.Optimal);
            using (var writer = manifestEntry.Open())
            {
                JsonSerializer.Serialize(writer, manifest, JsonOptions);
            }

            foreach (string file in Directory.EnumerateFiles(repositoryPath, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string relative = Path.GetRelativePath(repositoryPath, file).Replace('\\', '/');
                if (relative.StartsWith(LOCK_FOLDER + "/", StringComparison.Ordinal))
                {
                    continue;
                }

                archive.CreateEntryFromFile(file, $"{REPOSITORY_FOLDER}/{relative}", CompressionLevel.Optimal);
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Validates every entry of the package and extracts the repository into <paramref name="destination"/>.
    /// Nothing outside <c>manifest.json</c> and the allowed object type folders is accepted.
    /// </summary>
    /// <returns>The manifest, or null with errors when the package is rejected.</returns>
    public static ContentModelManifest? Extract(byte[] package, string destination, long maxUncompressedBytes, List<string> errors)
    {
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            errors.Add("The file isn't a valid .zip package.");
            return null;
        }

        using (archive)
        {
            var files = archive.Entries.Where(e => !e.FullName.EndsWith('/')).ToList();
            if (files.Count > MAX_ENTRIES)
            {
                errors.Add($"The package has more than {MAX_ENTRIES} files.");
                return null;
            }

            if (files.Sum(e => e.Length) > maxUncompressedBytes)
            {
                errors.Add("The package is too large once uncompressed.");
                return null;
            }

            var rejected = files.Where(e => !IsAllowedEntry(e.FullName)).Select(e => e.FullName).ToList();
            if (rejected.Count > 0)
            {
                errors.Add("The package contains files that aren't part of a content model, so it was rejected: "
                    + string.Join(", ", rejected.Take(10)) + (rejected.Count > 10 ? $" and {rejected.Count - 10} more" : string.Empty) + ".");
                return null;
            }

            var manifestEntry = files.Find(e => e.FullName == MANIFEST_FILE);
            if (manifestEntry is null)
            {
                errors.Add($"The package has no {MANIFEST_FILE}. Only packages exported from the Export page (Content types application) are supported.");
                return null;
            }

            ContentModelManifest? manifest;
            try
            {
                using var manifestStream = manifestEntry.Open();
                manifest = JsonSerializer.Deserialize<ContentModelManifest>(manifestStream, JsonOptions);
            }
            catch (JsonException ex)
            {
                errors.Add($"{MANIFEST_FILE} can't be read: {ex.Message}");
                return null;
            }

            if (manifest is null)
            {
                errors.Add($"{MANIFEST_FILE} is empty.");
                return null;
            }

            string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
            foreach (var entry in files.Where(e => e.FullName.StartsWith(REPOSITORY_FOLDER + "/", StringComparison.Ordinal)))
            {
                string relative = entry.FullName[(REPOSITORY_FOLDER.Length + 1)..];
                string path = Path.GetFullPath(Path.Combine(destination, relative));
                if (!path.StartsWith(root, StringComparison.Ordinal))
                {
                    errors.Add($"Invalid path in the package: {entry.FullName}");
                    return null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, overwrite: false);
            }

            return manifest;
        }
    }

    private static bool IsAllowedEntry(string fullName)
    {
        if (fullName == MANIFEST_FILE || fullName == $"{REPOSITORY_FOLDER}/{CONFIG_FILE}")
        {
            return true;
        }

        if (fullName.Contains('\\') || fullName.Contains(':') || fullName.StartsWith('/'))
        {
            return false;
        }

        // repository/@global/<object type>/<file>.xml
        string[] segments = fullName.Split('/');
        return segments.Length == 4
            && segments[0] == REPOSITORY_FOLDER
            && segments[1] == GLOBAL_FOLDER
            && AllowedObjectTypes.Contains(segments[2])
            && segments[3].EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            && segments[3] is not ("." or "..")
            && !segments[3].StartsWith("..", StringComparison.Ordinal);
    }
}
