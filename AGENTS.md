# Agent instructions

Fetchly is a public NuGet package of HTTP helpers for .NET API tests. `src/Fetchly` is
the library, `src/Fetchly.Tests` the unit tests, and `tests/*Consumer` check the packed
package from outside the solution.

## Rules

- Never break a consumer. Follow the compatibility rules in [CONTRIBUTING.md](CONTRIBUTING.md#compatibility-rules).
- Library code must compile for .NET Standard 2.0 as well as .NET 8 to 11. Guard newer APIs with `#if NET8_0_OR_GREATER`.
- Keep the library free of test-framework, assertion, and logging dependencies.
- Never retry, swallow exceptions, or log automatically. Never put secrets in exception messages or diagnostics.
- Use `ConfigureAwait(false)` on every library await; the synchronous API blocks on the same pipeline.
- Document every public member with XML comments; a missing one fails the build.
- Tests use MSTest with a Softly scope per test, ending in `scope.Log.ThrowIfFailed()`. Use a stub handler, not the network.

## Checks before finishing

```shell
dotnet format Fetchly.slnx --verify-no-changes
dotnet build Fetchly.slnx -c Release
dotnet test Fetchly.slnx -c Release --no-build
dotnet test src/Fetchly.Tests -c Release -f net8.0 -p:FetchlyForceNetStandard=true -p:CollectCoverage=false
dotnet test src/Fetchly.Tests -c Release -f net8.0 -p:FetchlyForceNetStandard=true -p:FetchlyNetStandardTarget=netstandard2.1 -p:CollectCoverage=false
dotnet pack src/Fetchly/Fetchly.csproj -c Release -o artifacts
pwsh tests/PackageConsumer/verify.ps1 -PackageDirectory artifacts
```

CI also runs `tests/FrameworkConsumer/verify.ps1` on Windows. Say which checks you could not run.

## Documentation

Before finalizing every pull request, audit the README, `docs/`, `changelog.md`, and
these instructions against the implementation. Update what the change affects and fix
stale text. Summarize the audit in the pull request description, including anything
that could not be verified.
