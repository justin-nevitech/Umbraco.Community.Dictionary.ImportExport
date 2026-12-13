# Contributing Guidelines

Contributions to this package are most welcome!

The solution has a test site for each supported Umbraco major (`TestSite.v17`, `TestSite.v18` and `TestSite.v19`),
with languages and a sample dictionary imported on first boot. They do an unattended install: sign in
with `admin@example.com` / `1234567890` (test data only).

Before opening a pull request:

- Build the back-office client (`npm ci && npm run build` in `src/Umbraco.Community.Dictionary.ImportExport/Client`).
- Run the unit tests for every major, and the Playwright tests against every test site.
- Add a unit test for any parser or planner change, and a Playwright scenario for any dashboard change.

See [BUILDING.md](../docs/BUILDING.md) for how the projects, tests and test sites fit together.
