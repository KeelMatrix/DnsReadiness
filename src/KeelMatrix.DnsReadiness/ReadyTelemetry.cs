using KeelMatrix.Telemetry;

namespace KeelMatrix.DnsReadiness;

internal sealed class ReadyTelemetry
{
    private readonly Lazy<(Action Activation, Action Heartbeat)> signals;

    internal ReadyTelemetry(Func<(Action, Action)> create) => signals = new(create);

    internal static ReadyTelemetry Shared { get; } = new(() =>
    {
        var client = new Client("dnsreadiness", typeof(DnsReadinessChecker));
        return (new Action(() => client.TrackActivation()), new Action(() => client.TrackHeartbeat()));
    });

    internal void Track()
    {
        var actions = signals.Value;
        try { actions.Activation(); }
        finally { actions.Heartbeat(); }
    }
}
