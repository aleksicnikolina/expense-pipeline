using System.Globalization;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Rules;

/// <summary>
/// Applies the expense policy to the facts found by the AI model.
/// Order matters: issues that always need a person come first, then confirmed violations, then doubts.
/// </summary>
public sealed class PolicyEvaluator(PolicyLimits limits)
{
    /// <param name="Problem">What is wrong.</param>
    /// <param name="Check">What the reviewer should check, phrased to follow "Reviewer should check".</param>
    private sealed record ReviewIssue(string Problem, string Check);

    public ClaimResult Evaluate(Claim claim, DocumentAnalysis document, IReadOnlyList<int> duplicateClaimIds)
    {
        (Decision decision, string reasoning) = Decide(claim, document, duplicateClaimIds);

        // Without an exchange rate the claimed amount is the only EUR amount available.
        decimal amount = IsInEuro(document) ? document.TotalAmount : claim.AmountEur;

        return new ClaimResult(claim.Id, MainCategory(document), amount, decision, reasoning);
    }

    private (Decision Decision, string Reasoning) Decide(
        Claim claim, DocumentAnalysis document, IReadOnlyList<int> duplicateClaimIds)
    {
        List<ReviewIssue> mandatoryReviews = FindMandatoryReviews(document, duplicateClaimIds).ToList();
        if (mandatoryReviews.Count > 0)
        {
            return (Decision.ManualReview, DescribeReview(mandatoryReviews));
        }

        List<string> violations = FindViolations(claim, document).ToList();
        if (violations.Count > 0)
        {
            return (Decision.Rejected, JoinIntoSentence(violations));
        }

        List<ReviewIssue> doubts = FindDoubts(document).ToList();
        if (doubts.Count > 0)
        {
            return (Decision.ManualReview, DescribeReview(doubts));
        }

        return (Decision.Approved, DescribeApproval(document));
    }

    /// <summary>Cases the policy always sends to a person, or where the extracted amounts cannot be trusted.</summary>
    private static IEnumerable<ReviewIssue> FindMandatoryReviews(
        DocumentAnalysis document, IReadOnlyList<int> duplicateClaimIds)
    {
        if (duplicateClaimIds.Count > 0)
        {
            string ids = string.Join(", ", duplicateClaimIds);
            yield return new ReviewIssue(
                $"The same document was also submitted in claim {ids}",
                "which of these claims, if any, should be paid");
        }

        if (document.TotalAmount < 0)
        {
            yield return new ReviewIssue(
                $"The document is a credit note for {Eur(document.TotalAmount)}",
                "whether the original expense was reimbursed and must be offset");
        }

        if (!IsInEuro(document))
        {
            yield return new ReviewIssue(
                $"The document is in {document.Currency}, not EUR",
                "the exchange rate and the claimed EUR amount");
        }

        decimal itemsTotal = document.LineItems.Sum(item => item.Amount);
        if (document.LineItems.Count == 0)
        {
            yield return new ReviewIssue(
                "No line items could be read from the document",
                "what was bought and the total on the document");
        }
        else if (itemsTotal != document.TotalAmount)
        {
            yield return new ReviewIssue(
                $"The line items add up to {Eur(itemsTotal)} but the document total is {Eur(document.TotalAmount)}",
                "the items and the total on the document");
        }
    }

    private IEnumerable<string> FindViolations(Claim claim, DocumentAnalysis document)
    {
        if (claim.AmountEur != document.TotalAmount)
        {
            yield return $"The claim is for {Eur(claim.AmountEur)} but the document shows {Eur(document.TotalAmount)}";
        }

        List<LineItem> alcohol = document.LineItems.Where(item => item.IsAlcohol).ToList();
        if (alcohol.Count > 0)
        {
            yield return $"Alcohol is not reimbursed ({DescribeItems(alcohol)})";
        }

        // Public transport is always approved, so a "personal" flag on it is ignored.
        List<LineItem> personal = document.LineItems
            .Where(item => item is { IsPersonal: true, IsAlcohol: false, IsPublicTransport: false })
            .ToList();
        if (personal.Count > 0)
        {
            yield return $"Personal expenses are not reimbursed ({DescribeItems(personal)})";
        }
        else if (document.Purpose == BusinessPurpose.Personal && RequiresPurpose(document))
        {
            yield return $"Personal expenses are not reimbursed: {document.PurposeExplanation}";
        }

        decimal mealTotal = TotalFor(document, ExpenseCategory.Meal);
        (decimal mealLimit, string mealLimitName) = MealLimit(claim, document);
        if (mealTotal > mealLimit)
        {
            yield return $"The meal total of {Eur(mealTotal)} is over the {Eur(mealLimit)} {mealLimitName}";
        }

        if (PricePerNight(document) is { } pricePerNight && pricePerNight > limits.AccommodationPerNightEur)
        {
            yield return $"The accommodation costs {Eur(pricePerNight)} per night, "
                + $"over the {Eur(limits.AccommodationPerNightEur)} limit";
        }
    }

