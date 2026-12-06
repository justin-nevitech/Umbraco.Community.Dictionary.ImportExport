using CsvHelper;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace Umbraco.Community.Dictionary.ImportExport.Services
{
    /// <summary>
    /// Writes every dictionary item to CSV.
    /// </summary>
    public interface IDictionaryCsvExporter
    {
        /// <summary>
        /// Writes the CSV (UTF-8 with BOM, comma delimited, RFC 4180 quoting) to <paramref name="output"/>.
        /// Columns: Key, Parent, the default language, then the other languages by ISO code. Rows: each
        /// parent before its children, siblings by key.
        /// </summary>
        Task ExportAsync(Stream output, CancellationToken cancellationToken = default);
    }

    public class DictionaryCsvExporter : IDictionaryCsvExporter
    {
        private readonly IDictionaryItemService _dictionaryItemService;
        private readonly ILanguageService _languageService;

        public DictionaryCsvExporter(IDictionaryItemService dictionaryItemService, ILanguageService languageService)
        {
            _dictionaryItemService = dictionaryItemService;
            _languageService = languageService;
        }

        public async Task ExportAsync(Stream output, CancellationToken cancellationToken = default)
        {
            var isoCodes = OrderLanguages(await _languageService.GetAllAsync());
            var items = (await _dictionaryItemService.GetDescendantsAsync(null, null)).ToList();
            var byId = items.ToDictionary(i => i.Key);

            var options = new CsvWriterOptions
            {
                Mode = CsvMode.Rfc4180,
                Separator = ',',
                NewLine = "\r\n",
                WriteByteOrderMark = true,

                // Also quote values with leading or trailing whitespace, so spreadsheets keep it.
                Quoting = CsvQuoting.WhenNeededOrWhitespace,

                // Values are written verbatim, as they are stored in Umbraco.
                Injection = CsvInjection.None,
            };

            // Async all the way: the output may be an HTTP response body, which doesn't allow synchronous writes.
            await using var csv = CsvWriter.Create(output, options, leaveOpen: true);

            csv.WriteField(Constants.KeyHeader);
            csv.WriteField(Constants.ParentHeader);
            foreach (var isoCode in isoCodes)
            {
                csv.WriteField(isoCode);
            }

            await csv.EndRecordAsync(cancellationToken);

            foreach (var item in OrderItems(items, byId))
            {
                cancellationToken.ThrowIfCancellationRequested();

                csv.WriteField(item.ItemKey);
                csv.WriteField(item.ParentId is Guid parentId && byId.TryGetValue(parentId, out var parent) ? parent.ItemKey : string.Empty);
                foreach (var isoCode in isoCodes)
                {
                    csv.WriteField(item.GetValueOrEmpty(isoCode));
                }

                await csv.EndRecordAsync(cancellationToken);
            }

            await csv.FlushAsync(cancellationToken);
        }

        /// <summary>The default language first, then the others by ISO code.</summary>
        public static IReadOnlyList<string> OrderLanguages(IEnumerable<ILanguage> languages) =>
            languages
                .OrderByDescending(l => l.IsDefault)
                .ThenBy(l => l.IsoCode, StringComparer.OrdinalIgnoreCase)
                .Select(l => l.IsoCode)
                .ToList();

        /// <summary>Depth-first: each parent before its children, siblings by key.</summary>
        private static IEnumerable<IDictionaryItem> OrderItems(IReadOnlyCollection<IDictionaryItem> items, IReadOnlyDictionary<Guid, IDictionaryItem> byId)
        {
            // Items whose parent isn't known are treated as roots, so nothing is left out.
            var children = items.ToLookup(i => i.ParentId is Guid parentId && byId.ContainsKey(parentId) ? parentId : (Guid?)null);

            var stack = new Stack<IDictionaryItem>(SortDescending(children[null]));
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                yield return item;

                foreach (var child in SortDescending(children[item.Key]))
                {
                    stack.Push(child);
                }
            }
        }

        // Pushed in descending order so they pop in ascending order.
        private static IEnumerable<IDictionaryItem> SortDescending(IEnumerable<IDictionaryItem> items) =>
            items.OrderByDescending(i => i.ItemKey, StringComparer.OrdinalIgnoreCase);
    }
}
