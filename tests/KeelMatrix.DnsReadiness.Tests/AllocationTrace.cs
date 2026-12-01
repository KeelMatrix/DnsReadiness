using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

namespace KeelMatrix.DnsReadiness.Tests;

// Runtime allocation ticks sample types across the test process. Use a single-test
// filter for a repeatable diagnostic and keep the trace out of the shipping library.
internal sealed class AllocationTrace : EventListener
{
    private readonly ConcurrentDictionary<string, long> bytes = new(StringComparer.Ordinal);

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
            EnableEvents(source, EventLevel.Verbose, (EventKeywords)1);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true ||
            e.PayloadNames == null || e.Payload == null || bytes == null) return;
        int type = e.PayloadNames.IndexOf("TypeName"), amount = e.PayloadNames.IndexOf("AllocationAmount64");
        if (type < 0 || amount < 0 || e.Payload[type] is not string name) return;
        long size = Convert.ToInt64(e.Payload[amount], System.Globalization.CultureInfo.InvariantCulture);
        bytes.AddOrUpdate(name, size, (_, total) => total + size);
    }

    internal string Summary => string.Join(", ", bytes.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key} {x.Value:N0}"));
}
