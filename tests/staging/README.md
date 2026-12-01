# Local ACME staging test

Run `pebble_flow.py <pebble-executable> <packed-Consumer.dll> <host.runtimeconfig.json>` in a disposable environment where loopback UDP and TCP port 53 is available. Use Pebble v2.10.3 from the Let's Encrypt release, Python 3, acme 5.10.0 and dnslib 0.9.26. The consumer and runtime configuration come from `build/smoke.ps1`. Set `KEELMATRIX_NO_TELEMETRY=1` for all test processes.

The fixture creates its own TLS identity, local ACME account, DNS zone and challenge. It first withholds the TXT value and requires TimedOut. It then publishes the requested value, requires Ready, submits the challenge to the local CA and checks for a valid authorization. The DNS server, CA and management port bind to loopback. Test identities are discarded when the run finishes.
