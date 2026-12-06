namespace Umbraco.Community.Dictionary.ImportExport
{
    public class Constants
    {
        public const string ApiName = "umbracocommunitydictionaryimportexport";

        /// <summary>Header of the column holding the dictionary item key.</summary>
        public const string KeyHeader = "Key";

        /// <summary>Header of the column holding the parent item's key (blank for a root item).</summary>
        public const string ParentHeader = "Parent";

        /// <summary>Largest CSV file accepted for import, in bytes (10 MB).</summary>
        public const long MaxFileSizeBytes = 10 * 1024 * 1024;

        /// <summary>Most data rows accepted in one CSV file.</summary>
        public const int MaxRows = 20_000;

        /// <summary>Most items accepted in one apply request.</summary>
        public const int MaxApplyBatchSize = 100;

        /// <summary>Most file-level errors reported for one CSV file; further errors are summarised.</summary>
        public const int MaxReportedErrors = 50;
    }
}
