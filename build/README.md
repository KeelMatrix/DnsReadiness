# Repository validation

Run `pwsh build/validate.ps1` from the checkout. It checks project and website metadata, local-file ignores, first-release changelog fixtures, locked restore, formatting, Release build, tests on .NET 10 and 11, both NuGet archives and isolated package consumers. The package validator checks the root artwork against the embedded bytes. Use `-WithoutIcon` for development qualification when artwork is unavailable. The default pack requires the artwork.

The locked source restore uses a repository-specific cache under `artifacts/restore/` and the public NuGet feed. Each validation writes to a new directory under `artifacts/`. The smoke test uses a separate NuGet cache and a local feed mapped only to this package ID. It runs both the modern and .NET Standard package assemblies on .NET 10 and 11. The same feed builds the actual Observe sample. Its compiled DLL is under `consumer/Observe/bin/Release/net10.0/` next to the framework-specific consumer directories.

The hosted Validate workflow runs the same script. The .NET test suite exercises UDP, TCP fallback and cancellation against local sockets. To test direct DNS on port 53 or challenge submission to a local ACME server, run the separate [staging fixtures](../tests/staging/README.md).

The Security analysis workflow runs CodeQL on the Release build and submits the restored NuGet dependency graph to GitHub. Snapshot submission requires the repository's [dependency graph](https://docs.github.com/en/code-security/how-tos/secure-your-supply-chain/secure-your-dependencies/enable-dependency-graph) to be enabled.
