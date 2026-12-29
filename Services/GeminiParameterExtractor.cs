using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CADAutomation.Models;

namespace CADAutomation.Services;

public sealed record ParameterExtractionResult(
    bool IsSuccess,
    BracketParameters? Parameters,
    IReadOnlyList<string> MissingParameters,
    string? ErrorMessage,
    IReadOnlyDictionary<string, double>? PartialParameters = null)
{
    public bool NeedsClarification => MissingParameters.Count > 0;

    public static ParameterExtractionResult Success(BracketParameters parameters) =>
        new(true, parameters, Array.Empty<string>(), null, null);

    public static ParameterExtractionResult ClarificationRequired(
        IReadOnlyList<string> missingParameters,
        string message,
        IReadOnlyDictionary<string, double>? partialParameters = null) =>
        new(false, null, missingParameters, message, partialParameters);

    public static ParameterExtractionResult Failure(string errorMessage) =>
        new(false, null, Array.Empty<string>(), errorMessage, null);
}

public class GeminiParameterExtractor
{
    public const string DefaultModel = "gemini-3.5-flash-lite";
    private const string ApiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/models";
    private const int MaxAttempts = 2;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly string[] RequiredParameters =
    {
        nameof(BracketParameters.Leg1LengthMm),
        nameof(BracketParameters.Leg2LengthMm),
        nameof(BracketParameters.WidthMm),
        nameof(BracketParameters.ThicknessMm),
        nameof(BracketParameters.BendRadiusMm),
        nameof(BracketParameters.HoleDiameterMm),
        nameof(BracketParameters.HolesPerLeg)
    };

