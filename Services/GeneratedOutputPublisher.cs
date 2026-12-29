namespace CADAutomation.Services;

public static class GeneratedOutputPublisher
{
    private static readonly string[] OwnedFileNames =
    {
        "BracketBody.stl",
        "BracketBody.brep",
        "BracketDrawing.dxf"
    };

    public static string[] Publish(string stagingDirectory, string outputsRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputsRoot);

        string staging = Path.GetFullPath(stagingDirectory);
        string root = Path.GetFullPath(outputsRoot);
        if (string.Equals(
                Path.TrimEndingDirectorySeparator(staging),
                Path.TrimEndingDirectorySeparator(root),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The staging directory must differ from the Outputs directory.",
                nameof(stagingDirectory));
        }

        string[] missingFiles = OwnedFileNames
            .Where(fileName => !File.Exists(Path.Combine(staging, fileName)))
            .ToArray();
        if (missingFiles.Length > 0)
        {
            throw new InvalidOperationException(
                $"Previous outputs cannot be replaced until generation is complete. Missing: {string.Join(", ", missingFiles)}.");
        }

        Directory.CreateDirectory(root);
        string[] publishedPaths = new string[OwnedFileNames.Length];
        for (int index = 0; index < OwnedFileNames.Length; index++)
        {
            string fileName = OwnedFileNames[index];
            string sourcePath = Path.Combine(staging, fileName);
            string destinationPath = Path.Combine(root, fileName);
            if (Directory.Exists(destinationPath))
                throw new IOException($"Cannot replace output file because a directory exists at '{destinationPath}'.");

            File.Move(sourcePath, destinationPath, overwrite: true);
            publishedPaths[index] = destinationPath;
        }

        return publishedPaths;
    }
}
