using CADAutomation.Services;
using CADAutomation.Generators;
using CADAutomation.Models;
using CADAutomation.Validation;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

var extractor = new RuleBasedNlpExtractor();
var passed = 0;
const string CompleteGeminiJson =
    """{"Leg1LengthMm":200,"Leg2LengthMm":120,"WidthMm":60,"ThicknessMm":5,"BendRadiusMm":4,"HoleDiameterMm":10,"HolesPerLeg":3}""";

Test("generated DXF includes millimetre dimensions, title-block metadata, and presentation layers", () =>
{
    string outputPath = Path.Combine(Path.GetTempPath(), $"CADAutomation_{Guid.NewGuid():N}.dxf");
    try
    {
        new DxfDrawingGenerator().Generate(
            new BracketParameters
            {
                Leg1LengthMm = 200,
                Leg2LengthMm = 120,
                WidthMm = 60,
                ThicknessMm = 5,
                BendRadiusMm = 4,
                HoleDiameterMm = 10,
                HolesPerLeg = 3
            },
            123.45,
            outputPath);

        string drawing = File.ReadAllText(outputPath);
        foreach (string expectedText in new[]
        {
            "L1=200 mm",
            "L2=120 mm",
            "W=60 mm",
            "T=5 mm",
            "R4 mm INNER",
            "10 mm THRU",
            "DRAWING TITLE",
            "L-Bracket Engineering Drawing",
            "MATERIAL",
            "Steel",
            "UNITS",
            "SCALE",
            "1:1",
            "DATE",
            DxfDrawingGenerator.HiddenEdgesLayer,
            "DASHED"
        })
        {
            Assert(drawing.Contains(expectedText, StringComparison.Ordinal),
                $"Generated DXF should contain '{expectedText}'.");
        }

        Assert(ReadDxfLayerStyle(drawing, DxfDrawingGenerator.VisibleEdgesLayer) == (7, "CONTINUOUS"),
            "Visible edges should use adaptive white/black continuous lines.");
        Assert(ReadDxfLayerStyle(drawing, DxfDrawingGenerator.DimensionsLayer) == (7, "CONTINUOUS"),
            "Dimensions and their text should use adaptive white/black continuous lines.");
        Assert(ReadDxfLayerStyle(drawing, DxfDrawingGenerator.TitleBlockLayer) == (7, "CONTINUOUS"),
            "The border and title block should use adaptive white/black continuous lines.");
        Assert(ReadDxfLayerStyle(drawing, DxfDrawingGenerator.CenterlinesLayer) == (1, "CENTER"),
            "Centerlines should use red center linetype.");
        Assert(ReadDxfLayerStyle(drawing, DxfDrawingGenerator.HiddenEdgesLayer) == (8, "DASHED"),
            "Hidden edges should use grey dashed lines.");

        var dimensionAndTitleEntities = ReadDxfEntityStyles(drawing)
            .Where(entity => entity.Layer is DxfDrawingGenerator.DimensionsLayer or DxfDrawingGenerator.TitleBlockLayer)
            .ToArray();
        Assert(dimensionAndTitleEntities.Length > 0,
            "Generated dimensions and title-block entities should be assigned to their layers.");
        Assert(dimensionAndTitleEntities.Any(entity => entity.Type is "TEXT" or "MTEXT"),
            "Dimension and title-block text entities should be included in the BYLAYER check.");
        Assert(dimensionAndTitleEntities.All(entity =>
                (entity.ColorIndex is null or 256) &&
                string.IsNullOrEmpty(entity.TrueColor) &&
                string.IsNullOrEmpty(entity.ColorName)),
            "Dimension, text, border, and title-block entities should inherit colors from their layers.");
    }
    finally
    {
        if (File.Exists(outputPath))
            File.Delete(outputPath);
    }
});

Test("publishes the three CAD outputs at the Outputs root and preserves other files", () =>
{
    string outputsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.OutputPublish.{Guid.NewGuid():N}");
    string stagingDirectory = Path.Combine(outputsRoot, $".bracket-generation-{Guid.NewGuid():N}");
    string fromJsonDirectory = Path.Combine(outputsRoot, "FromJson", "sample");
    string fromNaturalLanguageDirectory = Path.Combine(outputsRoot, "FromNaturalLanguage", "sample");
    string testCasesDirectory = Path.Combine(outputsRoot, "TestCases", "sample");
    string[] generatedNames = { "BracketBody.stl", "BracketBody.brep", "BracketDrawing.dxf" };
    string previousDocumentsOutput = Path.Combine(
        Path.GetTempPath(),
        $"CADAutomation.DocumentsOutputs.{Guid.NewGuid():N}",
        "BracketBody.stl");

    try
    {
        Directory.CreateDirectory(stagingDirectory);
        Directory.CreateDirectory(fromJsonDirectory);
        Directory.CreateDirectory(fromNaturalLanguageDirectory);
        Directory.CreateDirectory(testCasesDirectory);
        foreach (string fileName in generatedNames)
        {
            File.WriteAllText(Path.Combine(outputsRoot, fileName), "previous app output");
            File.WriteAllText(Path.Combine(stagingDirectory, fileName), "new app output");
        }

        string rootNote = Path.Combine(outputsRoot, "keep.txt");
        File.WriteAllText(rootNote, "unrelated root file");
        foreach (string directory in new[] { fromJsonDirectory, fromNaturalLanguageDirectory, testCasesDirectory })
            File.WriteAllText(Path.Combine(directory, "keep.txt"), "existing CLI output");
        Directory.CreateDirectory(Path.GetDirectoryName(previousDocumentsOutput)!);
        File.WriteAllText(previousDocumentsOutput, "existing Documents output");

        string[] publishedPaths = GeneratedOutputPublisher.Publish(stagingDirectory, outputsRoot);

        Assert(publishedPaths.SequenceEqual(generatedNames.Select(name => Path.Combine(outputsRoot, name))),
            "Published output paths should point directly into the Outputs root.");
        Assert(generatedNames.All(name => File.ReadAllText(Path.Combine(outputsRoot, name)) == "new app output"),
            "Only the three owned output files should be replaced.");
        Assert(File.Exists(rootNote), "Unrelated files in the Outputs root must remain.");
        Assert(new[] { fromJsonDirectory, fromNaturalLanguageDirectory, testCasesDirectory }
                .All(directory => File.Exists(Path.Combine(directory, "keep.txt"))),
            "FromJson, FromNaturalLanguage, and TestCases contents must remain.");
        Assert(File.ReadAllText(previousDocumentsOutput) == "existing Documents output",
            "Existing Documents outputs must not be touched.");
    }
    finally
    {
        if (Directory.Exists(outputsRoot))
            Directory.Delete(outputsRoot, recursive: true);
        string? documentsTestDirectory = Path.GetDirectoryName(previousDocumentsOutput);
        if (documentsTestDirectory is not null && Directory.Exists(documentsTestDirectory))
            Directory.Delete(documentsTestDirectory, recursive: true);
    }
});

Test("incomplete CAD generation does not replace existing Outputs files", () =>
{
    string outputsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.OutputPublishIncomplete.{Guid.NewGuid():N}");
    string stagingDirectory = Path.Combine(outputsRoot, $".bracket-generation-{Guid.NewGuid():N}");
    string[] generatedNames = { "BracketBody.stl", "BracketBody.brep", "BracketDrawing.dxf" };

    try
    {
        Directory.CreateDirectory(stagingDirectory);
        foreach (string fileName in generatedNames)
            File.WriteAllText(Path.Combine(outputsRoot, fileName), "previous output");
        File.WriteAllText(Path.Combine(stagingDirectory, generatedNames[0]), "partial output");

        bool incompleteGenerationWasRejected = false;
        try
        {
            GeneratedOutputPublisher.Publish(stagingDirectory, outputsRoot);
        }
        catch (InvalidOperationException)
        {
            incompleteGenerationWasRejected = true;
        }

        Assert(incompleteGenerationWasRejected,
            "Publishing must reject a staging directory missing any expected CAD file.");
        Assert(generatedNames.All(name => File.ReadAllText(Path.Combine(outputsRoot, name)) == "previous output"),
            "Existing outputs must remain untouched until all generated files are verified.");
    }
    finally
    {
        if (Directory.Exists(outputsRoot))
            Directory.Delete(outputsRoot, recursive: true);
    }
});

Test("successful design publication creates unique history folders", () =>
{
    string resultsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.DesignHistoryUnique.{Guid.NewGuid():N}");
    try
    {
        var store = new DesignHistoryStore(resultsRoot);
        DesignHistoryEntry first = PublishTestDesign(store, DesignInputModes.Manual);
        DesignHistoryEntry second = PublishTestDesign(store, DesignInputModes.Manual);

        Assert(first.Metadata.DesignId != second.Metadata.DesignId,
            "Each saved design should receive a unique ID.");
        Assert(first.DesignDirectory != second.DesignDirectory,
            "Each saved design should be published into its own folder.");
        Assert(Directory.Exists(first.DesignDirectory) && Directory.Exists(second.DesignDirectory),
            "Both complete design folders should remain available.");
    }
    finally
    {
        if (Directory.Exists(resultsRoot))
            Directory.Delete(resultsRoot, recursive: true);
    }
});

Test("publication persists all metadata and reloads history from disk", () =>
{
    string resultsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.DesignHistoryMetadata.{Guid.NewGuid():N}");
    const string prompt = "Create an L-bracket, 250 by 150 mm, 70 mm wide, with 3 holes per leg.";
    try
    {
        var store = new DesignHistoryStore(resultsRoot);
        DesignHistoryEntry published = PublishTestDesign(
            store,
            DesignInputModes.NaturalLanguage,
            prompt);

        foreach (string path in new[] { published.StlPath, published.BrepPath, published.DxfPath })
            Assert(File.Exists(path), $"Published artifact should exist: {Path.GetFileName(path)}.");
        Assert(File.Exists(Path.Combine(published.DesignDirectory, DesignHistoryStore.MetadataFileName)),
            "The metadata file should be published alongside all CAD artifacts.");
        Assert(published.Metadata.OriginalNaturalLanguagePrompt == prompt,
            "The original natural-language prompt should be preserved.");

        DesignHistoryLoadResult reloaded = new DesignHistoryStore(resultsRoot).LoadHistory();
        Assert(reloaded.Errors.Count == 0, "A complete saved design should reload without errors.");
        Assert(reloaded.Entries.Count == 1, "A new store instance should find the saved design.");
        DesignHistoryEntry loaded = reloaded.Entries[0];
        Assert(loaded.Metadata.DesignId == published.Metadata.DesignId, "The design ID should persist.");
        Assert(loaded.Metadata.InputMode == DesignInputModes.NaturalLanguage, "The input mode should persist.");
        Assert(loaded.Metadata.Parameters.Leg1LengthMm == 250 &&
               loaded.Metadata.Parameters.Leg2LengthMm == 150 &&
               loaded.Metadata.Parameters.WidthMm == 70 &&
               loaded.Metadata.Parameters.ThicknessMm == 6 &&
               loaded.Metadata.Parameters.BendRadiusMm == 5 &&
               loaded.Metadata.Parameters.HoleDiameterMm == 12 &&
               loaded.Metadata.Parameters.HolesPerLeg == 3,
            "All seven bracket parameters should persist.");
        Assert(loaded.Metadata.VolumeMm3 == 12345.6 &&
               loaded.Metadata.MassGrams == 96.91 &&
               loaded.Metadata.HoleCount == 6,
            "Volume, mass, and total hole count should persist.");
        Assert(loaded.Metadata.Artifacts == new DesignArtifactPaths(
                "BracketBody.stl",
                "BracketBody.brep",
                "BracketDrawing.dxf"),
            "Metadata should store artifact paths relative to the design folder.");
        Assert(Path.GetDirectoryName(loaded.StlPath) == loaded.DesignDirectory,
            "History should resolve relative artifact paths to their original files.");
    }
    finally
    {
        if (Directory.Exists(resultsRoot))
            Directory.Delete(resultsRoot, recursive: true);
    }
});

