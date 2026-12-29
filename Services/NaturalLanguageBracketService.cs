using System;
using System.Collections.Generic;
using System.Linq;
using CADAutomation.Models;

namespace CADAutomation.Services;

public enum NaturalLanguageExtractionFailure
{
    None,
    EmptyDescription,
    InvalidBendRadius,
    InvalidLocalValues,
    ConflictingValues,
    MissingParameters,
    InvalidResolvedValues,
    UnsupportedHoleDistribution
}

public sealed record NaturalLanguageExtractionResult(
    BracketParameters? Parameters,
    string ParameterSource,
    string? GeminiFallbackReason,
    IReadOnlyList<string> MissingParameters,
    IReadOnlyList<string> Conflicts,
    IReadOnlyList<string> InvalidValues,
    NaturalLanguageExtractionFailure Failure)
{
    public bool IsSuccess => Parameters is not null;

    public bool NeedsClarification =>
        MissingParameters.Count > 0 || Conflicts.Count > 0 || InvalidValues.Count > 0;

    public string SourceDisplayName => ParameterSource switch
    {
        "Gemini API" => "Gemini AI",
        "Hybrid (Gemini API + Local NLP bend radius)" => "Gemini AI + local NLP bend-radius check",
        "Local rule-based NLP fallback" => "Local rule-based NLP fallback",
        _ when ParameterSource.StartsWith("Hybrid (", StringComparison.Ordinal) =>
            "Hybrid (Gemini AI + local rule-based NLP fallback)",
        _ => ParameterSource
    };
}

public sealed class NaturalLanguageBracketService
{
    private static readonly string[] RequiredParameterNames =
    {
        nameof(BracketParameters.Leg1LengthMm),
        nameof(BracketParameters.Leg2LengthMm),
        nameof(BracketParameters.WidthMm),
        nameof(BracketParameters.ThicknessMm),
        nameof(BracketParameters.BendRadiusMm),
        nameof(BracketParameters.HoleDiameterMm),
        nameof(BracketParameters.HolesPerLeg)
    };

    private readonly GeminiParameterExtractor _geminiExtractor;
    private readonly RuleBasedNlpExtractor _localExtractor;

    public NaturalLanguageBracketService(
        GeminiParameterExtractor? geminiExtractor = null,
        RuleBasedNlpExtractor? localExtractor = null)
    {
        _geminiExtractor = geminiExtractor ?? new GeminiParameterExtractor();
        _localExtractor = localExtractor ?? new RuleBasedNlpExtractor();
    }

    public async Task<NaturalLanguageExtractionResult> ExtractAsync(
        string description,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return Failure(
                NaturalLanguageExtractionFailure.EmptyDescription,
                invalidValues: new[] { "Describe the bracket dimensions before extracting parameters." });
        }

        ParameterExtractionResult geminiResult = await _geminiExtractor
            .ExtractAsync(description, cancellationToken, progress)
            .ConfigureAwait(false);

        if (!geminiResult.IsSuccess)
            progress?.Report("Using local NLP...");

        RuleBasedExtractionResult localResult = _localExtractor.Extract(description);

        if (localResult.UnsupportedDesignMessage is string unsupportedDesignMessage)
        {
            return Failure(
                NaturalLanguageExtractionFailure.UnsupportedHoleDistribution,
                invalidValues: new[] { unsupportedDesignMessage },
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: "Local rule-based NLP fallback");
        }

        if (localResult.HasTotalCountWithoutDistribution &&
            localResult.MissingParameters.Contains(nameof(BracketParameters.HolesPerLeg), StringComparer.OrdinalIgnoreCase))
        {
            return Failure(
                NaturalLanguageExtractionFailure.MissingParameters,
                missingParameters: new[] { nameof(BracketParameters.HolesPerLeg) },
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: "Local rule-based NLP fallback");
        }

