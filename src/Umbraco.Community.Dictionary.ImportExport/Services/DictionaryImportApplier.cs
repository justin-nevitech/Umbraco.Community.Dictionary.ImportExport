using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Community.Dictionary.ImportExport.Models;
using Umbraco.Extensions;

namespace Umbraco.Community.Dictionary.ImportExport.Services
{
    /// <summary>
    /// Saves planned changes. Each item is saved on its own, so one failure doesn't stop the rest.
    /// </summary>
    public interface IDictionaryImportApplier
    {
        /// <summary>
        /// Applies the items in order (parents must come before their children, deletes deepest first)
        /// and returns one result per item, in the same order.
        /// </summary>
        Task<IReadOnlyList<DictionaryImportApplyResult>> ApplyAsync(IEnumerable<DictionaryImportApplyItem> items, Guid userKey, CancellationToken cancellationToken = default);
    }

    public class DictionaryImportApplier : IDictionaryImportApplier
    {
        private readonly IDictionaryItemService _dictionaryItemService;
        private readonly ILanguageService _languageService;
        private readonly ILogger<DictionaryImportApplier> _logger;

        public DictionaryImportApplier(IDictionaryItemService dictionaryItemService, ILanguageService languageService, ILogger<DictionaryImportApplier> logger)
        {
            _dictionaryItemService = dictionaryItemService;
            _languageService = languageService;
            _logger = logger;
        }

