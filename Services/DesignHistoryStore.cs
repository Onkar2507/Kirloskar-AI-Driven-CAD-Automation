using System.Text.Json;
using CADAutomation.Models;

namespace CADAutomation.Services;

public static class DesignInputModes
{
    public const string Manual = "Manual";
    public const string NaturalLanguage = "Natural Language";
}

public sealed record DesignArtifactPaths(string Stl, string Brep, string Dxf);

public sealed record DesignMetadata(
    int SchemaVersion,
    string DesignId,
    string DesignName,
    DateTimeOffset CreatedAtUtc,
    string InputMode,
    string? OriginalNaturalLanguagePrompt,
    BracketParameters Parameters,
    double VolumeMm3,
    double MassGrams,
    int HoleCount,
    DesignArtifactPaths Artifacts);

public sealed record DesignHistoryEntry(
    DesignMetadata Metadata,
    string DesignDirectory,
    string StlPath,
    string BrepPath,
    string DxfPath);

public sealed record DesignHistoryLoadResult(
    IReadOnlyList<DesignHistoryEntry> Entries,
    IReadOnlyList<string> Errors);

public sealed class DesignHistoryStore
{
    public const int CurrentSchemaVersion = 1;
    public const string MetadataFileName = "metadata.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _resultsRoot;

    public DesignHistoryStore(string resultsRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resultsRoot);
        _resultsRoot = Path.GetFullPath(resultsRoot);
    }

    public string CreateStagingDirectory()
    {
        Directory.CreateDirectory(_resultsRoot);
        string stagingDirectory = Path.Combine(_resultsRoot, $".staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        return stagingDirectory;
    }

    public DesignHistoryEntry Publish(string stagingDirectory, DesignMetadata metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentNullException.ThrowIfNull(metadata);

        string staging = Path.GetFullPath(stagingDirectory);
        string resultsRoot = Path.TrimEndingDirectorySeparator(_resultsRoot);
        string? stagingParent = Directory.GetParent(staging)?.FullName;
        if (!string.Equals(
                Path.TrimEndingDirectorySeparator(stagingParent ?? string.Empty),
                resultsRoot,
                PathComparison))
        {
            throw new ArgumentException(
                "The staging directory must be a direct child of the results root.",
                nameof(stagingDirectory));
        }

        if (!Path.GetFileName(staging).StartsWith(".staging-", StringComparison.Ordinal) ||
            !Directory.Exists(staging))
        {
            throw new ArgumentException("The staging directory is not a valid design staging folder.",
                nameof(stagingDirectory));
        }

        ValidateMetadata(metadata);
        string stagingStl = ResolveArtifactPath(staging, metadata.Artifacts.Stl);
        string stagingBrep = ResolveArtifactPath(staging, metadata.Artifacts.Brep);
        string stagingDxf = ResolveArtifactPath(staging, metadata.Artifacts.Dxf);
        string[] missingFiles = new[] { stagingStl, stagingBrep, stagingDxf }
            .Where(path => !File.Exists(path))
            .ToArray();
        if (missingFiles.Length > 0)
        {
            throw new InvalidOperationException(
                $"The design is incomplete and cannot be published. Missing: {string.Join(", ", missingFiles.Select(Path.GetFileName))}.");
        }

        string folderName = $"design-{metadata.CreatedAtUtc.UtcDateTime:yyyyMMddTHHmmssfffZ}-{metadata.DesignId}";
        string finalDirectory = Path.Combine(_resultsRoot, folderName);
        if (Directory.Exists(finalDirectory) || File.Exists(finalDirectory))
            throw new IOException($"A design folder already exists for ID '{metadata.DesignId}'.");

        string metadataPath = Path.Combine(staging, MetadataFileName);
        using (var stream = new FileStream(metadataPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            JsonSerializer.Serialize(stream, metadata, JsonOptions);

        Directory.Move(staging, finalDirectory);
        return CreateEntry(metadata, finalDirectory);
    }

    public DesignHistoryLoadResult LoadHistory()
    {
        if (!Directory.Exists(_resultsRoot))
            return new DesignHistoryLoadResult(Array.Empty<DesignHistoryEntry>(), Array.Empty<string>());

        var entries = new List<DesignHistoryEntry>();
        var errors = new List<string>();
        foreach (string directory in Directory.EnumerateDirectories(_resultsRoot, "design-*", SearchOption.TopDirectoryOnly))
        {
            try
            {
                string metadataPath = Path.Combine(directory, MetadataFileName);
                if (!File.Exists(metadataPath))
                    throw new InvalidDataException($"'{MetadataFileName}' is missing.");

                DesignMetadata? metadata =
                    JsonSerializer.Deserialize<DesignMetadata>(File.ReadAllText(metadataPath), JsonOptions);
                if (metadata is null)
                    throw new InvalidDataException($"'{MetadataFileName}' is empty.");

                ValidateMetadata(metadata);
                if (!Path.GetFileName(directory).EndsWith(metadata.DesignId, StringComparison.Ordinal))
                    throw new InvalidDataException("The design folder name does not match its metadata ID.");

                DesignHistoryEntry entry = CreateEntry(metadata, directory);
                if (!File.Exists(entry.StlPath) || !File.Exists(entry.BrepPath) || !File.Exists(entry.DxfPath))
                    throw new InvalidDataException("One or more design artifacts are missing.");

                entries.Add(entry);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or
                JsonException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                errors.Add($"{Path.GetFileName(directory)}: {exception.Message}");
            }
        }

        entries.Sort((left, right) => right.Metadata.CreatedAtUtc.CompareTo(left.Metadata.CreatedAtUtc));
        return new DesignHistoryLoadResult(entries, errors);
    }

    private static DesignHistoryEntry CreateEntry(DesignMetadata metadata, string directory)
    {
        return new DesignHistoryEntry(
            metadata,
            directory,
            ResolveArtifactPath(directory, metadata.Artifacts.Stl),
            ResolveArtifactPath(directory, metadata.Artifacts.Brep),
            ResolveArtifactPath(directory, metadata.Artifacts.Dxf));
    }

    private static void ValidateMetadata(DesignMetadata metadata)
    {
        if (metadata.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported metadata schema version '{metadata.SchemaVersion}'.");
        if (!Guid.TryParseExact(metadata.DesignId, "N", out _))
            throw new InvalidDataException("The design ID is invalid.");
        if (string.IsNullOrWhiteSpace(metadata.DesignName))
            throw new InvalidDataException("The design name is missing.");
        if (metadata.InputMode is not (DesignInputModes.Manual or DesignInputModes.NaturalLanguage))
            throw new InvalidDataException("The input mode is invalid.");
        if (metadata.Parameters is null || metadata.Artifacts is null)
            throw new InvalidDataException("The parameters or artifact paths are missing.");
        if (metadata.InputMode == DesignInputModes.Manual && metadata.OriginalNaturalLanguagePrompt is not null)
            throw new InvalidDataException("Manual designs cannot contain a natural-language prompt.");
        if (!double.IsFinite(metadata.VolumeMm3) || !double.IsFinite(metadata.MassGrams) || metadata.HoleCount < 0)
            throw new InvalidDataException("The generated design metrics are invalid.");
    }

    private static string ResolveArtifactPath(string designDirectory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new InvalidDataException("An artifact path must be a non-empty relative path.");

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(designDirectory));
        string artifactPath = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!artifactPath.StartsWith(root + Path.DirectorySeparatorChar, PathComparison))
            throw new InvalidDataException("An artifact path escapes its design folder.");

        return artifactPath;
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
