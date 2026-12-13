Review ALL source files in `src/Umbraco.Community.Dictionary.ImportExport/` (C# and `Client/src`, excluding the generated `Client/src/api`) for:

## Data Integrity
- Analyse (`DictionaryImportPlanner`) never saves; apply (`DictionaryImportApplier`) saves each item on its own and reports every item's outcome
- Each item is validated (language, parent, move cycle) before its first save
- Values are written and read verbatim – no trimming, line-ending normalisation or formula escaping
- Keys match ignoring case; existing items keep the site's casing in plans and results
- Blank cells only clear values when `BlankClears` is on

## Hierarchy
- Parents are created before children; moves are ordered so no intermediate state is a cycle
- Cycles (including through items not in the CSV) and self-parents are errors; moves into own descendants are rejected in both the planner and the applier
- Children of a failed new item are skipped; failed existing items stay where they are
- Deletes keep any item with a CSV row beneath it (now or after the import) and run deepest first
- No recursion that a hostile 20,000-row chain could overflow

## CSV Handling
- Export: UTF-8 BOM, CRLF, RFC 4180 quoting (plus leading/trailing whitespace), column and row order as documented
- Parse: strict UTF-8, comma/semicolon detection, headers by name, unknown language header rejects the file, duplicate keys, malformed quoting, extra cells, row and size limits
- Export → parse → plan of an unchanged site reports zero changes

## API and Auth
- Every endpoint inherits `[Authorize(Policy = AuthorizationPolicies.TreeAccessDictionary)]`; no `[AllowAnonymous]`
- Upload limits (`RequestSizeLimit`, `.csv` only, `Constants.MaxFileSizeBytes`) and the apply batch size are enforced
- Errors the back office must read are returned as ProblemDetails

## Client
- Analyse errors shown inline (not swallowed by the HTTP interceptor); downloads bypass the router
- Busy states disable controls; delete needs confirmation; progress and results stay consistent if a batch request fails
- All user-facing text comes from `lang/en.ts`

## Resource Management and Exceptions
- Streams and readers disposed; async I/O only
- Specific exception types; per-item failures logged and reported, never thrown out of the batch

## Multi-major support
- New sources in the shared folder, not a `.vNN` wrapper (except the per-major OpenAPI composer)
- Range floors 17.0.0 / 18.0.0 / 19.0.0; no `#if`
- Build every variant: `dotnet build src/Umbraco.Community.Dictionary.ImportExport.slnx`

Report ALL findings with file paths and line numbers. Flag severity as Critical, High, Medium, or Low.
