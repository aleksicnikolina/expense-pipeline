namespace ExpensePipeline.Domain;

/// <summary>
/// The expense policy. <see cref="Limits"/> drive the decisions made in code;
/// <see cref="Rules"/> are the original wording, given to the AI model as context.
/// </summary>
public sealed record ExpensePolicy(PolicyLimits Limits, IReadOnlyList<string> Rules);

/// <param name="AutoApprovalEur">Highest equipment, software and services amount approved without manual review.</param>
public sealed record PolicyLimits(
    decimal MealEur,
    decimal ClientMealEur,
    decimal AccommodationPerNightEur,
    decimal AutoApprovalEur);