Test("failed design publication creates no history entry and preserves existing designs", () =>
{
    string resultsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.DesignHistoryFailure.{Guid.NewGuid():N}");
    try
    {
        var store = new DesignHistoryStore(resultsRoot);
        DesignHistoryEntry existing = PublishTestDesign(store, DesignInputModes.Manual);
        File.WriteAllText(existing.StlPath, "existing design remains intact");

        string incompleteStaging = store.CreateStagingDirectory();
        File.WriteAllText(Path.Combine(incompleteStaging, "BracketBody.stl"), "partial");
        File.WriteAllText(Path.Combine(incompleteStaging, "BracketBody.brep"), "partial");
        bool failedGenerationRejected = false;
        try
        {
            store.Publish(incompleteStaging, CreateTestDesignMetadata(DesignInputModes.Manual));
        }
        catch (InvalidOperationException)
        {
            failedGenerationRejected = true;
        }

        Assert(failedGenerationRejected, "Incomplete CAD output must not publish.");
        Assert(File.ReadAllText(existing.StlPath) == "existing design remains intact",
            "A failed generation must not alter a previously saved design.");
        DesignHistoryLoadResult history = store.LoadHistory();
        Assert(history.Entries.Count == 1 && history.Entries[0].Metadata.DesignId == existing.Metadata.DesignId,
            "A failed generation must not create a visible history entry.");
    }
    finally
    {
        if (Directory.Exists(resultsRoot))
            Directory.Delete(resultsRoot, recursive: true);
    }
});

Test("history loading reports malformed records without hiding valid designs", () =>
{
    string resultsRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.DesignHistoryLoad.{Guid.NewGuid():N}");
    try
    {
        var store = new DesignHistoryStore(resultsRoot);
        DesignHistoryEntry existing = PublishTestDesign(store, DesignInputModes.Manual);
        string malformedDirectory = Path.Combine(resultsRoot, "design-malformed");
        Directory.CreateDirectory(malformedDirectory);
        File.WriteAllText(Path.Combine(malformedDirectory, DesignHistoryStore.MetadataFileName), "{ invalid json");

        DesignHistoryLoadResult history = new DesignHistoryStore(resultsRoot).LoadHistory();
        Assert(history.Entries.Count == 1 && history.Entries[0].Metadata.DesignId == existing.Metadata.DesignId,
            "Valid designs should still load when another saved record is malformed.");
        Assert(history.Errors.Count == 1 && history.Errors[0].Contains("design-malformed", StringComparison.Ordinal),
            "Malformed records should be reported to the UI.");
    }
    finally
    {
        if (Directory.Exists(resultsRoot))
            Directory.Delete(resultsRoot, recursive: true);
    }
});

Test("extracts all seven parameters from the reported description", () =>
{
    var result = extractor.Extract(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(result.IsComplete,
        $"Expected a complete extraction without conflicts or invalid values. Missing: " +
        $"{string.Join(", ", result.MissingParameters)}; conflicts: {string.Join(", ", result.Conflicts.Keys)}; " +
        $"invalid: {string.Join(", ", result.InvalidValues)}.");
    AssertValue(result, "Leg1LengthMm", 200);
    AssertValue(result, "Leg2LengthMm", 120);
    AssertValue(result, "WidthMm", 60);
    AssertValue(result, "ThicknessMm", 5);
    AssertValue(result, "BendRadiusMm", 4);
    AssertValue(result, "HoleDiameterMm", 10);
    AssertValue(result, "HolesPerLeg", 3);
});

var vocabularyCases = new (string Parameter, string Phrase, double Expected)[]
{
    (nameof(BracketParameters.Leg1LengthMm), "vertical leg length 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "upright height is 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "standing side of 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "vertical side extends 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "upright section measures 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "height of the bracket 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "vertical arm 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "upright leg 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "vertical length: 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "leg 1 length = 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "L1: 250 mm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "250 mm tall vertical side", 250),
    (nameof(BracketParameters.Leg1LengthMm), "height of bracket is 25 cm", 250),
    (nameof(BracketParameters.Leg1LengthMm), "standing side 10 inches", 254),
    (nameof(BracketParameters.Leg1LengthMm), "vertical arm 25mm", 25),
    (nameof(BracketParameters.Leg1LengthMm), "standing side 20cm", 200),
    (nameof(BracketParameters.Leg1LengthMm), "upright height 2m", 2000),
    (nameof(BracketParameters.Leg1LengthMm), "vertical arm 8in", 203.2),

    (nameof(BracketParameters.Leg2LengthMm), "horizontal leg length 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "base length 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "bottom side is 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal arm 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "base extension 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "projecting length 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "foot length 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal side extends 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "Make the base 180 mm long", 180),
    (nameof(BracketParameters.Leg2LengthMm), "The base should extend 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "Use a 180 mm horizontal section", 180),
    (nameof(BracketParameters.Leg2LengthMm), "180 mm horizontal section", 180),
    (nameof(BracketParameters.Leg2LengthMm), "base leg 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "bottom leg 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal length 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "leg 2: 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "L2 = 180 mm", 180),

    (nameof(BracketParameters.WidthMm), "width 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "bracket width is 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "plate width 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "breadth: 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "extrusion width is 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "flange width 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "70 mm wide", 70),
    (nameof(BracketParameters.WidthMm), "W = 70 mm", 70),
    (nameof(BracketParameters.WidthMm), "70 mm bracket width", 70),

    (nameof(BracketParameters.ThicknessMm), "thickness 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "plate thickness is 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "sheet thickness 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "material thickness 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "sheet gauge 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "stock thickness 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "wall thickness 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "thick 6 mm", 6),
    (nameof(BracketParameters.ThicknessMm), "6 mm thick", 6),
    (nameof(BracketParameters.ThicknessMm), "T: 6 mm", 6),

    (nameof(BracketParameters.BendRadiusMm), "bend radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inner bend radius is 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inside radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "internal radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "fillet radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inside curve radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inside bend radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inner radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "bend R: 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "5 mm bend radius", 5),
    (nameof(BracketParameters.BendRadiusMm), "R = 5 mm", 5),

    (nameof(BracketParameters.HoleDiameterMm), "hole diameter 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "mounting hole diameter is 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "bore diameter 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "drill diameter 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "mounting hole size 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "diameter of each hole 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "Use 12 mm holes", 12),
    (nameof(BracketParameters.HoleDiameterMm), "12 mm diameter mounting holes", 12),
    (nameof(BracketParameters.HoleDiameterMm), "mounting holes of 12 mm diameter", 12),
    (nameof(BracketParameters.HoleDiameterMm), "The holes should be 12 mm in diameter", 12),
    (nameof(BracketParameters.HoleDiameterMm), "Ø12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "D = 12 mm", 12),
    (nameof(BracketParameters.HoleDiameterMm), "hole size 12 mm", 12),

    (nameof(BracketParameters.HolesPerLeg), "holes per leg: 3", 3),
    (nameof(BracketParameters.HolesPerLeg), "3 holes per leg", 3),
    (nameof(BracketParameters.HolesPerLeg), "3 holes on each leg", 3),
    (nameof(BracketParameters.HolesPerLeg), "5 equally spaced mounting holes on each leg", 5),
    (nameof(BracketParameters.HolesPerLeg), "4 evenly spaced holes on each leg", 4),
    (nameof(BracketParameters.HolesPerLeg), "holes on each side 3", 3),
    (nameof(BracketParameters.HolesPerLeg), "holes on each arm: 3", 3),
    (nameof(BracketParameters.HolesPerLeg), "mounting points per leg 3", 3),
    (nameof(BracketParameters.HolesPerLeg), "each leg has 3 holes", 3),
    (nameof(BracketParameters.HolesPerLeg), "each leg should have four holes", 4),
    (nameof(BracketParameters.HolesPerLeg), "Add four mounting holes to both arms", 4),
    (nameof(BracketParameters.HolesPerLeg), "two holes on each leg", 2),
    (nameof(BracketParameters.HolesPerLeg), "3 mounting holes on each leg", 3),
    (nameof(BracketParameters.HolesPerLeg), "mounting holes per leg: 4", 4),
    (nameof(BracketParameters.HolesPerLeg), "holes on each side = 4", 4),
    (nameof(BracketParameters.HolesPerLeg), "4 holes per arm", 4),
    (nameof(BracketParameters.HolesPerLeg), "4 holes on each arm", 4),
    (nameof(BracketParameters.HolesPerLeg), "three mounting holes along each arm", 3),
    (nameof(BracketParameters.HolesPerLeg), "four mounting bores on each flange", 4),
    (nameof(BracketParameters.HolesPerLeg), "both sections should have 4 mounting holes", 4)
};

foreach (var testCase in vocabularyCases)
{
    Test($"recognizes {testCase.Parameter} phrase '{testCase.Phrase}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(testCase.Phrase);
        AssertValue(result, testCase.Parameter, testCase.Expected);
    });
}

var expandedVocabularyCases = new (string Parameter, string Phrase, double Expected)[]
{
    (nameof(BracketParameters.Leg2LengthMm), "Sticks out 130 mm from the wall.", 130),
    (nameof(BracketParameters.Leg2LengthMm), "Projects 135 mm outward.", 135),
    (nameof(BracketParameters.Leg2LengthMm), "Horizontal foot projects 135 mm outward.", 135),
    (nameof(BracketParameters.Leg2LengthMm), "Foot extends 140 mm.", 140),
    (nameof(BracketParameters.Leg2LengthMm), "Base extends 180 mm outward.", 180),
    (nameof(BracketParameters.Leg2LengthMm), "Horizontal section extends 180 mm.", 180),
    (nameof(BracketParameters.Leg2LengthMm), "Horizontal leg projects outward by 160 mm.", 160),
    (nameof(BracketParameters.Leg2LengthMm), "180 mm horizontal base", 180),
    (nameof(BracketParameters.Leg2LengthMm), "base flange measuring 200 mm", 200),
    (nameof(BracketParameters.Leg2LengthMm), "extend 160 mm out from the wall", 160),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal projection of 170 mm", 170),
    (nameof(BracketParameters.Leg2LengthMm), "bottom part should extend 140 mm", 140),
    (nameof(BracketParameters.Leg2LengthMm), "projecting section measuring 160 mm", 160),
    (nameof(BracketParameters.Leg1LengthMm), "220 mm vertical flange", 220),
    (nameof(BracketParameters.Leg1LengthMm), "220 mm standing arm", 220),
    (nameof(BracketParameters.Leg1LengthMm), "300 mm vertical section", 300),
    (nameof(BracketParameters.Leg1LengthMm), "upright section measures 275 mm", 275),
    (nameof(BracketParameters.Leg1LengthMm), "standing side of 220 mm", 220),
    (nameof(BracketParameters.Leg1LengthMm), "upright part should be 220 mm long", 220),
    (nameof(BracketParameters.Leg1LengthMm), "standing section measuring 240 mm", 240),
    (nameof(BracketParameters.Leg1LengthMm), "upright side 230 mm", 230),
    (nameof(BracketParameters.Leg1LengthMm), "30 cm height", 300),
    (nameof(BracketParameters.Leg1LengthMm), "vertical section measuring 300 mm from bottom to top", 300),
    (nameof(BracketParameters.Leg1LengthMm), "300 mm upright", 300),
    (nameof(BracketParameters.Leg1LengthMm), "250 mm tall", 250),
    (nameof(BracketParameters.Leg1LengthMm), "260 mm tall vertical arm", 260),
    (nameof(BracketParameters.Leg1LengthMm), "220 mm standing side", 220),
    (nameof(BracketParameters.Leg1LengthMm), "280 mm vertical section", 280),
    (nameof(BracketParameters.Leg1LengthMm), "standing side length 220 mm", 220),
    (nameof(BracketParameters.Leg1LengthMm), "vertical arm length is 260 mm", 260),
    (nameof(BracketParameters.Leg1LengthMm), "The upright should stand 250 mm high.", 250),
    (nameof(BracketParameters.Leg2LengthMm), "180 mm base", 180),
    (nameof(BracketParameters.Leg2LengthMm), "160 mm horizontal flange", 160),
    (nameof(BracketParameters.Leg2LengthMm), "140 mm foot", 140),
    (nameof(BracketParameters.Leg2LengthMm), "The foot extends 140 mm", 140),
    (nameof(BracketParameters.Leg2LengthMm), "The base extends 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal section extending 180 mm outward", 180),
    (nameof(BracketParameters.Leg2LengthMm), "bottom section measures 185 mm", 185),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal arm length 160 mm", 160),
    (nameof(BracketParameters.Leg2LengthMm), "projecting length is 170 mm", 170),
    (nameof(BracketParameters.Leg2LengthMm), "18 cm base", 180),
    (nameof(BracketParameters.Leg2LengthMm), "150 mm long", 150),
    (nameof(BracketParameters.Leg2LengthMm), "175 mm extension", 175),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal arm measures 180 mm", 180),
    (nameof(BracketParameters.Leg2LengthMm), "bottom side 150 mm", 150),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal section measures 190 mm", 190),
    (nameof(BracketParameters.Leg2LengthMm), "The base should extend 200 mm.", 200),
    (nameof(BracketParameters.WidthMm), "70 mm wide", 70),
    (nameof(BracketParameters.WidthMm), "75 mm across", 75),
    (nameof(BracketParameters.WidthMm), "65 mm breadth", 65),
    (nameof(BracketParameters.WidthMm), "plate width should be 72 mm", 72),
    (nameof(BracketParameters.WidthMm), "bracket width 74 mm", 74),
    (nameof(BracketParameters.WidthMm), "extrusion width of 76 mm", 76),
    (nameof(BracketParameters.WidthMm), "Make the plate 70 mm across.", 70),
    (nameof(BracketParameters.ThicknessMm), "6 mm thick", 6),
    (nameof(BracketParameters.ThicknessMm), "5 mm plate", 5),
    (nameof(BracketParameters.ThicknessMm), "8 mm wall thickness", 8),
    (nameof(BracketParameters.ThicknessMm), "sheet thickness 4 mm", 4),
    (nameof(BracketParameters.ThicknessMm), "stock thickness of 7 mm", 7),
    (nameof(BracketParameters.ThicknessMm), "material thickness 3 mm", 3),
    (nameof(BracketParameters.ThicknessMm), "plate thickness 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "5 mm bend radius", 5),
    (nameof(BracketParameters.BendRadiusMm), "6 mm inner radius", 6),
    (nameof(BracketParameters.BendRadiusMm), "inner corner radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inside corner radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "internal bend radius 4 mm", 4),
    (nameof(BracketParameters.BendRadiusMm), "internal corner radius 4 mm", 4),
    (nameof(BracketParameters.BendRadiusMm), "Ri 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "Ri = 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "Ri=5mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "Inside curve radius 5 mm", 5),
    (nameof(BracketParameters.BendRadiusMm), "inside curve radius of 7 mm", 7),
    (nameof(BracketParameters.BendRadiusMm), "internal radius 8 mm", 8),
    (nameof(BracketParameters.BendRadiusMm), "inside bend radius is 4 mm", 4),
    (nameof(BracketParameters.BendRadiusMm), "fillet radius 3 mm", 3),
    (nameof(BracketParameters.HoleDiameterMm), "12 mm hole diameter", 12),
    (nameof(BracketParameters.HoleDiameterMm), "12 mm diameter holes", 12),
    (nameof(BracketParameters.HoleDiameterMm), "holes of 12 mm diameter", 12),
    (nameof(BracketParameters.HoleDiameterMm), "12 mm mounting holes", 12),
    (nameof(BracketParameters.HoleDiameterMm), "10 mm bores", 10),
    (nameof(BracketParameters.HoleDiameterMm), "each bore measuring 8 mm in diameter", 8),
    (nameof(BracketParameters.HoleDiameterMm), "each hole measuring 10 mm across", 10),
    (nameof(BracketParameters.HoleDiameterMm), "12 mm diameter mounting holes", 12),
    (nameof(BracketParameters.HoleDiameterMm), "hole size 10 mm", 10),
    (nameof(BracketParameters.HoleDiameterMm), "diameter of each hole is 9 mm", 9),
    (nameof(BracketParameters.HolesPerLeg), "three per leg", 3),
    (nameof(BracketParameters.HolesPerLeg), "five holes on each arm", 5),
    (nameof(BracketParameters.HolesPerLeg), "four holes on each leg", 4),
    (nameof(BracketParameters.HolesPerLeg), "two mounting points per leg", 2),
    (nameof(BracketParameters.HolesPerLeg), "quantity 3 per side", 3),
    (nameof(BracketParameters.HolesPerLeg), "four holes on both arms", 4),
    (nameof(BracketParameters.HolesPerLeg), "four mounting holes to each arm", 4),
    (nameof(BracketParameters.HolesPerLeg), "three mounting bores per flange", 3),
    (nameof(BracketParameters.HolesPerLeg), "four mounting points on each leg", 4),
    (nameof(BracketParameters.HolesPerLeg), "five holes on both sides", 5),
    (nameof(BracketParameters.HolesPerLeg), "N=4", 4),
    (nameof(BracketParameters.HolesPerLeg), "N = 4", 4)
};

foreach (var testCase in expandedVocabularyCases)
{
    Test($"recognizes conversational phrase '{testCase.Phrase}' as {testCase.Parameter}", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(testCase.Phrase);
        AssertValue(result, testCase.Parameter, testCase.Expected);
    });
}

Test("does not interpret an upright part length as horizontal length", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "The upright part should be 220 mm long.");

    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 220);
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.Leg2LengthMm)),
        "The upright length must not also populate the horizontal leg.");
});

Test("keeps wide plate dimensions separate from thickness", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Use a 60 mm wide plate, 5 mm thick.");

    AssertValue(result, nameof(BracketParameters.WidthMm), 60);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 5);
    Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.ThicknessMm)),
        "The plate width must not be treated as a second thickness.");
});

