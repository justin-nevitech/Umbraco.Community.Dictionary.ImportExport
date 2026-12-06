using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;
using Umbraco.Community.Dictionary.ImportExport.Models;

namespace Umbraco.Community.Dictionary.ImportExport.Services
{
    /// <summary>
    /// Works out what importing a CSV file would change, without saving anything.
    /// </summary>
    public interface IDictionaryImportPlanner
    {
        Task<DictionaryImportPlan> PlanAsync(DictionaryCsvDocument document, DictionaryImportOptions options, CancellationToken cancellationToken = default);
    }

    public class DictionaryImportPlanner : IDictionaryImportPlanner
    {
        private readonly IDictionaryItemService _dictionaryItemService;

        public DictionaryImportPlanner(IDictionaryItemService dictionaryItemService)
        {
            _dictionaryItemService = dictionaryItemService;
        }

        public async Task<DictionaryImportPlan> PlanAsync(DictionaryCsvDocument document, DictionaryImportOptions options, CancellationToken cancellationToken = default)
        {
            var siteItems = await _dictionaryItemService.GetDescendantsAsync(null, null);
            cancellationToken.ThrowIfCancellationRequested();
            return new PlanBuilder(document, siteItems, options).Build();
        }

        /// <summary>
        /// Builds a plan for one import. Rows are matched to site items by key (case-insensitive).
        /// <para>
        /// The "effective tree" is the tree as it will be after the import: a valid row sits under its
        /// CSV parent; a failed row that exists on the site, and any site item not in the CSV, stays under
        /// its current parent; a failed new row isn't created, so rows beneath it are skipped.
        /// </para>
        /// </summary>
        private sealed class PlanBuilder
        {
            private static readonly StringComparer KeyComparer = StringComparer.OrdinalIgnoreCase;

            private readonly DictionaryCsvDocument _document;
            private readonly DictionaryImportOptions _options;
            private readonly List<IDictionaryItem> _siteItems;
            private readonly Dictionary<Guid, IDictionaryItem> _siteById;
            private readonly Dictionary<string, IDictionaryItem> _siteByKey = new(KeyComparer);
            private readonly HashSet<string> _ambiguousSiteKeys = new(KeyComparer);
            private readonly Dictionary<string, DictionaryCsvRow> _rows = new(KeyComparer);
            private readonly Dictionary<string, (DictionaryImportAction Action, string Message)> _failed = new(KeyComparer);

            public PlanBuilder(DictionaryCsvDocument document, IEnumerable<IDictionaryItem> siteItems, DictionaryImportOptions options)
            {
                _document = document;
                _options = options;
                _siteItems = siteItems.ToList();
                _siteById = _siteItems.ToDictionary(i => i.Key);

                foreach (var item in _siteItems)
                {
                    if (!_siteByKey.TryAdd(item.ItemKey, item))
                    {
                        _ambiguousSiteKeys.Add(item.ItemKey);
                    }
                }

                foreach (var row in document.Rows)
                {
                    _rows[row.Key] = row;
                }
            }

            public DictionaryImportPlan Build()
            {
                FailInvalidRows();

                // Failing a row can change the effective tree (an existing item that can't move stays put),
                // which can expose a new cycle, so repeat until nothing changes.
                bool changed;
                do
                {
                    changed = FailCycles();
                    changed |= SkipRowsUnderFailedNewRows();
                }
                while (changed);

                var items = new List<DictionaryImportPlanItem>();
                items.AddRange(PlanValidRows());
                items.AddRange(PlanFailedRows());
                if (_options.DeleteMissing)
                {
                    items.AddRange(PlanDeletes());
                }

                return new DictionaryImportPlan { Items = items };
            }

            private void FailInvalidRows()
            {
                foreach (var row in _document.Rows)
                {
                    if (_ambiguousSiteKeys.Contains(row.Key))
                    {
                        Fail(row.Key, DictionaryImportAction.Error, $"More than one item on the site has the key \"{row.Key}\" (ignoring case), so it can't be matched.");
                    }
                    else if (row.Parent is null)
                    {
                        continue;
                    }
                    else if (KeyComparer.Equals(row.Parent, row.Key))
                    {
                        Fail(row.Key, DictionaryImportAction.Error, "An item can't be its own parent.");
                    }
                    else if (_ambiguousSiteKeys.Contains(row.Parent))
                    {
                        Fail(row.Key, DictionaryImportAction.Error, $"More than one item on the site has the parent's key \"{row.Parent}\" (ignoring case), so the parent can't be matched.");
                    }
                    else if (!_rows.ContainsKey(row.Parent) && !_siteByKey.ContainsKey(row.Parent))
                    {
                        Fail(row.Key, DictionaryImportAction.Error, $"The parent \"{row.Parent}\" wasn't found on the site or in the file.");
                    }
                }
            }

