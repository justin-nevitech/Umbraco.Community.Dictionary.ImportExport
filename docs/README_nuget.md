# Dictionary Import/Export

[![Downloads](https://img.shields.io/nuget/dt/Umbraco.Community.Dictionary.ImportExport?color=cc9900)](https://www.nuget.org/packages/Umbraco.Community.Dictionary.ImportExport/)
[![NuGet](https://img.shields.io/nuget/vpre/Umbraco.Community.Dictionary.ImportExport?color=0273B3)](https://www.nuget.org/packages/Umbraco.Community.Dictionary.ImportExport)
[![GitHub license](https://img.shields.io/github/license/justin-nevitech/Umbraco.Community.Dictionary.ImportExport?color=8AB803)](https://github.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/blob/main/LICENSE)

An Umbraco package that adds an **Import / Export** dashboard to the Translation section. Download
every dictionary item as a CSV file, edit the translations in a spreadsheet (or send the file to a
translator), then upload it again to add and update dictionary items – with a dry run that shows
exactly what will change, live progress and a full results report.

![The Import / Export dashboard in the Translation section](https://raw.githubusercontent.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/main/docs/screenshots/dashboard.png)

## Compatibility

The package major tracks the Umbraco major, so you install the release line that matches your site:

| Umbraco | .NET | Package version | Status |
|---|---|---|---|
| 17.x | .NET 10 | `17.x` | Supported |
| 18.x | .NET 10 | `18.x` | Supported |
| 19.x | .NET 11 | `19.x` | Supported |

**Versioning.** This package deliberately does not follow semantic versioning at the major
level. The major number tracks the **Umbraco major** the release targets, not breaking changes in
the package itself – so `17.x`, `18.x` and `19.x` are parallel release lines of the same code rather than
successive rewrites. Within a line, minor and patch keep their usual meaning: minor for new
functionality, patch for fixes.

> **Pin the major when installing.** All lines publish under the same package ID, and NuGet
> resolves the *latest* version rather than the one matching your Umbraco major – so a bare
> `dotnet add package` on an Umbraco 17 or 18 site pulls the `19.x` package and fails to restore
> (`NU1202`: it needs .NET 11). Specify the major you need (see [Installation](#installation)).

Every release line is built from the same sources – see [BUILDING.md](https://github.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/blob/main/docs/BUILDING.md) for how
the variants are produced.

## Installation

Add the package to an existing Umbraco website from NuGet, choosing the version that matches your
Umbraco major:

```bash
# Umbraco 17
dotnet add package Umbraco.Community.Dictionary.ImportExport --version 17.*

# Umbraco 18
dotnet add package Umbraco.Community.Dictionary.ImportExport --version 18.*

# Umbraco 19
dotnet add package Umbraco.Community.Dictionary.ImportExport --version 19.*
```

No startup configuration is needed: the package registers itself with an Umbraco composer. After
restarting the site, open **Translation › Import / Export**.

## How It Works

1. **Download** – exports every dictionary item to CSV: one row per item, a `Key` and `Parent`
   column, and one column per language.
2. **Edit** – change translations, add rows for new items, move items by changing their `Parent`.
3. **Upload and analyse** – the file is checked and compared with the site. Nothing is saved yet:
   you see every item's action (add, update, move, unchanged, delete, skipped or error) with the old
   and new value of each translation that changes.
4. **Apply** – the changes are saved item by item, with a progress bar and a result for each item.
   One item failing doesn't stop the others. The results can be filtered and downloaded as CSV.

![A dry run showing the planned changes](https://raw.githubusercontent.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/main/docs/screenshots/dry-run.png)

![The results after applying the import](https://raw.githubusercontent.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/main/docs/screenshots/applied.png)

A file that can't be imported – a missing column, an unknown language, a duplicate or blank key,
malformed CSV – is rejected before anything is compared, with every problem and its row:

![A rejected file with the reasons](https://raw.githubusercontent.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/main/docs/screenshots/rejected.png)

## CSV Format

| Header | Content |
|---|---|
| `Key` | The dictionary item key, e.g. `Footer.CopyrightTitle`. Required, and unique in the file (ignoring case). |
| `Parent` | The parent item's key; blank for a root item. The column is required; its cells may be blank. |
| Language ISO code, e.g. `en-US`, `fr-FR` | The translation for that language. One column per language on the site. |

- **Headers are matched by name, not position** – the column order doesn't matter.
- **Language headers** must match the ISO codes of the site's languages (Settings › Languages),
  ignoring case. An unknown language header rejects the whole file; a missing language column leaves
  that language untouched.
- **Blank cells** leave the translation unchanged, unless *Blank cells clear values* is on.
- **Keys** match existing items ignoring case. Renaming a key isn't supported: a renamed key is
  treated as a new item (and, with *Delete items missing from the CSV* on, the old one is deleted).
- **Encoding**: UTF-8, with or without a byte order mark. In Excel, save as
  *CSV UTF-8 (Comma delimited)*. Comma and semicolon delimiters are both accepted (some Excel locales
  save with semicolons). Values with commas, quotes or line breaks use standard CSV quoting.
- **Export**: UTF-8 with a byte order mark (so Excel shows accents correctly), comma delimited,
  parents before children and siblings by key; columns `Key`, `Parent`, the default language, then
  the other languages by ISO code. Values are written exactly as stored.

### Editing in Excel

Excel doesn't always keep values as they were exported. When it opens a CSV file it converts some
values, and when you save it writes the converted values back:

- Values starting with `=` are treated as formulas and replaced by their result – `=SUM(A1:A2)`
  becomes `0`, and a formula Excel doesn't recognise becomes `#NAME?`. Values starting with `+`,
  `-` or `@` can be treated the same way.
- Values that look like numbers or dates are converted – leading zeros are lost (`0012` becomes `12`),
  `1/2` can become a date, and long numbers are rounded or shown in scientific notation.

Run a **dry run** first: any value Excel changed shows up as an update. To keep values exactly as
exported, open the file with **Data › From Text/CSV** and set the language columns to *Text*
instead of opening it directly, or delete the affected rows before uploading (rows missing from the
file are left unchanged unless *Delete items missing from the CSV* is on).

### Hierarchy

- A new item is created under the item named in `Parent`, which can be an existing item or another
  new item in the same file – rows can be in any order, parents are always created first.
- An existing item whose `Parent` differs from its current parent is **moved**.
- An item can't be its own parent, or be moved under one of its own descendants. Rows with a parent
  that isn't on the site or in the file, or that form a cycle, are reported as errors, and new items
  beneath them are skipped. Everything else in the file is still imported.

## Upload Options

| Option | Default | Effect |
|---|---|---|
| Dry run | On | Analyse only: show what would change, save nothing. |
| Delete items missing from the CSV | Off | Delete site items that aren't in the file. An item is kept if any item in the file is beneath it (deleting it would delete them too). Deletes run last, deepest first, and need confirming. |
| Blank cells clear values | Off | A blank cell clears the translation instead of leaving it unchanged. |

## Permissions

The dashboard and its API use the same permission as Umbraco's own dictionary: users need access to
the **Translation** section's dictionary tree. Every change is saved through Umbraco's dictionary
service as the signed-in user, so notifications and audit work as they do for manual edits.

## Limits

| Limit | Value |
|---|---|
| File type | `.csv` |
| File size | 10 MB |
| Rows | 20,000 |

## Author

Created and maintained by [Justin Neville](https://www.nevitech.co.uk) at
[Nevitech IT Solutions Ltd](https://www.nevitech.co.uk).

## Contributing

Contributions to this package are most welcome! Please read the [Contributing Guidelines](https://github.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/blob/main/.github/CONTRIBUTING.md),
and [BUILDING.md](https://github.com/justin-nevitech/Umbraco.Community.Dictionary.ImportExport/blob/main/docs/BUILDING.md) for how the per-Umbraco-major projects, tests and test sites
fit together.

## Acknowledgments

Thank you to the Umbraco HQ developers and contributors for the backoffice extension template and
the Management API patterns this package builds on, and to the [CsvHelper](https://joshclose.github.io/CsvHelper/)
project.

[Translation icons created by Pop Vectors - Flaticon](https://www.flaticon.com/free-icons/translation)