Test("treats hole and bore measurements across as diameters rather than bracket width", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "The plate is 70 mm wide. Each hole is 12 mm across. The holes measure 10 mm across.");

    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.HoleDiameterMm), out IReadOnlyList<double>? diameters),
        "Expected the two explicit hole diameters to conflict.");
    Assert(diameters!.Count == 2 && diameters.Contains(12) && diameters.Contains(10),
        "Expected hole diameters 12 mm and 10 mm.");
});

Test("separates a leading hole count from the mounting bore diameter", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Add three 10 mm mounting bores to each arm.");

    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 10);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

Test("extracts hole count and diameter from separate clauses", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Four holes per leg, each with a diameter of 12 mm.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
});

Test("does not map the number of holes across as bracket width", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Each hole is 12 mm across.");

    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.WidthMm)),
        "Expected bracket width to remain missing.");
});

foreach (var (phrase, expectedDiameter) in new[]
{
    ("Each hole should be 10 mm wide.", 10d),
    ("Every hole should be 12 mm across.", 12d)
})
{
    Test($"interprets hole-specific width wording as diameter in '{phrase}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(phrase);
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), expectedDiameter);
        Assert(result.MissingParameters.Contains(nameof(BracketParameters.WidthMm)),
            "Hole-specific width wording must not populate bracket width.");
    });
}

foreach (var (description, expectedRadius) in new[]
{
    ("Inner radius is 3 mm and outer radius is 8 mm.", 3d),
    ("The outside radius is 8 mm, but the inside radius is 3 mm.", 3d),
    ("Internal corner radius 4 mm, external bend radius 9 mm.", 4d)
})
{
    Test($"uses only the inner radius in '{description}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(description);
        AssertValue(result, nameof(BracketParameters.BendRadiusMm), expectedRadius);
        Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.BendRadiusMm)),
            "An outer radius must not conflict with the inner bend radius.");
    });
}

foreach (string description in new[]
{
    "Outer radius 8 mm.",
    "Outside radius 8 mm.",
    "External bend radius 9 mm."
})
{
    Test($"ignores outer-only radius phrase '{description}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(description);
        Assert(result.MissingParameters.Contains(nameof(BracketParameters.BendRadiusMm)),
            "An outer radius must not populate the inner bend radius.");
    });
}

Test("detects conflicting inner bend radii while ignoring an outer radius", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Inner radius is 3 mm, inside radius is 4 mm, and outer radius is 8 mm.");

    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.BendRadiusMm), out IReadOnlyList<double>? radii),
        "Expected the two different inner radii to conflict.");
    Assert(radii!.Count == 2 && radii.Contains(3) && radii.Contains(4),
        "Expected only the inner radii 3 mm and 4 mm in the conflict.");
});

Test("divides an explicitly equal total hole count between the two legs", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Ten holes overall, equally distributed between two legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 5);
});

Test("divides a total explicitly distributed equally between both legs", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Add 8 holes in total, distributed equally between both legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("divides mounting holes explicitly split evenly between the two legs", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "10 mounting holes overall, split evenly between the two legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 5);
});

Test("divides a count described as half on each leg", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Add 8 holes, half on each leg.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("supports an equal-distribution statement in the sentence following the total", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Eight holes overall. They are distributed equally between both legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("supports total-first wording for an explicitly equal hole distribution", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Eight total holes, evenly split between both legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("recognizes altogether as a total marker with explicit equal distribution", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Add 10 mounting holes altogether, split evenly between both legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 5);
});

Test("divides a numeric total hole count only when equal distribution is explicit", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "10 holes in total, evenly split between the two legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 5);
});

Test("does not treat an overall hole count as a per-leg count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Eight holes in total.");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "A total count without an equal-distribution statement must not become a per-leg count.");
    Assert(!result.ExtractedValues.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "Expected no per-leg count to be invented.");
});

Test("does not treat an altogether count without distribution as a per-leg count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Eight mounting holes altogether.");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "A total count without an equal-distribution statement must remain unresolved.");
    Assert(!result.ExtractedValues.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "Expected no per-leg count to be inferred from the total.");
});

Test("does not assume an unqualified hole quantity is a per-leg count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Use four mounting holes.");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "A bare hole quantity does not specify how it is distributed between the legs.");
    Assert(!result.ExtractedValues.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "An unqualified count must not be silently treated as a per-leg value.");
});

Test("reports a conflict between an equal total-derived count and an explicit per-leg count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Ten holes overall, evenly split between two legs, but four holes per leg.");

    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.HolesPerLeg), out IReadOnlyList<double>? counts),
        "Expected contradictory total-derived and explicit per-leg counts to conflict.");
    Assert(counts!.Count == 2 && counts.Contains(4) && counts.Contains(5),
        "Expected the conflict to contain per-leg counts 4 and 5.");
});

