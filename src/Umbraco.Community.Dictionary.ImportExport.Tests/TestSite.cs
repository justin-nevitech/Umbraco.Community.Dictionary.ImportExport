using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Community.Dictionary.ImportExport.Models;
using Umbraco.Community.Dictionary.ImportExport.Services;
using Umbraco.Extensions;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    /// <summary>
    /// An in-memory site: languages plus a dictionary, with the package's services wired to it.
    /// </summary>
    internal sealed class TestSite
    {
        public static readonly Guid UserKey = Guid.NewGuid();

        public TestSite(params string[] isoCodes)
        {
            isoCodes = isoCodes.Length > 0 ? isoCodes : ["en-US", "fr-FR", "de-DE"];
            Languages = isoCodes.Select((iso, i) => Mock.Of<ILanguage>(l => l.IsoCode == iso && l.IsDefault == (i == 0) && l.Id == i + 1)).ToList();

            var languageService = new Mock<ILanguageService>();
            languageService.Setup(s => s.GetAllAsync()).ReturnsAsync(() => Languages);
            LanguageService = languageService.Object;

            Exporter = new DictionaryCsvExporter(Dictionary, LanguageService);
            Parser = new DictionaryCsvParser();
            Planner = new DictionaryImportPlanner(Dictionary);
            Applier = new DictionaryImportApplier(Dictionary, LanguageService, NullLogger<DictionaryImportApplier>.Instance);
        }

        public List<ILanguage> Languages { get; }

        public IReadOnlyCollection<string> IsoCodes => Languages.Select(l => l.IsoCode).ToList();

        public ILanguageService LanguageService { get; }

        public FakeDictionaryItemService Dictionary { get; } = new();

        public DictionaryCsvExporter Exporter { get; }

        public DictionaryCsvParser Parser { get; }

        public DictionaryImportPlanner Planner { get; }

        public DictionaryImportApplier Applier { get; }

        /// <summary>Adds an item. Values are given as "iso=value" pairs.</summary>
        public IDictionaryItem Add(string key, string? parent = null, params string[] values)
        {
            Guid? parentId = parent is null ? null : Dictionary.Items.Single(i => i.ItemKey == parent).Key;
            var item = new DictionaryItem(parentId, key) { Key = Guid.NewGuid() };
            foreach (var pair in values)
            {
                var separator = pair.IndexOf('=');
                item.AddOrUpdateDictionaryValue(Languages.Single(l => l.IsoCode == pair[..separator]), pair[(separator + 1)..]);
            }

            Dictionary.Items.Add(item);
            return item;
        }

        public IDictionaryItem Get(string key) => Dictionary.Items.Single(i => i.ItemKey == key);

        public string? ParentOf(string key) =>
            Get(key).ParentId is Guid parentId ? Dictionary.Items.Single(i => i.Key == parentId).ItemKey : null;

        public async Task<string> ExportAsync()
        {
            using var stream = new MemoryStream();
            await Exporter.ExportAsync(stream);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        public async Task<DictionaryCsvParseResult> ParseAsync(string csv, bool bom = false)
        {
            var bytes = Encoding.UTF8.GetBytes(csv);
            if (bom)
            {
                bytes = [.. Encoding.UTF8.Preamble, .. bytes];
            }

            return await Parser.ParseAsync(new MemoryStream(bytes), IsoCodes);
        }

        public async Task<DictionaryImportPlan> PlanAsync(string csv, bool deleteMissing = false, bool blankClears = false)
        {
            var parsed = await ParseAsync(csv);
            Assert.True(parsed.Success, string.Join(Environment.NewLine, parsed.Errors.Select(e => e.Message)));
            return await Planner.PlanAsync(parsed.Document!, new DictionaryImportOptions { DeleteMissing = deleteMissing, BlankClears = blankClears });
        }

        /// <summary>Plans, then applies every actionable item in plan order.</summary>
        public async Task<(DictionaryImportPlan Plan, IReadOnlyList<DictionaryImportApplyResult> Results)> ImportAsync(string csv, bool deleteMissing = false, bool blankClears = false)
        {
            var plan = await PlanAsync(csv, deleteMissing, blankClears);
            var results = await Applier.ApplyAsync(ToApplyItems(plan), UserKey);
            return (plan, results);
        }

        public static IEnumerable<DictionaryImportApplyItem> ToApplyItems(DictionaryImportPlan plan) =>
            plan.Items
                .Where(i => i.Action is DictionaryImportAction.Add or DictionaryImportAction.Update or DictionaryImportAction.Move or DictionaryImportAction.Delete)
                .Select(i => new DictionaryImportApplyItem
                {
                    Key = i.Key,
                    Action = i.Action,
                    ParentKey = i.ParentKey,
                    Values = i.Changes.ToDictionary(c => c.IsoCode, c => c.NewValue),
                });
    }

    /// <summary>
    /// An in-memory <see cref="IDictionaryItemService"/> that behaves like Umbraco's: keys are unique
    /// (case-insensitive), parents must exist, moves can't create cycles and deletes cascade.
    /// </summary>
    internal sealed class FakeDictionaryItemService : IDictionaryItemService
    {
        public List<IDictionaryItem> Items { get; } = [];

        /// <summary>Keys whose create, update, move or delete fails with the given status.</summary>
        public Dictionary<string, DictionaryItemOperationStatus> FailingKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Keys whose move (only) fails with <see cref="DictionaryItemOperationStatus.InvalidParent"/>.</summary>
        public HashSet<string> FailingMoveKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Keys whose create or update throws, as a database error would.</summary>
        public HashSet<string> ThrowingKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int SaveCount { get; private set; }

        public Task<IDictionaryItem?> GetAsync(Guid id) => Task.FromResult(Items.FirstOrDefault(i => i.Key == id));

        public Task<IDictionaryItem?> GetAsync(string key) =>
            Task.FromResult(Items.FirstOrDefault(i => string.Equals(i.ItemKey, key, StringComparison.OrdinalIgnoreCase)));

        public Task<IEnumerable<IDictionaryItem>> GetManyAsync(params Guid[] ids) => Task.FromResult(Items.Where(i => ids.Contains(i.Key)));

        public Task<IEnumerable<IDictionaryItem>> GetManyAsync(params string[] keys) =>
            Task.FromResult(Items.Where(i => keys.Contains(i.ItemKey, StringComparer.OrdinalIgnoreCase)));

        public Task<IEnumerable<IDictionaryItem>> GetChildrenAsync(Guid parentId) => Task.FromResult(Items.Where(i => i.ParentId == parentId));

        public Task<IEnumerable<IDictionaryItem>> GetDescendantsAsync(Guid? parentId, string? filter = null) =>
            Task.FromResult<IEnumerable<IDictionaryItem>>(parentId is null ? Items.ToList() : Descendants(parentId.Value).ToList());

        public Task<IEnumerable<IDictionaryItem>> GetAtRootAsync() => Task.FromResult(Items.Where(i => i.ParentId is null));

        public Task<PagedModel<IDictionaryItem>> GetPagedAsync(Guid? parentId, int skip, int take)
        {
            var children = Items.Where(i => i.ParentId == parentId).ToList();
            return Task.FromResult(new PagedModel<IDictionaryItem>(children.Count, children.Skip(skip).Take(take)));
        }

        public Task<bool> ExistsAsync(string key) => Task.FromResult(Items.Any(i => string.Equals(i.ItemKey, key, StringComparison.OrdinalIgnoreCase)));

        public Task<int> CountChildrenAsync(Guid parentId) => Task.FromResult(Items.Count(i => i.ParentId == parentId));

        public Task<int> CountRootAsync() => Task.FromResult(Items.Count(i => i.ParentId is null));

        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> CreateAsync(IDictionaryItem dictionaryItem, Guid userKey)
        {
            if (ThrowingKeys.Contains(dictionaryItem.ItemKey))
            {
                throw new InvalidOperationException("Simulated database failure.");
            }

            if (FailingKeys.TryGetValue(dictionaryItem.ItemKey, out var failure))
            {
                return Fail(failure, dictionaryItem);
            }

            if (Items.Any(i => string.Equals(i.ItemKey, dictionaryItem.ItemKey, StringComparison.OrdinalIgnoreCase)))
            {
                return Fail(DictionaryItemOperationStatus.DuplicateItemKey, dictionaryItem);
            }

            if (dictionaryItem.ParentId is Guid parentId && Items.All(i => i.Key != parentId))
            {
                return Fail(DictionaryItemOperationStatus.ParentNotFound, dictionaryItem);
            }

            if (dictionaryItem.Key == Guid.Empty)
            {
                dictionaryItem.Key = Guid.NewGuid();
            }

            Items.Add(dictionaryItem);
            SaveCount++;
            return Succeed(dictionaryItem);
        }

        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> UpdateAsync(IDictionaryItem dictionaryItem, Guid userKey)
        {
            if (ThrowingKeys.Contains(dictionaryItem.ItemKey))
            {
                throw new InvalidOperationException("Simulated database failure.");
            }

            if (FailingKeys.TryGetValue(dictionaryItem.ItemKey, out var failure))
            {
                return Fail(failure, dictionaryItem);
            }

            if (Items.All(i => i.Key != dictionaryItem.Key))
            {
                return Fail(DictionaryItemOperationStatus.ItemNotFound, dictionaryItem);
            }

            SaveCount++;
            return Succeed(dictionaryItem);
        }

        public Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> MoveAsync(IDictionaryItem dictionaryItem, Guid? parentId, Guid userKey)
        {
            if (FailingMoveKeys.Contains(dictionaryItem.ItemKey))
            {
                return Fail(DictionaryItemOperationStatus.InvalidParent, dictionaryItem);
            }

            if (FailingKeys.TryGetValue(dictionaryItem.ItemKey, out var failure))
            {
                return Fail(failure, dictionaryItem);
            }

            if (parentId is Guid id && (id == dictionaryItem.Key || Descendants(dictionaryItem.Key).Any(d => d.Key == id)))
            {
                return Fail(DictionaryItemOperationStatus.InvalidParent, dictionaryItem);
            }

            if (parentId is Guid pid && Items.All(i => i.Key != pid))
            {
                return Fail(DictionaryItemOperationStatus.ParentNotFound, dictionaryItem);
            }

            dictionaryItem.ParentId = parentId;
            SaveCount++;
            return Succeed(dictionaryItem);
        }

        public Task<Attempt<IDictionaryItem?, DictionaryItemOperationStatus>> DeleteAsync(Guid id, Guid userKey)
        {
            var item = Items.FirstOrDefault(i => i.Key == id);
            if (item is null)
            {
                return Task.FromResult(Attempt.FailWithStatus<IDictionaryItem?, DictionaryItemOperationStatus>(DictionaryItemOperationStatus.ItemNotFound, null));
            }

            if (FailingKeys.TryGetValue(item.ItemKey, out var failure))
            {
                return Task.FromResult(Attempt.FailWithStatus<IDictionaryItem?, DictionaryItemOperationStatus>(failure, item));
            }

            foreach (var descendant in Descendants(id).ToList())
            {
                Items.Remove(descendant);
            }

            Items.Remove(item);
            SaveCount++;
            return Task.FromResult(Attempt.SucceedWithStatus<IDictionaryItem?, DictionaryItemOperationStatus>(DictionaryItemOperationStatus.Success, item));
        }

        private IEnumerable<IDictionaryItem> Descendants(Guid id)
        {
            foreach (var child in Items.Where(i => i.ParentId == id).ToList())
            {
                yield return child;
                foreach (var descendant in Descendants(child.Key))
                {
                    yield return descendant;
                }
            }
        }

        private static Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> Succeed(IDictionaryItem item) =>
            Task.FromResult(Attempt.SucceedWithStatus(DictionaryItemOperationStatus.Success, item));

        private static Task<Attempt<IDictionaryItem, DictionaryItemOperationStatus>> Fail(DictionaryItemOperationStatus status, IDictionaryItem item) =>
            Task.FromResult(Attempt.FailWithStatus(status, item));
    }
}
