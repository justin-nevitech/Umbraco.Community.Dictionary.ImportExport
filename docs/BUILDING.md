# Building & multi-major (Umbraco 17 / 18 / 19) support

This package supports Umbraco **17**, **18** and **19** from a single set of sources. Umbraco 17
and 18 both run on `net10.0` (19 on `net11.0`), so plain TFM-based multi-targeting cannot express
the difference between them. Instead there is **one package project per major, all compiling the
same source files** against different Umbraco package ranges.

## Layout

| Project | TFM | Umbraco.Cms.Api.Management | Produces |
| ------- | --- | -------------------------- | -------- |
| `src/Umbraco.Community.Dictionary.ImportExport.v17` | `net10.0` | `[17.0.0, 18.0.0)` | package `17.x` |
| `src/Umbraco.Community.Dictionary.ImportExport.v18` | `net10.0` | `[18.0.0, 19.0.0)` | package `18.x` |
| `src/Umbraco.Community.Dictionary.ImportExport.v19` | `net11.0` | `[19.0.0, 20.0.0)` | package `19.x` |

Building the 19 projects needs the .NET 11 SDK; the 17 and 18 unit tests need the .NET 10 runtime.

**`src/Umbraco.Community.Dictionary.ImportExport` is not a project – it is the shared source
folder.** It holds all the C# sources and the back-office client (`Client/`), but no `.csproj`.

Each wrapper imports `Dictionary.ImportExport.Shared.props` from that folder, which declares the
shared compile items, the client's static web assets, the CsvHelper dependency (`[34.0.0, 35.0.0)`)
and the package metadata using `$(MSBuildThisFileDirectory)`-anchored paths. Add new files to the
shared folder and every variant picks them up automatically. All produce the same assembly name and
the same `PackageId`.

There are **no `#if` directives**. The dictionary and language services and models the package uses
are identical on 17.0.0, 18.0.0 and 19.0.0 (checked by reflection), and all three majors protect
Umbraco's own dictionary endpoints with `AuthorizationPolicies.TreeAccessDictionary`, which the
package uses too. The one per-major file is the composer that registers the package's OpenAPI
document: Umbraco 18 replaced Swashbuckle with Microsoft.AspNetCore.OpenApi, so each wrapper compiles
its own `Composers/UmbracoCommunityDictionaryImportExportApiComposer.cs` (the 18 and 19 ones are
identical).

Each floor is the lowest release of its major (`17.0.0`, `18.0.0`, `19.0.0`) so that every patch
release of that major is a valid host. The ranges flow into the packed `.nuspec` dependency nodes.

### Why one project per major instead of one

Umbraco 17 and 18 both target `net10.0`, so a TFM list cannot say "net10.0 against Umbraco 17"
*and* "net10.0 against Umbraco 18". An MSBuild property such as `-p:UmbracoMajor=18` doesn't work
either: NuGet restore evaluates each project once with its default properties, so one solution
could never restore the shared project at several majors, and the test sites could not coexist
(`NU1107`). A project file per major gives each major its own restore.

## Back-office client

The dashboard is a Lit element built with Vite in `src/Umbraco.Community.Dictionary.ImportExport/Client`
(Node 20.17+). It is built **once** – against the 17.x `@umbraco-cms/backoffice` types – and shipped
in every variant; `@umbraco-cms/*` imports resolve to the host's back office at runtime. It also
type-checks cleanly against `@umbraco-cms/backoffice` 19.0.0.

```bash
cd src/Umbraco.Community.Dictionary.ImportExport/Client
npm ci
npm run build             # -> ../wwwroot/App_Plugins/UmbracoCommunityDictionaryImportExport
npm run watch             # rebuild on change
npm run generate-client   # regenerate src/api from the running v17 test site
```

- **Build the client before running a test site or packing.** Its output (`wwwroot/` in the shared
  folder) is git-ignored; the release workflow builds it.