await TestAsync("does not reuse one equal-split statement for a separate conflicting total", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, " +
        "inside radius 4 mm, hole diameter 10 mm, eight holes overall evenly split between both legs, " +
        "and ten holes in total.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "Distinct total counts must be reported instead of sharing one split statement.");
    Assert(result.Parameters is null,
        "Conflicting total counts must not produce CAD parameters.");
});

Test("preserves a per-leg count consistent with an explicitly equal total", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Four holes per leg and eight holes distributed equally between both legs.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
    Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "Consistent explicit and total-derived counts must not conflict.");
});

await TestAsync("does not accept a Gemini per-leg count for an undistributed total", async () =>
{
    using var client = CreateGeminiClient(CompleteGeminiJson);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync("Eight holes in total.");

    Assert(!result.IsSuccess, "An undistributed total must still require an explicit per-leg count.");
    Assert(result.Failure == NaturalLanguageExtractionFailure.MissingParameters,
        "Expected the total-only description to report missing values.");
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "Expected HolesPerLeg to remain missing despite Gemini output.");
});

Test("accepts matching directional counts as the per-leg count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Six holes on the vertical leg and six on the horizontal leg.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 6);
    Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "Matching leg-specific counts are supported.");
});

Test("recognizes equal directional counts when the leg is the sentence subject", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "The upright side has three mounting points, while the projecting flange contains three bores.");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
    Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.HolesPerLeg)),
        "Matching subject-first directional counts should resolve to the shared per-leg count.");
});

await TestAsync("rejects unequal subject-first directional counts as unsupported", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "The vertical leg has six holes, while the horizontal leg has four.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "Unequal subject-first directional counts must be rejected as unsupported.");
    Assert(result.Parameters is null,
        "Unequal subject-first counts must not produce CAD parameters.");
});

await TestAsync("rejects a subject-first count specified for only one leg", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "The vertical leg contains six mounting points.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "A subject-first one-leg count cannot determine the model's shared count.");
    Assert(result.Parameters is null,
        "A one-leg count must not be accepted as the per-leg count.");
});

await TestAsync("rejects unequal counts on upright and projecting sides", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Three holes on the upright side and two holes on the projecting side.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "Unequal upright/projecting counts must be rejected.");
    Assert(result.Parameters is null, "Unequal side counts must not produce CAD parameters.");
});

await TestAsync("accepts equal counts on the upright and projecting sides", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Three holes on the upright side and three holes on the projecting side.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.MissingParameters,
        "Equal directional counts should be accepted; unrelated bracket dimensions remain missing.");
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.Leg1LengthMm)),
        "Expected missing dimensions to remain reported.");
});

await TestAsync("reports unequal directional counts as an unsupported design without selecting either count", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, " +
        "bend radius 4 mm, hole diameter 10 mm, six holes on the vertical leg and four on the horizontal leg.");

    Assert(!result.IsSuccess, "Unequal hole distribution must block parameter resolution.");
    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        $"Expected unsupported distribution, received {result.Failure}.");
    Assert(result.Parameters is null, "Unsupported hole counts must not produce CAD parameters.");
    Assert(result.InvalidValues.Contains(
            "Unequal hole distribution is not supported. The current bracket model requires the same number of holes on both legs."),
        "Expected the user-facing unsupported-distribution message.");
});

await TestAsync("rejects unequal directional counts even when Gemini returns complete parameters", async () =>
{
    using var client = CreateGeminiClient(CompleteGeminiJson);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Six holes on the vertical leg and four holes on the horizontal leg.");

    Assert(!result.IsSuccess, "Gemini values must not override an unsupported hole distribution.");
    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "Expected the unsupported-distribution failure.");
    Assert(result.Parameters is null,
        "Unsupported hole distribution must not produce parameters that can reach generation.");
});

await TestAsync("reports a hole count on only one leg as unsupported", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Six holes on the vertical leg.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "A one-leg count cannot supply the shared per-leg model value safely.");
    Assert(result.Parameters is null, "Expected unsupported one-leg input not to resolve parameters.");
});

Test("retains genuine conflicts between explicit per-leg counts", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Three holes per leg, but five holes on each leg.");

    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.HolesPerLeg), out IReadOnlyList<double>? counts),
        "Expected distinct per-leg counts to conflict.");
    Assert(counts!.Count == 2 && counts.Contains(3) && counts.Contains(5),
        "Expected the conflict to contain per-leg counts 3 and 5.");
});

await TestAsync("reports an odd total as unsupported when equal distribution is requested", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Nine holes overall, equally distributed between two legs.");

    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "An odd total cannot be evenly split into equal integer counts.");
    Assert(result.Parameters is null, "Expected the odd total to be blocked before generation.");
});

await TestAsync("Gemini cannot override an odd total explicitly split between both legs", async () =>
{
    using var client = CreateGeminiClient(CompleteGeminiJson);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Nine holes in total, distributed equally between both legs.");

    Assert(!result.IsSuccess, "An odd total cannot be rounded or overridden by Gemini.");
    Assert(result.Failure == NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
        "Expected the odd equal split to be rejected.");
    Assert(result.Parameters is null, "Odd total must not produce parameters.");
});

foreach (string phrase in new[]
{
    "10 mm bore diameter",
    "12 mm mounting bores",
    "Each bore measures 10 mm across",
    "Every hole is 12 mm in diameter"
})
{
    Test($"extracts hole diameter without mapping it to bracket width in '{phrase}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(phrase);
        double expectedDiameter = phrase.StartsWith("12", StringComparison.Ordinal) ||
                                  phrase.StartsWith("Every", StringComparison.Ordinal)
            ? 12
            : 10;
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), expectedDiameter);
        Assert(result.MissingParameters.Contains(nameof(BracketParameters.WidthMm)),
            "Hole diameter language must not populate bracket width.");
    });
}

foreach (var (word, expected) in new[]
{
    ("one", 1d),
    ("two", 2d),
    ("three", 3d),
    ("four", 4d),
    ("five", 5d),
    ("six", 6d),
    ("seven", 7d),
    ("eight", 8d),
    ("nine", 9d),
    ("ten", 10d)
})
{
    Test($"parses written number '{word}' as a hole count", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"{word} holes per leg");
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), expected);
    });

    Test($"parses written number '{word}' as a dimension", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"vertical arm {word} mm");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), expected);
    });
}

for (int expected = 1; expected <= 99; expected++)
{
    string numberWord = NumberToWordsForTest(expected);
    Test($"parses number word '{numberWord}' as a vertical dimension", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"vertical arm {numberWord} mm");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), expected);
    });
}

foreach (var (numberWord, expected) in new[]
{
    ("twenty five", 25d),
    ("thirty two", 32d),
    ("forty eight", 48d)
})
{
    Test($"parses spaced compound number word '{numberWord}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"upright {numberWord} mm");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), expected);
    });
}

Test("parses zero as an explicit bend radius", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("bend radius zero mm");
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 0);
});

Test("parses number words with centimetre measurements and hole diameter", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Thirty centimetres upright, eighteen centimetres base, twelve millimetres diameter, " +
        "and twenty centimetres height.");

    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.Leg1LengthMm), out IReadOnlyList<double>? heights),
        "Expected the two vertical height phrases to conflict.");
    Assert(heights!.Count == 2 && heights.Contains(300) && heights.Contains(200),
        "Expected vertical lengths of 300 mm and 200 mm.");
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 180);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
});

foreach (var (numberWord, expected) in new[]
{
    ("eleven", 11d),
    ("twenty-five", 25d),
    ("thirty-two", 32d),
    ("forty-eight", 48d),
    ("ninety-nine", 99d)
})
{
    Test($"parses compound count word '{numberWord}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"{numberWord} holes per leg");
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), expected);
    });
}

Test("converts a mixed-unit description across all dimensional parameters", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Foot length 15 cm, vertical arm 2 m, extrusion width 70 mm, stock thickness 0.6 cm, " +
        "inside radius 0.5 cm, bore diameter 1.2 cm, and two holes per leg.");

    Assert(result.IsComplete, "Expected all seven parameters to be extracted.");
    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 2000);
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 150);
    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 2);
});

var individualUnitCases = new (string Unit, double ExpectedMm)[]
{
    ("mm", 12),
    ("millimetres", 12),
    ("cm", 120),
    ("centimetres", 120),
    ("m", 12000),
    ("metres", 12000),
    ("in", 304.8),
    ("inches", 304.8),
    ("\"", 304.8)
};

foreach (var (unit, expectedMm) in individualUnitCases)
{
    Test($"converts vertical length units written as '{unit}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"upright 12 {unit}");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), expectedMm);
    });
}

var completeConversationalDescriptions = new (string Description, double L1, double L2, double Width, double Thickness, double Radius, double Diameter, double Count)[]
{
    ("The upright should stand 250 mm high. The base should extend 150 mm. " +
        "Make the plate 70 mm across. Use 6 mm thick material with a 5 mm bend radius. " +
        "The holes must be 12 mm in diameter, with four mounting holes on each leg.",
        250, 150, 70, 6, 5, 12, 4),
    ("Create a bracket: 300 mm upright, 180 mm base, 75 mm wide, 8 mm wall thickness, " +
        "6 mm inner radius, 12 mm diameter holes, and five holes on each arm.",
        300, 180, 75, 8, 6, 12, 5),
    ("L1 = 240 mm; L2 = 160 mm; W = 70 mm; T = 6 mm; R = 5 mm; D = 12 mm; N = 4.",
        240, 160, 70, 6, 5, 12, 4),
    ("Standing side length 220 mm; bottom side 150 mm; breadth 65 mm; stock thickness 5 mm; " +
        "inside curve radius 4 mm; hole size 10 mm; two mounting points per leg.",
        220, 150, 65, 5, 4, 10, 2),
    ("The vertical arm length is 260 mm. The horizontal section measures 190 mm. " +
        "Extrusion width is 76 mm, plate thickness 5 mm, fillet radius 3 mm, " +
        "holes of 9 mm diameter, and three per leg.",
        260, 190, 76, 5, 3, 9, 3),
    ("280 mm vertical section, 175 mm extension, 72 mm plate width, 7 mm material thickness, " +
        "8 mm internal radius, 12 mm mounting holes, quantity 3 per side.",
        280, 175, 72, 7, 8, 12, 3),
    ("Upright height 25 cm; base length 15 cm; bracket width 7 cm; thickness 0.6 cm; " +
        "bend radius 0.5 cm; hole diameter 1.2 cm; 3 holes per leg.",
        250, 150, 70, 6, 5, 12, 3),
    ("The L1 should be 250 mm and L2 should be 150 mm. Width is 70 mm, T is 6 mm, " +
        "R is 5 mm, D is 12 mm, and there are four holes on both arms.",
        250, 150, 70, 6, 5, 12, 4),
    ("All dimensions are in mm. L1=250, L2=150, W=70, T=6, R=5, D=12, N=3.",
        250, 150, 70, 6, 5, 12, 3)
};

foreach (var testCase in completeConversationalDescriptions)
{
    Test($"extracts all bracket parameters from '{testCase.Description}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(testCase.Description);
        Assert(result.IsComplete,
            $"Expected all seven values without conflicts or invalid values. Missing: " +
            $"{string.Join(", ", result.MissingParameters)}; conflicts: {string.Join(", ", result.Conflicts.Keys)}; " +
            $"invalid: {string.Join(", ", result.InvalidValues)}.");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), testCase.L1);
        AssertValue(result, nameof(BracketParameters.Leg2LengthMm), testCase.L2);
        AssertValue(result, nameof(BracketParameters.WidthMm), testCase.Width);
        AssertValue(result, nameof(BracketParameters.ThicknessMm), testCase.Thickness);
        AssertValue(result, nameof(BracketParameters.BendRadiusMm), testCase.Radius);
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), testCase.Diameter);
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), testCase.Count);
    });
}

