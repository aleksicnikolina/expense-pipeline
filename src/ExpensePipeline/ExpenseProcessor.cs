using System.Security.Cryptography;
using ExpensePipeline.Ai;
using ExpensePipeline.Domain;
using ExpensePipeline.Rules;

namespace ExpensePipeline;

/// <summary>Runs all claims through analysis, duplicate detection and the policy.</summary>
public sealed class ExpenseProcessor(
    IDocumentAnalyzer analyzer,
    PolicyEvaluator evaluator,
    string documentsDirectory,
    Action<string> log)
{
    /// <param name="ContentHash">Null when the file could not be read.</param>
    /// <param name="Failure">Why there is no analysis; null when there is one.</param>
    private sealed record AnalyzedClaim(
        Claim Claim, string? ContentHash, DocumentAnalysis? Analysis, string? Failure);

    public async Task<IReadOnlyList<ClaimResult>> ProcessAsync(
        IReadOnlyList<Claim> claims, CancellationToken cancellationToken)
    {
        var analyzedClaims = new List<AnalyzedClaim>();
        foreach (Claim claim in claims)
        {
            log($"[{analyzedClaims.Count + 1}/{claims.Count}] Claim {claim.Id}: {claim.Document}");
            analyzedClaims.Add(await AnalyzeAsync(claim, cancellationToken));
        }

        // Decisions come after all documents are read, because duplicates can appear anywhere in the list.
        IReadOnlyDictionary<int, IReadOnlyList<int>> duplicates = DuplicateDetector.Find(analyzedClaims
            .Where(item => item.ContentHash is not null)
            .Select(item => new SubmittedDocument(item.Claim.Id, item.ContentHash!, item.Analysis))
            .ToList());

        return analyzedClaims
            .Select(item => item.Analysis is null
                ? CreateUnprocessedResult(item)
                : evaluator.Evaluate(item.Claim, item.Analysis, duplicates[item.Claim.Id]))
            .ToList();
    }

    private async Task<AnalyzedClaim> AnalyzeAsync(Claim claim, CancellationToken cancellationToken)
    {
        string? contentHash = null;
        try
        {
            byte[] pdf = await ReadDocumentAsync(claim.Document, cancellationToken);
            contentHash = Convert.ToHexString(SHA256.HashData(pdf));

            return new AnalyzedClaim(
                claim, contentHash, await analyzer.AnalyzeAsync(claim, pdf, cancellationToken), Failure: null);
        }
        catch (Exception exception) when (exception is AnalysisFailedException or IOException or UnauthorizedAccessException)
        {
            log($"Claim {claim.Id} goes to manual review: {exception.Message}");
            string failure = exception is AnalysisFailedException
                ? "The document could not be analyzed automatically"
                : $"The document {claim.Document} is missing or cannot be read";

            return new AnalyzedClaim(claim, contentHash, Analysis: null, failure);
        }
    }

    private Task<byte[]> ReadDocumentAsync(string fileName, CancellationToken cancellationToken)
    {
        // The name comes from user input and the file is sent to an external service: stay inside the folder.
        if (fileName != Path.GetFileName(fileName))
        {
            throw new IOException($"'{fileName}' is not a plain file name.");
        }

        return File.ReadAllBytesAsync(Path.Combine(documentsDirectory, fileName), cancellationToken);
    }

    private static ClaimResult CreateUnprocessedResult(AnalyzedClaim item) => new(
        item.Claim.Id,
        ExpenseCategory.Other,
        item.Claim.AmountEur,
        Decision.ManualReview,
        $"{item.Failure}, so the category is unknown and the amount is the claimed one. "
            + "Reviewer should check the whole claim by hand.");
}