- The shared props link that output into each wrapper as static web assets (which is what gets
  packed, under `staticwebassets/App_Plugins/...`). In development, though, ASP.NET serves a
  project's assets from *that project's own* `wwwroot`, so the target
  `MirrorDictionaryImportExportClientAssets` copies the output into each wrapper's `wwwroot` at build
  time (also git-ignored).
- Chunk file names are hashed, so **restart a running test site after rebuilding the client**.
- The API client (`Client/src/api`) is generated from the v17 site's OpenAPI document. The v18 and
  v19 documents (`/umbraco/openapi/umbracocommunitydictionaryimportexport.json`) have the same
  operations and operation ids.
- Two back-office behaviours the client works around: Umbraco's HTTP interceptor replaces any error
  body that isn't a ProblemDetails (so `analyse` returns its file errors as a ProblemDetails with a
  `csvErrors` list), and the router treats clicks on same-origin links – including `blob:` download
  links – as navigation (so download links set `data-router-slot="disabled"`).

## Build and pack

```bash
dotnet build src/Umbraco.Community.Dictionary.ImportExport.slnx

dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v17/Umbraco.Community.Dictionary.ImportExport.v17.csproj -c Release /p:Version=17.0.0
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v18/Umbraco.Community.Dictionary.ImportExport.v18.csproj -c Release /p:Version=18.0.0
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v19/Umbraco.Community.Dictionary.ImportExport.v19.csproj -c Release /p:Version=19.0.0
```

(In Git Bash, write `-p:Version=…` instead: it rewrites `/p:…` as a path.)

Each nupkg contains the DLL, the client under `staticwebassets/App_Plugins/UmbracoCommunityDictionaryImportExport/`,
`README_nuget.md`, `icon.png` and `LICENSE`.

## Packaging model: version-aligned, one PackageId

There is **one** PackageId (`Umbraco.Community.Dictionary.ImportExport`). The package major tracks
the Umbraco major: install `17.x` on Umbraco 17, `18.x` on Umbraco 18 and `19.x` on Umbraco 19. The package therefore
**does not follow semantic versioning at the major level** – the lines are parallel builds of the
same code, not successive rewrites. Minor and patch keep their semantic meaning within a line.

Because all the lines share one PackageId, NuGet resolves a bare `dotnet add package` to the highest
version, which is wrong for anyone not on the newest Umbraco major. Consumers must pin the major.

The release workflow (`.github/workflows/release.yml`) selects the project from the leading major of
the pushed tag (`17.2.3` packs `.v17`, `18.0.0` packs `.v18`, `19.0.0` packs `.v19`; any other major
fails the build). It sets up .NET 10 and 11, builds the client, runs that major's unit tests, packs,
checks the client is in the package and pushes to NuGet. The Playwright tests are not part of the
release gate.

Publishing uses **NuGet trusted publishing**: the `NuGet/login` step exchanges the job's GitHub OIDC
token for a temporary API key (valid for an hour), so no long-lived key is stored. It needs:

- a Trusted Publishing policy on nuget.org (your username › Trusted Publishing) for repository owner
  `justin-nevitech`, repository `Umbraco.Community.Dictionary.ImportExport`, workflow file
  `release.yml` and no environment;
- the repository secret `NUGET_USER` – the nuget.org profile name, not the email address.

Supporting a new Umbraco major (e.g. 20) means a new wrapper, test project, test site and workflow
case – copy the newest `.vNN` ones and change the ranges, TFM, ports and uSync folder, then check the
.NET versions the workflow sets up.

## Unit tests

`src/Umbraco.Community.Dictionary.ImportExport.Tests` is a **shared source folder, not a project**;
`Tests.v17`, `Tests.v18` and `Tests.v19` compile the same test files against their package variant,
so every test runs on every major (xUnit + Moq).

```bash
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v17
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v18
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v19
```

Coverage (coverlet; the generated `OpenApiXmlCommentSupport.generated.cs` in the v18 and v19 builds
can be ignored):

```bash
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v18 --collect:"XPlat Code Coverage"
```

Every line of the package's own code is covered except a few defensive paths in the CSV parser that
CsvHelper's recover mode can't reach from text input.