var consolidatedNaturalLanguageCases = new (
    string Description,
    double L1,
    double L2,
    double Width,
    double Thickness,
    double Radius,
    double Diameter,
    double Count)[]
{
    (
        "Please make the upright section 250 millimeters tall and the base should project 150 mm. " +
        "The bracket is 70 mm across and 6 mm thick, with an inside bend radius of 5 mm. " +
        "Each hole is 12 mm in diameter, and put three holes per leg.",
        250, 150, 70, 6, 5, 12, 3),
    (
        "Standing side length is twenty-five centimeters; bottom section measures fifteen centimeters; " +
        "flange width 7 cm; wall thickness is 6 mm; Ri = 4 mm; the bores measure 10 mm diameter; " +
        "both arms have four holes.",
        250, 150, 70, 6, 4, 10, 4),
    (
        "L1=250mm, L2=15cm, W=70mm, T=6mm, Ri=5mm, Ø12mm, N=3.",
        250, 150, 70, 6, 5, 12, 3),
    (
        "12 mm mounting holes, four mounting holes on each flange, stock thickness is 6 mm, " +
        "5 mm internal radius, 70 mm breadth, 150 mm base extension, and 250 mm standing side.",
        250, 150, 70, 6, 5, 12, 4)
};

foreach (var testCase in consolidatedNaturalLanguageCases)
{
    Test("consolidated natural-language regression: " + testCase.Description, () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(testCase.Description);
        Assert(result.IsComplete,
            $"Expected all parameters with no conflicts or invalid values. Missing: " +
            $"{string.Join(", ", result.MissingParameters)}; conflicts: {string.Join(", ", result.Conflicts.Keys)}; " +
            $"invalid: {string.Join(", ", result.InvalidValues)}.");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), testCase.L1);
        AssertValue(result, nameof(BracketParameters.Leg2LengthMm), testCase.L2);
        AssertValue(result, nameof(BracketParameters.WidthMm), testCase.Width);
        AssertValue(result, nameof(BracketParameters.ThicknessMm), testCase.Thickness);
        AssertValue(result, nameof(BracketParameters.BendRadiusMm), testCase.Radius);
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), testCase.Diameter);
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), testCase.Count);
    });
}

Test("applies a common unit statement to otherwise unitless dimensions", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "All dimensions are in cm. Upright 25, base 15, width 7, thickness 0.6, " +
        "bend radius 0.5, hole diameter 1.2, and 3 holes per leg.");

    Assert(result.IsComplete, "Expected the common centimetre unit to complete all dimensions.");
    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 250);
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 150);
    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

Test("explicit dimension units override the common unit statement", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "All dimensions are in cm. Upright 25 cm, base 150 mm, width 7, thickness 6 mm, " +
        "bend radius 0.5, hole diameter 12 mm, and 3 holes per leg.");

    Assert(result.IsComplete, "Expected explicit units and common-unit defaults to coexist.");
    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 250);
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 150);
    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

Test("does not assume a unit for otherwise unitless dimensions", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "L1=250, L2=150, W=70, T=6, R=5, D=12, N=3");

    foreach (string parameter in new[]
    {
        nameof(BracketParameters.Leg1LengthMm),
        nameof(BracketParameters.Leg2LengthMm),
        nameof(BracketParameters.WidthMm),
        nameof(BracketParameters.ThicknessMm),
        nameof(BracketParameters.BendRadiusMm),
        nameof(BracketParameters.HoleDiameterMm)
    })
    {
        Assert(result.MissingParameters.Contains(parameter),
            $"Expected {parameter} to remain missing without a unit statement.");
    }
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

Test("reports a missing hole count without inventing it", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "L1=250 mm, L2=150 mm, W=70 mm, T=6 mm, R=5 mm, D=12 mm");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "Expected the unspecified hole count to remain missing.");
});

Test("reports a missing hole diameter without inventing it", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "L1=250 mm, L2=150 mm, W=70 mm, T=6 mm, R=5 mm, N=3");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HoleDiameterMm)),
        "Expected the unspecified hole diameter to remain missing.");
});

Test("supports compact engineering notation with unit separators and operator spacing", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "L1 = 240 mm, L2 = 160 mm, W = 70 mm, T = 6 mm, R = 5 mm, D = 12 mm, N = 4");

    Assert(result.IsComplete, "Expected all compact engineering values to be extracted.");
    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 240);
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 160);
    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("extracts parameters when they appear in a different order", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Four holes on each arm; 12 inches hole diameter; 6 mm sheet gauge; 70 mm breadth; " +
        "5 mm internal radius; 180 mm base extension; 250 mm upright height.");

    Assert(result.IsComplete, "Expected all seven parameters to be extracted.");
    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 250);
    AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 180);
    AssertValue(result, nameof(BracketParameters.WidthMm), 70);
    AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
    AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 304.8);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 4);
});

Test("does not interpret the hole count as a diameter", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("3 holes per leg");

    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HoleDiameterMm)),
        "Expected hole diameter to remain missing.");
});

foreach (string holePhrase in new[]
{
    "3 holes of 12 mm diameter on each leg",
    "3 mounting holes, each 12 mm in diameter, on each leg",
    "3 holes, 12 mm diameter, on each leg"
})
{
    Test($"does not interpret the hole count as a diameter in '{holePhrase}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(
            "Create an L-bracket with height 250 mm, base 150 mm, width 70 mm, thickness 6 mm, " +
            $"bend radius 5 mm, {holePhrase}.");

        Assert(result.IsComplete,
            $"Expected a complete extraction for '{holePhrase}'. Missing: " +
            $"{string.Join(", ", result.MissingParameters)}; conflicts: {string.Join(", ", result.Conflicts.Keys)}; " +
            $"invalid: {string.Join(", ", result.InvalidValues)}.");
        AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 250);
        AssertValue(result, nameof(BracketParameters.Leg2LengthMm), 150);
        AssertValue(result, nameof(BracketParameters.WidthMm), 70);
        AssertValue(result, nameof(BracketParameters.ThicknessMm), 6);
        AssertValue(result, nameof(BracketParameters.BendRadiusMm), 5);
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
    });
}

Test("does not interpret a unit-qualified hole diameter as the hole count", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Use 12 mm holes");

    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "Expected holes per leg to remain missing.");
});

foreach (string phrase in new[] { "hole diameter 12", "diameter 12 holes" })
{
    Test($"does not interpret an unqualified explicit diameter as a hole count in '{phrase}'", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract($"All dimensions are in mm; {phrase}");

        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
        Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
            "Expected holes per leg to remain missing.");
    });
}

Test("does not treat an unqualified sheet gauge number as millimetres", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("Sheet gauge 16");

    Assert(result.MissingParameters.Contains(nameof(BracketParameters.ThicknessMm)),
        "A gauge number needs a material standard or a linear unit before it can determine thickness.");
});

var requiredParameterPhrases = new (string Parameter, string Phrase)[]
{
    (nameof(BracketParameters.Leg1LengthMm), "vertical leg 200 mm"),
    (nameof(BracketParameters.Leg2LengthMm), "horizontal leg 120 mm"),
    (nameof(BracketParameters.WidthMm), "width 60 mm"),
    (nameof(BracketParameters.ThicknessMm), "thickness 5 mm"),
    (nameof(BracketParameters.BendRadiusMm), "bend radius 4 mm"),
    (nameof(BracketParameters.HoleDiameterMm), "hole diameter 10 mm"),
    (nameof(BracketParameters.HolesPerLeg), "3 holes per leg")
};
foreach (var missingParameter in requiredParameterPhrases)
{
    Test($"reports missing {missingParameter.Parameter} without inventing a value", () =>
    {
        string description = string.Join(
            ", ",
            requiredParameterPhrases
                .Where(item => item.Parameter != missingParameter.Parameter)
                .Select(item => item.Phrase));
        RuleBasedExtractionResult result = extractor.Extract(description);

        Assert(result.MissingParameters.Contains(missingParameter.Parameter),
            $"Expected {missingParameter.Parameter} to remain missing.");
    });
}

var conflictingParameterDescriptions = new (string Parameter, string Description)[]
{
    (nameof(BracketParameters.Leg1LengthMm),
        "vertical leg 200 mm and upright height 210 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm, and 3 holes per leg"),
    (nameof(BracketParameters.Leg2LengthMm),
        "vertical leg 200 mm, horizontal leg 120 mm and foot length 130 mm, width 60 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm, and 3 holes per leg"),
    (nameof(BracketParameters.WidthMm),
        "vertical leg 200 mm, horizontal leg 120 mm, width 60 mm and breadth 70 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm, and 3 holes per leg"),
    (nameof(BracketParameters.ThicknessMm),
        "vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm and stock thickness 6 mm, bend radius 4 mm, hole diameter 10 mm, and 3 holes per leg"),
    (nameof(BracketParameters.BendRadiusMm),
        "vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm and inside radius 5 mm, hole diameter 10 mm, and 3 holes per leg"),
    (nameof(BracketParameters.HoleDiameterMm),
        "vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm and drill diameter 12 mm, and 3 holes per leg"),
    (nameof(BracketParameters.HolesPerLeg),
        "vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm, hole diameter 10 mm, 3 holes per leg and four holes on each side")
};
foreach (var conflictCase in conflictingParameterDescriptions)
{
    Test($"reports conflicting values for {conflictCase.Parameter}", () =>
    {
        RuleBasedExtractionResult result = extractor.Extract(conflictCase.Description);
        Assert(result.Conflicts.ContainsKey(conflictCase.Parameter),
            $"Expected conflicting {conflictCase.Parameter} values.");
    });
}

Test("does not report a conflict when unit conversions produce the same value", () =>
{
    RuleBasedExtractionResult result = extractor.Extract(
        "Vertical leg 20 cm and standing side 200 mm");

    AssertValue(result, nameof(BracketParameters.Leg1LengthMm), 200);
    Assert(!result.Conflicts.ContainsKey(nameof(BracketParameters.Leg1LengthMm)),
        "Equivalent converted values should not conflict.");
});

Test("rejects fractional hole counts without duplicating the validation message", () =>
{
    RuleBasedExtractionResult result = extractor.Extract("2.5 holes per leg");

    Assert(result.InvalidValues.Count(error => error.Contains(nameof(BracketParameters.HolesPerLeg), StringComparison.Ordinal)) == 1,
        "Expected one integer validation error for a fractional hole count.");
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg)),
        "Expected an invalid count not to be returned as an extracted value.");
});

foreach (string holeDiameterPhrase in new[]
{
    "mounting holes of 12 mm diameter",
    "12 mm diameter mounting holes",
    "hole diameter 12 mm",
    "mounting hole diameter is 12 mm"
})
{
    Test($"extracts hole diameter from '{holeDiameterPhrase}' without confusing hole count", () =>
    {
        var result = extractor.Extract(
            $"Create an L-shaped steel mounting bracket with a vertical leg of 250 mm, a horizontal leg of 150 mm, " +
            $"a width of 70 mm, a thickness of 6 mm, an inner bend radius of 5 mm, {holeDiameterPhrase}, " +
            "and 3 holes on each leg.");

        Assert(result.IsComplete, "Expected a complete extraction without conflicts or invalid values.");
        AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
        AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
    });
}

