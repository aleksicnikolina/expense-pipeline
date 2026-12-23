using ExpensePipeline.Domain;
using ExpensePipeline.Rules;

namespace ExpensePipeline.Tests;

public class DuplicateDetectorTests
{
    [Fact]
    public void Identical_files_are_duplicates_of_each_other()
    {
        IReadOnlyDictionary<int, IReadOnlyList<int>> duplicates =
            DuplicateDetector.Find([new(8, "A", null), new(9, "B", null), new(23, "A", null)]);

        Assert.Equal([23], duplicates[8]);
        Assert.Empty(duplicates[9]);
        Assert.Equal([8], duplicates[23]);
    }

    [Theory]
    [InlineData("Kod Lale", "33311/2026", true)]
    [InlineData("Other vendor", "33311/2026", false)]
    [InlineData("KOD LALE", "44422/2026", false)]
    public void Different_files_are_duplicates_when_vendor_and_number_match(
        string vendor, string number, bool expected)
    {
        IReadOnlyDictionary<int, IReadOnlyList<int>> duplicates = DuplicateDetector.Find(
            [new(1, "A", Analysis("KOD LALE", "33311/2026")), new(2, "B", Analysis(vendor, number))]);

        Assert.Equal(expected, duplicates[1].Count == 1);
    }

    [Fact]
    public void Documents_without_a_number_are_not_matched_by_vendor()
    {
        IReadOnlyDictionary<int, IReadOnlyList<int>> duplicates =
            DuplicateDetector.Find([new(1, "A", Analysis("Taxi", "")), new(2, "B", Analysis("Taxi", ""))]);

        Assert.Empty(duplicates[1]);
    }

    private static DocumentAnalysis Analysis(string vendor, string number) =>
        new(vendor, number, "EUR", 0, [], null, false, null, "", BusinessPurpose.Clear);
}
