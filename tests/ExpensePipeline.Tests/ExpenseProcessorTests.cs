using ExpensePipeline.Ai;
using ExpensePipeline.Domain;
using ExpensePipeline.Output;
using ExpensePipeline.Rules;

namespace ExpensePipeline.Tests;

public sealed class ExpenseProcessorTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("expense-pipeline-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task One_failed_document_does_not_stop_the_others()
    {
        AddDocument("ok.pdf", "ok");
        AddDocument("broken.pdf", "broken");

        IReadOnlyList<ClaimResult> results = await ProcessAsync(
            new StubAnalyzer(claim => claim.Document == "broken.pdf"
                ? throw new AnalysisFailedException("No answer.")
                : Lunch),
            "broken.pdf", "missing.pdf", "../outside.pdf", "ok.pdf");

        Assert.Equal(
            [Decision.ManualReview, Decision.ManualReview, Decision.ManualReview, Decision.Approved],
            results.Select(result => result.Decision));
        Assert.Equal([1, 2, 3, 4], results.Select(result => result.Id));
    }

    [Fact]
    public async Task The_same_file_under_two_names_sends_both_claims_to_review()
    {
        AddDocument("first.pdf", "same");
        AddDocument("second.pdf", "same");

        IReadOnlyList<ClaimResult> results = await ProcessAsync(new StubAnalyzer(_ => Lunch), "first.pdf", "second.pdf");

        Assert.All(results, result => Assert.Equal(Decision.ManualReview, result.Decision));
    }

    [Fact]
    public async Task Unavailable_service_stops_the_run()
    {
        AddDocument("ok.pdf", "ok");
        var analyzer = new StubAnalyzer(_ => throw new AiServiceUnavailableException("Daily quota."));

        await Assert.ThrowsAsync<AiServiceUnavailableException>(() => ProcessAsync(analyzer, "ok.pdf"));
    }

    [Fact]
    public void Results_use_the_required_columns_and_values()
    {
        var writer = new StringWriter { NewLine = "\n" };

        ResultsWriter.Write(writer,
            [new ClaimResult(15, ExpenseCategory.Equipment, -20m, Decision.ManualReview, "Credit note, check it.")]);

        Assert.Equal(
            "id,category,amount_eur,decision,reasoning\n15,equipment,-20.00,MANUAL_REVIEW,\"Credit note, check it.\"\n",
            writer.ToString().ReplaceLineEndings("\n"));
    }

    private static DocumentAnalysis Lunch => new(
        "Bistro", "", "EUR", 20,
        [new LineItem("Lunch", 20, ExpenseCategory.Meal, false, false, false)],
        null, false, null, "Lunch on a workday.", BusinessPurpose.Clear);

    private void AddDocument(string name, string content) =>
        File.WriteAllText(Path.Combine(_directory, name), content);

    private Task<IReadOnlyList<ClaimResult>> ProcessAsync(IDocumentAnalyzer analyzer, params string[] documents)
    {
        List<Claim> claims = documents
            .Select((name, index) => new Claim(index + 1, "Ana", new DateOnly(2026, 12, 1), 20, "Lunch", name))
            .ToList();
        var evaluator = new PolicyEvaluator(new PolicyLimits(30, 80, 120, 200));

        return new ExpenseProcessor(analyzer, evaluator, _directory, log: _ => { })
            .ProcessAsync(claims, CancellationToken.None);
    }

    private sealed class StubAnalyzer(Func<Claim, DocumentAnalysis> analyze) : IDocumentAnalyzer
    {
        public Task<DocumentAnalysis> AnalyzeAsync(Claim claim, byte[] pdf, CancellationToken cancellationToken) =>
            Task.FromResult(analyze(claim));
    }
}