            /// <summary>Fails every valid row that is part of a cycle in the effective tree.</summary>
            private bool FailCycles()
            {
                var changed = false;
                var explored = new HashSet<string>(KeyComparer);

                foreach (var row in _document.Rows)
                {
                    if (_failed.ContainsKey(row.Key) || explored.Contains(row.Key))
                    {
                        continue;
                    }

                    var path = new List<string>();
                    var positions = new Dictionary<string, int>(KeyComparer);
                    for (var current = row.Key; current is not null && !explored.Contains(current); current = EffectiveParent(current))
                    {
                        if (positions.TryGetValue(current, out var start))
                        {
                            var cycle = path.Skip(start).Select(DisplayKey).ToList();
                            var description = string.Join(" → ", cycle.Append(cycle[0]));
                            foreach (var key in cycle)
                            {
                                if (_rows.ContainsKey(key) && !_failed.ContainsKey(key))
                                {
                                    Fail(key, DictionaryImportAction.Error, $"Parent cycle: {description}. An item can't be placed under itself or one of its own descendants.");
                                    changed = true;
                                }
                            }

                            break;
                        }

                        positions[current] = path.Count;
                        path.Add(current);
                    }

                    explored.UnionWith(path);
                }

                return changed;
            }

            /// <summary>
            /// Skips valid rows whose CSV parent is a new item that won't be created, and so on down.
            /// </summary>
            private bool SkipRowsUnderFailedNewRows()
            {
                var changed = false;
                var children = _document.Rows
                    .Where(r => r.Parent is not null && !_failed.ContainsKey(r.Key))
                    .ToLookup(r => r.Parent!, KeyComparer);

                var queue = new Queue<string>(_failed.Keys.Where(IsNew));
                while (queue.Count > 0)
                {
                    var parentKey = queue.Dequeue();
                    // Each child has one parent and wasn't failed when the lookup was built, so it is
                    // reached at most once here.
                    foreach (var child in children[parentKey])
                    {
                        Fail(child.Key, DictionaryImportAction.Skipped, $"Skipped because its parent \"{DisplayKey(parentKey)}\" can't be created.");
                        changed = true;

                        if (IsNew(child.Key))
                        {
                            queue.Enqueue(child.Key);
                        }
                    }
                }

                return changed;
            }

            private IEnumerable<DictionaryImportPlanItem> PlanValidRows()
            {
                var depths = new Dictionary<string, int>(KeyComparer);
                var planned = new List<(int Depth, DictionaryImportPlanItem Item)>();

                foreach (var row in _document.Rows.Where(r => !_failed.ContainsKey(r.Key)))
                {
                    var parentKey = row.Parent is null ? null : DisplayKey(row.Parent);
                    var depth = EffectiveDepth(row.Key, depths);

                    if (!_siteByKey.TryGetValue(row.Key, out var siteItem))
                    {
                        var values = _document.LanguageIsoCodes
                            .Where(iso => row.Values[iso].Length > 0)
                            .Select(iso => new DictionaryImportValueChange { IsoCode = iso, OldValue = string.Empty, NewValue = row.Values[iso] })
                            .ToList();

                        planned.Add((depth, new DictionaryImportPlanItem
                        {
                            Key = row.Key,
                            Action = DictionaryImportAction.Add,
                            Row = row.Row,
                            ParentKey = parentKey,
                            Changes = values,
                        }));
                        continue;
                    }

                    var changes = new List<DictionaryImportValueChange>();
                    foreach (var isoCode in _document.LanguageIsoCodes)
                    {
                        var newValue = row.Values[isoCode];
                        var oldValue = siteItem.GetValueOrEmpty(isoCode);
                        var isChange = newValue.Length == 0
                            ? _options.BlankClears && oldValue.Length > 0
                            : !string.Equals(newValue, oldValue, StringComparison.Ordinal);

                        if (isChange)
                        {
                            changes.Add(new DictionaryImportValueChange { IsoCode = isoCode, OldValue = oldValue, NewValue = newValue });
                        }
                    }

                    var currentParentKey = SiteParentKey(siteItem);
                    var moved = !KeyComparer.Equals(currentParentKey, parentKey);

                    planned.Add((depth, new DictionaryImportPlanItem
                    {
                        Key = siteItem.ItemKey,
                        Action = moved ? DictionaryImportAction.Move
                            : changes.Count > 0 ? DictionaryImportAction.Update
                            : DictionaryImportAction.Unchanged,
                        Row = row.Row,
                        ParentKey = parentKey,
                        PreviousParentKey = moved ? currentParentKey : null,
                        Changes = changes,
                    }));
                }

                // Parents before children: when an item is saved, every ancestor it will have is already in place.
                return planned
                    .OrderBy(p => p.Depth)
                    .ThenBy(p => p.Item.Key, KeyComparer)
                    .Select(p => p.Item);
            }

