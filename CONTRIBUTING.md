# Contributing to Fetchly

Thanks for helping improve Fetchly.

## Getting started

1. Install the .NET 11 SDK, plus the .NET 8, 9 and 10 runtimes to run every test target.
2. `dotnet build Fetchly.slnx -c Release` must finish with no warnings; warnings are errors.
3. `dotnet test Fetchly.slnx -c Release` must pass with line coverage above 91%.
4. `dotnet format Fetchly.slnx --verify-no-changes` must report nothing.

The [README](README.md#development-and-packaging) lists the .NET Standard and
installed-package checks that CI also runs.

## Compatibility rules

Fetchly follows SemVer and existing consumers must not break.

- Do not remove or change public signatures, parameter names, defaults, or documented behavior.
- Put new methods for existing types in `Fetchly.Extensions`, not on the type or in the
  `Fetchly` namespace, where they could take over a consumer's own extension methods.
- Do not add values to `ServiceParameterType` or dependencies to the modern .NET assets.
- After a release, set `PackageValidationBaselineVersion` to it and add it to the
  published versions in `tests/PackageConsumer/verify.ps1`.

## Other languages

Fetchly for Python is in [`python/`](python), for TypeScript in [`typescript/`](typescript), and for Java in [`java/`](java). The cases in [`spec/`](spec) keep the languages the same, and
`SharedSpecTests` runs them for C#. [spec/README.md](spec/README.md) explains how to change something.

## Pull requests

- Planned work is in the [backlog](docs/BACKLOG.md). Add new work there before you build it.
- Branch from `main`, keep the change focused, and add tests for new behavior.
- Update the README, `docs/`, and `changelog.md` with any public change.
- Never include credentials or private endpoints in tests, examples, or issues.

## Releasing (maintainers)

1. Set `<Version>` in `Directory.Build.props` and remove "(unreleased)" from its changelog heading.
2. Merge to `main`, then push a matching `vX.Y.Z` tag.
3. The workflow tests and packs, and stops when a dependency of the package is vulnerable
   or deprecated. Approve the `nuget` environment. It then publishes the package, attests
   its provenance, and attaches an SBOM to the GitHub release.
4. Update the website for the new version, as described in [Keep the sites in step](https://github.com/o0lp/o0lp-site/blob/main/docs/keeping-in-step.md).

The Python package has its own version in `python/pyproject.toml`. Its [workflow](.github/workflows/python-publish.yml)
runs on a `python-vX.Y.Z` tag that matches it, tests the built package, and publishes it to PyPI as `o0lp-fetchly`
through a trusted publisher and the `pypi` GitHub environment.

The TypeScript package has its own version in `typescript/package.json`. Its [workflow](.github/workflows/typescript-publish.yml)
runs on a `typescript-vX.Y.Z` tag that matches it, tests the packed package, and publishes it to npm as `@o0lp/fetchly`
through a trusted publisher and the `npm` GitHub environment.

The Java package has its own version in `java/pom.xml`. Its [workflow](.github/workflows/java-publish.yml)
runs on a `java-vX.Y.Z` tag that matches it, tests and signs the finished package, and sends it to Maven Central as
`com.o0lp:fetchly` with the secrets of the `maven-central` environment. A person then presses **Publish** at
[central.sonatype.com](https://central.sonatype.com/publishing/deployments). A published version can never be changed.
