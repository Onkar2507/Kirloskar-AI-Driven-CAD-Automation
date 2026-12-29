using System;
using System.Linq;
using CADAutomation.Models;

namespace CADAutomation.Services;

public sealed record BendRadiusResolution(double ValueMm, string? ErrorMessage)
{
    public bool IsSuccess => ErrorMessage is null;
}

public static class NaturalLanguageParameterResolver
{
    public static BendRadiusResolution ResolveBendRadius(
        double thicknessMm,
        RuleBasedExtractionResult localResult)
    {
        string parameter = nameof(BracketParameters.BendRadiusMm);

        if (localResult.Conflicts.TryGetValue(parameter, out IReadOnlyList<double>? conflictingValues))
        {
            return new BendRadiusResolution(
                0,
                $"{parameter} has conflicting values in the description ({string.Join(", ", conflictingValues)}).");
        }

        string? invalidValue = localResult.InvalidValues.FirstOrDefault(
            error => error.StartsWith(parameter, StringComparison.OrdinalIgnoreCase));
        if (invalidValue is not null)
            return new BendRadiusResolution(0, invalidValue);

        if (localResult.ExtractedValues.TryGetValue(parameter, out double explicitRadiusMm))
            return new BendRadiusResolution(explicitRadiusMm, null);

        return new BendRadiusResolution(thicknessMm, null);
    }
}
