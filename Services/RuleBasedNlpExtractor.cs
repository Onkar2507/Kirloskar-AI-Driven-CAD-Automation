using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CADAutomation.Models;

namespace CADAutomation.Services;

public sealed record RuleBasedExtractionResult(
    IReadOnlyDictionary<string, double> ExtractedValues,
    IReadOnlyList<string> MissingParameters,
    IReadOnlyDictionary<string, IReadOnlyList<double>> Conflicts,
    IReadOnlyList<string> InvalidValues)
{
    internal string? UnsupportedDesignMessage { get; init; }
    internal bool HasTotalCountWithoutDistribution { get; init; }

    public bool IsComplete =>
        MissingParameters.Count == 0 &&
        Conflicts.Count == 0 &&
        InvalidValues.Count == 0 &&
        UnsupportedDesignMessage is null;
}

public class RuleBasedNlpExtractor
{
    private static readonly RegexOptions Options =
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private const string NumberWordPattern =
        @"(?:zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[-\s]+(?:one|two|three|four|five|six|seven|eight|nine))?";

    private static readonly Dictionary<string, double> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zero"] = 0,
        ["one"] = 1,
        ["two"] = 2,
        ["three"] = 3,
        ["four"] = 4,
        ["five"] = 5,
        ["six"] = 6,
        ["seven"] = 7,
        ["eight"] = 8,
        ["nine"] = 9,
        ["ten"] = 10,
        ["eleven"] = 11,
        ["twelve"] = 12,
        ["thirteen"] = 13,
        ["fourteen"] = 14,
        ["fifteen"] = 15,
        ["sixteen"] = 16,
        ["seventeen"] = 17,
        ["eighteen"] = 18,
        ["nineteen"] = 19,
        ["twenty"] = 20,
        ["thirty"] = 30,
        ["forty"] = 40,
        ["fifty"] = 50,
        ["sixty"] = 60,
        ["seventy"] = 70,
        ["eighty"] = 80,
        ["ninety"] = 90
    };

    private static readonly Regex NumberTokenRegex = new(
        $@"(?:(?<=ø)|(?<![\p{{L}}\d.]))(?<number>-?\d+(?:\.\d+)?|{NumberWordPattern})(?!\d|\.(?=\d))(?:\s*(?<unit>millimeters?|millimetres?|mm|centimeters?|centimetres?|cm|meters?|metres?|m|inches?|in|""))?(?![\p{{L}}])",
        Options);

    private static readonly Regex CommonUnitRegex = new(
        @"\b(?:all\s+)?(?:dimensions?|measurements?|units?)\s*(?:(?:are|specified|given|:|=)\s*)?(?:in\s+)?(?<unit>millimeters?|millimetres?|mm|centimeters?|centimetres?|cm|meters?|metres?|m|inches?|in)\b",
        Options);

    private static readonly Regex AliasBeforeValueGap = new(
        @"^\s*(?:(?:should\s+(?:be|extend|measure|have|stand)|must\s+(?:be|have|stand)|is|are|was|be|of|equals?|measures?|measuring|measured|measure|extends?|extending|extend|projects?|projected|projecting|stands?|standing|length|long|tall|high|wide|thick|size|diameter|has|have|to|about|around|approximately|approx\.?|the|a|an|each|both|on|per|quantity|count|from|wall|outward|by|=|:)\s*)*$",
        Options);

    private static readonly Regex ValueBeforeAliasGap = new(
        @"^\s*(?:(?:long|tall|high|wide|thick|across|diameter|mounting|hole|in\s+(?:diameter|length|width)|of|to|is|are|=|:)\s*)*$",
        Options);

    private static readonly Regex SpacedHoleCountValueBeforeAliasGap = new(
        @"^\s*(?:(?:equally|evenly)\s+spaced\s*)+$",
        Options);

    private static readonly Regex HoleDiameterValueBeforeAliasGap = new(
        @"^\s*(?:(?:each|in|across)\s*)*$",
        Options);

    private static readonly Regex HoleCountWithSizePhrase = new(
        $@"(?<count>\d+(?:\.\d+)?|{NumberWordPattern})\s+(?:\d+(?:\.\d+)?|{NumberWordPattern})\s*(?:millimeters?|millimetres?|mm|centimeters?|centimetres?|cm|meters?|metres?|m|inches?|in|"")?\s+(?:mounting\s+)?(?:holes?|bores?)\s+(?:(?:to|on)\s+(?:each|both)\s+(?:leg|side|arm|flange)|per\s+(?:leg|side|arm|flange))\b",
        Options);

    private static readonly Regex CountSubjectAlias = new(
        @"(?:each|both)\s+(?:leg|side|arm|flange|section)\s+(?:(?:should|must)\s+)?(?:have|has)$",
        Options);

    private static readonly Regex CountSubjectBeforeNumber = new(
        @"\b(?:each|both)\s+(?:of\s+the\s+)?(?:two\s+)?(?:legs?|sides?|arms?|flanges?|sections?)\s+(?:(?:should|must)\s+)?(?:have|has|contain|contains)\s*$",
        Options);

    private static readonly Regex PerLegCountContext = new(
        @"\b(?:per\s+(?:each\s+)?(?:legs?|sides?|arms?|flanges?|sections?)|(?:(?:on|to|along|for)\s+)?(?:each|both|every|the\s+two)\s+(?:of\s+the\s+)?(?:legs?|sides?|arms?|flanges?|sections?))\b",
        Options);

    private static readonly Regex PerLegCountSuffix = new(
        $@"^\s*(?:(?:,\s*)?(?:of\s+)?(?:(?:each|every)\s+)?(?:{NumberWordPattern}|\d+(?:\.\d+)?)\s*(?:millimeters?|millimetres?|mm|centimeters?|centimetres?|cm|meters?|metres?|m|inches?|in)?\s*(?:in\s+)?diameter\s*,?\s*)?(?:[,;:]?\s*)?(?:per\s+(?:each\s+)?(?:legs?|sides?|arms?|flanges?|sections?)|(?:(?:on|to|along|for)\s+)?(?:each|both|every|the\s+two)\s+(?:of\s+the\s+)?(?:legs?|sides?|arms?|flanges?|sections?))\b",
        Options);

    private static readonly Regex HoleAfterCount = new(
        @"^\s+(?:mounting\s+)?(?:holes?|bores?|points?)\b",
        Options);

    private static readonly Regex DiameterWord = new(
        @"\b(?:diameter|dia|size|bore|drill|d)\b|[øØ]",
        Options);

    private static readonly Regex DiameterBeforeNumber = new(
        @"(?:\b(?:diameter|dia|size|bore|drill|d)\b|[øØ])\s*$",
        Options);

    private static readonly Regex Leg1ContextBeforeNumber = new(
        @"\b(?:upright(?:\s+(?:part|side))?|vertical(?:\s+(?:leg|arm|side|section|flange))?|standing\s+(?:side|arm|section)|height)(?:\s+(?:should\s+be|is|must\s+be))?\s*$",
        Options);

    private static readonly Regex PlateWidthSuffix = new(
        @"^\s+width\b",
        Options);

    private static readonly Regex PlateWidthCue = new(
        @"\b(?:wide|width|across|breadth)\b",
        Options);

    private static readonly Regex HoleSubjectBeforeNumber = new(
        @"\b(?:(?:each|every|the|these|those|all)\s+)?(?:mounting\s+)?(?:holes?|bores?)\s+(?:(?:must|should)\s+)?(?:be|is|are|measure|measures|measuring|measured)?\s*$",
        Options);

    private static readonly Regex HoleSubjectAfterMeasurement = new(
        @"^\s+(?:(?:for|on)\s+)?(?:(?:each|the|both)\s+)?(?:mounting\s+)?(?:holes?|bores?)\b",
        Options);

    private static readonly Regex OuterRadiusPrefix = new(
        @"\b(?:outer|outside|external)(?:\s+(?:bend|corner))?\s*$",
        Options);

    private const string EqualDistributionModifierPattern =
        @"(?:(?:are\s+)?(?:equally|evenly)\s+(?:distributed|divided|split)|(?:are\s+)?(?:distributed|divided|split)\s+(?:equally|evenly))";

    private const string HalfDistributionPattern =
        @"half\s+on\s+each\s+(?:(?:of\s+)?the\s+)?(?:two\s+)?(?:legs?|arms?|sides?)";

    private static readonly Regex TotalHoleCountPhrase = new(
        $@"(?:\b(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:mounting\s+)?(?:holes?|bores?)(?:\s+|,\s*)(?:overall|in\s+total|total|altogether|{EqualDistributionModifierPattern}\b|{HalfDistributionPattern}\b)|\b(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:total|overall|altogether)\s+(?:mounting\s+)?(?:holes?|bores?)\b|\btotal\s+of\s+(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:mounting\s+)?(?:holes?|bores?)\b|\b(?:total|overall|altogether)\s+(?:of\s+)?(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:mounting\s+)?(?:holes?|bores?)\b)",
        Options);

    private static readonly Regex EqualHoleDistributionPhrase = new(
        $@"\b(?:{EqualDistributionModifierPattern}\s+(?:between|across)\s+(?:(?:the\s+)?two|both)\s+(?:legs|arms|sides)|{HalfDistributionPattern})\b",
        Options);

    private static readonly Regex DirectionalHoleCountPhrase = new(
        $@"(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:(?:mounting\s+)?(?:holes?|bores?)\s+)?(?:on|in)\s+(?:the\s+)?(?<leg>vertical|upright|horizontal|projecting)\s+(?:leg|arm|side|flange)\b",
        Options);

    private static readonly Regex DirectionalHoleCountSubjectFirstPhrase = new(
        $@"\b(?<leg>vertical|upright|horizontal|projecting)\s+(?:leg|arm|side|flange)\s+(?:has|have|contains?|with|:)\s*(?<count>{NumberWordPattern}|\d+(?:\.\d+)?)\s+(?:(?:mounting\s+)?(?:holes?|bores?|points?))\b",
        Options);

    private const string UnequalHoleDistributionMessage =
        "Unequal hole distribution is not supported. The current bracket model requires the same number of holes on both legs.";

    private const string SingleLegHoleCountMessage =
        "A hole count specified for only one leg cannot determine the shared per-leg count required by the current bracket model.";

    private static readonly Regex SheetGaugeAlias = new(
        @"^sheet[\s-]+gauge$",
        Options);

    private static readonly ParameterRule[] Rules =
    {
        CreateRule(
            nameof(BracketParameters.Leg1LengthMm),
            new[]
            {
                "vertical leg length", "vertical leg", "vertical length", "upright height",
                "standing side", "standing section", "standing arm", "vertical flange", "vertical side",
                "upright part", "upright side",
                "upright section", "height of the bracket", "height of bracket",
                "vertical section", "vertical arm length", "vertical arm", "standing side length",
                "upright leg", "upright", "leg 1 length", "leg 1", "l1", "height", "tall", "high"
            },
            isLength: true),
        CreateRule(
            nameof(BracketParameters.Leg2LengthMm),
            new[]
            {
                "horizontal leg length", "horizontal leg", "horizontal length", "base length",
                "horizontal base", "base flange", "horizontal projection", "bottom part",
                "projecting section", "extend",
                "bottom side", "horizontal arm length", "horizontal arm", "horizontal flange",
                "base extension", "projecting length", "foot length", "horizontal side extends",
                "horizontal side", "horizontal section", "bottom section", "base leg", "bottom leg",
                "horizontal foot", "horizontal leg projects outward by", "projects outward by",
                "sticks out from wall", "sticks out", "projects", "project", "outward",
                "leg 2 length", "leg 2", "l2", "base", "extension", "foot", "long"
            },
            isLength: true),
        CreateRule(
            nameof(BracketParameters.WidthMm),
            new[]
            {
                "bracket width", "plate width", "flange width", "extrusion width",
                "width", "breadth", "wide", "across", "w"
            },
            isLength: true),
        CreateRule(
            nameof(BracketParameters.ThicknessMm),
            new[]
            {
                "plate thickness", "sheet thickness", "material thickness", "wall thickness",
                "stock thickness", "sheet gauge", "thickness", "thick", "plate", "t"
            },
            isLength: true),
        CreateRule(
            nameof(BracketParameters.BendRadiusMm),
            new[]
            {
                "inner bend radius", "inside bend radius", "internal bend radius", "bend radius",
                "inside corner radius", "internal corner radius", "inner corner radius",
                "inside radius", "internal radius", "inner radius", "fillet radius",
                "inside curve radius", "bend r", "ri", "radius", "r"
            },
            isLength: true),
        CreateRule(
            nameof(BracketParameters.HoleDiameterMm),
            new[]
            {
                "mounting hole diameter", "hole diameter", "bore diameter", "drill diameter",
                "mounting hole size", "diameter of each mounting hole", "diameter of each hole",
                "hole size", "diameter", "dia", "d", "mounting bores", "mounting bore",
                "mounting holes", "mounting hole", "bores", "bore", "holes", "hole", "ø"
            },
            isLength: true,
            isHoleDiameter: true),
        CreateRule(
            nameof(BracketParameters.HolesPerLeg),
            new[]
            {
                "mounting holes per leg", "mounting holes on each leg", "mounting holes on each side",
                "mounting holes on each arm", "mounting holes to both arms", "mounting holes on both arms",
                "mounting holes to each arm", "mounting bores per flange",
                "mounting bores to each arm", "mounting points on each leg",
                "mounting points on each side", "mounting points on each arm",
                "holes per leg", "hole per leg", "holes on each leg", "hole on each leg",
                "holes per side", "hole per side", "holes per arm", "hole per arm",
                "holes on each side", "hole on each side", "holes on each arm", "hole on each arm",
                "holes on both sides", "holes to both arms", "holes on both arms",
                "bores per flange", "bores on each flange", "mounting points per leg", "mounting point per leg",
                "number of holes per leg", "number of holes", "each leg should have", "each leg has",
                "each side should have", "each side has", "each arm should have", "each arm has",
                "each leg", "each side", "each arm", "each flange", "both sides",
                "both arms should have", "both arms have", "mounting holes", "mounting bores", "mounting points",
                "holes", "hole", "bores", "bore",
                "quantity", "count", "per leg", "per side", "per arm", "n"
            },
            isInteger: true,
            isHoleCount: true)
    };

    private static readonly string[] RequiredParameters = Rules.Select(rule => rule.Name).ToArray();

    public RuleBasedExtractionResult Extract(string description)
    {
        var extracted = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new Dictionary<string, IReadOnlyList<double>>(StringComparer.OrdinalIgnoreCase);
        var invalidValues = new List<string>();

        if (string.IsNullOrWhiteSpace(description))
        {
            return new RuleBasedExtractionResult(
                extracted,
                RequiredParameters.ToArray(),
                conflicts,
                invalidValues);
        }

        List<NumberToken> numberTokens = FindNumberTokens(description);
        string commonUnit = FindCommonUnit(description);
        HoleDistributionAnalysis holeDistribution = AnalyzeHoleDistribution(description, numberTokens);
        foreach (ParameterRule rule in Rules)
        {
            List<NumberToken> candidates;
            if (rule.IsHoleCount)
            {
                candidates = holeDistribution.UnsupportedMessage is null
                    ? FindParameterValues(rule, description, numberTokens)
                    : new List<NumberToken>();
                candidates.RemoveAll(candidate =>
                    holeDistribution.ExcludedCountSpans.Contains((candidate.Start, candidate.End)));
                candidates.AddRange(holeDistribution.DerivedPerLegCounts);
            }
            else
            {
                candidates = FindParameterValues(rule, description, numberTokens);
            }

            candidates.RemoveAll(candidate =>
                rule.IsLength &&
                string.IsNullOrEmpty(candidate.Unit) &&
                string.IsNullOrEmpty(commonUnit));
            if (candidates.Count == 0)
                continue;

            var convertedValues = new List<double>();
            foreach (NumberToken candidate in candidates)
            {
                double converted = rule.IsLength
                    ? ConvertToMillimetres(
                        candidate.Value,
                        string.IsNullOrEmpty(candidate.Unit) ? commonUnit : candidate.Unit)
                    : candidate.Value;
                convertedValues.Add(converted);

                if (rule.IsInteger && Math.Abs(converted - Math.Round(converted)) > 1e-9)
                    invalidValues.Add($"{rule.Name} must be an integer value (found {candidate.RawValue}).");
            }

            var distinctValues = DeduplicateValues(convertedValues);
            if (distinctValues.Count > 1)
            {
                conflicts[rule.Name] = distinctValues;
            }
            else
            {
                double val = distinctValues[0];
                if (rule.IsInteger && Math.Abs(val - Math.Round(val)) > 1e-9)
                    continue;

                if (!ValidateBounds(rule.Name, val, invalidValues))
                    continue;

                extracted[rule.Name] = val;
            }
        }

        var missing = RequiredParameters
            .Where(p => !extracted.ContainsKey(p) && !conflicts.ContainsKey(p))
            .ToList();

        return new RuleBasedExtractionResult(extracted, missing, conflicts, invalidValues)
        {
            UnsupportedDesignMessage = holeDistribution.UnsupportedMessage,
            HasTotalCountWithoutDistribution = holeDistribution.HasTotalCountWithoutDistribution
        };
    }

    private static HoleDistributionAnalysis AnalyzeHoleDistribution(
        string description,
        IReadOnlyList<NumberToken> numberTokens)
    {
        var excludedCountSpans = new HashSet<(int Start, int End)>();
        var directionalCounts = new Dictionary<string, List<NumberToken>>(StringComparer.OrdinalIgnoreCase)
        {
            ["vertical"] = new(),
            ["horizontal"] = new()
        };

        foreach (Match match in DirectionalHoleCountPhrase.Matches(description)
                     .Cast<Match>()
                     .Concat(DirectionalHoleCountSubjectFirstPhrase.Matches(description).Cast<Match>()))
        {
            if (!TryGetCountToken(match.Groups["count"], numberTokens, out NumberToken token))
                continue;

            excludedCountSpans.Add((token.Start, token.End));
            string legName = match.Groups["leg"].Value;
            string leg = legName.Equals("horizontal", StringComparison.OrdinalIgnoreCase) ||
                         legName.Equals("projecting", StringComparison.OrdinalIgnoreCase)
                ? "horizontal"
                : "vertical";
            directionalCounts[leg].Add(token);
        }

        var derivedCounts = new List<NumberToken>();
        string? unsupportedMessage = null;
        List<double> verticalValues = directionalCounts["vertical"].Select(token => token.Value).Distinct().ToList();
        List<double> horizontalValues = directionalCounts["horizontal"].Select(token => token.Value).Distinct().ToList();
        bool hasDirectionalCounts = verticalValues.Count > 0 || horizontalValues.Count > 0;

        if (hasDirectionalCounts)
        {
            foreach (List<NumberToken> counts in directionalCounts.Values)
            {
                foreach (NumberToken count in counts)
                    excludedCountSpans.Add((count.Start, count.End));
            }

            if (verticalValues.Count == 0 || horizontalValues.Count == 0)
            {
                unsupportedMessage = SingleLegHoleCountMessage;
            }
            else if (verticalValues.Count != 1 ||
                     horizontalValues.Count != 1 ||
                     Math.Abs(verticalValues[0] - horizontalValues[0]) > 1e-9)
            {
                unsupportedMessage = UnequalHoleDistributionMessage;
            }
            else
            {
                NumberToken source = directionalCounts["vertical"][0];
                derivedCounts.Add(source with { Value = verticalValues[0] });
            }
        }

        List<NumberToken> totalCounts = new();
        foreach (Match match in TotalHoleCountPhrase.Matches(description))
        {
            if (TryGetCountToken(match.Groups["count"], numberTokens, out NumberToken token))
            {
                excludedCountSpans.Add((token.Start, token.End));
                totalCounts.Add(token);
            }
        }

        Match[] equalDistributionMatches = EqualHoleDistributionPhrase.Matches(description)
            .Cast<Match>()
            .ToArray();
        var distributionsByTotal = AssociateDistributionsWithTotals(totalCounts, equalDistributionMatches);
        if (totalCounts.Select(total => total.Value).Distinct().Count() > 1)
        {
            unsupportedMessage ??=
                "Conflicting total hole counts are specified. The current bracket model requires one consistent total.";
        }

        foreach (NumberToken total in totalCounts)
        {
            if (!distributionsByTotal.Contains((total.Start, total.End)))
                continue;

            if (Math.Abs(total.Value - Math.Round(total.Value)) > 1e-9 ||
                total.Value < 2 ||
                Math.Abs(total.Value % 2) > 1e-9)
            {
                unsupportedMessage ??=
                    "An equal distribution between two legs requires an even total number of holes.";
                continue;
            }

            derivedCounts.Add(total with
            {
                Value = total.Value / 2,
                RawValue = $"{total.RawValue} total, divided equally"
            });
        }

        return new HoleDistributionAnalysis(
            excludedCountSpans,
            derivedCounts,
            unsupportedMessage,
            totalCounts.Any(total => !distributionsByTotal.Contains((total.Start, total.End))));
    }

    private static HashSet<(int Start, int End)> AssociateDistributionsWithTotals(
        IReadOnlyList<NumberToken> totalCounts,
        IReadOnlyList<Match> distributionMatches)
    {
        var associatedTotals = new HashSet<(int Start, int End)>();
        foreach (Match distribution in distributionMatches)
        {
            NumberToken? nearestTotal = null;
            long nearestDistance = long.MaxValue;
            foreach (NumberToken total in totalCounts)
            {
                bool hasInterveningTotal = totalCounts.Any(other =>
                    (other.Start, other.End) != (total.Start, total.End) &&
                    IsBetween(
                        other.Start,
                        other.End,
                        total.Start,
                        total.End,
                        distribution.Index,
                        distribution.Index + distribution.Length));
                if (hasInterveningTotal)
                    continue;

                long distance = Distance(
                    total.Start,
                    total.End,
                    distribution.Index,
                    distribution.Index + distribution.Length);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestTotal = total;
                }
            }

            if (nearestTotal is NumberToken associatedTotal)
                associatedTotals.Add((associatedTotal.Start, associatedTotal.End));
        }

        return associatedTotals;
    }

    private static bool IsBetween(
        int candidateStart,
        int candidateEnd,
        int firstStart,
        int firstEnd,
        int secondStart,
        int secondEnd)
    {
        int rangeStart = Math.Min(firstStart, secondStart);
        int rangeEnd = Math.Max(firstEnd, secondEnd);
        return candidateStart >= rangeStart && candidateEnd <= rangeEnd &&
               (candidateStart != firstStart || candidateEnd != firstEnd) &&
               (candidateStart != secondStart || candidateEnd != secondEnd);
    }

    private static long Distance(int firstStart, int firstEnd, int secondStart, int secondEnd)
    {
        if (firstEnd <= secondStart)
            return secondStart - firstEnd;
        if (secondEnd <= firstStart)
            return firstStart - secondEnd;
        return 0;
    }

    private static bool TryGetCountToken(
        Group countGroup,
        IReadOnlyList<NumberToken> numberTokens,
        out NumberToken token)
    {
        foreach (NumberToken candidate in numberTokens)
        {
            if (candidate.Start == countGroup.Index &&
                candidate.End == countGroup.Index + countGroup.Length &&
                string.IsNullOrEmpty(candidate.Unit))
            {
                token = candidate;
                return true;
            }
        }

        token = default;
        return false;
    }

    private static string FindCommonUnit(string description)
    {
        Match match = CommonUnitRegex.Match(description);
        return match.Success ? match.Groups["unit"].Value : string.Empty;
    }

    private static ParameterRule CreateRule(
        string name,
        string[] aliases,
        bool isLength = false,
        bool isInteger = false,
        bool isHoleDiameter = false,
        bool isHoleCount = false) =>
        new(name, CreateAliasRegex(aliases), isLength, isInteger, isHoleDiameter, isHoleCount);

    private static Regex CreateAliasRegex(IEnumerable<string> aliases)
    {
        string alternatives = string.Join(
            "|",
            aliases
                .OrderByDescending(alias => alias.Length)
                .Select(alias =>
                {
                    string pattern = Regex.Escape(alias).Replace(@"\ ", @"[\s-]+");
                    string trailingBoundary = alias.Equals("ø", StringComparison.OrdinalIgnoreCase)
                        ? @"(?![\p{L}])"
                        : @"(?![\p{L}\d])";
                    return pattern + trailingBoundary;
                }));
        return new Regex($@"(?<![\p{{L}}\d])(?:{alternatives})", Options);
    }

    private static List<NumberToken> FindNumberTokens(string description)
    {
        var tokens = new List<NumberToken>();
        foreach (Match match in NumberTokenRegex.Matches(description))
        {
            string rawValue = match.Groups["number"].Value;
            if (!TryParseNumber(rawValue, out double value))
            {
                continue;
            }

            tokens.Add(new NumberToken(
                value,
                rawValue,
                match.Groups["unit"].Value,
                match.Index,
                match.Index + match.Length));
        }

        return tokens;
    }

    private static bool TryParseNumber(string rawValue, out double value)
    {
        if (double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;

        string normalized = rawValue.Replace('-', ' ');
        string[] parts = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1 && NumberWords.TryGetValue(parts[0], out value))
            return true;

        if (parts.Length == 2 &&
            NumberWords.TryGetValue(parts[0], out double tens) &&
            tens >= 20 &&
            tens % 10 == 0 &&
            NumberWords.TryGetValue(parts[1], out double ones) &&
            ones is >= 1 and <= 9)
        {
            value = tens + ones;
            return true;
        }

        value = 0;
        return false;
    }

    private static List<NumberToken> FindParameterValues(
        ParameterRule rule,
        string description,
        IReadOnlyList<NumberToken> numberTokens)
    {
        var candidates = new List<NumberToken>();
        var seenSpans = new HashSet<(int Start, int End)>();

        if (rule.IsHoleCount)
        {
            foreach (Match phrase in HoleCountWithSizePhrase.Matches(description))
            {
                Group count = phrase.Groups["count"];
                foreach (NumberToken number in numberTokens)
                {
                    if (number.Start != count.Index ||
                        number.End != count.Index + count.Length ||
                        !string.IsNullOrEmpty(number.Unit))
                    {
                        continue;
                    }

                    if (seenSpans.Add((number.Start, number.End)))
                        candidates.Add(number);
                    break;
                }
            }
        }

        foreach (Match alias in rule.AliasRegex.Matches(description))
        {
            foreach (NumberToken number in numberTokens)
            {
                if (!TryRelateAliasAndNumber(alias, number, rule, description))
                    continue;

                if (seenSpans.Add((number.Start, number.End)))
                    candidates.Add(number);
            }
        }

        return candidates;
    }

    private static bool TryRelateAliasAndNumber(
        Match alias,
        NumberToken number,
        ParameterRule rule,
        string description)
    {
        if (RangesOverlap(alias.Index, alias.Index + alias.Length, number.Start, number.End))
            return false;

        bool aliasBeforeNumber;
        string gap;
        if (alias.Index + alias.Length <= number.Start)
        {
            aliasBeforeNumber = true;
            gap = description.Substring(alias.Index + alias.Length, number.Start - (alias.Index + alias.Length));
            if (!AliasBeforeValueGap.IsMatch(gap))
                return false;
        }
        else if (number.End <= alias.Index)
        {
            aliasBeforeNumber = false;
            gap = description.Substring(number.End, alias.Index - number.End);
            if (!ValueBeforeAliasGap.IsMatch(gap) &&
                !(rule.IsHoleDiameter && HoleDiameterValueBeforeAliasGap.IsMatch(gap)) &&
                !(rule.IsHoleCount && SpacedHoleCountValueBeforeAliasGap.IsMatch(gap)))
                return false;
        }
        else
        {
            return false;
        }

        if (rule.Name.Equals(
                nameof(BracketParameters.BendRadiusMm),
                StringComparison.OrdinalIgnoreCase))
        {
            int clauseStart = FindClauseStart(description, alias.Index);
            string beforeAlias = description[Math.Max(clauseStart, alias.Index - 48)..alias.Index];
            if (OuterRadiusPrefix.IsMatch(beforeAlias))
                return false;
        }

        if (string.Equals(
                rule.Name,
                nameof(BracketParameters.WidthMm),
                StringComparison.OrdinalIgnoreCase) &&
            (alias.Value.Equals("wide", StringComparison.OrdinalIgnoreCase) ||
             alias.Value.Equals("across", StringComparison.OrdinalIgnoreCase)) &&
            IsHoleMeasurementContext(alias, number, description))
        {
            return false;
        }

        if (rule.IsHoleCount)
        {
            if (!string.IsNullOrEmpty(number.Unit))
                return false;

            if (!HasPerLegCountContext(alias, number, description))
                return false;

            if ((aliasBeforeNumber && DiameterWord.IsMatch(gap)) ||
                (!aliasBeforeNumber && DiameterBeforeNumber.IsMatch(description[..number.Start])))
            {
                return false;
            }

            if (aliasBeforeNumber &&
                CountSubjectAlias.IsMatch(alias.Value) &&
                !HoleAfterCount.IsMatch(description[number.End..]))
            {
                return false;
            }
        }

        if (string.Equals(
                rule.Name,
                nameof(BracketParameters.ThicknessMm),
                StringComparison.OrdinalIgnoreCase) &&
            alias.Value.Equals("plate", StringComparison.OrdinalIgnoreCase) &&
            (aliasBeforeNumber ||
                 PlateWidthCue.IsMatch(gap) ||
             PlateWidthSuffix.IsMatch(description[(alias.Index + alias.Length)..])))
        {
            return false;
        }

        if (string.Equals(
                rule.Name,
                nameof(BracketParameters.Leg2LengthMm),
                StringComparison.OrdinalIgnoreCase) &&
            alias.Value.Equals("long", StringComparison.OrdinalIgnoreCase) &&
            Leg1ContextBeforeNumber.IsMatch(description[..number.Start]))
        {
            return false;
        }

        if (string.Equals(
                rule.Name,
                nameof(BracketParameters.ThicknessMm),
                StringComparison.OrdinalIgnoreCase) &&
            SheetGaugeAlias.IsMatch(alias.Value) &&
            string.IsNullOrEmpty(number.Unit))
        {
            return false;
        }

        if (rule.IsHoleDiameter &&
            string.IsNullOrEmpty(number.Unit) &&
            !aliasBeforeNumber &&
            HoleAfterCount.IsMatch(description[number.End..]))
        {
            return false;
        }

        if (rule.IsHoleDiameter &&
            string.IsNullOrEmpty(number.Unit) &&
            !DiameterWord.IsMatch(alias.Value) &&
            !DiameterWord.IsMatch(gap) &&
            !DiameterWord.IsMatch(description[number.End..Math.Min(description.Length, number.End + 24)]))
        {
            return false;
        }

        return true;
    }

    private static bool HasPerLegCountContext(
        Match alias,
        NumberToken number,
        string description)
    {
        if (alias.Value.Equals("n", StringComparison.OrdinalIgnoreCase) ||
            PerLegCountContext.IsMatch(alias.Value))
        {
            return true;
        }

        int clauseStart = FindClauseStart(description, number.Start);
        int clauseEnd = FindClauseEnd(description, number.End);
        string beforeNumber = description[Math.Max(clauseStart, number.Start - 80)..number.Start];
        if (CountSubjectBeforeNumber.IsMatch(beforeNumber))
            return true;

        int aliasEnd = alias.Index + alias.Length;
        string afterAlias = description[aliasEnd..Math.Min(clauseEnd, aliasEnd + 48)];
        return PerLegCountSuffix.IsMatch(afterAlias);
    }

    private static bool IsHoleMeasurementContext(
        Match alias,
        NumberToken number,
        string description)
    {
        int clauseStart = FindClauseStart(description, number.Start);
        string beforeNumber = description[Math.Max(clauseStart, number.Start - 64)..number.Start];
        if (HoleSubjectBeforeNumber.IsMatch(beforeNumber))
            return true;

        int aliasEnd = alias.Index + alias.Length;
        int clauseEnd = FindClauseEnd(description, aliasEnd);
        string afterAlias = description[aliasEnd..Math.Min(clauseEnd, aliasEnd + 64)];
        return HoleSubjectAfterMeasurement.IsMatch(afterAlias);
    }

    private static int FindClauseStart(string text, int position)
    {
        int clauseStart = 0;
        for (int index = position - 1; index >= 0; index--)
        {
            if (text[index] is '.' or ';' or '!' or '?' or '\r' or '\n')
            {
                clauseStart = index + 1;
                break;
            }
        }
        return clauseStart;
    }

    private static int FindClauseEnd(string text, int position)
    {
        for (int index = position; index < text.Length; index++)
        {
            if (text[index] is '.' or ';' or '!' or '?' or '\r' or '\n')
                return index;
        }
        return text.Length;
    }

    private static double ConvertToMillimetres(double value, string unitRaw)
    {
        string unit = unitRaw.Trim().ToLowerInvariant();
        return unit switch
        {
            "" or "mm" or "millimeter" or "millimeters" or "millimetre" or "millimetres" => value,
            "cm" or "centimeter" or "centimeters" or "centimetre" or "centimetres" => value * 10.0,
            "m" or "meter" or "meters" or "metre" or "metres" => value * 1000.0,
            "in" or "inch" or "inches" or "\"" => value * 25.4,
            _ => value
        };
    }

    private static List<double> DeduplicateValues(IEnumerable<double> values)
    {
        var distinct = new List<double>();
        foreach (double value in values)
        {
            if (!distinct.Any(existing => Math.Abs(existing - value) <= 1e-6))
            {
                distinct.Add(value);
            }
        }
        return distinct;
    }

    private static bool ValidateBounds(string parameter, double value, List<string> invalidValues)
    {
        if (!double.IsFinite(value))
        {
            invalidValues.Add($"{parameter} must be a finite number.");
            return false;
        }

        if (string.Equals(parameter, nameof(BracketParameters.BendRadiusMm), StringComparison.OrdinalIgnoreCase))
        {
            if (value < 0)
            {
                invalidValues.Add($"{parameter} must be >= 0 mm (found {value:0.##}).");
                return false;
            }
            return true;
        }

        if (string.Equals(parameter, nameof(BracketParameters.HolesPerLeg), StringComparison.OrdinalIgnoreCase))
        {
            if (value < 1 || Math.Abs(value - Math.Round(value)) > 1e-9)
            {
                invalidValues.Add($"{parameter} must be an integer >= 1 (found {value:0.##}).");
                return false;
            }
            return true;
        }

        if (value <= 0)
        {
            invalidValues.Add($"{parameter} must be > 0 mm (found {value:0.##}).");
            return false;
        }

        return true;
    }

    private static bool RangesOverlap(int startA, int endA, int startB, int endB) =>
        startA < endB && startB < endA;

    private sealed record ParameterRule(
        string Name,
        Regex AliasRegex,
        bool IsLength,
        bool IsInteger,
        bool IsHoleDiameter = false,
        bool IsHoleCount = false);

    private sealed record HoleDistributionAnalysis(
        HashSet<(int Start, int End)> ExcludedCountSpans,
        IReadOnlyList<NumberToken> DerivedPerLegCounts,
        string? UnsupportedMessage,
        bool HasTotalCountWithoutDistribution);

    private readonly record struct NumberToken(
        double Value,
        string RawValue,
        string Unit,
        int Start,
        int End);
}