            private IEnumerable<DictionaryImportPlanItem> PlanFailedRows() =>
                _document.Rows
                    .Where(r => _failed.ContainsKey(r.Key))
                    .Select(r => new DictionaryImportPlanItem
                    {
                        Key = DisplayKey(r.Key),
                        Action = _failed[r.Key].Action,
                        Row = r.Row,
                        ParentKey = r.Parent is null ? null : DisplayKey(r.Parent),
                        Message = _failed[r.Key].Message,
                    });

            /// <summary>
            /// Items on the site that aren't in the CSV. An item is kept (skipped) when an item in the CSV
            /// is beneath it now or will be after the import, as deleting it would delete that item too.
            /// Deletes are ordered deepest first.
            /// </summary>
            private IEnumerable<DictionaryImportPlanItem> PlanDeletes()
            {
                var keptBySiteTree = new HashSet<string>(KeyComparer);
                var keptByEffectiveTree = new HashSet<string>(KeyComparer);

                foreach (var row in _document.Rows)
                {
                    if (_siteByKey.TryGetValue(row.Key, out var siteItem))
                    {
                        for (var parent = SiteParentKey(siteItem); parent is not null && keptBySiteTree.Add(parent); parent = SiteParentKey(_siteByKey[parent]))
                        {
                        }
                    }

                    if (!_failed.ContainsKey(row.Key))
                    {
                        for (var parent = EffectiveParent(row.Key); parent is not null && keptByEffectiveTree.Add(parent); parent = EffectiveParent(parent))
                        {
                        }
                    }
                }

                var siteDepths = new Dictionary<Guid, int>();
                return _siteItems
                    .Where(i => !_rows.ContainsKey(i.ItemKey))
                    .Select(i => (Depth: SiteDepth(i, siteDepths), Item: i))
                    .OrderByDescending(p => p.Depth)
                    .ThenBy(p => p.Item.ItemKey, KeyComparer)
                    .Select(p =>
                    {
                        var kept = keptBySiteTree.Contains(p.Item.ItemKey) || keptByEffectiveTree.Contains(p.Item.ItemKey);
                        return new DictionaryImportPlanItem
                        {
                            Key = p.Item.ItemKey,
                            Action = kept ? DictionaryImportAction.Skipped : DictionaryImportAction.Delete,
                            ParentKey = SiteParentKey(p.Item),
                            Message = kept ? "Not in the file, but not deleted because items beneath it are in the file." : null,
                        };
                    })
                    .ToList();
            }

            private void Fail(string key, DictionaryImportAction action, string message) => _failed[key] = (action, message);

            private bool IsNew(string key) => !_siteByKey.ContainsKey(key);

            private string? SiteParentKey(IDictionaryItem item) =>
                item.ParentId is Guid parentId && _siteById.TryGetValue(parentId, out var parent) ? parent.ItemKey : null;

            /// <summary>The parent in the effective tree, or <c>null</c> for a root (or an item not in it).</summary>
            private string? EffectiveParent(string key)
            {
                if (_rows.TryGetValue(key, out var row) && !_failed.ContainsKey(key))
                {
                    return row.Parent;
                }

                return _siteByKey.TryGetValue(key, out var siteItem) ? SiteParentKey(siteItem) : null;
            }

            /// <summary>The site's casing for a key on the site, otherwise the CSV's.</summary>
            private string DisplayKey(string key) =>
                _siteByKey.TryGetValue(key, out var siteItem) ? siteItem.ItemKey
                : _rows.TryGetValue(key, out var row) ? row.Key
                : key;

            private int EffectiveDepth(string key, Dictionary<string, int> depths)
            {
                var path = new List<string>();
                var current = key;
                while (current is not null && !depths.ContainsKey(current))
                {
                    if (path.Count > _rows.Count + _siteItems.Count)
                    {
                        throw new InvalidOperationException($"Cycle in the dictionary hierarchy above \"{key}\".");
                    }

                    path.Add(current);
                    current = EffectiveParent(current);
                }

                var depth = current is null ? -1 : depths[current];
                for (var i = path.Count - 1; i >= 0; i--)
                {
                    depths[path[i]] = ++depth;
                }

                return depths[key];
            }

            private int SiteDepth(IDictionaryItem item, Dictionary<Guid, int> depths)
            {
                var path = new List<IDictionaryItem>();
                IDictionaryItem? current = item;
                while (current is not null && !depths.ContainsKey(current.Key))
                {
                    if (path.Count > _siteItems.Count)
                    {
                        throw new InvalidOperationException($"Cycle in the site's dictionary hierarchy above \"{item.ItemKey}\".");
                    }

                    path.Add(current);
                    current = current.ParentId is Guid parentId && _siteById.TryGetValue(parentId, out var parent) ? parent : null;
                }

                var depth = current is null ? -1 : depths[current.Key];
                for (var i = path.Count - 1; i >= 0; i--)
                {
                    depths[path[i].Key] = ++depth;
                }

                return depths[item.Key];
            }
        }
    }
}
