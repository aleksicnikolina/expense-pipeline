using ExpensePipeline.Domain;
using ExpensePipeline.Rules;
using static ExpensePipeline.Domain.ExpenseCategory;

namespace ExpensePipeline.Tests;

/// <summary>Cases follow the kinds of claims found in data/claims.csv.</summary>
public class PolicyEvaluatorTests
{
    private static readonly PolicyLimits Limits = new(
        MealEur: 30, ClientMealEur: 80, AccommodationPerNightEur: 120, AutoApprovalEur: 200);

    [Theory]
    [InlineData(30.00, Decision.Approved)]
    [InlineData(30.01, Decision.Rejected)]
    public void Meal_limit_is_inclusive(decimal amount, Decision expected) =>
        AssertDecision(expected, Evaluate(Document(Item(amount, Meal))));

    [Theory]
    [InlineData("Lunch with client, Omega Ltd", "Omega Ltd", 80.00, Decision.Approved)]
    [InlineData("Lunch with client, Omega Ltd", "Omega Ltd", 95.00, Decision.Rejected)]
    [InlineData("Lunch with client", null, 60.00, Decision.Rejected)]
    [InlineData("Lunch with client", "Invented Ltd", 60.00, Decision.Rejected)]
    public void Client_meal_has_a_higher_limit_only_when_the_client_is_named(
        string description, string? clientName, decimal amount, Decision expected)
    {
        DocumentAnalysis document = Document(Item(amount, Meal)) with { IsClientMeal = true, ClientName = clientName };

        AssertDecision(expected, Evaluate(document, description: description));
    }

    [Theory]
    [InlineData(Equipment, 200.00, Decision.Approved)]
    [InlineData(Software, 200.01, Decision.ManualReview)]
    [InlineData(Services, 450.00, Decision.ManualReview)]
    public void Purchases_over_the_limit_go_to_manual_review(
        ExpenseCategory category, decimal amount, Decision expected) =>
        AssertDecision(expected, Evaluate(Document(Item(amount, category))));

    [Fact]
    public void Hotel_limit_applies_to_the_room_only()
    {
        DocumentAnalysis document = Document(Item(110, Accommodation), Item(20, Meal), Item(10, Transport)) with { Nights = 1 };

        ClaimResult result = Evaluate(document);

        AssertDecision(Decision.Approved, result);
        Assert.Equal(Accommodation, result.Category);
        Assert.Equal(140m, result.AmountEur);
    }

    [Theory]
    [InlineData(2, Decision.Rejected)]
    [InlineData(3, Decision.Approved)]
    [InlineData(null, Decision.ManualReview)]
    public void Accommodation_is_checked_per_night(int? nights, Decision expected) =>
        AssertDecision(expected, Evaluate(Document(Item(300, Accommodation)) with { Nights = nights }));

    [Theory]
    [InlineData(100, 140, Decision.ManualReview)]
    [InlineData(100, 120, Decision.Approved)]
    [InlineData(110, 140, Decision.Rejected)]
    public void Average_price_does_not_hide_an_expensive_night(decimal first, decimal second, Decision expected) =>
        AssertDecision(
            expected,
            Evaluate(Document(Item(first, Accommodation), Item(second, Accommodation)) with { Nights = 2 }));

    [Fact]
    public void Alcohol_is_rejected()
    {
        ClaimResult result = Evaluate(Document(Item(22, Meal) with { Description = "Draft beer", IsAlcohol = true }));

        AssertDecision(Decision.Rejected, result);
        Assert.Contains("Draft beer", result.Reasoning);
    }

    [Fact]
    public void Personal_items_are_rejected() =>
        AssertDecision(Decision.Rejected, Evaluate(Document(Item(60, Equipment) with { IsPersonal = true })));

