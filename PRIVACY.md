# Privacy

DNS discovery sends the challenge owner and nameserver queries to your configured bootstrap resolver. Direct TXT queries disclose the target owner to the nameservers being observed. Expected TXT data stays inside the host process. Results expose names and endpoints to your application. The library does not log them.

After the DNS operation has completed with Ready, the library calls the shared activation and heartbeat methods. The shared client can store identity and queued events locally and attempt outbound delivery. A delay or failure in telemetry delivery leaves the completed DNS result intact. The repository Observe sample disables telemetry before creating a checker. The product supplies its package identity and assembly type. It sends no DNS owner, zone, TXT value, server address, timing, diagnostics or exception message to telemetry.

Set `KEELMATRIX_NO_TELEMETRY=1` before starting the process to disable telemetry. The shared client also handles `DOTNET_CLI_TELEMETRY_OPTOUT`, `DO_NOT_TRACK` and repository-local configuration. See its released privacy policy for precedence, storage and delivery details. [KeelMatrix.Telemetry 0.1.1 privacy policy](https://github.com/KeelMatrix/Telemetry/blob/5b580fcbdb25c900a2d9d1aaee621ef4e89904c1/PRIVACY.md)
