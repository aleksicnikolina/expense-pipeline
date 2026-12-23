using System.Text.Json;
using ExpensePipeline.Domain;

namespace ExpensePipeline.Input;

public static class PolicyReader
{
    // Strict: a missing or misspelled limit must fail loudly instead of silently becoming 0.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static ExpensePolicy Read(string path) => Parse(File.ReadAllText(path));

    public static ExpensePolicy Parse(string json) =>
        JsonSerializer.Deserialize<ExpensePolicy>(json, Options)
        ?? throw new JsonException("The expense policy is empty.");
}
