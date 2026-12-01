# Contributing

Use the SDK selected by `global.json`. Set `KEELMATRIX_NO_TELEMETRY=1` before running the build, samples or tests. Run `pwsh build/validate.ps1`; use `-WithoutIcon` to build development packages when artwork is absent.

Use a local resolver or the in-memory DNS fixture for regression tests. Include the observed result, expected result and verification commands with a change. Report sensitive issues through the private route in SECURITY.md.
