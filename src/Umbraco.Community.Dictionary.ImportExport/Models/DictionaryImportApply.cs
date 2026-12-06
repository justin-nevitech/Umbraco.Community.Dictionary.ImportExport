namespace Umbraco.Community.Dictionary.ImportExport.Models
{
    /// <summary>
    /// One planned change sent back to be saved.
    /// </summary>
    public class DictionaryImportApplyItem
    {
        public required string Key { get; init; }

        /// <summary>Add, Update, Move or Delete.</summary>
        public required DictionaryImportAction Action { get; init; }

        /// <summary>The parent key after the change (Add and Move); <c>null</c> for the root.</summary>
        public string? ParentKey { get; init; }

        /// <summary>New translation values by language ISO code; an empty value clears the translation.</summary>
        public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();
    }

    public enum DictionaryImportApplyStatus
    {
        Succeeded,
        Failed,
        Skipped,
    }

    public class DictionaryImportApplyResult
    {
        public required string Key { get; init; }

        public required DictionaryImportAction Action { get; init; }

        public required DictionaryImportApplyStatus Status { get; init; }

        /// <summary>Why the item failed or was skipped, in English.</summary>
        public string? Message { get; init; }
    }
}
