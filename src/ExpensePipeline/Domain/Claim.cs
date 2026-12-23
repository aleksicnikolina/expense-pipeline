namespace ExpensePipeline.Domain;

/// <summary>One row of claims.csv, as submitted by the employee.</summary>
public sealed record Claim(
    int Id,
    string Employee,
    DateOnly SubmittedDate,
    decimal AmountEur,
    string Description,
    string Document);
