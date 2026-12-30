# Agent instructions

Fetchly is a public NuGet package of HTTP helpers for .NET API tests. `src/Fetchly` is
the library, `src/Fetchly.Tests` the unit tests, and `tests/*Consumer` check the packed
package from outside the solution. `python`, `typescript` and `java` are Fetchly for those languages, each with its own version, and `spec` has the cases for
every language.

## Rules

- Never break a consumer. Follow the compatibility rules in [CONTRIBUTING.md](CONTRIBUTING.md#compatibility-rules).
- Library code must compile for .NET Standard 2.0 as well as .NET 8 to 11. Guard newer APIs with `#if NET8_0_OR_GREATER`.
- Keep the library free of test-framework, assertion, and logging dependencies.
- Never retry, swallow exceptions, or log automatically. Never put secrets in exception messages or diagnostics.
- Use `ConfigureAwait(false)` on every library await; the synchronous API blocks on the same pipeline.
- Document every public member with XML comments; a missing one fails the build.
- Tests use MSTest with a Softly scope per test, ending in `scope.Log.ThrowIfFailed()`. Use a stub handler, not the network.
- A bug report is pasted without editing. Everything in `Fetchly.Diagnostics` is masked when it is created, and recording is opt-in. See [docs/bug-reports.md](docs/bug-reports.md).

## Keeping the languages in sync

Fetchly exists for C#, and for Python, TypeScript and Java in `python/`, `typescript/` and `java/`. Python and TypeScript are on PyPI and npm, Java isn't released yet.
A user must get the same addresses, the same rules and the same bug report in each. Read
[spec/README.md](spec/README.md) before you change how a request is built or what a report says in any of them.

1. **Start in `spec/`.** Add the case for a new option, a changed rule or a bug there first. The tests of every
   language run it, so they fail until each language does it.
2. **Change every language in the same pull request.** If one has to wait, say so in the table of
   `spec/README.md` and add a backlog item. Never leave it out silently.
3. **A bug in one language is a question for all.** Check the others, and say in the pull request what you found.
4. **Follow each language where it differs,** such as seconds in Python, milliseconds in TypeScript, `Duration` in Java and `TimeSpan` in C#. What is sent and
   reported never differs.
5. **Never delete or weaken a case** to get a language to pass.
6. **Documentation too.** Update the README and examples of each language that you changed. In the pull request,
   list each language with "changed", "nothing needed" or "waits, see backlog".
7. **A new language** gets its own folder, a runner for `spec/`, its column in the table, a workflow that also
   runs when `spec/` changes, and a line here.

After a change in `python/` or `spec/`, run in the `python` folder:
`pip install -e . --group dev`, then `ruff format --check && ruff check && mypy && pytest`.
After a change in `typescript/` or `spec/`, run in the `typescript` folder: `npm ci`, then `npm run check && npm test`.
After a change in `java/` or `spec/`, run in the `java` folder: `mvn spotless:check verify`. `mvn spotless:apply` formats the code.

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
