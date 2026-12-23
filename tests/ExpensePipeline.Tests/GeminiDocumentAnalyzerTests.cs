using System.Net;
using System.Text.Json.Nodes;
using ExpensePipeline.Ai;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Tests;

public class GeminiDocumentAnalyzerTests
{
    private const string Answer = """
        {
          "vendor": "Kod Lale", "documentNumber": "1/2026", "currency": "EUR", "totalAmount": 18.5,
          "lineItems": [{ "description": "Soup", "amount": 18.5, "category": "meal",
                          "isAlcohol": false, "isPersonal": false, "isPublicTransport": false }],
          "nights": null, "isClientMeal": false, "clientName": null,
          "purposeExplanation": "Lunch on a workday.", "purpose": "clear"
        }
        """;

    private static readonly Claim Claim = new(8, "Ana", new DateOnly(2026, 12, 3), 18.5m, "Lunch", "document_391.pdf");

    private readonly InstantTimeProvider _time = new();

    [Fact]
    public async Task Answer_is_parsed_and_the_key_is_sent_only_in_a_header()
    {
        var http = new StubHandler(Success(Answer));

        DocumentAnalysis analysis = await AnalyzeAsync(http);

        Assert.Equal(18.5m, analysis.TotalAmount);
        Assert.Equal(ExpenseCategory.Meal, Assert.Single(analysis.LineItems).Category);
        Assert.Equal(BusinessPurpose.Clear, analysis.Purpose);

        HttpRequestMessage request = Assert.Single(http.Requests);
        Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
        Assert.DoesNotContain("test-key", request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Temporary_errors_and_unusable_answers_are_retried()
    {
        var http = new StubHandler(
            Error(HttpStatusCode.ServiceUnavailable),
            Success("""{ "vendor": "incomplete" }"""),
            Success(Answer));

        await AnalyzeAsync(http);

        Assert.Equal(3, http.Requests.Count);
    }

    [Fact]
    public async Task Rate_limit_waits_as_long_as_the_service_asks()
    {
        var http = new StubHandler(
            Error(HttpStatusCode.TooManyRequests, """{ "error": { "details": [{ "retryDelay": "37s" }] } }"""),
            Success(Answer));

        await AnalyzeAsync(http);

        Assert.Contains(TimeSpan.FromSeconds(38), _time.Delays);
    }

    [Fact]
    public async Task Persistent_temporary_errors_fail_only_this_document()
    {
        var http = new StubHandler(Error(HttpStatusCode.ServiceUnavailable));

        await Assert.ThrowsAsync<AnalysisFailedException>(() => AnalyzeAsync(http));

        Assert.Equal(5, http.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{ "reason": "API_KEY_INVALID" }""")]
    [InlineData(HttpStatusCode.Forbidden, "{}")]
    [InlineData(HttpStatusCode.TooManyRequests, """{ "quotaId": "GenerateRequestsPerDayPerProjectPerModel-FreeTier" }""")]
    public async Task Problems_that_affect_every_document_stop_the_run_without_retrying(HttpStatusCode status, string body)
    {
        var http = new StubHandler(Error(status, body));

        await Assert.ThrowsAsync<AiServiceUnavailableException>(() => AnalyzeAsync(http));

        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Pacer_spreads_requests_over_the_minute()
    {
        var pacer = new RequestPacer(12, _time);

        await pacer.WaitAsync(CancellationToken.None);
        await pacer.WaitAsync(CancellationToken.None);
        await pacer.WaitAsync(CancellationToken.None);

        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], _time.Delays);
    }

    private Task<DocumentAnalysis> AnalyzeAsync(StubHandler http)
    {
        var analyzer = new GeminiDocumentAnalyzer(
            new HttpClient(http),
            new PipelineSettings("test-key", "test-model", 12),
            new ExpensePolicy(new PolicyLimits(30, 80, 120, 200), ["Meal: at most 30 EUR."]),
            new RequestPacer(12, _time),
            _time,
            log: _ => { });

        return analyzer.AnalyzeAsync(Claim, [1, 2, 3], CancellationToken.None);
    }

    private static Func<HttpResponseMessage> Success(string answer) => () => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = answer }) }
            })
        }.ToJsonString())
    };

    private static Func<HttpResponseMessage> Error(HttpStatusCode status, string body = "{}") =>
        () => new(status) { Content = new StringContent(body) };

    /// <summary>Returns the given responses in order and repeats the last one.</summary>
    private sealed class StubHandler(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responses[Math.Min(Requests.Count, responses.Length) - 1]());
        }
    }

    /// <summary>Records delays and moves its clock forward instead of really waiting.</summary>
    private sealed class InstantTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public List<TimeSpan> Delays { get; } = [];

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime);
            _now += dueTime;
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
