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
- A bug report is pasted without editing. Everything in `Fetchly.Diagnostics` is masked when it is created, and recording is opt-in. See [docs/bug-reports.md](docs/bug-reports.md).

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

## Backlog

Planned work is in [docs/BACKLOG.md](docs/BACKLOG.md), in the format of the [backlog standard](https://github.com/o0lp/o0lp-site/blob/main/docs/backlog-standard.md).

- When asked what to do next, use its suggested order. A direct request from the owner comes first.
- When asked for new work, look for it there first. If an item covers it, tell the owner which one. If not, add it with acceptance criteria before you build it.
- Update the item in the same pull request. Tick it only when its acceptance criteria were checked, not when the code is written. Add follow-up work that you find but don't do.

## Website

Fetchly has a website and a tile on o0lp.com, both in [o0lp/o0lp-site](https://github.com/o0lp/o0lp-site).
They describe the latest release.

- When you prepare a release, also open a pull request there with the new version, guides and
  examples. Follow [its guide](https://github.com/o0lp/o0lp-site/blob/main/docs/keeping-in-step.md).
  Merge it when the packages are on nuget.org.
- When another change makes something on the site wrong, fix it there the same way.
- **Keep the languages in sync.** The step-by-step guides at https://fetchly.o0lp.com/docs are written in
  [packages/guides/fetchly](https://github.com/o0lp/o0lp-site/tree/main/packages/guides/fetchly) there. They show
  each example in every programming language that the package can be installed in, and a dropdown switches
  between them. A new or changed feature is a change to the package, the guides and the examples of all
  those languages. If one can't have it, say so in the guide. Follow
  [its rules](https://github.com/o0lp/o0lp-site/blob/main/packages/README.md#keep-the-languages-in-sync).
- In every pull request here, review those guides for what you changed. Say which ones you reviewed, what the
  website needs, or that it needs nothing.
