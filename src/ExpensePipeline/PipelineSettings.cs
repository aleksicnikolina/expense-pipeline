using System.Globalization;

namespace ExpensePipeline;

/// <summary>Runtime settings. Environment variables take precedence over the .env file.</summary>
public sealed record PipelineSettings(string ApiKey, string Model, int RequestsPerMinute)
{
    private const string DefaultModel = "gemini-flash-lite-latest";

    // The free tier allows about 15 requests per minute; stay slightly below it.
    private const int DefaultRequestsPerMinute = 12;

    public static PipelineSettings Load(string envFilePath)
    {
        Dictionary<string, string> fileValues = File.Exists(envFilePath)
            ? ParseEnvFile(File.ReadLines(envFilePath))
            : new Dictionary<string, string>();

        return Create(name => Environment.GetEnvironmentVariable(name) ?? fileValues.GetValueOrDefault(name));
    }

    public static PipelineSettings Create(Func<string, string?> getValue)
    {
        string? apiKey = getValue("GEMINI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "GEMINI_API_KEY is not set. Add GEMINI_API_KEY=<your key> to a .env file in the repository root, or set the environment variable.");
        }

        string? model = getValue("GEMINI_MODEL");
        return new PipelineSettings(
            apiKey.Trim(),
            string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim(),
            ParseRequestsPerMinute(getValue("GEMINI_REQUESTS_PER_MINUTE")));
    }

    public static Dictionary<string, string> ParseEnvFile(IEnumerable<string> lines) =>
        lines
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0].Trim(), parts => parts[1].Trim().Trim('"'))
            .ToDictionary(group => group.Key, group => group.Last());

    // Keeps the API key out of logs if the settings object is ever printed.
    public override string ToString() => $"{Model}, {RequestsPerMinute} requests per minute";

    private static int ParseRequestsPerMinute(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultRequestsPerMinute;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
            ? parsed
            : throw new InvalidOperationException("GEMINI_REQUESTS_PER_MINUTE must be a positive whole number.");
    }
}
