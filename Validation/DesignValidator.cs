
using System;
using System.Collections.Generic;
using CADAutomation.Models;

namespace CADAutomation.Validation;

public class DesignValidator
{
    public void Validate(BracketParameters bracket)
    {
        var violations = new List<string>();

        // Rule 1: Minimum Thickness
        if (bracket.ThicknessMm < 2.0)
        {
            violations.Add("Thickness must be at least 2.0 mm.");
        }

        // Rule 2: Hole-to-Width Ratio
        if (bracket.HoleDiameterMm > 0.5 * bracket.WidthMm)
        {
            violations.Add("Hole diameter must not exceed 50% of bracket width.");
        }

        // Rule 3: Edge Clearance
        double edgeClearance = 1.5 * bracket.HoleDiameterMm;

        if (edgeClearance > bracket.WidthMm / 2.0)
        {
            violations.Add("Insufficient edge clearance for mounting holes.");
        }

        // Rule 4: Bend Clearance
        double bendClearance =
            bracket.BendRadiusMm +
            bracket.ThicknessMm +
            1.5 * bracket.HoleDiameterMm;

        if (bendClearance > Math.Min(
            bracket.Leg1LengthMm,
            bracket.Leg2LengthMm))
        {
            violations.Add("Insufficient bend clearance for the first mounting hole.");
        }

        // Rule 5: Hole Spacing
        double availableLength =
            Math.Min(bracket.Leg1LengthMm, bracket.Leg2LengthMm)
            - bendClearance - edgeClearance;

double requiredLength =
    (bracket.HolesPerLeg - 1) * bracket.HoleDiameterMm;

        if (availableLength < 0 ||
            requiredLength > availableLength)
        {
            violations.Add("Mounting holes cannot fit without violating clearances.");
        }

        if (violations.Count > 0)
        {
            throw new DesignRuleException(violations);
        }
    }
}
