# Observe a DNS-01 record

After publishing the record, run the sample with a trusted bootstrap resolver, port, challenge owner and expected value.

```sh
dotnet run --project samples/Observe -- <bootstrap-ip> <port> <challenge-owner> <expected-value>
```

The project references KeelMatrix.DnsReadiness 0.1.0. To run an unpublished build, use the `Observe/bin/Release/net10.0/Observe.dll` in the isolated consumer directory produced by the build guide. Run `dotnet <path-to-Observe.dll> <bootstrap-ip> <port> <challenge-owner> <expected-value>`. The sample disables telemetry for its own process before creating the checker. [Build guide](../../build/README.md)

The default direct-query policy requires public unicast addresses. For a disposable fixture with a loopback bootstrap, append `--allow-loopback-authority` to authorize direct DNS queries to 127.0.0.1 on port 53. Each result prints its outcome, reason and nameserver statuses. Exit code 0 means the view was confirmed Ready, 1 indicates a non-ready result, 2 indicates invalid arguments, and Ctrl+C cancels with exit code 130. Challenge submission and its outcome remain with the issuing application. [Interpreting the result](../../README.md#reading-the-result)
