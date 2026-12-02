# Local ACME staging test

The Ubuntu Validate job runs both fixtures against the consumers built from its own package. Use the commands below to run the same checks locally.

For the package socket regressions, install `dnslib==0.9.26` in a Python 3 environment and run the following command with loopback UDP port 53 available on 127.0.0.1, 127.0.0.2 and 127.0.0.3. Use the `consumer` directory next to the validated feed.

```sh
python tests/staging/packed_dns.py <consumer-directory>
```

The fixture tests bootstrap and confirming lookup failure, a sole unavailable route and fallback to a responding route for both assets on both hosts. For the sole unavailable route, the bootstrap serves one complete view and then closes. The checker must retain the unreachable endpoint from its one completed round when rediscovery times out. The fixture also runs Observe with and without an explicit loopback exception.

## Local certificate authority

Run `python tests/staging/pebble_flow.py <pebble-executable> <packed-Consumer.dll> <host.runtimeconfig.json>` in a disposable environment where loopback UDP and TCP port 53 is available. Use Pebble v2.10.3 from the Let's Encrypt release, Python 3, acme 5.10.0 and dnslib 0.9.26. The consumer and runtime configuration come from `build/smoke.ps1`. Set `KEELMATRIX_NO_TELEMETRY=1` for all test processes.

The fixture creates its own TLS identity, local ACME account, DNS zone and challenge. It first withholds the TXT value and requires TimedOut. It then publishes the requested value, requires Ready, submits the challenge to the local CA and checks for a valid authorization. The DNS server, CA and management port bind to loopback. Test identities are discarded when the run finishes.
