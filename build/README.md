# Repository validation

Run `pwsh build/validate.ps1` from the checkout. It checks project and website metadata, IDE ignores, locked restore, formatting, Release build, tests on .NET 10 and 11, both NuGet archives and isolated package consumers. The package validator checks the root artwork against the embedded bytes. Use `-WithoutIcon` for development qualification when artwork is unavailable. The default pack requires the artwork.

The locked source restore uses a repository-specific cache under `artifacts/restore/` and the public NuGet feed. Each validation writes to a new directory under `artifacts/`. The smoke test uses a separate NuGet cache and a local feed mapped only to this package ID. It runs both the modern and .NET Standard package assemblies on .NET 10 and 11. The ACME staging test has separate loopback DNS requirements. [Local ACME test](../tests/staging/README.md)
