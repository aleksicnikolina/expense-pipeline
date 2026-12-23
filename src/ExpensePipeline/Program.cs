using ExpensePipeline;
using ExpensePipeline.Input;

var settings = PipelineSettings.Load(".env");
var policy = PolicyReader.Read(Path.Combine("data", "policy.json"));
var claims = ClaimsReader.Read(Path.Combine("data", "claims.csv"));

Console.WriteLine($"Loaded {claims.Count} claims and {policy.Rules.Count} policy rules ({settings}).");
