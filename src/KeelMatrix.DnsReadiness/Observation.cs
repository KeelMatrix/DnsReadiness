using System.Net;
using DnsClientX;

namespace KeelMatrix.DnsReadiness;

internal sealed partial class Operation
{
    private async Task Observe(View view)
    {
        using var admission = new SemaphoreSlim(4);
        await Task.WhenAll(view.Servers.Select(async server =>
        {
            await admission.WaitAsync(lifetime.Token).ConfigureAwait(false);
            try
            {
                for (int i = 0; i < server.Addresses.Length; i++)
                {
                    CheckTime();
                    var attempt = new RouteAttempt();
                    var endpoint = new IPEndPoint(server.Addresses[i], 53);
                    var exchange = await Query(endpoint, view.Target!, DnsRecordType.TXT, false, attempt).ConfigureAwait(false);
                    if (!attempt.Transport.HasValue)
                    {
                        CheckTime();
                        continue;
                    }
                    var status = Classify(exchange, view.Target!);
                    server.Endpoints[i] = new DnsEndpointObservation(endpoint.Address.ToString(), status,
                        attempt.Transport, exchange.Reply?.Code, clock.UtcNow, clock.Now - attempt.Began);
                    server.Status = status;
                    CheckTime();
                    if (status != DnsAuthorityStatus.Unreachable) break;
                }
            }
            finally { admission.Release(); }
        })).ConfigureAwait(false);
    }

    private sealed class RouteAttempt
    {
        internal DnsTransport? Transport { get; private set; }
        internal TimeSpan Began { get; private set; }

        internal void Start(DnsTransport transport, TimeSpan now)
        {
            if (!Transport.HasValue) Began = now;
            Transport = transport;
        }
    }

    private DnsAuthorityStatus Classify(Exchange exchange, string target)
    {
        if (exchange.Status != DnsAuthorityStatus.NotAttempted) return exchange.Status;
        var reply = exchange.Reply!;
        return reply.Code switch
        {
            3 => DnsAuthorityStatus.NameError,
            2 => DnsAuthorityStatus.ServerFailure,
            5 => DnsAuthorityStatus.Refused,
            0 when !reply.Authoritative => DnsAuthorityStatus.NotAuthoritative,
            0 => reply.Answers.Any(a => a.Is(target, DnsRecordType.TXT) && DnsNames.MatchesTxt(a.Bytes, expected))
                ? DnsAuthorityStatus.Matched : DnsAuthorityStatus.MissingValue,
            _ => DnsAuthorityStatus.InvalidResponse
        };
    }
}