        public async Task<IReadOnlyList<DictionaryImportApplyResult>> ApplyAsync(IEnumerable<DictionaryImportApplyItem> items, Guid userKey, CancellationToken cancellationToken = default)
        {
            var languages = (await _languageService.GetAllAsync())
                .GroupBy(l => l.IsoCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var results = new List<DictionaryImportApplyResult>();
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    results.Add(item.Action switch
                    {
                        DictionaryImportAction.Add => await AddAsync(item, languages, userKey),
                        DictionaryImportAction.Update or DictionaryImportAction.Move => await UpdateAsync(item, languages, userKey),
                        DictionaryImportAction.Delete => await DeleteAsync(item, userKey),
                        _ => Result(item, DictionaryImportApplyStatus.Failed, $"\"{item.Action}\" isn't a change that can be applied."),
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Dictionary import couldn't {Action} the item {Key}", item.Action, item.Key);
                    results.Add(Result(item, DictionaryImportApplyStatus.Failed, $"Unexpected error: {ex.Message}"));
                }
            }

            return results;
        }

        private async Task<DictionaryImportApplyResult> AddAsync(DictionaryImportApplyItem item, IReadOnlyDictionary<string, ILanguage> languages, Guid userKey)
        {
            if (FindUnknownLanguage(item, languages) is string unknown)
            {
                return Result(item, DictionaryImportApplyStatus.Failed, $"\"{unknown}\" isn't a language on this site.");
            }

            if (await _dictionaryItemService.GetAsync(item.Key) is not null)
            {
                return Result(item, DictionaryImportApplyStatus.Failed, "An item with this key already exists.");
            }

            var (parentFound, parentId) = await ResolveParentAsync(item.ParentKey);
            if (!parentFound)
            {
                return Result(item, DictionaryImportApplyStatus.Failed, $"The parent \"{item.ParentKey}\" wasn't found.");
            }

            var dictionaryItem = new DictionaryItem(parentId, item.Key);
            foreach (var (isoCode, value) in item.Values)
            {
                if (value.Length > 0)
                {
                    dictionaryItem.AddOrUpdateDictionaryValue(languages[isoCode], value);
                }
            }

            var attempt = await _dictionaryItemService.CreateAsync(dictionaryItem, userKey);
            return attempt.Success
                ? Result(item, DictionaryImportApplyStatus.Succeeded)
                : Result(item, DictionaryImportApplyStatus.Failed, Describe(attempt.Status));
        }

        private async Task<DictionaryImportApplyResult> UpdateAsync(DictionaryImportApplyItem item, IReadOnlyDictionary<string, ILanguage> languages, Guid userKey)
        {
            if (FindUnknownLanguage(item, languages) is string unknown)
            {
                return Result(item, DictionaryImportApplyStatus.Failed, $"\"{unknown}\" isn't a language on this site.");
            }

            var dictionaryItem = await _dictionaryItemService.GetAsync(item.Key);
            if (dictionaryItem is null)
            {
                return Result(item, DictionaryImportApplyStatus.Failed, "The item wasn't found. It may have been deleted or renamed since the file was analysed.");
            }

            // Validate the move before saving anything, so a bad move doesn't leave the values half applied.
            Guid? parentId = null;
            var move = false;
            if (item.Action == DictionaryImportAction.Move)
            {
                var (parentFound, resolvedParentId) = await ResolveParentAsync(item.ParentKey);
                if (!parentFound)
                {
                    return Result(item, DictionaryImportApplyStatus.Failed, $"The parent \"{item.ParentKey}\" wasn't found.");
                }

                if (await IsSelfOrDescendantAsync(resolvedParentId, dictionaryItem.Key))
                {
                    return Result(item, DictionaryImportApplyStatus.Failed, $"The item can't be moved under \"{item.ParentKey}\", which is the item itself or one of its descendants.");
                }

                parentId = resolvedParentId;
                move = parentId != dictionaryItem.ParentId;
            }

            if (item.Values.Count > 0)
            {
                foreach (var (isoCode, value) in item.Values)
                {
                    dictionaryItem.AddOrUpdateDictionaryValue(languages[isoCode], value);
                }

                var updated = await _dictionaryItemService.UpdateAsync(dictionaryItem, userKey);
                if (!updated.Success)
                {
                    return Result(item, DictionaryImportApplyStatus.Failed, Describe(updated.Status));
                }

                dictionaryItem = updated.Result ?? dictionaryItem;
            }

            if (move)
            {
                var moved = await _dictionaryItemService.MoveAsync(dictionaryItem, parentId, userKey);
                if (!moved.Success)
                {
                    var message = Describe(moved.Status);
                    return Result(item, DictionaryImportApplyStatus.Failed, item.Values.Count > 0 ? $"The values were saved but the move failed: {message}" : message);
                }
            }

            return Result(item, DictionaryImportApplyStatus.Succeeded);
        }

        private async Task<DictionaryImportApplyResult> DeleteAsync(DictionaryImportApplyItem item, Guid userKey)
        {
            var dictionaryItem = await _dictionaryItemService.GetAsync(item.Key);
            if (dictionaryItem is null)
            {
                return Result(item, DictionaryImportApplyStatus.Skipped, "The item had already been deleted.");
            }

            var attempt = await _dictionaryItemService.DeleteAsync(dictionaryItem.Key, userKey);
            return attempt.Success
                ? Result(item, DictionaryImportApplyStatus.Succeeded)
                : Result(item, DictionaryImportApplyStatus.Failed, Describe(attempt.Status));
        }

        private async Task<(bool Found, Guid? ParentId)> ResolveParentAsync(string? parentKey)
        {
            if (string.IsNullOrWhiteSpace(parentKey))
            {
                return (true, null);
            }

            var parent = await _dictionaryItemService.GetAsync(parentKey);
            return parent is null ? (false, null) : (true, parent.Key);
        }

        /// <summary>Whether <paramref name="candidateId"/> is the item itself or one of its descendants.</summary>
        private async Task<bool> IsSelfOrDescendantAsync(Guid? candidateId, Guid itemId)
        {
            var visited = new HashSet<Guid>();
            for (var current = candidateId; current is Guid id && visited.Add(id);)
            {
                if (id == itemId)
                {
                    return true;
                }

                current = (await _dictionaryItemService.GetAsync(id))?.ParentId;
            }

            return false;
        }

        private static string? FindUnknownLanguage(DictionaryImportApplyItem item, IReadOnlyDictionary<string, ILanguage> languages) =>
            item.Values.Keys.FirstOrDefault(isoCode => !languages.ContainsKey(isoCode));

        private static DictionaryImportApplyResult Result(DictionaryImportApplyItem item, DictionaryImportApplyStatus status, string? message = null) =>
            new() { Key = item.Key, Action = item.Action, Status = status, Message = message };

        private static string Describe(DictionaryItemOperationStatus status) => status switch
        {
            DictionaryItemOperationStatus.CancelledByNotification => "The save was cancelled by a notification handler.",
            DictionaryItemOperationStatus.DuplicateItemKey or DictionaryItemOperationStatus.DuplicateKey => "An item with this key already exists.",
            DictionaryItemOperationStatus.ItemNotFound => "The item wasn't found.",
            DictionaryItemOperationStatus.ParentNotFound => "The parent wasn't found.",
            DictionaryItemOperationStatus.InvalidParent => "The parent isn't valid for this item.",
            DictionaryItemOperationStatus.InvalidId => "The item's id isn't valid.",
            _ => $"Umbraco reported {status}.",
        };
    }
}
