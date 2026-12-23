namespace ExpensePipeline.Domain;

public enum Decision
{
    Approved,
    Rejected,
    ManualReview
}

/// <summary>One row of results.csv.</summary>
public sealed record ClaimResult(
    int Id,
    ExpenseCategory Category,
    decimal AmountEur,
    Decision Decision,
    string Reasoning);
