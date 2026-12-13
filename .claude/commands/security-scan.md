Perform a security review of ALL source files in `src/Umbraco.Community.Dictionary.ImportExport/` (C# and `Client/src`).

## Dependency Review
Run `dotnet list <project> package --vulnerable --include-transitive` for each package variant and
`npm audit` in `src/Umbraco.Community.Dictionary.ImportExport/Client`, and report known CVEs:
- `src/Umbraco.Community.Dictionary.ImportExport.v17/Umbraco.Community.Dictionary.ImportExport.v17.csproj`
- `src/Umbraco.Community.Dictionary.ImportExport.v18/Umbraco.Community.Dictionary.ImportExport.v18.csproj`
- `src/Umbraco.Community.Dictionary.ImportExport.v19/Umbraco.Community.Dictionary.ImportExport.v19.csproj`

Separate the package's own dependencies (CsvHelper) from Umbraco's transitive ones.

## Authentication and Authorisation
- Every endpoint requires a back-office user with `AuthorizationPolicies.TreeAccessDictionary`; check for `[AllowAnonymous]` or routes outside the controller base
- Saves use the signed-in user's key from `IBackOfficeSecurityAccessor`; apply refuses requests without one
- Apply trusts the client's items only as far as the user could act through Umbraco's own dictionary API – confirm nothing lets them do more (e.g. touch other entity types)

## Upload and CSV Handling
- File size enforced before and while reading (`RequestSizeLimit`, `Constants.MaxFileSizeBytes`); row, error and batch limits enforced
- Only `.csv` accepted; content is parsed as text, never executed or saved to disk
- Malformed input (unterminated quotes, huge fields, invalid UTF-8, deep or cyclic hierarchies) can't cause unbounded memory, CPU or recursion
- Error messages don't leak internal paths, stack traces or server details

## Injection
- CSV export writes values verbatim by design (no formula escaping) – confirm this is documented and that nothing else is injected
- Dictionary values and keys are rendered in the dashboard through Lit templates (escaped) – check for `unsafeHTML` or `innerHTML`
- No SQL, command or path built from user input

## Denial of Service
- Planner and applier complexity with 20,000 rows (no O(n²) loops over all items per row)
- Apply batches bounded; per-item try/catch can't hide an endless loop

## Data Integrity
- A failed item never leaves another item changed; deletes can't remove items that are in the file (descendant protection)
- Dry run (analyse) never writes

Report findings with severity (Critical/High/Medium/Low), file path, line number, and recommended fix.