    [Theory]
    [InlineData(BusinessPurpose.Clear, Decision.Approved)]
    [InlineData(BusinessPurpose.Unclear, Decision.ManualReview)]
    [InlineData(BusinessPurpose.Personal, Decision.Rejected)]
    public void Taxi_depends_on_the_business_purpose(BusinessPurpose purpose, Decision expected) =>
        AssertDecision(expected, Evaluate(Document(Item(12, Transport)) with { Purpose = purpose }));

    [Theory]
    [InlineData(BusinessPurpose.Unclear)]
    [InlineData(BusinessPurpose.Personal)]
    public void Public_transport_is_approved_whatever_the_purpose(BusinessPurpose purpose)
    {
        LineItem ticket = Item(30, Transport) with { IsPublicTransport = true, IsPersonal = true };

        AssertDecision(Decision.Approved, Evaluate(Document(ticket) with { Purpose = purpose }));
    }

    [Fact]
    public void Amount_mismatch_is_rejected_and_reports_the_document_amount()
    {
        LineItem ticket = Item(10, Transport) with { IsPublicTransport = true };

        ClaimResult result = Evaluate(Document(ticket), claimedAmount: 30);

        AssertDecision(Decision.Rejected, result);
        Assert.Equal(10m, result.AmountEur);
    }

    [Fact]
    public void Credit_note_goes_to_manual_review()
    {
        ClaimResult result = Evaluate(Document(Item(-20, Equipment)));

        AssertDecision(Decision.ManualReview, result);
        Assert.Equal(Equipment, result.Category);
        Assert.Equal(-20m, result.AmountEur);
    }

    [Fact]
    public void Duplicate_goes_to_manual_review_even_when_it_also_breaks_a_rule()
    {
        ClaimResult result = Evaluate(Document(Item(95, Meal)), duplicates: [23]);

        AssertDecision(Decision.ManualReview, result);
        Assert.Contains("claim 23", result.Reasoning);
    }

    [Fact]
    public void Items_that_do_not_add_up_go_to_manual_review() =>
        AssertDecision(Decision.ManualReview, Evaluate(Document(Item(20, Meal)) with { TotalAmount = 25 }));

    [Fact]
    public void Document_without_items_goes_to_manual_review() =>
        AssertDecision(Decision.ManualReview, Evaluate(Document()));

    [Fact]
    public void Foreign_currency_goes_to_manual_review_with_the_claimed_amount()
    {
        ClaimResult result = Evaluate(Document(Item(2000, Meal)) with { Currency = "RSD" }, claimedAmount: 17);

        AssertDecision(Decision.ManualReview, result);
        Assert.Equal(17m, result.AmountEur);
    }

    private static ClaimResult Evaluate(
        DocumentAnalysis document,
        string description = "Business expense",
        decimal? claimedAmount = null,
        params int[] duplicates)
    {
        var claim = new Claim(
            1, "Ana", new DateOnly(2026, 12, 1), claimedAmount ?? document.TotalAmount, description, "document_1.pdf");

        return new PolicyEvaluator(Limits).Evaluate(claim, document, duplicates);
    }

    private static DocumentAnalysis Document(params LineItem[] items) => new(
        Vendor: "Vendor",
        DocumentNumber: "1/2026",
        Currency: "EUR",
        TotalAmount: items.Sum(item => item.Amount),
        LineItems: items,
        Nights: null,
        IsClientMeal: false,
        ClientName: null,
        PurposeExplanation: "Explanation from the model.",
        Purpose: BusinessPurpose.Clear);

    private static LineItem Item(decimal amount, ExpenseCategory category) =>
        new("Item", amount, category, IsAlcohol: false, IsPersonal: false, IsPublicTransport: false);

    private static void AssertDecision(Decision expected, ClaimResult result)
    {
        Assert.True(expected == result.Decision, $"Expected {expected}, got {result.Decision}: {result.Reasoning}");

        if (expected == Decision.ManualReview)
        {
            Assert.Contains("Reviewer should check", result.Reasoning);
        }
    }
}