Test("converts units in the mounting-holes-of-diameter phrasing", () =>
{
    var result = extractor.Extract(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, " +
        "bend radius 4 mm, mounting holes of 1.2 cm diameter, and 3 holes per leg.");

    AssertValue(result, nameof(BracketParameters.HoleDiameterMm), 12);
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

Test("detects conflicting hole diameters across supported phrasings", () =>
{
    var result = extractor.Extract(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, " +
        "bend radius 4 mm, mounting holes of 12 mm diameter, hole diameter 14 mm, and 3 holes per leg.");

    Assert(result.Conflicts.TryGetValue(nameof(BracketParameters.HoleDiameterMm), out var values),
        "Expected conflicting hole diameters to be reported.");
    Assert(values!.Count == 2, $"Expected two conflicting values, received {values!.Count}.");
    AssertValue(result, nameof(BracketParameters.HolesPerLeg), 3);
});

foreach (var (input, expected) in new[]
{
    ("20 mm", 20d),
    ("200 mm", 200d),
    ("2000 mm", 2000d),
    ("20 cm", 200d),
    ("2 m", 2000d),
    ("8 in", 203.2d),
    ("8 inches", 203.2d),
    ("8\"", 203.2d)
})
{
    Test($"parses vertical leg length {input}", () =>
    {
        var result = extractor.Extract(CreateDescription(input));
        AssertValue(result, "Leg1LengthMm", expected);
    });
}

Test("converts supported units across the seven parameters", () =>
{
    var result = extractor.Extract(
        "Create an L-bracket with vertical leg 2 meters, horizontal leg 12 centimetres, width 6 centimeters, thickness 5 millimetres, bend radius 4 mm, hole diameter 1 cm, and 3 holes per leg.");

    Assert(result.IsComplete, "Expected a complete extraction without conflicts or invalid values.");
    AssertValue(result, "Leg1LengthMm", 2000);
    AssertValue(result, "Leg2LengthMm", 120);
    AssertValue(result, "WidthMm", 60);
    AssertValue(result, "ThicknessMm", 5);
    AssertValue(result, "BendRadiusMm", 4);
    AssertValue(result, "HoleDiameterMm", 10);
    AssertValue(result, "HolesPerLeg", 3);
});

Test("defaults an omitted bend radius to sheet thickness", () =>
{
    var localResult = extractor.Extract(CreateDescription("200 mm", includeBendRadius: false));
    BendRadiusResolution radius = NaturalLanguageParameterResolver.ResolveBendRadius(5, localResult);

    Assert(radius.IsSuccess, radius.ErrorMessage ?? "Expected a successful radius resolution.");
    Assert(Math.Abs(radius.ValueMm - 5) <= 1e-6, $"Expected default radius 5, received {radius.ValueMm}.");
});

Test("preserves an explicitly supplied bend radius", () =>
{
    var localResult = extractor.Extract(CreateDescription("200 mm", "4 mm"));
    BendRadiusResolution radius = NaturalLanguageParameterResolver.ResolveBendRadius(5, localResult);

    Assert(radius.IsSuccess, radius.ErrorMessage ?? "Expected a successful radius resolution.");
    Assert(Math.Abs(radius.ValueMm - 4) <= 1e-6, $"Expected explicit radius 4, received {radius.ValueMm}.");
});

Test("does not default an explicitly invalid bend radius", () =>
{
    var localResult = extractor.Extract(CreateDescription("200 mm", "-1 mm"));
    BendRadiusResolution radius = NaturalLanguageParameterResolver.ResolveBendRadius(5, localResult);

    Assert(!radius.IsSuccess, "Expected an invalid explicit radius to remain an error.");
    Assert(radius.ErrorMessage?.Contains("BendRadiusMm", StringComparison.OrdinalIgnoreCase) == true,
        "Expected the error to identify BendRadiusMm.");
});

Test("does not default a conflicting bend radius", () =>
{
    var localResult = extractor.Extract(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, thickness 5 mm, bend radius 4 mm and radius 6 mm, hole diameter 10 mm, and 3 holes per leg.");
    BendRadiusResolution radius = NaturalLanguageParameterResolver.ResolveBendRadius(5, localResult);

    Assert(!radius.IsSuccess, "Expected conflicting explicit radii to remain an error.");
    Assert(radius.ErrorMessage?.Contains("conflicting", StringComparison.OrdinalIgnoreCase) == true,
        "Expected the error to identify the conflict.");
});

await TestAsync("uses local fallback and defaults omitted radius to thickness", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(result.IsSuccess, "Expected local NLP to resolve the complete description.");
    Assert(result.ParameterSource == "Local rule-based NLP fallback", "Expected local fallback as the source.");
    Assert(Math.Abs(result.Parameters!.BendRadiusMm - 5) <= 1e-6,
        "Expected an omitted bend radius to default to thickness.");
});

await TestAsync("reports missing parameters from local fallback", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected the incomplete description to require clarification.");
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.WidthMm)),
        "Expected WidthMm to be reported as missing.");
});

await TestAsync("reports conflicting local parameter values", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm and vertical leg 210 mm, " +
        "horizontal leg 120 mm, width 60 mm, thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected conflicting values to require clarification.");
    Assert(result.Conflicts.Any(conflict => conflict.Contains("Leg1LengthMm", StringComparison.Ordinal)),
        "Expected the vertical leg conflict to be reported.");
});

await TestAsync("uses Gemini results and applies the omitted-radius default", async () =>
{
    using var client = CreateGeminiClient(
        """{"Leg1LengthMm":200,"Leg2LengthMm":120,"WidthMm":60,"ThicknessMm":5,"BendRadiusMm":9,"HoleDiameterMm":10,"HolesPerLeg":3}""");
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(result.IsSuccess, "Expected the complete Gemini result to be accepted.");
    Assert(result.ParameterSource == "Gemini API", "Expected Gemini as the source.");
    Assert(Math.Abs(result.Parameters!.BendRadiusMm - 5) <= 1e-6,
        "Expected the local omitted-radius rule to override an unprovided Gemini radius.");
});

await TestAsync("uses one Gemini request when the first attempt succeeds", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => CreateGeminiResponse(HttpStatusCode.OK, CompleteGeminiJson));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));

    NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"));

    Assert(result.IsSuccess, "Expected the first Gemini attempt to succeed.");
    Assert(handler.RequestCount == 1, $"Expected 1 request, received {handler.RequestCount}.");
});

await TestAsync("retries a network failure once and succeeds on the second request", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => throw new HttpRequestException("Simulated network failure."),
        () => CreateGeminiResponse(HttpStatusCode.OK, CompleteGeminiJson));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));

    NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"));

    Assert(result.IsSuccess, "Expected Gemini to succeed after one network retry.");
    Assert(handler.RequestCount == 2, $"Expected 2 requests, received {handler.RequestCount}.");
});

await TestAsync("retries a timeout once and succeeds on the second request", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => throw new TaskCanceledException("Simulated request timeout."),
        () => CreateGeminiResponse(HttpStatusCode.OK, CompleteGeminiJson));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));

    NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"));

    Assert(result.IsSuccess, "Expected Gemini to succeed after one timeout retry.");
    Assert(handler.RequestCount == 2, $"Expected 2 requests, received {handler.RequestCount}.");
});

foreach (HttpStatusCode retryableStatus in new[]
{
    HttpStatusCode.TooManyRequests,
    HttpStatusCode.ServiceUnavailable
})
{
    await TestAsync($"retries HTTP {(int)retryableStatus} once", async () =>
    {
        var handler = new SequenceGeminiHandler(
            () => CreateGeminiResponse(retryableStatus),
            () => CreateGeminiResponse(HttpStatusCode.OK, CompleteGeminiJson));
        using var client = new HttpClient(handler);
        var service = new NaturalLanguageBracketService(
            new GeminiParameterExtractor(client, () => "test-only-key"));

        NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"));

        Assert(result.IsSuccess, $"Expected Gemini to recover from HTTP {(int)retryableStatus}.");
        Assert(handler.RequestCount == 2, $"Expected 2 requests, received {handler.RequestCount}.");
    });
}

await TestAsync("falls back locally after exactly two failed Gemini requests", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => CreateGeminiResponse(HttpStatusCode.ServiceUnavailable),
        () => CreateGeminiResponse(HttpStatusCode.BadGateway));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    var progress = new RecordingProgress();

    NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"), progress);

    Assert(result.IsSuccess, "Expected local NLP to resolve the description after Gemini failed.");
    Assert(result.ParameterSource == "Local rule-based NLP fallback", "Expected local fallback as the source.");
    Assert(handler.RequestCount == 2, $"Expected exactly 2 requests, received {handler.RequestCount}.");
    Assert(progress.Messages.Contains("Checking Gemini AI (attempt 1/2)..."),
        "Expected the first-attempt status.");
    Assert(progress.Messages.Contains("Gemini unavailable. Retrying once..."),
        "Expected the retry status.");
    Assert(progress.Messages.Contains("Using local NLP..."), "Expected the local-fallback status.");
});

foreach (HttpStatusCode nonRetryableStatus in new[]
{
    HttpStatusCode.Unauthorized,
    HttpStatusCode.Forbidden,
    HttpStatusCode.NotFound
})
{
    await TestAsync($"falls back after one HTTP {(int)nonRetryableStatus} response", async () =>
    {
        var handler = new SequenceGeminiHandler(
            () => CreateGeminiResponse(nonRetryableStatus));
        using var client = new HttpClient(handler);
        var service = new NaturalLanguageBracketService(
            new GeminiParameterExtractor(client, () => "test-only-key"));

        NaturalLanguageExtractionResult result = await service.ExtractAsync(CreateDescription("200 mm"));

        Assert(result.IsSuccess, "Expected local NLP to resolve the description after a client error.");
        Assert(handler.RequestCount == 1, $"Expected 1 request, received {handler.RequestCount}.");
    });
}

await TestAsync("merges partial Gemini extraction with local NLP", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => CreateGeminiResponse(HttpStatusCode.OK, """{"Leg1LengthMm":200,"ThicknessMm":5}"""));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(result.IsSuccess, "Expected local NLP to fill parameters missing from Gemini.");
    Assert(result.ParameterSource.StartsWith("Hybrid (", StringComparison.Ordinal),
        "Expected the merged result to report both extraction sources.");
    Assert(Math.Abs(result.Parameters!.Leg2LengthMm - 120) <= 1e-6,
        "Expected the horizontal leg to come from local NLP.");
    Assert(Math.Abs(result.Parameters.BendRadiusMm - 5) <= 1e-6,
        "Expected the omitted bend radius to default to thickness after merging.");
    Assert(handler.RequestCount == 1, "An incomplete successful Gemini response should not be retried.");
});

await TestAsync("rejects conflicting Gemini and local parameter values", async () =>
{
    using var client = CreateGeminiClient("""{"Leg1LengthMm":210}""");
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected the Gemini/local mismatch to require clarification.");
    Assert(result.Conflicts.Any(conflict => conflict.Contains("Gemini returned 210", StringComparison.Ordinal)),
        "Expected the conflicting Gemini value to be shown.");
});

await TestAsync("reports missing parameters after a non-retryable Gemini response", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => CreateGeminiResponse(HttpStatusCode.Unauthorized));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, " +
        "thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected an incomplete local fallback to require clarification.");
    Assert(result.MissingParameters.Contains(nameof(BracketParameters.WidthMm)),
        "Expected WidthMm to be reported as missing.");
    Assert(handler.RequestCount == 1, $"Expected 1 request, received {handler.RequestCount}.");
});

