namespace Umbraco.Community.Dictionary.ImportExport.Models
{
    /// <summary>
    /// A validated dictionary CSV file.
    /// </summary>
    public class DictionaryCsvDocument
    {
        /// <summary>
        /// The language columns present in the file, as the site's ISO codes (site casing), in file order.
        /// Languages without a column are left untouched by an import.
        /// </summary>
        public required IReadOnlyList<string> LanguageIsoCodes { get; init; }

        /// <summary>The data rows, in file order. Keys are unique (case-insensitive).</summary>
        public required IReadOnlyList<DictionaryCsvRow> Rows { get; init; }
    }

    /// <summary>
    /// One data row of a dictionary CSV file.
    /// </summary>
    public class DictionaryCsvRow
    {
        /// <summary>The row number as a spreadsheet shows it (the header is row 1).</summary>
        public required int Row { get; init; }

        /// <summary>The dictionary item key, trimmed.</summary>
        public required string Key { get; init; }

        /// <summary>The parent item's key, trimmed, or <c>null</c> for a root item.</summary>
        public string? Parent { get; init; }

        /// <summary>
        /// Cell values by language ISO code (site casing, case-insensitive lookup). Values are verbatim;
        /// a blank cell is an empty string.
        /// </summary>
        public required IReadOnlyDictionary<string, string> Values { get; init; }
    }
}
