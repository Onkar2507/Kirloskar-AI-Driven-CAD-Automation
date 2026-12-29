using System;
using System.IO;
using System.Runtime.InteropServices;
using CADAutomation.Generators;
using CADAutomation.Models;
using CADAutomation.Services;
using CADAutomation.Validation;

namespace CADAutomation.UI.Services;

public sealed record BracketGenerationOutput(
    string OutputDirectory,
    string BrepPath,
    string DxfPath,
    GenerationResult Generation);

public sealed class BracketGenerationService
{
    private static readonly object OcctInitializationLock = new();
    private static IntPtr _occtKernelHandle;

    private readonly DesignValidator _validator = new();
    private readonly ModelGenerator _modelGenerator = new();
    private readonly DxfDrawingGenerator _drawingGenerator = new();

    public BracketGenerationOutput Generate(
        BracketParameters bracket,
        string resultsRoot,
        string inputMode = DesignInputModes.Manual,
        string? originalNaturalLanguagePrompt = null)
    {
        ArgumentNullException.ThrowIfNull(bracket);
        ArgumentException.ThrowIfNullOrWhiteSpace(resultsRoot);
        if (inputMode is not (DesignInputModes.Manual or DesignInputModes.NaturalLanguage))
            throw new ArgumentOutOfRangeException(nameof(inputMode), "The input mode is not supported.");
        if (inputMode == DesignInputModes.Manual && originalNaturalLanguagePrompt is not null)
            throw new ArgumentException("Manual generation cannot include a natural-language prompt.",
                nameof(originalNaturalLanguagePrompt));

        _validator.Validate(bracket);
        InitializeOcctRuntime();

        var historyStore = new DesignHistoryStore(resultsRoot);
        string stagingDirectory = historyStore.CreateStagingDirectory();
        try
        {
            GenerationResult generation = _modelGenerator.Generate(bracket, stagingDirectory);
            string stagingDxfPath = Path.Combine(stagingDirectory, "BracketDrawing.dxf");
            _drawingGenerator.Generate(bracket, generation.MassGrams, stagingDxfPath);

            DateTimeOffset createdAtUtc = DateTimeOffset.UtcNow;
            string designId = Guid.NewGuid().ToString("N");
            var metadata = new DesignMetadata(
                DesignHistoryStore.CurrentSchemaVersion,
                designId,
                $"L-Bracket {createdAtUtc:yyyy-MM-dd HH:mm:ss} UTC ({designId[..8]})",
                createdAtUtc,
                inputMode,
                inputMode == DesignInputModes.NaturalLanguage ? originalNaturalLanguagePrompt : null,
                new BracketParameters
                {
                    Leg1LengthMm = bracket.Leg1LengthMm,
                    Leg2LengthMm = bracket.Leg2LengthMm,
                    WidthMm = bracket.WidthMm,
                    ThicknessMm = bracket.ThicknessMm,
                    BendRadiusMm = bracket.BendRadiusMm,
                    HoleDiameterMm = bracket.HoleDiameterMm,
                    HolesPerLeg = bracket.HolesPerLeg
                },
                generation.VolumeMm3,
                generation.MassGrams,
                generation.HoleCount,
                new DesignArtifactPaths("BracketBody.stl", "BracketBody.brep", "BracketDrawing.dxf"));

            DesignHistoryEntry entry = historyStore.Publish(stagingDirectory, metadata);
            var publishedGeneration = generation with { StlPath = entry.StlPath };
            return new BracketGenerationOutput(
                entry.DesignDirectory,
                entry.BrepPath,
                entry.DxfPath,
                publishedGeneration);
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);
        }
    }

    private static void InitializeOcctRuntime()
    {
        if (_occtKernelHandle != IntPtr.Zero)
            return;

        lock (OcctInitializationLock)
        {
            if (_occtKernelHandle != IntPtr.Zero)
                return;

            string architecture = Environment.Is64BitProcess ? "x64" : "x86";
            string nativeDirectory = Path.Combine(AppContext.BaseDirectory, "occt", architecture);
            string kernelPath = Path.Combine(nativeDirectory, "TKernel.dll");
            if (!File.Exists(kernelPath))
            {
                throw new FileNotFoundException(
                    $"OCCT runtime files were not deployed to the expected directory '{nativeDirectory}'.",
                    kernelPath);
            }

            CADAutomation.OcctConfiguration.Configure();

            try
            {
                _occtKernelHandle = NativeLibrary.Load(kernelPath);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"OCCT runtime initialization failed while loading '{kernelPath}': {exception.Message}",
                    exception);
            }
        }
    }
}
