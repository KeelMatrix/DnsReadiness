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
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller);
        lifetime.CancelAfter(settings.Timeout);
    }

    internal async Task<DnsReadinessResult> RunAsync()
    {
        using (lifetime)
        {
            try
            {
                while (true)
                {
                    CheckTime();
                    var view = new View(owner);
                    if (queries == 0) SetView(view);
                    // Keep the last useful evidence while a new discovery is in flight.
                    if (await Discover(view).ConfigureAwait(false))
                    {
                        lastComplete = view;
                        SetView(view);
                        discoveryUnavailable = false;
                        observedStart = clock.UtcNow;
                        await Observe(view).ConfigureAwait(false);
                        CheckTime();
                        observedEnd = clock.UtcNow;
                        rounds++;
                        if (view.Servers.All(s => s.Status == DnsAuthorityStatus.Matched))
                        {
                            var final = new View(owner);
                            if (await Discover(final).ConfigureAwait(false))
                            {
                                if (view.SameAs(final))
                                {
                                    CheckTime();
                                    var result = Result(DnsReadinessOutcome.Ready, DnsReadinessReason.None);
                                    CheckTime();
                                    return result;
                                }
                                lastComplete = final;
                                SetView(final);
                                if (restarts == 4) throw Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.TopologyChangeLimit);
                                restarts++;
                                continue;
                            }
                            SetView(final);
                            discoveryUnavailable = true;
                        }
                    }
                    else
                    {
                        SetView(view);
                        discoveryUnavailable = true;
                    }
                    CheckTime();
                    await clock.Delay(Min(settings.PollInterval, Remaining), lifetime.Token).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is Stop or OperationCanceledException)
            {
                caller.ThrowIfCancellationRequested();
                if (Remaining <= TimeSpan.Zero || terminal == null)
                    return Result(DnsReadinessOutcome.TimedOut, discoveryUnavailable ? DnsReadinessReason.DiscoveryUnavailable : DnsReadinessReason.Deadline);
                return Result(terminal.Outcome, terminal.Reason);
            }
        }
    }

    private void SetView(View view)
    {
        latest = view;
        observedStart = observedEnd = null;
    }

    private DnsReadinessResult Result(DnsReadinessOutcome outcome, DnsReadinessReason reason) =>
        new(outcome, reason, owner, lastComplete?.Target, lastComplete?.Zone, latest.Chain, latest.Servers.Select(s => s.Snapshot()).ToArray(),
            startedUtc, clock.UtcNow, observedStart, observedEnd, clock.Now - start, rounds, queries, restarts);

    private TimeSpan Remaining => settings.Timeout - (clock.Now - start);
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private void CheckTime()
    {
        caller.ThrowIfCancellationRequested();
        lifetime.Token.ThrowIfCancellationRequested();
        if (Remaining <= TimeSpan.Zero) throw new OperationCanceledException();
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

    private async Task<Exchange> Query(IPEndPoint endpoint, string name, DnsRecordType type, bool recursive)
    {
        CheckTime();
        int current;
        do
        {
            current = Volatile.Read(ref queries);
            if (current >= 2048) throw Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.QueryLimit);
        } while (Interlocked.CompareExchange(ref queries, current + 1, current) != current);

        using var query = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var duration = Min(settings.QueryTimeout, Remaining);
        CheckTime();
        if (duration <= TimeSpan.Zero) throw new OperationCanceledException();
        query.CancelAfter(duration);
        var expires = clock.Now + duration;
        var transport = DnsTransport.Udp;
        bool attempted = false;
        try
        {
            while (true)
            {
                CheckTime();
                TimeSpan left = expires - clock.Now;
                if (left <= TimeSpan.Zero) throw new TimeoutException();
                query.Token.ThrowIfCancellationRequested();
                attempted = true;
                var reply = await wire.SendAsync(endpoint, name, type, recursive, transport,
                    Math.Max(1, (int)Math.Ceiling(left.TotalMilliseconds)), query.Token).ConfigureAwait(false);
                CheckTime();
                if (clock.Now >= expires || query.IsCancellationRequested) throw new TimeoutException();
                if (reply.Count > 512)
                {
                    var limit = Halt(DnsReadinessOutcome.LimitExceeded, DnsReadinessReason.RecordLimit);
                    if (recursive) throw limit;
                    return new Exchange(reply, transport, DnsAuthorityStatus.InvalidResponse);
                }
                if (!reply.Truncated) return new Exchange(reply, transport, DnsAuthorityStatus.NotAttempted);
                if (transport == DnsTransport.Tcp) return new Exchange(reply, transport, DnsAuthorityStatus.InvalidResponse);
                transport = DnsTransport.Tcp;
            }
        }
        catch (Exception e) when (TransportCause(e) is EndOfStreamException)
        {
            CheckTime();
            return new Exchange(null, transport, DnsAuthorityStatus.InvalidResponse);
        }
        catch (Exception e) when (TransportCause(e) is SocketException or IOException or TimeoutException or OperationCanceledException or ObjectDisposedException)
        {
            caller.ThrowIfCancellationRequested();
            // A deadline can interrupt the final route. Retain the attempted
            // endpoint even though its reply cannot count toward readiness.
            if (attempted && !recursive && (Remaining <= TimeSpan.Zero || lifetime.IsCancellationRequested))
                return new Exchange(null, transport, DnsAuthorityStatus.Unreachable);
            CheckTime();
            return new Exchange(null, transport, DnsAuthorityStatus.Unreachable);
        }
        catch (Exception e) when (TransportCause(e) is DnsClientException or ArgumentException or FormatException)
        {
            CheckTime();
            return new Exchange(null, transport, DnsAuthorityStatus.InvalidResponse);
        }
    }

    // The .NET Standard transport can surface a single socket fault through Task.Result.
    private static Exception TransportCause(Exception error) =>
        error is AggregateException aggregate ? aggregate.GetBaseException() : error;

    private sealed class Exchange
    {
        internal Exchange(Reply? reply, DnsTransport transport, DnsAuthorityStatus status)
        { Reply = reply; Transport = transport; Status = status; }
        internal Reply? Reply { get; }
        internal DnsTransport Transport { get; }
        internal DnsAuthorityStatus Status { get; }
    }
}
