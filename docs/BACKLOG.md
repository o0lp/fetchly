# Backlog

Work on Fetchly that is planned or unfinished. Being on the list is no promise: the owner picks what is built.
Items follow the [backlog standard](https://github.com/o0lp/o0lp-site/blob/main/docs/backlog-standard.md).

## Packages and documentation

- [ ] **Failures that are finished bug reports (Diagnostics).** Built on 2026-12-30 for 1.2.0, the owner's request: copy the output of a failed test into a work item without editing. Acceptance criteria: a report has the request, a command that repeats it, the expected and actual results, and no secret; Softly.Automation 0.8.0 shows it for a failed test without code; both are released and on the website.
- [ ] **Link the package to the website (Packaging).** The project address on nuget.org still goes to GitHub. Acceptance criteria: `PackageProjectUrl` is <https://fetchly.o0lp.com> and the README links to the site (done on 2026-12-30); both are in the next release, because nuget.org cannot change a published version.
- [ ] **Audit dependencies in a release (Release).** Built on 2026-12-28: the release stops when a dependency of the package is vulnerable or deprecated. Before, only the checks of a pull request did that. Acceptance criteria: the step passed in the next release.

## Other languages

Asked for by the owner on 2026-12-30: the packages for the most used testing languages, kept in sync.

- [ ] **Fetchly for Python (Python).** Built on 2026-12-30: requests, uploads, asynchronous use, recording, and the bug report of 1.2.0. On PyPI as `o0lp-fetchly`, the owner's choice, because `fetchly` is taken. Acceptance criteria: it passes every case in `spec/` on Python 3.11 to 3.15; `pip install o0lp-fetchly` works from PyPI; the website has its guides.
- [ ] **Fetchly for TypeScript and JavaScript (TypeScript).** On npm as `@o0lp/fetchly`, the owner's choice on 2026-12-30. Built that day in `typescript/`. Acceptance criteria: it passes every case in `spec/` on Node.js 22 to 26 and on Windows; `npm install @o0lp/fetchly` works; the website has its guides.
- [ ] **Fetchly for Java (Java).** On Maven Central as `com.o0lp:fetchly`. Built on 2026-12-30 in `java/`. Acceptance criteria: it passes every case in `spec/` on Java 17, 21 and 25 and on Windows; a project gets it from Maven Central; the website has its guides.
- [ ] **Bug reports for other HTTP clients (Python).** Many teams already use `requests` or `httpx`. Acceptance criteria: a response of either becomes the same report, and Fetchly still needs no other package.

## Future ideas (not commitments)

- [ ] **Mono (Compatibility).** It was never tried. Find out if the .NET Standard build works there, and whether anybody needs it.

## Suggested order

1. **The website links,** together with the next release, which also shows that the audit works.
2. **Python, then TypeScript, then Java,** each together with Softly and Waitr in that language.
