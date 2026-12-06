namespace Umbraco.Community.Dictionary.ImportExport.Models
{
    /// <summary>
    /// Options chosen by the editor for an import.
    /// </summary>
    public class DictionaryImportOptions
    {
        /// <summary>Delete items that exist on the site but are missing from the CSV.</summary>
        public bool DeleteMissing { get; init; }

        /// <summary>A blank cell clears the translation, instead of leaving it unchanged.</summary>
        public bool BlankClears { get; init; }
    }

    public enum DictionaryImportAction
    {
        Add,
        Update,

        /// <summary>The item moves under a different parent; it may also have value changes.</summary>
        Move,
        Unchanged,
        Delete,
        Skipped,
        Error,
    }

    /// <summary>
    /// What an import would do. Actionable items (add, update, move, delete) are in the order they
    /// must be applied: parents before children, then deletes deepest first.
    /// </summary>
    public class DictionaryImportPlan
    {
        public required IReadOnlyList<DictionaryImportPlanItem> Items { get; init; }

        public int Count(DictionaryImportAction action) => Items.Count(i => i.Action == action);
    }

    public class DictionaryImportPlanItem
    {
        /// <summary>The item key: the site's key for an existing item, the CSV key for a new one.</summary>
        public required string Key { get; init; }

        public required DictionaryImportAction Action { get; init; }

        /// <summary>The CSV row number, or <c>null</c> for an item that isn't in the CSV.</summary>
        public int? Row { get; init; }

        /// <summary>
        /// The parent key after the import (or the current parent for an item not in the CSV);
        /// <c>null</c> for a root item.
        /// </summary>
        public string? ParentKey { get; init; }

        /// <summary>The current parent key of a moved item; <c>null</c> when it is currently at the root.</summary>
        public string? PreviousParentKey { get; init; }

        /// <summary>The translations that change, by language.</summary>
        public IReadOnlyList<DictionaryImportValueChange> Changes { get; init; } = [];

        /// <summary>Why the item was skipped or failed, in English.</summary>
        public string? Message { get; init; }
    }

    public class DictionaryImportValueChange
    {
        public required string IsoCode { get; init; }

        /// <summary>The current value; empty when there is none.</summary>
        public required string OldValue { get; init; }

        /// <summary>The new value; empty clears it.</summary>
        public required string NewValue { get; init; }
    }
}
