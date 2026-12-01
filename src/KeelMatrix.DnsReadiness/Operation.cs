using System.Net;
using System.Net.Sockets;
using DnsClientX;

namespace KeelMatrix.DnsReadiness;

internal sealed partial class Operation
{
    private readonly Settings settings;
    private readonly IDnsWire wire;
    private readonly IClock clock;
    private readonly string owner;
    private readonly string expected;
    private readonly CancellationToken caller;
    private readonly CancellationTokenSource lifetime;
    private readonly CancellationTokenSource deadline;
    private readonly DateTimeOffset startedUtc;
    private readonly TimeSpan start;
    private int queries, rounds, restarts;
    private Stop? terminal;
    private View latest;
    private View? lastComplete;
    private DateTimeOffset? observedStart, observedEnd;
    private bool discoveryUnavailable = true;

    internal Operation(Settings settings, IDnsWire wire, IClock clock, string owner, string expected, CancellationToken caller)
    {
        this.settings = settings;
        this.wire = wire;
        this.clock = clock;
        this.owner = owner;
        this.expected = expected;
        this.caller = caller;
        start = clock.Now;
        startedUtc = clock.UtcNow;
        latest = new View(owner);
        deadline = new CancellationTokenSource(settings.Timeout);
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller, deadline.Token);
    }

    internal async Task<DnsReadinessResult> RunAsync()
    {
        using (deadline)
        using (lifetime)
        {
            DnsReadinessOutcome outcome;
            try
            {
                await WaitForConfirmedRound().ConfigureAwait(false);
                outcome = DnsReadinessOutcome.Ready;
            }
            catch (Exception e) when (e is Stop or OperationCanceledException)
            {
                // Observe has drained all admitted work, including peers interrupted by a terminal stop.
                outcome = terminal?.Outcome ?? DnsReadinessOutcome.TimedOut;
            }

            var chain = Array.AsReadOnly(latest.Chain.ToArray());
            var servers = Array.AsReadOnly(latest.Servers.Select(s => s.Snapshot()).ToArray());
            var completed = clock.UtcNow;
            var elapsed = clock.Now - start;
            var reason = terminal?.Reason ?? DnsReadinessReason.None;
            if (elapsed >= settings.Timeout || deadline.IsCancellationRequested || outcome == DnsReadinessOutcome.TimedOut)
            {
                outcome = DnsReadinessOutcome.TimedOut;
                reason = discoveryUnavailable ? DnsReadinessReason.DiscoveryUnavailable : DnsReadinessReason.Deadline;
            }
            caller.ThrowIfCancellationRequested();
            return new DnsReadinessResult(outcome, reason, owner, lastComplete?.Target, lastComplete?.Zone,
                chain, servers, startedUtc, completed, observedStart, observedEnd, elapsed, rounds, queries, restarts);
        }
    }

    private async Task WaitForConfirmedRound()
    {
        while (true)
        {
            CheckTime();
            var view = new View(owner);
            if (await Discover(view).ConfigureAwait(false))
            {
                lastComplete = view;
                SetView(view);
                observedStart = clock.UtcNow;
                await Observe(view).ConfigureAwait(false);
                var end = clock.UtcNow;
                CheckTime();
                observedEnd = end;
                rounds++;
                if (view.Servers.All(s => s.Status == DnsAuthorityStatus.Matched))
                {
                    var final = new View(owner);
                    if (await Discover(final).ConfigureAwait(false))
                    {
                        lastComplete = final;
                        if (view.SameAs(final)) return;
                        SetView(final);
                        if (restarts == 4) throw Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.TopologyChangeLimit);
                        restarts++;
                        continue;
                    }
                }
            }
            CheckTime();
            var delay = Min(settings.PollInterval, Remaining);
            if (delay > TimeSpan.Zero) await clock.Delay(delay, lifetime.Token).ConfigureAwait(false);
        }
    }

    private void SetView(View view)
    {
        latest = view;
        observedStart = observedEnd = null;
    }

    private TimeSpan Remaining => settings.Timeout - (clock.Now - start);
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private void CheckTime()
    {
        caller.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
        if (Remaining <= TimeSpan.Zero)
        {
            lifetime.Cancel();
            throw new OperationCanceledException();
        }
    }

    private Stop Halt(DnsReadinessOutcome outcome, DnsReadinessReason reason)
    {
        var stop = new Stop(outcome, reason);
        Interlocked.CompareExchange(ref terminal, stop, null);
        lifetime.Cancel();
        return stop;
    }

    private sealed class Stop : Exception
    {
        internal Stop(DnsReadinessOutcome outcome, DnsReadinessReason reason) { Outcome = outcome; Reason = reason; }
        internal DnsReadinessOutcome Outcome { get; }
        internal DnsReadinessReason Reason { get; }
    }

    private async Task<Exchange> Query(IPEndPoint endpoint, string name, DnsRecordType type, bool recursive, RouteAttempt? attempt = null)
    {
        CheckTime();
        int current;
        do
        {
            current = Volatile.Read(ref queries);
            if (current >= 2048) throw Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.QueryLimit);
        } while (Interlocked.CompareExchange(ref queries, current + 1, current) != current);

        using var query = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var expires = Min(clock.Now + settings.QueryTimeout, start + settings.Timeout);
        var transport = DnsTransport.Udp;
        try
        {
            var duration = expires - clock.Now;
            if (duration <= TimeSpan.Zero) throw new TimeoutException();
            query.CancelAfter(duration);
            while (true)
            {
                CheckTime();
                var now = clock.Now;
                TimeSpan left = expires - now;
                if (left <= TimeSpan.Zero) throw new TimeoutException();
                query.Token.ThrowIfCancellationRequested();
                attempt?.Start(transport, now);
                var reply = await wire.SendAsync(endpoint, name, type, recursive, transport,
                    Math.Max(1, (int)Math.Ceiling(left.TotalMilliseconds)), query.Token).ConfigureAwait(false);
                CheckTime();
                if (clock.Now >= expires || query.IsCancellationRequested) throw new TimeoutException();
                if (reply.Count > 512)
                {
                    var limit = Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.RecordLimit);
                    if (recursive) throw limit;
                    return new Exchange(reply, DnsAuthorityStatus.InvalidResponse);
                }
                if (!reply.Truncated) return new Exchange(reply, DnsAuthorityStatus.NotAttempted);
                if (transport == DnsTransport.Tcp) return new Exchange(reply, DnsAuthorityStatus.InvalidResponse);
                transport = DnsTransport.Tcp;
            }
        }
        catch (Exception e) when (TransportCause(e) is EndOfStreamException or DnsClientException or ArgumentException or FormatException)
        {
            return new Exchange(null, DnsAuthorityStatus.InvalidResponse);
        }
        catch (Exception e) when (TransportCause(e) is SocketException or IOException or TimeoutException or OperationCanceledException or ObjectDisposedException)
        {
            return new Exchange(null, DnsAuthorityStatus.Unreachable);
        }
    }

    // The .NET Standard transport can surface a single socket fault through Task.Result.
    private static Exception TransportCause(Exception error) =>
        error is AggregateException aggregate ? aggregate.GetBaseException() : error;

    private sealed class Exchange
    {
        internal Exchange(Reply? reply, DnsAuthorityStatus status)
        { Reply = reply; Status = status; }
        internal Reply? Reply { get; }
        internal DnsAuthorityStatus Status { get; }
    }
}
