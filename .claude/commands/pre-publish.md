Run the full pre-publish checklist for the Umbraco.Community.Dictionary.ImportExport package.

## 1. Build the Client
```
cd src/Umbraco.Community.Dictionary.ImportExport/Client && npm ci && npm run build
```
- `tsc` and Vite must succeed with no errors

## 2. Build Solution
```
dotnet build src/Umbraco.Community.Dictionary.ImportExport.slnx -c Release
```
- Must be 0 errors
- Report any code warnings (ignore NuGet vulnerability warnings from Umbraco dependencies)

## 3. Run Tests
```
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v17 -c Release
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v18 -c Release
dotnet test src/Umbraco.Community.Dictionary.ImportExport.Tests.v19 -c Release
DICTIONARY_TEST_SITE=v17 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v18 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
DICTIONARY_TEST_SITE=v19 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
```
- All unit tests must pass on every major
- All Playwright scenarios must pass on every test site (stop any running test site first if the client changed)
- Afterwards `git status` must show no changes under the test sites' `uSync` folders

## 4. Pack and Inspect
One nupkg per Umbraco major, sharing one PackageId:
```
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v17/Umbraco.Community.Dictionary.ImportExport.v17.csproj -c Release -p:Version=17.0.0 -o <temp folder>
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v18/Umbraco.Community.Dictionary.ImportExport.v18.csproj -c Release -p:Version=18.0.0 -o <temp folder>
dotnet pack src/Umbraco.Community.Dictionary.ImportExport.v19/Umbraco.Community.Dictionary.ImportExport.v19.csproj -c Release -p:Version=19.0.0 -o <temp folder>
```
Verify each nupkg contains:
- `lib/net10.0/Umbraco.Community.Dictionary.ImportExport.dll` (17, 18) / `lib/net11.0/…` (19)
- `staticwebassets/App_Plugins/UmbracoCommunityDictionaryImportExport/` with `umbraco-package.json` and the JS bundles
- `README_nuget.md`, `icon.png` (the real icon, not a placeholder), `LICENSE`
- Correct nuspec metadata (ID, title "Dictionary Import/Export", description, authors, licence, tags, repository URL) – identical across all of them
- Dependencies: `Umbraco.Cms.Api.Management` `[17.0.0, 18.0.0)` / `[18.0.0, 19.0.0)` / `[19.0.0, 20.0.0)` and `CsvHelper` `[34.0.0, 35.0.0)`

## 5. Verify Documentation
- `.github/README.md` – compatibility table, install commands, CSV format, options, permissions, limits, screenshots
- `docs/README_nuget.md` – same content with absolute URLs
- `docs/BUILDING.md` – layout, ranges, client build, test sites (ports), Playwright, release
- `docs/screenshots/*` – current (regenerate with `DICTIONARY_SCREENSHOTS=1 DICTIONARY_TEST_SITE=v18 dotnet test src/Umbraco.Community.Dictionary.ImportExport.PlaywrightTests --filter FullyQualifiedName~ScreenshotGenerator`)
- `umbraco-marketplace.json` – category `Translations`, description, tags, icon and screenshot URLs, title
- `CLAUDE.md` – architecture and commands accurate

## 6. Verify CI/CD
- `.github/workflows/release.yml` maps tag majors 17, 18 and 19 to the right package and test project; any other major fails; it sets up .NET 10.0.x and 11.0.x
- The client is built (`npm ci && npm run build`) before testing and packing
- The suite for the major being published runs before the pack step, and the nupkg is checked for the client
- Version is injected via `/p:Version=${{github.ref_name}}`
- Publishing uses trusted publishing: job `permissions` include `id-token: write`, `NuGet/login@v1` runs just before the push with `user: ${{secrets.NUGET_USER}}`, and the push uses `steps.login.outputs.NUGET_API_KEY` (no long-lived `NUGET_API_KEY` secret)

## 7. Report
Summarise the results as a checklist with pass/fail for each item.