await TestAsync("reports local conflicts after both Gemini attempts fail", async () =>
{
    var handler = new SequenceGeminiHandler(
        () => CreateGeminiResponse(HttpStatusCode.ServiceUnavailable),
        () => CreateGeminiResponse(HttpStatusCode.ServiceUnavailable));
    using var client = new HttpClient(handler);
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(client, () => "test-only-key"));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm and vertical leg 210 mm, " +
        "horizontal leg 120 mm, width 60 mm, thickness 5 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected conflicting local values to require clarification.");
    Assert(result.Conflicts.Any(conflict => conflict.Contains(nameof(BracketParameters.Leg1LengthMm), StringComparison.Ordinal)),
        "Expected the vertical leg conflict to be reported.");
    Assert(handler.RequestCount == 2, $"Expected exactly 2 requests, received {handler.RequestCount}.");
});

await TestAsync("does not default an explicitly invalid radius in local fallback", async () =>
{
    var service = new NaturalLanguageBracketService(
        new GeminiParameterExtractor(apiKeyProvider: () => null));
    NaturalLanguageExtractionResult result = await service.ExtractAsync(
        "Create an L-bracket with vertical leg 200 mm, horizontal leg 120 mm, width 60 mm, " +
        "thickness 5 mm, bend radius -1 mm, hole diameter 10 mm, and 3 holes per leg.");

    Assert(!result.IsSuccess, "Expected an explicitly invalid radius to be rejected.");
    Assert(result.InvalidValues.Any(error => error.Contains("BendRadiusMm", StringComparison.Ordinal)),
        "Expected the invalid bend radius to be identified.");
});

var designValidator = new DesignValidator();

Test("Rule 5 accepts one hole when its center fits", () =>
{
    designValidator.Validate(CreateRule5Bracket(1, 32));
});

Test("Rule 5 accepts two holes exactly touching", () =>
{
    var bracket = CreateRule5Bracket(2, 42);
    designValidator.Validate(bracket);
    AssertCentersJustTouch(bracket);
});

Test("Rule 5 accepts multiple holes at the touching boundary", () =>
{
    var bracket = CreateRule5Bracket(4, 62);
    designValidator.Validate(bracket);
    AssertCentersJustTouch(bracket);
});

Test("Rule 5 rejects two overlapping holes", () =>
{
    AssertRule5Rejected(CreateRule5Bracket(2, 41.99));
});

Test("Rule 5 rejects overlap in a multiple-hole row", () =>
{
    AssertRule5Rejected(CreateRule5Bracket(3, 51.99));
});

Test("ModelGenerator evenly spaces hole centers on both legs", () =>
{
    double[] horizontal = Enumerable.Range(0, 3)
        .Select(index => GetGeneratedHoleCentre(24, 105, 3, index))
        .ToArray();
    double[] vertical = Enumerable.Range(0, 3)
        .Select(index => GetGeneratedHoleCentre(24, 185, 3, index))
        .ToArray();

    AssertSequence(horizontal, new[] { 24d, 64.5d, 105d }, "horizontal leg");
    AssertSequence(vertical, new[] { 24d, 104.5d, 185d }, "vertical leg");
    Assert(
        Math.Abs(GetGeneratedHoleCentre(24, 105, 1, 0) - 24) <= 1e-9,
        "A single generated hole should use the first center.");
});

Test("FreeCAD process uses its own Qt plugins and excludes app-local DLL paths", () =>
{
    string tempRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.FreeCadEnvironment.{Guid.NewGuid():N}");
    string executableDirectory = Path.Combine(tempRoot, "bin");
    string platformPluginDirectory = Path.Combine(tempRoot, "lib", "qt6", "plugins", "platforms");
    string executablePath = Path.Combine(executableDirectory, "FreeCAD.exe");
    string appBaseDirectory = Path.GetFullPath(AppContext.BaseDirectory)
        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    string appLocalOcctDirectory = Path.Combine(appBaseDirectory, "occt", "x64");
    string preservedPathEntry = Path.Combine(tempRoot, "other-tools");
    string? originalPath = Environment.GetEnvironmentVariable("PATH");
    string? originalQtPluginPath = Environment.GetEnvironmentVariable("QT_PLUGIN_PATH");
    string? originalQpaPluginPath = Environment.GetEnvironmentVariable("QT_QPA_PLATFORM_PLUGIN_PATH");

    try
    {
        Directory.CreateDirectory(executableDirectory);
        Directory.CreateDirectory(platformPluginDirectory);
        File.WriteAllText(executablePath, string.Empty);
        File.WriteAllText(Path.Combine(platformPluginDirectory, "qwindows.dll"), string.Empty);

        Environment.SetEnvironmentVariable(
            "PATH",
            string.Join(Path.PathSeparator, appBaseDirectory, appLocalOcctDirectory, preservedPathEntry));
        Environment.SetEnvironmentVariable("QT_PLUGIN_PATH", Path.Combine(tempRoot, "wrong-plugins"));
        Environment.SetEnvironmentVariable("QT_QPA_PLATFORM_PLUGIN_PATH", Path.Combine(tempRoot, "wrong-platforms"));

        var startInfo = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false
        };
        MethodInfo configureEnvironment = typeof(CADAutomation.UI.Form1).GetMethod(
            "ConfigureFreeCadProcessEnvironment",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("FreeCAD environment configurator was not found.");

        configureEnvironment.Invoke(null, new object[] { startInfo, executablePath });

        string[] childPathEntries = startInfo.Environment["PATH"]!
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        Assert(
            !startInfo.Environment.ContainsKey("QT_PLUGIN_PATH"),
            "The child should not inherit QT_PLUGIN_PATH.");
        Assert(
            string.Equals(
                startInfo.Environment["QT_QPA_PLATFORM_PLUGIN_PATH"],
                platformPluginDirectory,
                StringComparison.OrdinalIgnoreCase),
            "The child should use the detected FreeCAD platform plugin directory.");
        Assert(
            string.Equals(childPathEntries[0], executableDirectory, StringComparison.OrdinalIgnoreCase),
            "FreeCAD's executable directory should lead its PATH.");
        Assert(
            childPathEntries.All(path => !path.StartsWith(appBaseDirectory, StringComparison.OrdinalIgnoreCase)),
            "CAD Automation app-local paths should not be present in FreeCAD's PATH.");
        Assert(
            childPathEntries.Contains(preservedPathEntry, StringComparer.OrdinalIgnoreCase),
            "Unrelated inherited PATH entries should be preserved.");
    }
    finally
    {
        Environment.SetEnvironmentVariable("PATH", originalPath);
        Environment.SetEnvironmentVariable("QT_PLUGIN_PATH", originalQtPluginPath);
        Environment.SetEnvironmentVariable("QT_QPA_PLATFORM_PLUGIN_PATH", originalQpaPluginPath);
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }
});

Test("native exporter resolution prefers the installation copy over project build paths", () =>
{
    string tempRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.ExporterResolution.{Guid.NewGuid():N}");
    string appBaseDirectory = Path.Combine(tempRoot, "Install");
    string projectRoot = Path.Combine(tempRoot, "Source");
    string appLocalExporter = Path.Combine(appBaseDirectory, "StlExporter.exe");
    string projectExporter = Path.Combine(projectRoot, "native", "StlExporter", "build", "StlExporter.exe");

    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(appLocalExporter)!);
        Directory.CreateDirectory(Path.GetDirectoryName(projectExporter)!);
        File.WriteAllText(appLocalExporter, "app-local");
        File.WriteAllText(projectExporter, "project-local");

        string? resolved = ResolveNativeExporterForTest(appBaseDirectory, projectRoot, null);
        Assert(
            string.Equals(resolved, appLocalExporter, StringComparison.OrdinalIgnoreCase),
            "The app-local exporter should be selected before development-tree candidates.");

        string configuredExporter = Path.Combine(tempRoot, "Configured", "StlExporter.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(configuredExporter)!);
        File.WriteAllText(configuredExporter, "configured");
        resolved = ResolveNativeExporterForTest(appBaseDirectory, projectRoot, configuredExporter);
        Assert(
            string.Equals(resolved, configuredExporter, StringComparison.OrdinalIgnoreCase),
            "An explicit STL_EXPORTER_PATH should remain the highest-priority override.");
    }
    finally
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }
});

Test("native exporter PATH uses app-local OCCT DLLs without a machine-specific default", () =>
{
    string tempRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.ExporterPath.{Guid.NewGuid():N}");
    string appBaseDirectory = Path.Combine(tempRoot, "Install");
    string appLocalOcctDirectory = Path.Combine(appBaseDirectory, "occt", "x64");
    const string inheritedPath = "inherited-path";

    try
    {
        Directory.CreateDirectory(appLocalOcctDirectory);
        string childPath = BuildNativeExporterPathForTest(
            appBaseDirectory,
            null,
            null,
            inheritedPath);
        string[] entries = childPath.Split(Path.PathSeparator);

        Assert(
            string.Equals(entries[0], appLocalOcctDirectory, StringComparison.OrdinalIgnoreCase),
            "The app-local OCCT directory should be first when no developer overrides are set.");
        Assert(
            string.Equals(entries[1], appBaseDirectory, StringComparison.OrdinalIgnoreCase),
            "The application directory should remain available for Core CLI DLL placement.");
        Assert(entries.Contains(inheritedPath, StringComparer.Ordinal),
            "The parent process PATH should be preserved.");
        Assert(!childPath.Contains(@"C:\OCCT790", StringComparison.OrdinalIgnoreCase),
            "The default child PATH must not depend on C:\\OCCT790.");
    }
    finally
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }
});

Test("native exporter PATH supports Core CLI DLLs beside the application", () =>
{
    string tempRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.ExporterCorePath.{Guid.NewGuid():N}");
    string appBaseDirectory = Path.Combine(tempRoot, "Install");
    const string inheritedPath = "inherited-path";

    try
    {
        Directory.CreateDirectory(appBaseDirectory);
        string childPath = BuildNativeExporterPathForTest(
            appBaseDirectory,
            null,
            null,
            inheritedPath);
        string[] entries = childPath.Split(Path.PathSeparator);

        Assert(
            string.Equals(entries[0], appBaseDirectory, StringComparison.OrdinalIgnoreCase),
            "The app directory should be used when Core places OCCT DLLs beside the application.");
        Assert(entries.Contains(inheritedPath, StringComparer.Ordinal),
            "The parent process PATH should be preserved.");
    }
    finally
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }
});

Test("native exporter PATH retains optional OCCT developer overrides", () =>
{
    string tempRoot = Path.Combine(Path.GetTempPath(), $"CADAutomation.ExporterOverrides.{Guid.NewGuid():N}");
    string appBaseDirectory = Path.Combine(tempRoot, "Install");
    string appLocalOcctDirectory = Path.Combine(appBaseDirectory, "occt", "x64");
    string occtRoot = Path.Combine(tempRoot, "OCCT");
    string occtBinDirectory = Path.Combine(occtRoot, "win64", "vc14", "bin");
    string occtBaseDirectory = Path.Combine(tempRoot, "OCCTBase");
    string tbbDirectory = Path.Combine(
        occtBaseDirectory, "3rdparty-vc14-64", "tbb-2021.13.0-x64", "bin");
    const string inheritedPath = "inherited-path";

    try
    {
        Directory.CreateDirectory(appLocalOcctDirectory);
        Directory.CreateDirectory(occtBinDirectory);
        Directory.CreateDirectory(tbbDirectory);

        string childPath = BuildNativeExporterPathForTest(
            appBaseDirectory,
            occtRoot,
            occtBaseDirectory,
            inheritedPath);
        string[] entries = childPath.Split(Path.PathSeparator);

        Assert(
            string.Equals(entries[0], occtBinDirectory, StringComparison.OrdinalIgnoreCase),
            "An explicit OCCT_ROOT should remain available as a developer override.");
        Assert(
            string.Equals(entries[1], tbbDirectory, StringComparison.OrdinalIgnoreCase),
            "An explicit OCCT_BASE_DIR should contribute its third-party runtime paths.");
        Assert(
            entries.Contains(appLocalOcctDirectory, StringComparer.OrdinalIgnoreCase),
            "App-local OCCT DLLs should remain available as a fallback.");
        Assert(
            string.Equals(entries[^1], inheritedPath, StringComparison.Ordinal),
            "The parent process PATH should remain last.");
    }
    finally
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }
});

