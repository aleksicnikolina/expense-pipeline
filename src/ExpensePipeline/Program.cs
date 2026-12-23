using System.Text.Json;
using CsvHelper;
using ExpensePipeline;
using ExpensePipeline.Ai;
using ExpensePipeline.Domain;
using ExpensePipeline.Input;
using ExpensePipeline.Output;
using ExpensePipeline.Rules;

const string dataDirectory = "data";
const string resultsPath = "results.csv";

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

try
{
    var settings = PipelineSettings.Load(".env");
    ExpensePolicy policy = PolicyReader.Read(Path.Combine(dataDirectory, "policy.json"));
    IReadOnlyList<Claim> claims = ClaimsReader.Read(Path.Combine(dataDirectory, "claims.csv"));
    ResultsWriter.EnsureWritable(resultsPath);
    Console.WriteLine($"Processing {claims.Count} claims with {settings}.");

    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    var pacer = new RequestPacer(settings.RequestsPerMinute, TimeProvider.System);
    var analyzer = new GeminiDocumentAnalyzer(
        httpClient, settings, policy, pacer, TimeProvider.System, Console.WriteLine);
    var processor = new ExpenseProcessor(
        analyzer, new PolicyEvaluator(policy.Limits), Path.Combine(dataDirectory, "documents"), Console.WriteLine);

    IReadOnlyList<ClaimResult> results = await processor.ProcessAsync(claims, cancellation.Token);
    ResultsWriter.Write(resultsPath, results);

    Console.WriteLine($"Saved {results.Count} results to {Path.GetFullPath(resultsPath)}:");
    foreach (IGrouping<Decision, ClaimResult> group in results.GroupBy(result => result.Decision).OrderBy(group => group.Key))
    {
        Console.WriteLine($"  {group.Key}: {group.Count()}");
    }

    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Cancelled. No results were written.");
    return 1;
}
catch (Exception exception) when (exception
    is AiServiceUnavailableException
    or InvalidOperationException
    or IOException
    or UnauthorizedAccessException
    or JsonException
    or CsvHelperException)
{
    Console.Error.WriteLine($"The pipeline stopped: {exception.Message}");
    return 1;
}
