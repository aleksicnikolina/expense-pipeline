namespace ExpensePipeline.Ai;

/// <summary>
/// Spaces requests evenly to stay within a requests-per-minute limit.
/// Not thread-safe: the pipeline sends one request at a time.
/// </summary>
public sealed class RequestPacer(int requestsPerMinute, TimeProvider timeProvider)
{
    private readonly TimeSpan _interval = TimeSpan.FromMinutes(1) / requestsPerMinute;
    private DateTimeOffset _nextRequestAt = DateTimeOffset.MinValue;

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        TimeSpan delay = _nextRequestAt - timeProvider.GetUtcNow();
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, timeProvider, cancellationToken);
        }

        _nextRequestAt = timeProvider.GetUtcNow() + _interval;
    }
}
