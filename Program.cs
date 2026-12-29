using System.Text.Json;
using CADAutomation;
using CADAutomation.Generators;
using CADAutomation.Models;
using CADAutomation.Services;
using CADAutomation.Validation;

OcctConfiguration.Configure();

if (args.Length > 0 && string.Equals(args[0], "--test-cases", StringComparison.OrdinalIgnoreCase))
{
    RunAssignmentTestCases();
    return;
}

if (args.Length > 0 && string.Equals(args[0], "--input", StringComparison.OrdinalIgnoreCase))
{
    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
    {
        Console.Error.WriteLine("Missing JSON file path. Usage: CADAutomation --input <path/to/bracket.json>");
        Environment.ExitCode = 1;
        return;
    }

    Environment.ExitCode = RunFromJsonInput(args[1]);
    return;
}

if (args.Length > 0 && string.Equals(args[0], "--natural-language", StringComparison.OrdinalIgnoreCase))
{
    string? descriptionArg = args.Length >= 2 ? string.Join(" ", args.Skip(1)) : null;
    Environment.ExitCode = await RunFromNaturalLanguageAsync(descriptionArg);
    return;
}

var bracket = new BracketParameters
{
    Leg1LengthMm = 200,
    Leg2LengthMm = 120,
    WidthMm = 60,
    ThicknessMm = 5,
    BendRadiusMm = 4,
    HoleDiameterMm = 10,
    HolesPerLeg = 3
};

try
{
    new DesignValidator().Validate(bracket);
    Console.WriteLine("Generating rounded OpenCascade bracket...");
    GenerationResult result = new ModelGenerator().Generate(bracket);

    string dxfPath = Path.Combine(Path.GetDirectoryName(result.StlPath)!, "BracketDrawing.dxf");
    new DxfDrawingGenerator().Generate(bracket, result.MassGrams, dxfPath);

    Console.WriteLine("Rounded OpenCascade bracket generated successfully.");
    Console.WriteLine($"Through-holes created: {result.HoleCount}");
    Console.WriteLine($"Final volume: {result.VolumeMm3:F2} mm3");
    Console.WriteLine($"Steel mass: {result.MassGrams:F2} g");
    Console.WriteLine($"STL saved at: {result.StlPath}");
    Console.WriteLine($"DXF saved at: {dxfPath}");
}
catch (DesignRuleException ex)
{
    Console.WriteLine($"Design validation failed: {ex.Message}");
}
catch (Exception ex)
{
    Console.WriteLine($"3D generation failed: {ex.Message}");
}