        if (geminiResult.IsSuccess)
        {
            if (geminiResult.Parameters is null)
            {
                return Failure(
                    NaturalLanguageExtractionFailure.InvalidResolvedValues,
                    invalidValues: new[] { "Gemini reported success without returning bracket parameters." });
            }

            BendRadiusResolution radiusResolution = NaturalLanguageParameterResolver.ResolveBendRadius(
                geminiResult.Parameters.ThicknessMm,
                localResult);
            if (!radiusResolution.IsSuccess)
            {
                return Failure(
                    NaturalLanguageExtractionFailure.InvalidBendRadius,
                    invalidValues: new[] { radiusResolution.ErrorMessage! },
                    parameterSource: localResult.ExtractedValues.ContainsKey(nameof(BracketParameters.BendRadiusMm))
                        ? "Hybrid (Gemini API + Local NLP bend radius)"
                        : "Gemini API");
            }

            geminiResult.Parameters.BendRadiusMm = radiusResolution.ValueMm;
            string source = localResult.ExtractedValues.ContainsKey(nameof(BracketParameters.BendRadiusMm))
                ? "Hybrid (Gemini API + Local NLP bend radius)"
                : "Gemini API";
            progress?.Report("Gemini AI extraction completed.");
            return Success(geminiResult.Parameters, source);
        }

        IReadOnlyDictionary<string, double> geminiPartial =
            geminiResult.PartialParameters ??
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        if (localResult.InvalidValues.Count > 0)
        {
            return Failure(
                NaturalLanguageExtractionFailure.InvalidLocalValues,
                invalidValues: localResult.InvalidValues,
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: "Local rule-based NLP fallback");
        }

        var merged = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var fromGemini = new List<string>();
        var fromLocal = new List<string>();
        var conflicts = new List<string>();

        foreach (string name in RequiredParameterNames)
        {
            if (localResult.Conflicts.TryGetValue(name, out IReadOnlyList<double>? localConflictingValues))
            {
                conflicts.Add(
                    $"  - {name}: conflicting values in description " +
                    $"({string.Join(", ", localConflictingValues.Select(value => value.ToString("0.##")))}).");
                continue;
            }

            bool hasGemini = geminiPartial.TryGetValue(name, out double geminiValue);
            bool hasLocal = localResult.ExtractedValues.TryGetValue(name, out double localValue);

            if (string.Equals(name, nameof(BracketParameters.BendRadiusMm), StringComparison.OrdinalIgnoreCase))
            {
                if (hasLocal)
                    merged[name] = localValue;
                continue;
            }

            if (hasGemini && hasLocal)
            {
                if (Math.Abs(geminiValue - localValue) > 1e-6)
                {
                    conflicts.Add(
                        $"  - {name}: Gemini returned {geminiValue:0.##}, " +
                        $"but local NLP extracted {localValue:0.##}.");
                    continue;
                }

                merged[name] = geminiValue;
                fromGemini.Add(name);
            }
            else if (hasGemini)
            {
                merged[name] = geminiValue;
                fromGemini.Add(name);
            }
            else if (hasLocal)
            {
                merged[name] = localValue;
                fromLocal.Add(name);
            }
        }

        if (conflicts.Count > 0)
        {
            return Failure(
                NaturalLanguageExtractionFailure.ConflictingValues,
                conflicts: conflicts,
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: GetFallbackSource(fromGemini, fromLocal));
        }

        string thicknessName = nameof(BracketParameters.ThicknessMm);
        string bendRadiusName = nameof(BracketParameters.BendRadiusMm);
        if (merged.TryGetValue(thicknessName, out double thicknessMm))
        {
            BendRadiusResolution radiusResolution = NaturalLanguageParameterResolver.ResolveBendRadius(
                thicknessMm,
                localResult);
            if (!radiusResolution.IsSuccess)
            {
                return Failure(
                    NaturalLanguageExtractionFailure.InvalidBendRadius,
                    invalidValues: new[] { radiusResolution.ErrorMessage! },
                    geminiFallbackReason: geminiResult.ErrorMessage,
                    parameterSource: "Local rule-based NLP fallback");
            }

            merged[bendRadiusName] = radiusResolution.ValueMm;
            if (localResult.ExtractedValues.ContainsKey(bendRadiusName))
                fromLocal.Add(bendRadiusName);
            else
                fromLocal.Add($"{bendRadiusName} (defaulted from {thicknessName})");
        }

        var missing = RequiredParameterNames.Where(name => !merged.ContainsKey(name)).ToList();
        if (missing.Count > 0)
        {
            return Failure(
                NaturalLanguageExtractionFailure.MissingParameters,
                missingParameters: missing,
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: GetFallbackSource(fromGemini, fromLocal));
        }

        var boundsErrors = new List<string>();
        CheckPositiveFinite(merged[nameof(BracketParameters.Leg1LengthMm)], nameof(BracketParameters.Leg1LengthMm), boundsErrors);
        CheckPositiveFinite(merged[nameof(BracketParameters.Leg2LengthMm)], nameof(BracketParameters.Leg2LengthMm), boundsErrors);
        CheckPositiveFinite(merged[nameof(BracketParameters.WidthMm)], nameof(BracketParameters.WidthMm), boundsErrors);
        CheckPositiveFinite(merged[nameof(BracketParameters.ThicknessMm)], nameof(BracketParameters.ThicknessMm), boundsErrors);
        double bendRadius = merged[bendRadiusName];
        if (!double.IsFinite(bendRadius) || bendRadius < 0)
            boundsErrors.Add($"{bendRadiusName} must be a finite number >= 0.");
        CheckPositiveFinite(merged[nameof(BracketParameters.HoleDiameterMm)], nameof(BracketParameters.HoleDiameterMm), boundsErrors);

        double holesRaw = merged[nameof(BracketParameters.HolesPerLeg)];
        if (!double.IsFinite(holesRaw) || holesRaw < 1 || Math.Abs(holesRaw - Math.Round(holesRaw)) > 1e-9)
            boundsErrors.Add($"{nameof(BracketParameters.HolesPerLeg)} must be an integer >= 1.");

        if (boundsErrors.Count > 0)
        {
            return Failure(
                NaturalLanguageExtractionFailure.InvalidResolvedValues,
                invalidValues: boundsErrors,
                geminiFallbackReason: geminiResult.ErrorMessage,
                parameterSource: GetFallbackSource(fromGemini, fromLocal));
        }

        var bracket = new BracketParameters
        {
            Leg1LengthMm = merged[nameof(BracketParameters.Leg1LengthMm)],
            Leg2LengthMm = merged[nameof(BracketParameters.Leg2LengthMm)],
            WidthMm = merged[nameof(BracketParameters.WidthMm)],
            ThicknessMm = merged[nameof(BracketParameters.ThicknessMm)],
            BendRadiusMm = bendRadius,
            HoleDiameterMm = merged[nameof(BracketParameters.HoleDiameterMm)],
            HolesPerLeg = (int)Math.Round(holesRaw)
        };

        string extractionSource = GetFallbackSource(fromGemini, fromLocal);
        progress?.Report("Local parameter extraction completed.");
        return Success(bracket, extractionSource, geminiResult.ErrorMessage);
    }

