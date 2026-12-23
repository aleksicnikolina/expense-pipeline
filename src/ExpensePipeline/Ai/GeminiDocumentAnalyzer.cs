using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Ai;

/// <summary>Sends the PDF itself to Gemini, so the model sees the real layout and scanned documents work too.</summary>
public sealed partial class GeminiDocumentAnalyzer(
    HttpClient httpClient,
    PipelineSettings settings,
    ExpensePolicy policy,
    RequestPacer pacer,
    TimeProvider timeProvider,
    Action<string> log) : IDocumentAnalyzer
{
    private const int MaxAttempts = 5;

    // 5 + 10 + 20 + 40 seconds outlasts a one-minute rate limit window.
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(5);

    // Strict, so that an incomplete answer is retried instead of being read as zeros and blanks.
    private static readonly JsonSerializerOptions AnswerOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly Uri _endpoint = new(
        $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(settings.Model)}:generateContent");

    /// <summary>A failure that is worth another attempt.</summary>
    private sealed class TransientException(string message, TimeSpan? retryAfter = null, Exception? inner = null)
        : Exception(message, inner)
    {
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }

    public async Task<DocumentAnalysis> AnalyzeAsync(Claim claim, byte[] pdf, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            await pacer.WaitAsync(cancellationToken);
            try
            {
                return ParseAnswer(await SendAsync(claim, pdf, cancellationToken));
            }
            catch (TransientException exception) when (attempt < MaxAttempts)
            {
                TimeSpan delay = exception.RetryAfter ?? FirstRetryDelay * Math.Pow(2, attempt - 1);
                log($"{exception.Message} Retrying in {delay.TotalSeconds:0} s (attempt {attempt} of {MaxAttempts}).");
                await Task.Delay(delay, timeProvider, cancellationToken);
            }
            catch (TransientException exception)
            {
                throw new AnalysisFailedException($"{exception.Message} Gave up after {MaxAttempts} attempts.", exception);
            }
        }
    }

    private async Task<string> SendAsync(Claim claim, byte[] pdf, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Add("x-goog-api-key", settings.ApiKey);
        request.Content = JsonContent.Create(CreateRequestBody(claim, pdf));

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateException(response, body);
            }

            return body;
        }
        catch (HttpRequestException exception)
        {
            throw new TransientException("Gemini could not be reached.", inner: exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransientException("Gemini did not answer in time.", inner: exception);
        }
    }

    private JsonObject CreateRequestBody(Claim claim, byte[] pdf) => new()
    {
        ["systemInstruction"] = new JsonObject
        {
            ["parts"] = new JsonArray(TextPart(AnalysisPrompt.SystemInstruction(policy)))
        },
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(
                new JsonObject
                {
                    ["inlineData"] = new JsonObject
                    {
                        ["mimeType"] = "application/pdf",
                        ["data"] = Convert.ToBase64String(pdf)
                    }
                },
                TextPart(AnalysisPrompt.ClaimText(claim)))
        }),
        ["generationConfig"] = new JsonObject
        {
            ["temperature"] = 0,
            ["responseMimeType"] = "application/json",
            ["responseSchema"] = AnalysisPrompt.ResponseSchema()
        }
    };

    private static JsonNode TextPart(string text) => new JsonObject { ["text"] = text };

    private Exception CreateException(HttpResponseMessage response, string body)
    {
        int status = (int)response.StatusCode;

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            || body.Contains("API_KEY_INVALID"))
        {
            return new AiServiceUnavailableException($"Gemini refused the API key (HTTP {status}). Check GEMINI_API_KEY.");
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new AiServiceUnavailableException($"Gemini does not know the model '{settings.Model}'. Check GEMINI_MODEL.");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            // Waiting a minute does not help here, so do not burn retries on every remaining claim.
            return body.Contains("PerDay")
                ? new AiServiceUnavailableException("The daily Gemini quota is used up. Try again after it resets.")
                : new TransientException("Gemini rate limit reached (HTTP 429).", ReadRetryDelay(response, body));
        }

        return status >= 500 || response.StatusCode == HttpStatusCode.RequestTimeout
            ? new TransientException($"Gemini is temporarily unavailable (HTTP {status}).", ReadRetryDelay(response, body))
            : new AnalysisFailedException($"Gemini rejected the request (HTTP {status}).");
    }

    /// <summary>The wait requested by the service: a Retry-After header or "retryDelay" in the error body.</summary>
    private static TimeSpan? ReadRetryDelay(HttpResponseMessage response, string body)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta;
        }

        Match match = RetryDelayPattern().Match(body);
        return match.Success ? TimeSpan.FromSeconds(int.Parse(match.Groups[1].Value) + 1) : null;
    }

    [GeneratedRegex("""
        "retryDelay":\s*"(\d{1,4})(?:\.\d+)?s"
        """)]
    private static partial Regex RetryDelayPattern();

    private static DocumentAnalysis ParseAnswer(string body)
    {
        try
        {
            JsonArray parts = JsonNode.Parse(body)?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [];
            string answer = string.Concat(parts
                .Where(part => part?["thought"]?.GetValue<bool>() != true)
                .Select(part => part?["text"]?.GetValue<string>()));

            return JsonSerializer.Deserialize<DocumentAnalysis>(answer, AnswerOptions)
                ?? throw new JsonException("The answer is empty.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            throw new TransientException("Gemini returned an unusable answer.", inner: exception);
        }
    }
}
