using System.Globalization;
using System.Text.Json;
using CsvHelper;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Output;

public static class ResultsWriter
{
    private static readonly string[] Header = ["id", "category", "amount_eur", "decision", "reasoning"];

    /// <summary>Fails early when an existing file is locked, for example open in Excel, before any AI calls are made.</summary>
    public static void EnsureWritable(string path)
    {
        if (File.Exists(path))
        {
            using FileStream stream = File.Open(path, FileMode.Open, FileAccess.Write);
        }
    }

    public static void Write(string path, IEnumerable<ClaimResult> results)
    {
        using var writer = new StreamWriter(path);
        Write(writer, results);
    }

    public static void Write(TextWriter writer, IEnumerable<ClaimResult> results)
    {
        using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        WriteRow(csv, Header);

        foreach (ClaimResult result in results)
        {
            decimal amount = Math.Round(result.AmountEur, 2, MidpointRounding.AwayFromZero);
            WriteRow(csv,
            [
                result.Id.ToString(CultureInfo.InvariantCulture),
                JsonNamingPolicy.SnakeCaseLower.ConvertName(result.Category.ToString()),
                amount.ToString("0.00", CultureInfo.InvariantCulture),
                JsonNamingPolicy.SnakeCaseUpper.ConvertName(result.Decision.ToString()),
                result.Reasoning
            ]);
        }
    }

    private static void WriteRow(CsvWriter csv, IEnumerable<string> fields)
    {
        foreach (string field in fields)
        {
            csv.WriteField(field);
        }

        csv.NextRecord();
    }
}
