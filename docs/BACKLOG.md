# Backlog

Work on Fetchly that is planned or unfinished. Being on the list is no promise: the owner picks what is built.
Items follow the [backlog standard](https://github.com/o0lp/o0lp-site/blob/main/docs/backlog-standard.md).

## Packages and documentation

- [ ] **Failures that are finished bug reports (Diagnostics).** Built on 2026-12-30 for 1.2.0, the owner's request: copy the output of a failed test into a work item without editing. Acceptance criteria: a report has the request, a command that repeats it, the expected and actual results, and no secret; Softly.Automation 0.8.0 shows it for a failed test without code; both are released and on the website.
- [ ] **Link the package to the website (Packaging).** The project address on nuget.org still goes to GitHub. Acceptance criteria: `PackageProjectUrl` is <https://fetchly.o0lp.com> and the README links to the site (done on 2026-12-30); both are in the next release, because nuget.org cannot change a published version.
- [ ] **Audit dependencies in a release (Release).** Built on 2026-12-28: the release stops when a dependency of the package is vulnerable or deprecated. Before, only the checks of a pull request did that. Acceptance criteria: the step passed in the next release.

## Future ideas (not commitments)

- [ ] **Mono (Compatibility).** It was never tried. Find out if the .NET Standard build works there, and whether anybody needs it.

## Suggested order

1. **The website links,** together with the next release, which also shows that the audit works.
