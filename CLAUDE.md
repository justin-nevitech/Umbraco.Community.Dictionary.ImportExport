# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Test Commands

```bash
# Back-office client (build before running a test site or packing; output is git-ignored)
cd src/Umbraco.Community.Dictionary.ImportExport/Client && npm ci && npm run build

# Build everything (all package variants, unit tests, Playwright tests, all test sites)
dotnet build src/Umbraco.Community.Dictionary.ImportExport.slnx

# Unit tests, per Umbraco major
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v17
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v18
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v19

# One test
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v18 --filter "FullyQualifiedName~DictionaryImportPlannerTests.Move_to_root"

# Browser tests against a test site (started by the fixture if it isn't running)
DICTIONARY_TEST_SITE=v17 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v18 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v19 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests

# Pack (version injected by CI; the major must match the variant)
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v19/Umbraco.Community.Dictionary.ImportExport.v19.csproj -c Release -p:Version=19.0.0
```

## Architecture

An Umbraco 17/18/19 package that adds an **Import / Export** dashboard to the Translation section:
download every dictionary item as CSV, edit it, upload it to add/update/move (and optionally delete)
items, with a dry run, live progress and per-item results.

### Multi-major support

`src/Umbraco.Community.Dictionary.ImportExport/` is **not a project** – it is the shared folder for
the C# sources, the Lit/Vite client (`Client/`) and `Dictionary.ImportExport.Shared.props`. The
wrappers `.v17` (`Umbraco.Cms.Api.Management [17.0.0, 18.0.0)`, net10.0), `.v18` (`[18.0.0, 19.0.0)`,
net10.0) and `.v19` (`[19.0.0, 20.0.0)`, **net11.0** – needs the .NET 11 SDK)
import the props and own no sources, **except** `Composers/UmbracoCommunityDictionaryImportExportApiComposer.cs`:
Umbraco 18 replaced Swashbuckle, so 17 registers the package's OpenAPI document differently (the 18 and
19 composers are identical).
No `#if` directives. Same assembly name and PackageId; package major = Umbraco major.

**Read [docs/BUILDING.md](docs/BUILDING.md) before touching the project layout, the client build,
the test sites or the release workflow.**

### Flow

1. **Export** – `IDictionaryCsvExporter`: all items via `IDictionaryItemService.GetDescendantsAsync(null, null)`,
   CsvHelper 34 (`CsvWriter.Create`, UTF-8 BOM, RFC 4180, quote when needed or whitespace), columns
   `Key, Parent, default language, other languages by ISO code`, rows depth-first, siblings by key.
2. **Parse** – `IDictionaryCsvParser`: strict UTF-8 (rejects legacy code pages), own comma/semicolon
   detection, headers by name (case-insensitive), row numbers = spreadsheet rows. Any file-level problem
   → `DictionaryCsvError` list (code + English message + row); nothing is analysed.
3. **Plan** – `IDictionaryImportPlanner`: compares rows with site items (keys ignoring case) and returns
   every item's action (Add/Update/Move/Unchanged/Delete/Skipped/Error) with value changes. Works on the
   *effective tree* (the tree after the import): cycles are checked on it repeatedly until stable;
   children of a failed *new* item are skipped; a failed *existing* item stays put. Delete keeps any
   absent item with a CSV row beneath it now or after the import. Actionable items are ordered parents
   first (by final depth), then deletes deepest first. Saves nothing (this is the dry run).
4. **Apply** – `IDictionaryImportApplier`: the client sends the plan's actionable items in groups of 25;
   each item is saved on its own (try/catch per item), validated (language, parent, move cycle) before
   saving.

