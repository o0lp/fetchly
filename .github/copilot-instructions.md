# Copilot repository instructions

Follow [AGENTS.md](../AGENTS.md) for the repository layout, coding rules, and required checks.
The rule that matters most: existing consumers of the package must not break. New methods for
existing types go in the `Fetchly.Extensions` namespace, and library code must compile for
.NET Standard 2.0.

## Documentation audit for pull requests

Before creating or finalizing every pull request:

- Audit the repository's documentation, including the README, `docs/`, `changelog.md`, and agent instructions, against the current implementation and the changes in the PR.
- Update documentation affected by the PR, and correct other stale or inaccurate documentation when appropriate. Report unrelated issues that are outside the PR's scope.
- In the PR description, summarize the documentation audit and updates. If no updates are needed, explain why; disclose anything that could not be verified.