    private static readonly Dictionary<string, string> FriendlyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(BracketParameters.Leg1LengthMm)] = "Leg 1 / vertical leg length (mm)",
        [nameof(BracketParameters.Leg2LengthMm)] = "Leg 2 / horizontal leg length (mm)",
        [nameof(BracketParameters.WidthMm)] = "Bracket width (mm)",
        [nameof(BracketParameters.ThicknessMm)] = "Plate thickness (mm)",
        [nameof(BracketParameters.BendRadiusMm)] = "Inner bend radius (mm)",
        [nameof(BracketParameters.HoleDiameterMm)] = "Mounting hole diameter (mm)",
        [nameof(BracketParameters.HolesPerLeg)] = "Number of holes per leg (integer)"
    };

    private readonly HttpClient _httpClient;
    private readonly Func<string?> _apiKeyProvider;
    private readonly string _model;

    public GeminiParameterExtractor(
        HttpClient? httpClient = null,
        Func<string?>? apiKeyProvider = null,
        string? model = null)
    {
        _httpClient = httpClient ?? new HttpClient();
        _apiKeyProvider = apiKeyProvider ?? (() => Environment.GetEnvironmentVariable("GEMINI_API_KEY"));

        string? envModel = Environment.GetEnvironmentVariable("GEMINI_MODEL");
        _model = !string.IsNullOrWhiteSpace(model)
            ? model.Trim()
            : !string.IsNullOrWhiteSpace(envModel)
                ? envModel.Trim()
                : DefaultModel;
    }

    public async Task<ParameterExtractionResult> ExtractAsync(
        string userDescription,
        CancellationToken cancellationToken = default,
        IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(userDescription))
            return ParameterExtractionResult.Failure("Description cannot be empty. Please describe the L-bracket dimensions.");

        string? apiKey = _apiKeyProvider();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return ParameterExtractionResult.Failure(
                "GEMINI_API_KEY environment variable is not set. Set GEMINI_API_KEY before running --natural-language mode.");
        }

        string endpoint = $"{ApiBaseUrl}/{Uri.EscapeDataString(_model)}:generateContent";
        string requestJson = BuildRequestPayload(userDescription);

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (attempt == 1)
                progress?.Report("Checking Gemini AI (attempt 1/2)...");

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(requestJson, Encoding.UTF8, "application/json")
            };
            // Pass API key via header instead of URL query string to avoid leaking it in logs or errors.
            request.Headers.Add("x-goog-api-key", apiKey);

            using var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptTimeout.CancelAfter(RequestTimeout);

            try
            {
                using HttpResponseMessage response = await _httpClient
                    .SendAsync(request, attemptTimeout.Token)
                    .ConfigureAwait(false);
                string responseBody = await response.Content
                    .ReadAsStringAsync(attemptTimeout.Token)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return ParseGeminiResponse(responseBody);

                if (IsRetryableHttpStatus(response.StatusCode) && attempt < MaxAttempts)
                {
                    progress?.Report("Gemini unavailable. Retrying once...");
                    continue;
                }

                return ParameterExtractionResult.Failure(FormatHttpError(response.StatusCode, responseBody));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt < MaxAttempts)
                {
                    progress?.Report("Gemini unavailable. Retrying once...");
                    continue;
                }

                return ParameterExtractionResult.Failure(
                    $"Gemini API request timed out after {RequestTimeout.TotalSeconds:0} seconds.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                if (attempt < MaxAttempts)
                {
                    progress?.Report("Gemini unavailable. Retrying once...");
                    continue;
                }

                return ParameterExtractionResult.Failure(
                    $"Gemini API network request failed: {ex.Message}");
            }
        }

        throw new InvalidOperationException("Gemini extraction exited without a result.");
    }

    private static bool IsRetryableHttpStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
        (int)statusCode >= 500 && (int)statusCode <= 599;

    internal static string BuildRequestPayload(string userDescription)
    {
        var payload = new
        {
            systemInstruction = new
            {
                parts = new[]
                {
                    new
                    {
                        text =
                            "You are a precision CAD parameter extractor for an L-bracket. " +
                            "Extract ONLY the seven required parameters from the user's description into JSON. " +
                            "Convert explicitly given units (e.g., cm, m, inches) to millimetres. " +
                            "Map vertical leg length to Leg1LengthMm and horizontal leg length to Leg2LengthMm. " +
                            "Map bend radius to BendRadiusMm, thickness to ThicknessMm, width to WidthMm, " +
                            "hole diameter to HoleDiameterMm, and holes per leg to HolesPerLeg. " +
                            "Per the assignment, if bend radius is omitted, use ThicknessMm as BendRadiusMm. " +
                            "Do not replace an explicitly supplied invalid or conflicting bend radius with the default. " +
                            "Never invent, assume, guess, or default any other dimension. " +
                            "If another parameter is missing or ambiguous, set its value to null."
                    }
                }
            },
            contents = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new { text = userDescription }
                    }
                }
            },
            generationConfig = new
            {
                responseMimeType = "application/json",
                responseJsonSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        Leg1LengthMm = new { type = new[] { "number", "null" }, description = "Vertical leg length (L1) in mm, or null if missing/ambiguous." },
                        Leg2LengthMm = new { type = new[] { "number", "null" }, description = "Horizontal leg length (L2) in mm, or null if missing/ambiguous." },
                        WidthMm = new { type = new[] { "number", "null" }, description = "Bracket width (W) in mm, or null if missing/ambiguous." },
                        ThicknessMm = new { type = new[] { "number", "null" }, description = "Plate thickness (T) in mm, or null if missing/ambiguous." },
                        BendRadiusMm = new { type = new[] { "number", "null" }, description = "Inner bend radius (R) in mm; use ThicknessMm when omitted, but null if explicitly invalid or conflicting." },
                        HoleDiameterMm = new { type = new[] { "number", "null" }, description = "Mounting hole diameter (D) in mm, or null if missing/ambiguous." },
                        HolesPerLeg = new { type = new[] { "integer", "null" }, description = "Number of mounting holes per leg (N), or null if missing/ambiguous." }
                    },
                    required = RequiredParameters,
                    additionalProperties = false
                }
            }
        };

        return JsonSerializer.Serialize(payload);
    }

    internal static ParameterExtractionResult ParseGeminiResponse(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
            return ParameterExtractionResult.Failure("Gemini API returned an empty response body.");

        string? extractedJson;
        try
        {
            using JsonDocument envelope = JsonDocument.Parse(responseBody);
            if (!envelope.RootElement.TryGetProperty("candidates", out JsonElement candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                return ParameterExtractionResult.Failure("Gemini API returned no candidates.");
            }

            JsonElement firstCandidate = candidates[0];
            if (!firstCandidate.TryGetProperty("content", out JsonElement content) ||
                !content.TryGetProperty("parts", out JsonElement parts) ||
                parts.ValueKind != JsonValueKind.Array ||
                parts.GetArrayLength() == 0)
            {
                return ParameterExtractionResult.Failure("Gemini API response did not contain any content parts.");
            }

            if (!parts[0].TryGetProperty("text", out JsonElement textElement) ||
                textElement.ValueKind != JsonValueKind.String)
            {
                return ParameterExtractionResult.Failure("Gemini API response part did not contain JSON text.");
            }

            extractedJson = textElement.GetString();
        }
        catch (JsonException ex)
        {
            return ParameterExtractionResult.Failure($"Malformed JSON received from Gemini API envelope: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(extractedJson))
            return ParameterExtractionResult.Failure("Gemini API returned empty structured JSON text.");

        return ParseAndValidateExtractedJson(extractedJson);
    }

    internal static ParameterExtractionResult ParseAndValidateExtractedJson(string extractedJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(extractedJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return ParameterExtractionResult.Failure("Extracted parameter JSON must be an object.");

            var properties = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                properties[prop.Name] = prop.Value;
            }

            var missing = new List<string>();
            foreach (string required in RequiredParameters)
            {
                if (!properties.TryGetValue(required, out JsonElement value) ||
                    value.ValueKind == JsonValueKind.Null ||
                    value.ValueKind == JsonValueKind.Undefined)
                {
                    missing.Add(required);
                }
            }

            if (missing.Count > 0)
            {
                var partial = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (string required in RequiredParameters)
                {
                    if (properties.TryGetValue(required, out JsonElement value) &&
                        value.ValueKind == JsonValueKind.Number &&
                        value.TryGetDouble(out double numericValue) &&
                        double.IsFinite(numericValue))
                    {
                        partial[required] = numericValue;
                    }
                }

                string missingList = string.Join(
                    Environment.NewLine,
                    missing.Select(m => $"  - {m}: {FriendlyNames.GetValueOrDefault(m, m)}"));
                return ParameterExtractionResult.ClarificationRequired(
                    missing,
                    $"Could not generate bracket because {missing.Count} required parameter(s) were missing or ambiguous:{Environment.NewLine}" +
                    $"{missingList}{Environment.NewLine}Please provide the missing value(s) and try again.",
                    partial);
            }

            var typeOrValueErrors = new List<string>();
            double l1 = ReadDouble(properties[nameof(BracketParameters.Leg1LengthMm)], nameof(BracketParameters.Leg1LengthMm), typeOrValueErrors);
            double l2 = ReadDouble(properties[nameof(BracketParameters.Leg2LengthMm)], nameof(BracketParameters.Leg2LengthMm), typeOrValueErrors);
            double w = ReadDouble(properties[nameof(BracketParameters.WidthMm)], nameof(BracketParameters.WidthMm), typeOrValueErrors);
            double t = ReadDouble(properties[nameof(BracketParameters.ThicknessMm)], nameof(BracketParameters.ThicknessMm), typeOrValueErrors);
            double r = ReadDouble(properties[nameof(BracketParameters.BendRadiusMm)], nameof(BracketParameters.BendRadiusMm), typeOrValueErrors);
            double d = ReadDouble(properties[nameof(BracketParameters.HoleDiameterMm)], nameof(BracketParameters.HoleDiameterMm), typeOrValueErrors);
            int n = ReadInt(properties[nameof(BracketParameters.HolesPerLeg)], nameof(BracketParameters.HolesPerLeg), typeOrValueErrors);

            if (typeOrValueErrors.Count > 0)
                return ParameterExtractionResult.Failure($"Invalid extracted parameter value(s): {string.Join(" ", typeOrValueErrors)}");

            CheckPositiveFinite(l1, nameof(BracketParameters.Leg1LengthMm), typeOrValueErrors);
            CheckPositiveFinite(l2, nameof(BracketParameters.Leg2LengthMm), typeOrValueErrors);
            CheckPositiveFinite(w, nameof(BracketParameters.WidthMm), typeOrValueErrors);
            CheckPositiveFinite(t, nameof(BracketParameters.ThicknessMm), typeOrValueErrors);
            if (!double.IsFinite(r) || r < 0)
                typeOrValueErrors.Add($"{nameof(BracketParameters.BendRadiusMm)} must be a finite number >= 0.");
            CheckPositiveFinite(d, nameof(BracketParameters.HoleDiameterMm), typeOrValueErrors);
            if (n <= 0)
                typeOrValueErrors.Add($"{nameof(BracketParameters.HolesPerLeg)} must be an integer >= 1.");

            if (typeOrValueErrors.Count > 0)
                return ParameterExtractionResult.Failure($"Invalid extracted parameter value(s): {string.Join(" ", typeOrValueErrors)}");

            return ParameterExtractionResult.Success(new BracketParameters
            {
                Leg1LengthMm = l1,
                Leg2LengthMm = l2,
                WidthMm = w,
                ThicknessMm = t,
                BendRadiusMm = r,
                HoleDiameterMm = d,
                HolesPerLeg = n
            });
        }
        catch (JsonException ex)
        {
            return ParameterExtractionResult.Failure($"Malformed structured parameter JSON returned by Gemini: {ex.Message}");
        }
    }

    private static double ReadDouble(JsonElement element, string name, List<string> errors)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double value))
            return value;

        errors.Add($"{name} must be a numeric value.");
        return double.NaN;
    }

    private static int ReadInt(JsonElement element, string name, List<string> errors)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value))
            return value;

        errors.Add($"{name} must be an integer value.");
        return 0;
    }

    private static void CheckPositiveFinite(double value, string name, List<string> errors)
    {
        if (!double.IsFinite(value) || value <= 0)
            errors.Add($"{name} must be a finite number > 0.");
    }

    private string FormatHttpError(HttpStatusCode statusCode, string responseBody)
    {
        string detail = string.Empty;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("error", out JsonElement errorObj) &&
                errorObj.TryGetProperty("message", out JsonElement messageEl) &&
                messageEl.ValueKind == JsonValueKind.String)
            {
                detail = messageEl.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON error bodies.
        }

        string prefix = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Gemini API authentication failed (check GEMINI_API_KEY).",
            HttpStatusCode.NotFound => $"Gemini API model '{_model}' was not found or is unavailable (override via GEMINI_MODEL).",
            HttpStatusCode.TooManyRequests => "Gemini API quota or rate limit exceeded.",
            _ => $"Gemini API request failed with HTTP {(int)statusCode} ({statusCode})."
        };

        return string.IsNullOrWhiteSpace(detail) ? prefix : $"{prefix} Detail: {detail}";
    }
}
