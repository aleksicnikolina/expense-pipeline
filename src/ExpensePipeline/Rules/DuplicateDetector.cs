using ExpensePipeline.Domain;

namespace ExpensePipeline.Rules;

/// <param name="Analysis">Null when the document could not be analyzed.</param>
public sealed record SubmittedDocument(int ClaimId, string ContentHash, DocumentAnalysis? Analysis);

public static class DuplicateDetector
{
    /// <summary>Returns, for every claim, the ids of the other claims that submitted the same document.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<int>> Find(IReadOnlyList<SubmittedDocument> documents) =>
        documents.ToDictionary(
            document => document.ClaimId,
            IReadOnlyList<int> (document) => documents
                .Where(other => other.ClaimId != document.ClaimId && AreSame(document, other))
                .Select(other => other.ClaimId)
                .ToList());

    private static bool AreSame(SubmittedDocument first, SubmittedDocument second) =>
        first.ContentHash == second.ContentHash || HaveSameNumberAndVendor(first.Analysis, second.Analysis);

    // Catches the same invoice saved as a different file, for example scanned twice.
    private static bool HaveSameNumberAndVendor(DocumentAnalysis? first, DocumentAnalysis? second) =>
        first is not null
        && second is not null
        && !string.IsNullOrWhiteSpace(first.DocumentNumber)
        && AreEqual(first.DocumentNumber, second.DocumentNumber)
        && AreEqual(first.Vendor, second.Vendor);

    private static bool AreEqual(string first, string second) =>
        string.Equals(first.Trim(), second.Trim(), StringComparison.OrdinalIgnoreCase);
}
