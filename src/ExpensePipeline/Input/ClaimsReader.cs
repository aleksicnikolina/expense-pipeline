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
        List<Claim> claims = csv.GetRecords<Claim>().ToList();
        EnsureUniqueIds(claims);

        return claims;
    }

    private static void EnsureUniqueIds(IEnumerable<Claim> claims)
    {
        List<int> repeatedIds = claims
            .GroupBy(claim => claim.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        if (repeatedIds.Count > 0)
        {
            throw new InvalidOperationException($"Claim ids must be unique. Repeated: {string.Join(", ", repeatedIds)}.");
        }
    }

    private sealed class ClaimMap : ClassMap<Claim>
    {
        public ClaimMap()
        {
            Parameter("Id").Name("id");
            Parameter("Employee").Name("employee");
            Parameter("SubmittedDate").Name("submitted_date");
            // No thousands separators: "22,50" must be refused, not read as 2250.
            Parameter("AmountEur").Name("amount_eur")
                .TypeConverterOption.NumberStyles(NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint);
            Parameter("Description").Name("description");
            Parameter("Document").Name("document");
        }
    }
}