static void RunAssignmentTestCases()
{
    var validator = new DesignValidator();
    var modelGenerator = new ModelGenerator();
    var dxfGenerator = new DxfDrawingGenerator();

    string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
    string testCasesRoot = Path.Combine(projectRoot, "Outputs", "TestCases");

    var testCases = new (string Name, string FolderName, BracketParameters Parameters)[]
    {
        (
            "Compact",
            "Compact",
            new BracketParameters
            {
                Leg1LengthMm = 100,
                Leg2LengthMm = 80,
                WidthMm = 40,
                ThicknessMm = 3,
                BendRadiusMm = 3,
                HoleDiameterMm = 8,
                HolesPerLeg = 2
            }
        ),
        (
            "Heavy-duty",
            "HeavyDuty",
            new BracketParameters
            {
                Leg1LengthMm = 400,
                Leg2LengthMm = 250,
                WidthMm = 100,
                ThicknessMm = 8,
                BendRadiusMm = 10,
                HoleDiameterMm = 16,
                HolesPerLeg = 4
            }
        ),
        (
            "Invalid",
            "Invalid",
            new BracketParameters
            {
                Leg1LengthMm = 60,
                Leg2LengthMm = 50,
                WidthMm = 20,
                ThicknessMm = 1.5,
                BendRadiusMm = 2,
                HoleDiameterMm = 12,
                HolesPerLeg = 3
            }
        )
    };

    var summaries = new List<string>();

    foreach (var (name, folderName, parameters) in testCases)
    {
        Console.WriteLine();
        Console.WriteLine($"========================================");
        Console.WriteLine($"TEST CASE: {name}");
        Console.WriteLine(
            $"Parameters: L1={parameters.Leg1LengthMm}, L2={parameters.Leg2LengthMm}, " +
            $"W={parameters.WidthMm}, T={parameters.ThicknessMm}, R={parameters.BendRadiusMm}, " +
            $"D={parameters.HoleDiameterMm}, N={parameters.HolesPerLeg}");
        Console.WriteLine($"========================================");

        try
        {
            validator.Validate(parameters);
        }
        catch (DesignRuleException ex)
        {
            Console.WriteLine($"[REJECTED] Design validation failed: {ex.Message}");
            Console.WriteLine("Skipping 3D BREP/STL and 2D DXF generation.");
            summaries.Add($"{name}: REJECTED (DesignRuleException: {ex.Message})");
            continue;
        }

        try
        {
            string caseOutputDir = Path.Combine(testCasesRoot, folderName);
            Directory.CreateDirectory(caseOutputDir);

            GenerationResult result = modelGenerator.Generate(parameters, caseOutputDir);
            string brepPath = Path.Combine(caseOutputDir, "BracketBody.brep");
            string dxfPath = Path.Combine(caseOutputDir, "BracketDrawing.dxf");
            dxfGenerator.Generate(parameters, result.MassGrams, dxfPath);

            Console.WriteLine($"[PASSED] {name} generated successfully.");
            Console.WriteLine($"Through-holes created: {result.HoleCount}");
            Console.WriteLine($"Final volume: {result.VolumeMm3:F2} mm3");
            Console.WriteLine($"Steel mass: {result.MassGrams:F2} g");
            Console.WriteLine($"BREP saved at: {brepPath}");
            Console.WriteLine($"STL saved at:  {result.StlPath}");
            Console.WriteLine($"DXF saved at:  {dxfPath}");

            summaries.Add(
                $"{name}: PASSED | Holes={result.HoleCount} | Vol={result.VolumeMm3:F2} mm3 | " +
                $"Mass={result.MassGrams:F2} g | Dir={caseOutputDir}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAILED] Generation error: {ex.Message}");
            summaries.Add($"{name}: FAILED ({ex.Message})");
        }
    }

    Console.WriteLine();
    Console.WriteLine("========================================");
    Console.WriteLine("TEST CASE SUMMARY");
    Console.WriteLine("========================================");
    foreach (string line in summaries)
    {
        Console.WriteLine(line);
    }
}

static int RunFromJsonInput(string inputPath)
{
    string fullInputPath = Path.GetFullPath(inputPath);
    if (!File.Exists(fullInputPath))
    {
        Console.Error.WriteLine($"Error: JSON input file not found: {fullInputPath}");
        return 1;
    }

    string json;
    try
    {
        json = File.ReadAllText(fullInputPath);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: Could not read JSON input file '{fullInputPath}': {ex.Message}");
        return 1;
    }

    BracketParameters bracket;
    try
    {
        bracket = ParseAndCheckBracketJson(json);
    }
    catch (JsonException ex)
    {
        Console.Error.WriteLine($"Error: Malformed JSON in '{fullInputPath}': {ex.Message}");
        return 1;
    }
    catch (InvalidDataException ex)
    {
        Console.Error.WriteLine($"Error: Invalid JSON input in '{fullInputPath}': {ex.Message}");
        return 1;
    }

    Console.WriteLine($"Loaded JSON parameters from: {fullInputPath}");
    Console.WriteLine(
        $"Parameters: L1={bracket.Leg1LengthMm}, L2={bracket.Leg2LengthMm}, " +
        $"W={bracket.WidthMm}, T={bracket.ThicknessMm}, R={bracket.BendRadiusMm}, " +
        $"D={bracket.HoleDiameterMm}, N={bracket.HolesPerLeg}");

    try
    {
        new DesignValidator().Validate(bracket);
    }
    catch (DesignRuleException ex)
    {
        Console.Error.WriteLine($"Design validation failed: {ex.Message}");
        return 2;
    }

    try
    {
        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        string caseName = Path.GetFileNameWithoutExtension(fullInputPath);
        if (string.IsNullOrWhiteSpace(caseName))
            caseName = "bracket";

        string outputDirectory = Path.Combine(projectRoot, "Outputs", "FromJson", caseName);
        Directory.CreateDirectory(outputDirectory);

        Console.WriteLine($"Generating rounded OpenCascade bracket into: {outputDirectory}");
        GenerationResult result = new ModelGenerator().Generate(bracket, outputDirectory);
        string brepPath = Path.Combine(outputDirectory, "BracketBody.brep");
        string dxfPath = Path.Combine(outputDirectory, "BracketDrawing.dxf");
        new DxfDrawingGenerator().Generate(bracket, result.MassGrams, dxfPath);

        Console.WriteLine("JSON-driven bracket generated successfully.");
        Console.WriteLine($"Through-holes created: {result.HoleCount}");
        Console.WriteLine($"Final volume: {result.VolumeMm3:F2} mm3");
        Console.WriteLine($"Steel mass: {result.MassGrams:F2} g");
        Console.WriteLine($"BREP saved at: {brepPath}");
        Console.WriteLine($"STL saved at:  {result.StlPath}");
        Console.WriteLine($"DXF saved at:  {dxfPath}");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Generation failed: {ex.Message}");
        return 3;
    }
}