`TestSite.cs` provides an in-memory `IDictionaryItemService` that behaves like Umbraco's (unique
keys ignoring case, parent checks, cycle-safe moves, cascading deletes) and wires up the exporter,
parser, planner, applier and controller.

The only warnings in a build are NuGet vulnerability advisories (`NU1902`/`NU1903`) for packages
that arrive transitively through Umbraco's own dependency tree.

## Test sites

| Site | Umbraco | URL | References |
| ---- | ------- | --- | ---------- |
| `TestSite.v17` | 17 (latest 17.x) | `https://localhost:44383` | `Umbraco.Community.Dictionary.ImportExport.v17` |
| `TestSite.v18` | 18 (latest 18.x) | `https://localhost:44385` | `Umbraco.Community.Dictionary.ImportExport.v18` |
| `TestSite.v19` | 19 (latest 19.x) | `https://localhost:44386` | `Umbraco.Community.Dictionary.ImportExport.v19` |

```bash
dotnet run --project src/Umbraco.Community.Dictionary.ImportExport.TestSite.v17
dotnet run --project src/Umbraco.Community.Dictionary.ImportExport.TestSite.v18
dotnet run --project src/Umbraco.Community.Dictionary.ImportExport.TestSite.v19
```

The test sites track the **newest** release of their Umbraco major. All use the Clean starter kit
(on v19 a release candidate, 19.0.0-rc04, until Clean 19 is stable), unattended install
(admin@example.com / 1234567890 – test data only), SQLite, and listen on different ports (from the
sibling Examine.OpenXml repo's sites too) so all can run at once.

**Languages and dictionary come from uSync** (`uSync/v17`, `uSync/v18`, `uSync/v19`), imported on
first boot:
`en-US` (default), `fr-FR`, `de-DE`, and the dictionary in `samples/baseline.csv` – Clean's items
translated into French and German plus 40 test items (three-level hierarchies, multi-line values,
commas, quotes, accents, emoji, other scripts, HTML, empty and partial translations). uSync is
limited to the Language and Dictionary handlers, and **`ExportOnSave` is `None`**, so using the
dashboard on a test site never rewrites the committed uSync files. Delete `umbraco/Data` to start
again from the uSync state.

To regenerate the uSync files (e.g. after changing `samples/baseline.csv`), stop the site and run the
seeder, which starts the site with `ExportOnSave` on, adds the languages and imports the baseline:

```bash
DICTIONARY_SEED=1 DICTIONARY_TEST_SITE=v17 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests --filter FullyQualifiedName~TestSiteSeeder
```

and again with `DICTIONARY_TEST_SITE=v18` and `v19`. (`uSync/v19` started as a copy of `uSync/v18`,
which uSync 19 imports unchanged.)

## Sample files

`samples/generate_samples.py` writes every CSV in `samples/`: the baseline (written exactly as the
export writes it, so a seeded site's export matches it byte for byte) and variations – updates,
nested new items, reordered columns, semicolon-delimited, no BOM, blank cells, and files that are
rejected or partly fail (unknown language, duplicate key, malformed, missing parent, cycle) – plus a
delete scenario.

## Playwright tests

`src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests` (Microsoft.Playwright + xUnit) drives
the dashboard in a real back office. One project runs against either site:

```bash
DICTIONARY_TEST_SITE=v17 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v18 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v19 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
```

- The fixture checks the site (`/umbraco/management/api/v1/server/status`); if it isn't running it
  starts it with `dotnet run` and stops it afterwards. It signs in once and shares the session.
- Tests that change the dictionary reset it to `samples/baseline.csv` first (through the dashboard).
- `HEADED=1` shows the browser. Browsers: `pwsh src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests/bin/Debug/net10.0/playwright.ps1 install chromium`.
- Calling the Management API from a test: the back office keeps its access token in an HttpOnly
  cookie and sends `Authorization: Bearer [redacted]`, which the server swaps for the cookie's token –
  send the same header from Playwright's request context.
