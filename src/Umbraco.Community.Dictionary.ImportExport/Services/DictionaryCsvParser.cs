using System.Text;
using CsvHelper;
using Umbraco.Community.Dictionary.ImportExport.Models;

namespace Umbraco.Community.Dictionary.ImportExport.Services
{
    /// <summary>
    /// Reads and validates a dictionary CSV file.
    /// </summary>
    public interface IDictionaryCsvParser
    {
        /// <summary>
        /// Parses a CSV file (UTF-8 with or without BOM, comma or semicolon delimited, header row required).
        /// Headers are matched by name: <c>Key</c>, <c>Parent</c> and the site's language ISO codes
        /// (case-insensitive), in any order.
        /// </summary>
        /// <param name="stream">The file contents.</param>
        /// <param name="languageIsoCodes">The ISO codes of the languages installed on the site.</param>
        Task<DictionaryCsvParseResult> ParseAsync(Stream stream, IReadOnlyCollection<string> languageIsoCodes, CancellationToken cancellationToken = default);
    }

    public class DictionaryCsvParser : IDictionaryCsvParser
    {
        public async Task<DictionaryCsvParseResult> ParseAsync(Stream stream, IReadOnlyCollection<string> languageIsoCodes, CancellationToken cancellationToken = default)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > Constants.MaxFileSizeBytes)
                {
                    return Fail(DictionaryCsvErrorCode.FileTooLarge, $"The file is larger than the {Constants.MaxFileSizeBytes / (1024 * 1024)} MB limit.");
                }

