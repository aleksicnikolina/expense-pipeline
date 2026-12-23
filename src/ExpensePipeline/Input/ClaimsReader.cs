using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Input;

public static class ClaimsReader
{
    public static IReadOnlyList<Claim> Read(string path)
    {
        using var reader = new StreamReader(path);
        return Read(reader);
    }

    public static IReadOnlyList<Claim> Read(TextReader reader)
    {
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<ClaimMap>();
        return csv.GetRecords<Claim>().ToList();
    }

    private sealed class ClaimMap : ClassMap<Claim>
    {
        public ClaimMap()
        {
            Parameter("Id").Name("id");
            Parameter("Employee").Name("employee");
            Parameter("SubmittedDate").Name("submitted_date");
            Parameter("AmountEur").Name("amount_eur");
            Parameter("Description").Name("description");
            Parameter("Document").Name("document");
        }
    }
}
