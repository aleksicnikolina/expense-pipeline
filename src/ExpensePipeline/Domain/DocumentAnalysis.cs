namespace ExpensePipeline.Domain;

public enum BusinessPurpose
{
    Clear,
    Unclear,
    Personal
}

/// <summary>
/// Facts the AI model reads from a document and its claim description.
/// It deliberately contains no decision: decisions are made in code.
/// </summary>
/// <param name="Nights">Number of nights covered by accommodation items; null when there are none.</param>
/// <param name="ClientName">Client named in the claim description; null when none is named.</param>
public sealed record DocumentAnalysis(
    string Vendor,
    string DocumentNumber,
    string Currency,
    decimal TotalAmount,
    IReadOnlyList<LineItem> LineItems,
    int? Nights,
    bool IsClientMeal,
    string? ClientName,
    string PurposeExplanation,
    BusinessPurpose Purpose);

public sealed record LineItem(
    string Description,
    decimal Amount,
    ExpenseCategory Category,
    bool IsAlcohol,
    bool IsPersonal,
    bool IsPublicTransport);
