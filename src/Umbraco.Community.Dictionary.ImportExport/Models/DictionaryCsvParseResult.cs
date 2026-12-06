namespace Umbraco.Community.Dictionary.ImportExport.Models
{
    /// <summary>
    /// The outcome of parsing a dictionary CSV file. Any error blocks the whole import.
    /// </summary>
    public class DictionaryCsvParseResult
    {
        public DictionaryCsvDocument? Document { get; init; }

        public IReadOnlyList<DictionaryCsvError> Errors { get; init; } = [];

        public bool Success => Document is not null && Errors.Count == 0;
    }

    /// <summary>
    /// A file-level problem that stops a CSV file being imported.
    /// </summary>
    public class DictionaryCsvError
    {
        public required DictionaryCsvErrorCode Code { get; init; }

        /// <summary>A description of the problem, in English.</summary>
        public required string Message { get; init; }

        /// <summary>The row number the problem was found on (the header is row 1), if any.</summary>
        public int? Row { get; init; }
    }

    public enum DictionaryCsvErrorCode
    {
        NoFile,
        InvalidFileType,
        EmptyFile,
        FileTooLarge,
        TooManyRows,
        InvalidEncoding,
        MalformedCsv,
        MissingKeyHeader,
        MissingParentHeader,
        UnknownLanguageHeader,
        DuplicateHeader,
        MissingHeader,
        MissingKey,
        DuplicateKey,
        TooManyErrors,
    }
}
