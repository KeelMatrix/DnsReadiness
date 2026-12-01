# Observe a DNS-01 record

Set `KEELMATRIX_NO_TELEMETRY=1` for development. Run `dotnet run --project samples/Observe -- <bootstrap-ip> <port> <challenge-owner> <expected-value>` after publishing the record. The sample uses the default public-unicast policy. Exit code 0 means every discovered nameserver matched and final discovery confirmed the view. Exit code 1 means the wait ended without readiness, 2 indicates an argument error and 130 indicates cancellation. The issuing application owns challenge submission and handles its outcome.
