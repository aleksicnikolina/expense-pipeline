using System.Text.Json;
using CsvHelper;
using ExpensePipeline.Domain;
using ExpensePipeline.Input;

namespace ExpensePipeline.Tests;

public class InputTests
{
    [Fact]
    public void Claims_are_read_with_quoted_commas_negative_amounts_and_unicode()
    {
        const string csv = """
            id,employee,submitted_date,amount_eur,description,document
            1,Đorđe,2026-12-04,22.50,"Lunch with client, Beta Ltd",document_761.pdf
            15,Sara,2026-12-15,-20.00,Refund for a returned mouse,document_481.pdf
            """;

        IReadOnlyList<Claim> claims = ClaimsReader.Read(new StringReader(csv));

        Assert.Equal(
            [
                new Claim(1, "Đorđe", new DateOnly(2026, 12, 4), 22.50m, "Lunch with client, Beta Ltd", "document_761.pdf"),
                new Claim(15, "Sara", new DateOnly(2026, 12, 15), -20m, "Refund for a returned mouse", "document_481.pdf")
            ],
            claims);
    }

    [Fact]
    public void Amount_with_a_decimal_comma_is_refused()
    {
        const string csv = """
            id,employee,submitted_date,amount_eur,description,document
            1,Ana,2026-12-04,"22,50",Lunch,document_1.pdf
            """;

        Assert.ThrowsAny<CsvHelperException>(() => ClaimsReader.Read(new StringReader(csv)));
    }

    [Fact]
    public void Claims_with_a_repeated_id_are_refused()
    {
        const string csv = """
            id,employee,submitted_date,amount_eur,description,document
            1,Ana,2026-12-04,20.00,Lunch,document_1.pdf
            1,Ana,2026-12-05,25.00,Lunch,document_2.pdf
            """;

        Assert.Throws<InvalidOperationException>(() => ClaimsReader.Read(new StringReader(csv)));
    }

    [Fact]
    public void Policy_with_a_missing_limit_is_refused()
    {
        const string json = """{ "limits": { "mealEur": 30 }, "rules": [] }""";

        Assert.Throws<JsonException>(() => PolicyReader.Parse(json));
    }

    [Fact]
    public void Env_file_ignores_comments_and_keeps_equals_signs_in_values()
    {
        Dictionary<string, string> values = PipelineSettings.ParseEnvFile(["# comment", "", "GEMINI_API_KEY = \"abc=123\""]);

        Assert.Equal("abc=123", Assert.Single(values).Value);
    }

    [Fact]
    public void Settings_use_defaults_but_require_an_api_key()
    {
        var settings = PipelineSettings.Create(name => name == "GEMINI_API_KEY" ? "test-key" : null);

        Assert.Equal("gemini-flash-lite-latest", settings.Model);
        Assert.Equal(12, settings.RequestsPerMinute);
        Assert.DoesNotContain("test-key", settings.ToString());
        Assert.Throws<InvalidOperationException>(() => PipelineSettings.Create(_ => null));
    }
}
