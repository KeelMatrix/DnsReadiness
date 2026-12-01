# Contributor guide

The public library is in `src/KeelMatrix.DnsReadiness`. Its public API baselines live alongside the source. Discovery, destination selection and TXT matching have separate tests in `tests`. Keep DNS fixtures local and set `KEELMATRIX_NO_TELEMETRY=1` for development.

Run `dotnet test -c Release` for behavior changes. Run `pwsh build/validate.ps1` for the full local package and consumer checks. Use `-WithoutIcon` for a development package before brand artwork is present. The separate Observe sample builds against the packed library during validation. Keep changes scoped to the affected contract, update the packaged README with its examples, and describe the checks you ran.