`Controllers/DictionaryImportExportController.cs`: `GET export`, `GET languages`, `POST analyse`
(multipart; 400 = `AnalyseErrorResponseModel`, a **ProblemDetails** with `csvErrors`), `POST apply`
(1–100 items). Policy `AuthorizationPolicies.TreeAccessDictionary` (same as Umbraco's dictionary API).

### Client

`Client/src/dashboards/dashboard.element.ts` (+ `import-rows.ts`), labels in `lang/en.ts`, API client
generated into `src/api` (`npm run generate-client` against the running v17 site). Back-office gotchas:
the HTTP interceptor replaces non-ProblemDetails error bodies, and the router hijacks same-origin link
clicks (download links need `data-router-slot="disabled"`).

### Key constants (`Constants.cs`)

Max file 10 MB, max 20,000 rows, max 100 items per apply request, max 50 reported file errors.

## Solution Structure

- `src/Umbraco.Community.Dictionary.ImportExport/` – shared sources + client (**not a project**)
- `src/Umbraco.Community.Dictionary.ImportExport.v17|.v18|.v19/` – package projects
- `src/Umbraco.Community.Dictionary.ImportExport.Tests/` – shared unit tests (**not a project**; xUnit + Moq;
  `TestSite.cs` has an in-memory `IDictionaryItemService`) + `Tests.v17|.v18|.v19` projects
- `src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests/` – browser tests (`SiteFixture`,
  `DashboardPage`), plus `TestSiteSeeder` and `ScreenshotGenerator`, which only run when asked
  (`DICTIONARY_SEED=1`, `DICTIONARY_SCREENSHOTS=1`)
- `src/Umbraco.Community.Dictionary.ImportExport.TestSite.v17` (https 44383) / `.TestSite.v18` (https 44385) /
  `.TestSite.v19` (https 44386)
- `samples/` – CSVs generated by `generate_samples.py`; `baseline.csv` is the test sites' dictionary

### Test Sites

Latest 17.x / 18.x / 19.x, Clean starter kit (19.0.0-rc04 on v19 until Clean 19 is stable),
unattended install (admin@example.com / 1234567890, test data only), SQLite. Languages (en-US default, fr-FR, de-DE) and dictionary come from uSync on first boot;
uSync is limited to the Language and Dictionary handlers and **`ExportOnSave` is `None`**, so test
runs never rewrite the committed uSync files. Delete `umbraco/Data` to reset a site. Regenerate the
uSync files with the seeder (see BUILDING.md). Restart a running site after rebuilding the client
(chunk names are hashed).

## Coding Standards

### Umbraco package conventions
- Register services through the composer + `AddDictionaryImportExport()`; use `AddUnique` so consumers
  can override them
- Save dictionary changes only through `IDictionaryItemService` (notifications, audit, cache refresh)
  with the signed-in user's key
- Never use `ILocalizationService` (obsolete); keep to `IDictionaryItemService` / `ILanguageService`
- New Management API endpoints go in the existing controller base (route, policy, `MapToApi`); don't add
  `[ProducesResponseType(401)]` – Umbraco's security filter adds it and Swashbuckle throws on duplicates

### Data integrity
- Analyse never saves; apply saves item by item and reports every item's outcome
- Validate everything you can before the first save of an item (no half-applied items where avoidable)
- Values are stored and exported verbatim – never trim, normalise line endings or escape formulas
- Keys match ignoring case; output uses the site's casing for existing items

### .NET / C# standards
- Async all the way; no synchronous writes to `Response.Body`
- Limits on all untrusted input (file size, rows, batch size, reported errors)
- Specific exception types; don't put user input in exception messages that reach HTTP responses
- Block-scoped namespaces (as the rest of the code)

### Multi-major support
- New sources go in the shared folders, never in a `.vNN` wrapper (except per-major composers)
- Range floors are the lowest release of each major (17.0.0, 18.0.0, 19.0.0)
- Adding a major: package project, test project, test site (port, uSync folder), `release.yml` case
  (and its .NET versions if the TFM changes), `.slnx`, `SiteFixture`, `docs/BUILDING.md`

### Testing
- Unit tests must not need an Umbraco instance – use `TestSite`/`FakeDictionaryItemService`
- Every planner/parser behaviour change needs a unit test; dashboard changes need a Playwright scenario
- Playwright tests that change data must reset to `samples/baseline.csv` first

## Custom Commands

| Command | Use For |
|---------|---------|
| `/project:review` | Code quality review against project standards (data integrity, hierarchy, CSV handling, client) |
| `/project:pre-publish` | Full pre-publish checklist – client build, build, tests, pack, inspect nupkg, docs, CI/CD |
| `/project:security-scan` | Security review – dependency CVEs, CSV/upload handling, auth, injection, DoS |

## Release Process

Push a version tag whose major is 17, 18 or 19 (e.g. `19.0.0`). The workflow selects the matching package
project, builds the client, runs that major's unit tests, packs, checks the client is in the nupkg and
publishes to NuGet through **trusted publishing** (`NuGet/login` swaps the job's OIDC token for a
one-hour key; needs the `NUGET_USER` repository secret and a nuget.org Trusted Publishing policy for
`release.yml`). Any other major fails the build. Playwright tests are not part of the release gate –
run them against every site before tagging.
