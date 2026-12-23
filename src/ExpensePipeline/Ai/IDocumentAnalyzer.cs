using ExpensePipeline.Domain;

namespace ExpensePipeline.Ai;

public interface IDocumentAnalyzer
{
    /// <exception cref="AnalysisFailedException">This document could not be analyzed; others may still succeed.</exception>
    /// <exception cref="AiServiceUnavailableException">No document can be analyzed, so the run should stop.</exception>
    Task<DocumentAnalysis> AnalyzeAsync(Claim claim, byte[] pdf, CancellationToken cancellationToken);
}

public sealed class AnalysisFailedException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class AiServiceUnavailableException(string message) : Exception(message);