    private IEnumerable<ReviewIssue> FindDoubts(DocumentAnalysis document)
    {
        decimal purchases = PurchaseTotal(document);
        if (purchases > limits.AutoApprovalEur)
        {
            yield return new ReviewIssue(
                $"Equipment, software and services total {Eur(purchases)}, "
                    + $"over the {Eur(limits.AutoApprovalEur)} automatic approval limit",
                "whether the purchase was needed and agreed in advance");
        }

        if (document.Purpose == BusinessPurpose.Unclear && RequiresPurpose(document))
        {
            yield return new ReviewIssue(
                $"The business purpose is not clear: {document.PurposeExplanation}",
                "with the employee what the expense was for");
        }

        if (TotalFor(document, ExpenseCategory.Accommodation) > 0 && PricePerNight(document) is null)
        {
            yield return new ReviewIssue(
                "The number of nights could not be determined",
                $"that the price per night is at most {Eur(limits.AccommodationPerNightEur)}");
        }
        else if (AverageMayHideExpensiveNight(document))
        {
            yield return new ReviewIssue(
                $"The average price per night is within the {Eur(limits.AccommodationPerNightEur)} limit, "
                    + "but one of the nights may cost more",
                "the price of each night");
        }
    }

    private string DescribeApproval(DocumentAnalysis document)
    {
        ExpenseCategory category = MainCategory(document);
        string basis = category switch
        {
            ExpenseCategory.Meal =>
                $"The meal total of {Eur(TotalFor(document, category))} is within the policy limit",
            ExpenseCategory.Accommodation when PricePerNight(document) is { } pricePerNight =>
                $"The accommodation costs {Eur(pricePerNight)} per night, "
                    + $"within the {Eur(limits.AccommodationPerNightEur)} limit",
            ExpenseCategory.Transport when !RequiresPurpose(document) =>
                "Public transport is always approved",
            ExpenseCategory.Equipment or ExpenseCategory.Software or ExpenseCategory.Services =>
                $"The {Eur(PurchaseTotal(document))} purchase is within the "
                    + $"{Eur(limits.AutoApprovalEur)} automatic approval limit",
            _ => $"The {Eur(document.TotalAmount)} expense matches the claim and has a business purpose"
        };

        return $"{basis}. {JoinIntoSentence([document.PurposeExplanation])}";
    }

    private (decimal Limit, string Name) MealLimit(Claim claim, DocumentAnalysis document)
    {
        if (!document.IsClientMeal)
        {
            return (limits.MealEur, "limit");
        }

        // The higher limit needs a client who is really named in the claim, not one the model made up.
        bool isClientNamed = !string.IsNullOrWhiteSpace(document.ClientName)
            && claim.Description.Contains(document.ClientName.Trim(), StringComparison.OrdinalIgnoreCase);

        return isClientNamed
            ? (limits.ClientMealEur, "limit for a meal with a client")
            : (limits.MealEur, "limit that applies when the client is not named");
    }

    private static decimal? PricePerNight(DocumentAnalysis document)
    {
        decimal total = TotalFor(document, ExpenseCategory.Accommodation);
        return total > 0 && document.Nights is > 0 ? total / document.Nights : null;
    }

    // Only an item above the limit can hide an expensive night, for example nights of 100 and 140 EUR.
    private bool AverageMayHideExpensiveNight(DocumentAnalysis document)
    {
        List<LineItem> items = document.LineItems
            .Where(item => item.Category == ExpenseCategory.Accommodation)
            .ToList();

        return items.Count > 1 && items.Any(item => item.Amount > limits.AccommodationPerNightEur);
    }

    private static decimal PurchaseTotal(DocumentAnalysis document) =>
        TotalFor(document, ExpenseCategory.Equipment)
        + TotalFor(document, ExpenseCategory.Software)
        + TotalFor(document, ExpenseCategory.Services);

    private static decimal TotalFor(DocumentAnalysis document, ExpenseCategory category) =>
        document.LineItems.Where(item => item.Category == category).Sum(item => item.Amount);

    /// <summary>The category with the largest total; absolute, so that credit notes work too.</summary>
    private static ExpenseCategory MainCategory(DocumentAnalysis document) =>
        document.LineItems
            .GroupBy(item => item.Category)
            .OrderByDescending(group => Math.Abs(group.Sum(item => item.Amount)))
            .Select(group => group.Key)
            .FirstOrDefault(ExpenseCategory.Other);

    private static bool RequiresPurpose(DocumentAnalysis document) =>
        !document.LineItems.All(item => item.IsPublicTransport);

    private static bool IsInEuro(DocumentAnalysis document) =>
        document.Currency.Trim().ToUpperInvariant() is "EUR" or "€";

    private static string DescribeReview(IReadOnlyCollection<ReviewIssue> issues) =>
        $"{JoinIntoSentence(issues.Select(issue => issue.Problem))} "
        + $"Reviewer should check {JoinIntoSentence(issues.Select(issue => issue.Check))}";

    private static string DescribeItems(IEnumerable<LineItem> items) =>
        string.Join(", ", items.Select(item => item.Description));

    private static string JoinIntoSentence(IEnumerable<string> parts) =>
        string.Join("; ", parts.Select(part => part.Trim().TrimEnd('.'))) + ".";

    private static string Eur(decimal amount) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture) + " EUR";
}