Console.WriteLine($"Passed {passed} tests.");

static DesignHistoryEntry PublishTestDesign(
    DesignHistoryStore store,
    string inputMode,
    string? prompt = null)
{
    string stagingDirectory = store.CreateStagingDirectory();
    foreach (string fileName in new[] { "BracketBody.stl", "BracketBody.brep", "BracketDrawing.dxf" })
        File.WriteAllText(Path.Combine(stagingDirectory, fileName), $"test artifact {fileName}");

    return store.Publish(stagingDirectory, CreateTestDesignMetadata(inputMode, prompt));
}

static DesignMetadata CreateTestDesignMetadata(string inputMode, string? prompt = null)
{
    DateTimeOffset createdAtUtc = DateTimeOffset.UtcNow;
    string designId = Guid.NewGuid().ToString("N");
    return new DesignMetadata(
        DesignHistoryStore.CurrentSchemaVersion,
        designId,
        $"Test bracket {designId[..8]}",
        createdAtUtc,
        inputMode,
        inputMode == DesignInputModes.NaturalLanguage ? prompt : null,
        new BracketParameters
        {
            Leg1LengthMm = 250,
            Leg2LengthMm = 150,
            WidthMm = 70,
            ThicknessMm = 6,
            BendRadiusMm = 5,
            HoleDiameterMm = 12,
            HolesPerLeg = 3
        },
        12345.6,
        96.91,
        6,
        new DesignArtifactPaths("BracketBody.stl", "BracketBody.brep", "BracketDrawing.dxf"));
}

void Test(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine($"PASS {name}");
}

static (int ColorIndex, string LineTypeName) ReadDxfLayerStyle(string drawing, string layerName)
{
    string[] lines = drawing.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
        .Select(line => line.Trim())
        .ToArray();
    for (int i = 0; i + 1 < lines.Length; i++)
    {
        if (lines[i] != "0" || lines[i + 1] != "LAYER")
            continue;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int j = i + 2; j + 1 < lines.Length && lines[j] != "0"; j += 2)
            fields[lines[j]] = lines[j + 1];

        if (fields.TryGetValue("2", out string? name) &&
            string.Equals(name, layerName, StringComparison.Ordinal))
        {
            return (
                int.Parse(fields["62"], System.Globalization.CultureInfo.InvariantCulture),
                fields["6"]);
        }
    }

    throw new InvalidDataException($"DXF layer '{layerName}' was not found.");
}

static IReadOnlyList<(string Type, string Layer, int? ColorIndex, string? TrueColor, string? ColorName)>
    ReadDxfEntityStyles(string drawing)
{
    string[] lines = drawing.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
        .Select(line => line.Trim())
        .ToArray();
    var entities = new List<(string Type, string Layer, int? ColorIndex, string? TrueColor, string? ColorName)>();
    string? type = null;
    string layer = string.Empty;
    int? colorIndex = null;
    string? trueColor = null;
    string? colorName = null;

    void AddEntity()
    {
        if (type is not null)
            entities.Add((type, layer, colorIndex, trueColor, colorName));

        type = null;
        layer = string.Empty;
        colorIndex = null;
        trueColor = null;
        colorName = null;
    }

    bool insideEntities = false;
    for (int i = 0; i + 1 < lines.Length; i += 2)
    {
        string code = lines[i];
        string value = lines[i + 1];

        if (!insideEntities)
        {
            if (code == "0" && value == "SECTION" &&
                i + 3 < lines.Length && lines[i + 2] == "2" && lines[i + 3] == "ENTITIES")
            {
                insideEntities = true;
                i += 2;
            }

            continue;
        }

        if (code == "0" && value == "ENDSEC")
        {
            AddEntity();
            break;
        }

        if (code == "0")
        {
            AddEntity();
            type = value;
        }
        else if (type is not null)
        {
            switch (code)
            {
                case "8":
                    layer = value;
                    break;
                case "62":
                    colorIndex = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "420":
                    trueColor = value;
                    break;
                case "430":
                    colorName = value;
                    break;
            }
        }
    }

    return entities;
}

async Task TestAsync(string name, Func<Task> test)
{
    await test();
    passed++;
    Console.WriteLine($"PASS {name}");
}

static HttpClient CreateGeminiClient(string extractedParametersJson) =>
    new(new StubGeminiHandler(extractedParametersJson));

static HttpResponseMessage CreateGeminiResponse(HttpStatusCode statusCode, string? extractedParametersJson = null)
{
    string responseBody;
    if (extractedParametersJson is null)
    {
        responseBody = """{"error":{"message":"Simulated Gemini error."}}""";
    }
    else
    {
        var envelope = new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[] { new { text = extractedParametersJson } }
                    }
                }
            }
        };
        responseBody = JsonSerializer.Serialize(envelope);
    }

    return new HttpResponseMessage(statusCode)
    {
        Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
    };
}

static string CreateDescription(string verticalLeg, string? bendRadius = "4 mm", bool includeBendRadius = true) =>
    $"Create an L-bracket with vertical leg {verticalLeg}, horizontal leg 120 mm, width 60 mm, thickness 5 mm, " +
    $"{(includeBendRadius ? $"bend radius {bendRadius}, " : string.Empty)}" +
    "hole diameter 10 mm, and 3 holes per leg.";

static string NumberToWordsForTest(int value)
{
    string[] smallNumbers =
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
        "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen",
        "eighteen", "nineteen"
    };
    string[] tens =
    {
        "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"
    };

    if (value < 20)
        return smallNumbers[value];
    return value % 10 == 0
        ? tens[value / 10]
        : $"{tens[value / 10]}-{smallNumbers[value % 10]}";
}

static BracketParameters CreateRule5Bracket(int holesPerLeg, double legLength)
{
    return new BracketParameters
    {
        Leg1LengthMm = legLength,
        Leg2LengthMm = legLength,
        WidthMm = 30,
        ThicknessMm = 2,
        BendRadiusMm = 0,
        HoleDiameterMm = 10,
        HolesPerLeg = holesPerLeg
    };
}

static void AssertRule5Rejected(BracketParameters bracket)
{
    try
    {
        new DesignValidator().Validate(bracket);
    }
    catch (DesignRuleException exception)
    {
        Assert(
            exception.Violations.Contains("Mounting holes cannot fit without violating clearances."),
            "Expected Rule 5 to report insufficient hole spacing.");
        Assert(
            GetGeneratedPitch(bracket) < bracket.HoleDiameterMm,
            "Expected generated adjacent holes to overlap.");
        return;
    }

    throw new InvalidOperationException("Expected Rule 5 to reject overlapping holes.");
}

static void AssertCentersJustTouch(BracketParameters bracket)
{
    Assert(
        Math.Abs(GetGeneratedPitch(bracket) - bracket.HoleDiameterMm) <= 1e-9,
        "Expected generated adjacent holes to touch without overlapping.");
}

static double GetGeneratedPitch(BracketParameters bracket)
{
    double first = bracket.BendRadiusMm + bracket.ThicknessMm + 1.5 * bracket.HoleDiameterMm;
    double last = bracket.Leg1LengthMm - 1.5 * bracket.HoleDiameterMm;
    return GetGeneratedHoleCentre(first, last, bracket.HolesPerLeg, 1)
        - GetGeneratedHoleCentre(first, last, bracket.HolesPerLeg, 0);
}

static double GetGeneratedHoleCentre(double first, double last, int count, int index)
{
    MethodInfo method = typeof(ModelGenerator).GetMethod(
        "GetHoleCentre",
        BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("Could not locate ModelGenerator.GetHoleCentre.");

    return (double)(method.Invoke(null, new object[] { first, last, count, index })
        ?? throw new InvalidOperationException("ModelGenerator.GetHoleCentre returned null."));
}

static string? ResolveNativeExporterForTest(
    string appBaseDirectory,
    string projectRoot,
    string? configuredExporter)
{
    MethodInfo method = typeof(ModelGenerator).GetMethod(
        "ResolveNativeExporterExecutable",
        BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("Could not locate ModelGenerator.ResolveNativeExporterExecutable.");

    return (string?)method.Invoke(
        null,
        new object?[] { appBaseDirectory, projectRoot, configuredExporter });
}

static string BuildNativeExporterPathForTest(
    string appBaseDirectory,
    string? occtRoot,
    string? occtBaseDirectory,
    string existingPath)
{
    MethodInfo method = typeof(ModelGenerator).GetMethod(
        "BuildNativeExporterPath",
        BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("Could not locate ModelGenerator.BuildNativeExporterPath.");

    return (string)(method.Invoke(
        null,
        new object?[] { appBaseDirectory, occtRoot, occtBaseDirectory, existingPath })
        ?? throw new InvalidOperationException("ModelGenerator.BuildNativeExporterPath returned null."));
}

static void AssertSequence(double[] actual, double[] expected, string name)
{
    Assert(actual.Length == expected.Length, $"Unexpected number of {name} centers.");
    for (int i = 0; i < expected.Length; i++)
    {
        Assert(
            Math.Abs(actual[i] - expected[i]) <= 1e-9,
            $"Unexpected {name} center at index {i}: expected {expected[i]}, received {actual[i]}.");
    }
}

static void AssertValue(RuleBasedExtractionResult result, string parameter, double expected)
{
    Assert(
        result.ExtractedValues.TryGetValue(parameter, out double actual),
        $"Expected {parameter} to be extracted; missing: {string.Join(", ", result.MissingParameters)}; conflicts: {string.Join(", ", result.Conflicts.Keys)}.");
    Assert(
        Math.Abs(actual - expected) <= 1e-6,
        $"Expected {parameter}={expected}, received {actual}.");
}

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

sealed class StubGeminiHandler : HttpMessageHandler
{
    private readonly string _extractedParametersJson;

    public StubGeminiHandler(string extractedParametersJson)
    {
        _extractedParametersJson = extractedParametersJson;
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var envelope = new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = _extractedParametersJson }
                        }
                    }
                }
            }
        };
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(envelope), Encoding.UTF8, "application/json")
        };
        return Task.FromResult(response);
    }
}

sealed class SequenceGeminiHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _responses;

    public SequenceGeminiHandler(params Func<HttpResponseMessage>[] responses)
    {
        _responses = new Queue<Func<HttpResponseMessage>>(responses);
    }

    public int RequestCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestCount++;
        if (_responses.Count == 0)
            throw new InvalidOperationException("Received an unexpected extra Gemini request.");

        return Task.FromResult(_responses.Dequeue()());
    }
}

sealed class RecordingProgress : IProgress<string>
{
    public List<string> Messages { get; } = new();

    public void Report(string value) => Messages.Add(value);
}