    private static void CheckPositiveFinite(double value, string name, List<string> errors)
    {
        if (!double.IsFinite(value) || value <= 0)
            errors.Add($"{name} must be a finite number > 0.");
    }

    private static string GetFallbackSource(IReadOnlyCollection<string> fromGemini, IReadOnlyCollection<string> fromLocal) =>
        fromGemini.Count > 0 && fromLocal.Count > 0
            ? $"Hybrid (Gemini API: {string.Join(", ", fromGemini)}; Local NLP: {string.Join(", ", fromLocal)})"
            : "Local rule-based NLP fallback";

    private static NaturalLanguageExtractionResult Success(
        BracketParameters parameters,
        string source,
        string? geminiFallbackReason = null) =>
        new(
            parameters,
            source,
            geminiFallbackReason,
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            NaturalLanguageExtractionFailure.None);

    private static NaturalLanguageExtractionResult Failure(
        NaturalLanguageExtractionFailure failure,
        IReadOnlyList<string>? missingParameters = null,
        IReadOnlyList<string>? conflicts = null,
        IReadOnlyList<string>? invalidValues = null,
        string? geminiFallbackReason = null,
        string parameterSource = "") =>
        new(
            null,
            parameterSource,
            geminiFallbackReason,
            missingParameters ?? Array.Empty<string>(),
            conflicts ?? Array.Empty<string>(),
            invalidValues ?? Array.Empty<string>(),
            failure);
}