static BracketParameters ParseAndCheckBracketJson(string json)
{
    var documentOptions = new JsonDocumentOptions
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    using JsonDocument doc = JsonDocument.Parse(json, documentOptions);
    if (doc.RootElement.ValueKind != JsonValueKind.Object)
        throw new InvalidDataException("Root JSON value must be an object containing bracket parameters.");

    var presentProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
    {
        if (prop.Value.ValueKind != JsonValueKind.Null)
        {
            presentProperties.Add(prop.Name);
        }
    }

    string[] requiredProperties =
    {
        nameof(BracketParameters.Leg1LengthMm),
        nameof(BracketParameters.Leg2LengthMm),
        nameof(BracketParameters.WidthMm),
        nameof(BracketParameters.ThicknessMm),
        nameof(BracketParameters.BendRadiusMm),
        nameof(BracketParameters.HoleDiameterMm),
        nameof(BracketParameters.HolesPerLeg)
    };

    var missing = requiredProperties.Where(p => !presentProperties.Contains(p)).ToList();
    if (missing.Count > 0)
    {
        throw new InvalidDataException($"Missing required parameter(s): {string.Join(", ", missing)}.");
    }

    var serializerOptions = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    BracketParameters bracket = JsonSerializer.Deserialize<BracketParameters>(json, serializerOptions)
        ?? throw new InvalidDataException("JSON deserialized to null.");

    var invalidValues = new List<string>();
    CheckPositiveFinite(bracket.Leg1LengthMm, nameof(BracketParameters.Leg1LengthMm), invalidValues);
    CheckPositiveFinite(bracket.Leg2LengthMm, nameof(BracketParameters.Leg2LengthMm), invalidValues);
    CheckPositiveFinite(bracket.WidthMm, nameof(BracketParameters.WidthMm), invalidValues);
    CheckPositiveFinite(bracket.ThicknessMm, nameof(BracketParameters.ThicknessMm), invalidValues);
    if (!double.IsFinite(bracket.BendRadiusMm) || bracket.BendRadiusMm < 0)
        invalidValues.Add($"{nameof(BracketParameters.BendRadiusMm)} must be a finite number >= 0.");
    CheckPositiveFinite(bracket.HoleDiameterMm, nameof(BracketParameters.HoleDiameterMm), invalidValues);
    if (bracket.HolesPerLeg <= 0)
        invalidValues.Add($"{nameof(BracketParameters.HolesPerLeg)} must be an integer >= 1.");

    if (invalidValues.Count > 0)
    {
        throw new InvalidDataException(string.Join(" ", invalidValues));
    }

    return bracket;
}

