
using System;
using System.Collections.Generic;
using System.Linq;

namespace CADAutomation.Validation;

public class DesignRuleException : Exception
{
    public IReadOnlyList<string> Violations { get; }

    public DesignRuleException(string message)
        : base(message)
    {
        Violations = new[] { message };
    }

    public DesignRuleException(IReadOnlyList<string> violations)
        : base(FormatMessage(violations))
    {
        Violations = violations;
    }

    private static string FormatMessage(IReadOnlyList<string> violations)
    {
        if (violations.Count == 1)
            return violations[0];

        return $"{violations.Count} design rule violations detected:{Environment.NewLine}" +
               string.Join(Environment.NewLine, violations.Select((v, i) => $"  {i + 1}. {v}"));
    }
}
