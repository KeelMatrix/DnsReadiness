# Repository validation

Run `pwsh build/validate.ps1` from the checkout. It checks project and website metadata, local-file ignores, first-release changelog and README fixtures, locked restore, formatting, Release build, tests on .NET 10 and 11, both NuGet archives and isolated package consumers. The package validator checks the root artwork against the embedded bytes. Use `-WithoutIcon` for development qualification when artwork is unavailable. The default pack requires the artwork.

To check ignore rules alone, run `pwsh build/check-ignores.ps1 -Root .` and `pwsh build/test-ignores.ps1`. The first command checks that the root `.gitignore` covers generated files and keeps project files trackable. The second removes each IDE, OS and build output rule in a temporary Git repository, then limits it to the root to test nested paths. The guard must report the affected path even when local Git exclusions would hide it.

The locked source restore uses a repository-specific cache under `artifacts/restore/` and the public NuGet feed. Each validation writes to a new directory under `artifacts/`. The smoke test uses a separate NuGet cache and a local feed mapped only to this package ID. It runs both the modern and .NET Standard package assemblies on .NET 10 and 11. The same feed builds the actual Observe sample. Its compiled DLL is under `consumer/Observe/bin/Release/net10.0/` next to the framework-specific consumer directories.

Validate runs on pushes and pull requests to `main`, and can also run manually. All three operating systems run the default icon-bearing pack. The .NET test suite exercises UDP, TCP fallback and cancellation against local sockets. Ubuntu additionally records an allocation trace for a maximum-sized TCP response. It runs the installed consumers and Observe sample against loopback DNS on port 53, then submits a DNS-01 challenge to a disposable Pebble server. See the [staging fixtures](../tests/staging/README.md) for local commands.

Security analysis runs on pushes to `main` and on manual dispatch. It runs CodeQL on the Release build and submits the restored NuGet dependency graph to GitHub. Snapshot submission requires the repository's [dependency graph](https://docs.github.com/en/code-security/how-tos/secure-your-supply-chain/secure-your-dependencies/enable-dependency-graph) to be enabled.

## Prepare the first release

Keep the unreleased notice, yellow status badge and coming-soon installation heading in the root README throughout development and release review. The NuGet package uses the separate README in the library project.

After the release review is accepted, finalize the dated `CHANGELOG.md` entry and the root `README.md` in one commit. Remove the notice and badge, restore `## Install`, and check the installation command and affected links. Push that commit and run normal validation. Set `$packageDirectory` to the package directory printed by the validator, then check the release candidate.

```powershell
pwsh build/check-release.ps1 -Tag v0.1.0 -Package "$packageDirectory/KeelMatrix.DnsReadiness.0.1.0.nupkg"
```

Obtain independent verification, successful CI and release authorization for that exact commit before tagging. The tag workflow repeats the check against its checkout and the same archive it publishes. If first publication is suspended or fails, check NuGet.org and restore the root markers on `main` if the package is still unpublished. If the package exists but installation fails, document the installation problem.