static async Task<int> RunFromNaturalLanguageAsync(string? descriptionArg)
{
    string? description = descriptionArg;
    if (string.IsNullOrWhiteSpace(description))
    {
        Console.WriteLine("Describe the L-bracket you want to generate (include L1/vertical leg, L2/horizontal leg, width, thickness, bend radius, hole diameter, and holes per leg):");
        Console.Write("> ");
        description = Console.ReadLine();
    }

    if (string.IsNullOrWhiteSpace(description))
    {
        Console.Error.WriteLine("Error: No bracket description provided.");
        return 1;
    }

    Console.WriteLine("Attempting parameter extraction using Gemini API (primary)...");
    NaturalLanguageExtractionResult extraction = await new NaturalLanguageBracketService().ExtractAsync(description);
    if (extraction.GeminiFallbackReason is not null)
    {
        Console.Error.WriteLine(
            $"Gemini extraction did not produce a complete result: {extraction.GeminiFallbackReason}");
        Console.WriteLine("Falling back to local rule-based NLP parser on the original description...");
    }

    if (!extraction.IsSuccess)
    {
        switch (extraction.Failure)
        {
            case NaturalLanguageExtractionFailure.UnsupportedHoleDistribution:
                Console.Error.WriteLine(string.Join(" ", extraction.InvalidValues));
                break;
            case NaturalLanguageExtractionFailure.InvalidBendRadius:
                Console.Error.WriteLine($"Invalid bend radius: {string.Join(" ", extraction.InvalidValues)}");
                break;
            case NaturalLanguageExtractionFailure.InvalidLocalValues:
                Console.Error.WriteLine("Invalid parameter value(s) detected by local NLP parser:");
                foreach (string error in extraction.InvalidValues)
                    Console.Error.WriteLine($"  - {error}");
                break;
            case NaturalLanguageExtractionFailure.ConflictingValues:
                Console.Error.WriteLine("Conflicting parameter value(s) detected. Please clarify and try again:");
                foreach (string conflict in extraction.Conflicts)
                    Console.Error.WriteLine(conflict);
                break;
            case NaturalLanguageExtractionFailure.MissingParameters:
                Console.Error.WriteLine(
                    $"Could not generate bracket because {extraction.MissingParameters.Count} " +
                    "required parameter(s) are still missing:");
                foreach (string missing in extraction.MissingParameters)
                    Console.Error.WriteLine($"  - {missing}");
                Console.Error.WriteLine("Please provide the missing value(s) and try again.");
                break;
            case NaturalLanguageExtractionFailure.InvalidResolvedValues:
                Console.Error.WriteLine(
                    $"Invalid resolved parameter value(s): {string.Join(" ", extraction.InvalidValues)}");
                break;
            default:
                Console.Error.WriteLine(string.Join(" ", extraction.InvalidValues));
                break;
        }

        return extraction.Failure == NaturalLanguageExtractionFailure.EmptyDescription ? 1 : 4;
    }

    BracketParameters bracket = extraction.Parameters
        ?? throw new InvalidOperationException("Natural-language extraction succeeded without bracket parameters.");
    Console.WriteLine($"Parameter source: {extraction.ParameterSource}");
    Console.WriteLine("Extracted parameters:");
    Console.WriteLine(
        $"  L1={bracket.Leg1LengthMm}, L2={bracket.Leg2LengthMm}, " +
        $"W={bracket.WidthMm}, T={bracket.ThicknessMm}, R={bracket.BendRadiusMm}, " +
        $"D={bracket.HoleDiameterMm}, N={bracket.HolesPerLeg}");

    try
    {
        new DesignValidator().Validate(bracket);
    }
    catch (DesignRuleException ex)
    {
        Console.Error.WriteLine($"Design validation failed: {ex.Message}");
        return 2;
    }

    try
    {
        string projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        string runFolder = $"bracket-{DateTime.Now:yyyyMMdd-HHmmss}";
        string outputDirectory = Path.Combine(projectRoot, "Outputs", "FromNaturalLanguage", runFolder);
        Directory.CreateDirectory(outputDirectory);

        Console.WriteLine($"Generating rounded OpenCascade bracket into: {outputDirectory}");
        GenerationResult result = new ModelGenerator().Generate(bracket, outputDirectory);
        string brepPath = Path.Combine(outputDirectory, "BracketBody.brep");
        string dxfPath = Path.Combine(outputDirectory, "BracketDrawing.dxf");
        new DxfDrawingGenerator().Generate(bracket, result.MassGrams, dxfPath);

        Console.WriteLine("Natural-language bracket generated successfully.");
        Console.WriteLine($"Through-holes created: {result.HoleCount}");
        Console.WriteLine($"Final volume: {result.VolumeMm3:F2} mm3");
        Console.WriteLine($"Steel mass: {result.MassGrams:F2} g");
        Console.WriteLine($"BREP saved at: {brepPath}");
        Console.WriteLine($"STL saved at:  {result.StlPath}");
        Console.WriteLine($"DXF saved at:  {dxfPath}");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Generation failed: {ex.Message}");
        return 3;
    }
}

static void CheckPositiveFinite(double value, string name, List<string> errors)
{
    if (!double.IsFinite(value) || value <= 0)
    {
        errors.Add($"{name} must be a finite number > 0.");
    }
}