                buffer.Write(chunk, 0, read);
            }

            buffer.Position = 0;

            string text;
            try
            {
                // Strict UTF-8, so a file saved in a legacy code page is rejected rather than silently garbled.
                using var reader = new StreamReader(buffer, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
                text = await reader.ReadToEndAsync(cancellationToken);
            }
            catch (DecoderFallbackException)
            {
                return Fail(DictionaryCsvErrorCode.InvalidEncoding, "The file isn't UTF-8 encoded. In Excel, save it as \"CSV UTF-8 (Comma delimited)\".");
            }

            return Parse(text, languageIsoCodes);
        }

        internal static DictionaryCsvParseResult Parse(string text, IReadOnlyCollection<string> languageIsoCodes)
        {
            text = text.TrimStart('﻿');
            if (string.IsNullOrWhiteSpace(text))
            {
                return Fail(DictionaryCsvErrorCode.EmptyFile, "The file is empty.");
            }

            var errors = new ErrorCollector();
            var options = new CsvReaderOptions
            {
                Mode = CsvMode.Rfc4180,
                Separator = DetectDelimiter(text),

                // The header is read as an ordinary record, so record numbers match spreadsheet rows
                // (header = row 1); empty lines are records too, for the same reason, and are ignored below.
                HasHeader = false,
                SkipEmptyLines = false,
                TrimWhitespace = false,
                AllowLineBreaksInQuotes = true,
                MalformedData = CsvMalformedDataHandling.Recover,
                FieldCountMismatch = CsvFieldCountHandling.Allow,
                MissingField = CsvMissingFieldHandling.ReturnEmpty,
                OnMalformedRecord = record => errors.Add(
                    DictionaryCsvErrorCode.MalformedCsv,
                    DescribeMalformed(record.Reason, (int)record.RecordNumber),
                    (int)record.RecordNumber),
            };

            try
            {
                using var reader = CsvReader.FromText(text, options);

                if (!reader.Read())
                {
                    return Fail(DictionaryCsvErrorCode.EmptyFile, "The file is empty.");
                }

                var header = ReadHeader(ReadRecord(reader), languageIsoCodes, errors);
                if (errors.Any)
                {
                    return new DictionaryCsvParseResult { Errors = errors.ToList() };
                }

                var rows = ReadRows(reader, header, errors);
                if (errors.Any)
                {
                    return new DictionaryCsvParseResult { Errors = errors.ToList() };
                }

                return new DictionaryCsvParseResult
                {
                    Document = new DictionaryCsvDocument
                    {
                        LanguageIsoCodes = header.Languages.Select(l => l.IsoCode).ToList(),
                        Rows = rows,
                    },
                };
            }
            catch (CsvFormatException ex)
            {
                int? row = ex.RecordNumber > 0 ? (int)ex.RecordNumber : null;
                errors.Add(DictionaryCsvErrorCode.MalformedCsv, $"The file couldn't be read as CSV: {ex.Message}", row);
                return new DictionaryCsvParseResult { Errors = errors.ToList() };
            }
        }

        private static string[] ReadRecord(CsvReader reader)
        {
            var record = new string[reader.FieldCount];
            for (var i = 0; i < record.Length; i++)
            {
                record[i] = reader.GetString(i);
            }

            return record;
        }

        private static string DescribeMalformed(CsvMalformedReason reason, int row) => reason switch
        {
            CsvMalformedReason.UnterminatedQuote => $"Row {row} has a quoted value with no closing quote.",
            CsvMalformedReason.StrayQuote or CsvMalformedReason.TextAfterClosingQuote =>
                $"Row {row} has a badly quoted value. A value containing quotes must be wrapped in quotes, with each quote doubled (\"\").",
            _ => $"Row {row} is badly formed ({reason}).",
        };

        /// <summary>
        /// Picks the delimiter used in the header row: semicolon if it has more semicolons than commas
        /// (Excel in some locales saves CSV with semicolons), otherwise comma.
        /// </summary>
        internal static char DetectDelimiter(string text)
        {
            int commas = 0, semicolons = 0;
            var inQuotes = false;
            foreach (var c in text)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (!inQuotes)
                {
                    if (c is '\r' or '\n')
                    {
                        break;
                    }

                    if (c == ',')
                    {
                        commas++;
                    }
                    else if (c == ';')
                    {
                        semicolons++;
                    }
                }
            }

            return semicolons > commas ? ';' : ',';
        }

        private static Header ReadHeader(string[] record, IReadOnlyCollection<string> languageIsoCodes, ErrorCollector errors)
        {
            var isoCodes = languageIsoCodes
                .GroupBy(i => i, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var header = new Header { Count = record.Length };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < record.Length; i++)
            {
                var name = record[i].Trim();
                if (name.Length == 0)
                {
                    header.Unnamed.Add(i);
                    continue;
                }

                if (!seen.Add(name))
                {
                    errors.Add(DictionaryCsvErrorCode.DuplicateHeader, $"The column \"{name}\" appears more than once.", 1);
                }
                else if (string.Equals(name, Constants.KeyHeader, StringComparison.OrdinalIgnoreCase))
                {
                    header.KeyIndex = i;
                }
                else if (string.Equals(name, Constants.ParentHeader, StringComparison.OrdinalIgnoreCase))
                {
                    header.ParentIndex = i;
                }
                else if (isoCodes.TryGetValue(name, out var isoCode))
                {
                    header.Languages.Add((i, isoCode));
                }
                else
                {
                    errors.Add(
                        DictionaryCsvErrorCode.UnknownLanguageHeader,
                        $"\"{name}\" isn't a language on this site. Language columns must be one of: {string.Join(", ", isoCodes.Values)}.",
                        1);
                }
            }

            if (header.KeyIndex < 0)
            {
                errors.Add(DictionaryCsvErrorCode.MissingKeyHeader, $"The \"{Constants.KeyHeader}\" column is missing.", 1);
            }

            if (header.ParentIndex < 0)
            {
                errors.Add(DictionaryCsvErrorCode.MissingParentHeader, $"The \"{Constants.ParentHeader}\" column is missing. Leave its cells blank for root items.", 1);
            }

            return header;
        }

        private static List<DictionaryCsvRow> ReadRows(CsvReader reader, Header header, ErrorCollector errors)
        {
            var rows = new List<DictionaryCsvRow>();
            var firstRowByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var reportedUnnamed = new HashSet<int>();

            while (reader.Read())
            {
                var record = ReadRecord(reader);
                var row = (int)reader.RowNumber;

                if (record.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }

                if (rows.Count >= Constants.MaxRows)
                {
                    errors.Add(DictionaryCsvErrorCode.TooManyRows, $"The file has more than {Constants.MaxRows:N0} rows.", row);
                    break;
                }

                string Cell(int index) => index < record.Length ? record[index] : string.Empty;

                for (var i = header.Count; i < record.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(record[i]))
                    {
                        errors.Add(
                            DictionaryCsvErrorCode.MalformedCsv,
                            $"Row {row} has more values than there are column headers. A value containing the delimiter must be wrapped in quotes.",
                            row);
                        break;
                    }
                }

                foreach (var index in header.Unnamed)
                {
                    if (!string.IsNullOrWhiteSpace(Cell(index)) && reportedUnnamed.Add(index))
                    {
                        errors.Add(DictionaryCsvErrorCode.MissingHeader, $"Column {index + 1} has values but no header.", row);
                    }
                }

                var key = Cell(header.KeyIndex).Trim();
                if (key.Length == 0)
                {
                    errors.Add(DictionaryCsvErrorCode.MissingKey, $"The \"{Constants.KeyHeader}\" cell is blank.", row);
                    continue;
                }

                if (firstRowByKey.TryGetValue(key, out var firstRow))
                {
                    errors.Add(
                        DictionaryCsvErrorCode.DuplicateKey,
                        $"The key \"{key}\" is on rows {firstRow} and {row}. Keys must be unique (ignoring case).",
                        row);
                    continue;
                }

                firstRowByKey[key] = row;

                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (index, isoCode) in header.Languages)
                {
                    values[isoCode] = Cell(index);
                }

                var parent = Cell(header.ParentIndex).Trim();
                rows.Add(new DictionaryCsvRow
                {
                    Row = row,
                    Key = key,
                    Parent = parent.Length == 0 ? null : parent,
                    Values = values,
                });
            }

            return rows;
        }

        private static DictionaryCsvParseResult Fail(DictionaryCsvErrorCode code, string message) =>
            new() { Errors = [new DictionaryCsvError { Code = code, Message = message }] };

        private sealed class Header
        {
            public int Count { get; init; }

            public int KeyIndex { get; set; } = -1;

            public int ParentIndex { get; set; } = -1;

            public List<(int Index, string IsoCode)> Languages { get; } = [];

            public List<int> Unnamed { get; } = [];
        }

        private sealed class ErrorCollector
        {
            private readonly List<DictionaryCsvError> _errors = [];
            private int _overflow;

            public bool Any => _errors.Count > 0;

            public void Add(DictionaryCsvErrorCode code, string message, int? row)
            {
                if (_errors.Count < Constants.MaxReportedErrors)
                {
                    _errors.Add(new DictionaryCsvError { Code = code, Message = message, Row = row });
                }
                else
                {
                    _overflow++;
                }
            }

            public List<DictionaryCsvError> ToList()
            {
                var list = _errors.ToList();
                if (_overflow > 0)
                {
                    list.Add(new DictionaryCsvError { Code = DictionaryCsvErrorCode.TooManyErrors, Message = $"…and {_overflow:N0} more errors." });
                }

                return list;
            }
        }
    }
}
