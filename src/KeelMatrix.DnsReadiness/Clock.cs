using System.Diagnostics;

namespace KeelMatrix.DnsReadiness;

internal interface IClock
{
    TimeSpan Now { get; }
    DateTimeOffset UtcNow { get; }
    Task Delay(TimeSpan delay, CancellationToken token);
}

internal sealed class Clock : IClock
{
    private readonly Stopwatch stopwatch = Stopwatch.StartNew();
    public TimeSpan Now => stopwatch.Elapsed;
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public Task Delay(TimeSpan delay, CancellationToken token) => Task.Delay(delay, token);
}
