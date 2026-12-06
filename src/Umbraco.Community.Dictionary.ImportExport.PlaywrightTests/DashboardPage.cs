using System.Text;
using Microsoft.Playwright;

namespace Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
{
    /// <summary>
    /// Drives the Import / Export dashboard. Playwright's CSS locators pierce the open shadow roots
    /// of the back office's web components.
    /// </summary>
    public sealed class DashboardPage
    {
        private readonly SiteFixture _site;

        public DashboardPage(IPage page, SiteFixture site)
        {
            Page = page;
            _site = site;
        }

        public IPage Page { get; }

        public ILocator Dashboard => Page.Locator("dictionary-import-export-dashboard");

        public ILocator FileErrors => Dashboard.Locator("#file-errors");

        public ILocator Summary => Dashboard.Locator("#summary");

        public ILocator Results => Dashboard.Locator("#results");

        public ILocator ApplyButton => Dashboard.Locator("#apply");

        public ILocator Row(string key) => Results.Locator($"uui-table-row[data-key=\"{key}\"]");

        public ILocator Count(string id) => Summary.Locator($"[data-count=\"{id}\"] .count-value");

        public async Task GotoAsync()
        {
            await Page.GotoAsync(_site.DashboardUrl);
            await Dashboard.Locator("#download").WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });
        }

        public async Task ChooseFileAsync(string csv, string fileName = "dictionary.csv")
        {
            await Dashboard.Locator("#dropzone input[type=\"file\"]").SetInputFilesAsync(new FilePayload
            {
                Name = fileName,
                MimeType = "text/csv",
                Buffer = Encoding.UTF8.GetBytes(csv),
            });
            await Dashboard.Locator("#file-name").WaitForAsync();
        }

        public async Task SetToggleAsync(string id, bool on)
        {
            var toggle = Dashboard.Locator($"#{id}");
            if (await toggle.EvaluateAsync<bool>("t => t.checked") != on)
            {
                await toggle.ClickAsync();
            }
        }

        public async Task SetOptionsAsync(bool dryRun, bool deleteMissing = false, bool blankClears = false)
        {
            await SetToggleAsync("dry-run", dryRun);
            await SetToggleAsync("delete-missing", deleteMissing);
            await SetToggleAsync("blank-clears", blankClears);
        }

        /// <summary>Analyses and waits for the summary or the file errors.</summary>
        public async Task AnalyseAsync()
        {
            await Dashboard.Locator("#analyse").ClickAsync();
            await Dashboard.Locator("#summary, #file-errors").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });
        }

        /// <summary>Applies, confirming the delete dialog if one appears, and waits until every item is done.</summary>
        public async Task ApplyAsync(bool confirmDeletes = true, float timeout = 120_000)
        {
            await ApplyButton.ClickAsync();

            var confirm = Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Delete and apply" });
            var done = Dashboard.Locator("#summary[headline=\"Import complete\"]");
            await confirm.Or(done).First.WaitForAsync(new LocatorWaitForOptions { Timeout = timeout });

            if (await confirm.IsVisibleAsync())
            {
                if (!confirmDeletes)
                {
                    await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Cancel" }).ClickAsync();
                    return;
                }

                await confirm.ClickAsync();
            }

            await done.WaitForAsync(new LocatorWaitForOptions { Timeout = timeout });
        }

        public async Task ImportAsync(string csv, bool deleteMissing = false, bool blankClears = false)
        {
            await ChooseFileAsync(csv);
            await SetOptionsAsync(dryRun: false, deleteMissing, blankClears);
            await AnalyseAsync();
            if (await ApplyButton.IsVisibleAsync())
            {
                await ApplyAsync();
            }
        }

        /// <summary>Downloads the export and returns its text (BOM included).</summary>
        public async Task<string> DownloadCsvAsync()
        {
            var download = await Page.RunAndWaitForDownloadAsync(() => Dashboard.Locator("#download").ClickAsync());
            LastDownloadName = download.SuggestedFilename;
            await using var stream = await download.CreateReadStreamAsync();
            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
            return await reader.ReadToEndAsync();
        }

        /// <summary>The file name of the last <see cref="DownloadCsvAsync"/>.</summary>
        public string? LastDownloadName { get; private set; }

        /// <summary>
        /// Deletes a dictionary item through Umbraco's own Management API, behind the dashboard's back
        /// (e.g. to make an analysed plan stale). The back office keeps its token in an HttpOnly cookie
        /// and sends this placeholder bearer token, which the server swaps for the cookie's token.
        /// </summary>
        public async Task DeleteThroughManagementApiAsync(string key)
        {
            var api = Page.Context.APIRequest;
            var options = new APIRequestContextOptions { Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer [redacted]" } };
            var baseUrl = $"{_site.BaseUrl}/umbraco/management/api/v1/dictionary";

            var found = await api.GetAsync($"{baseUrl}?filter={Uri.EscapeDataString(key)}&skip=0&take=100", options);
            Assert.True(found.Ok, $"Finding {key} failed: {found.Status}");
            using var json = System.Text.Json.JsonDocument.Parse(await found.TextAsync());
            var id = json.RootElement.GetProperty("items").EnumerateArray()
                .Single(i => i.GetProperty("name").GetString() == key)
                .GetProperty("id").GetString();

            var deleted = await api.DeleteAsync($"{baseUrl}/{id}", options);
            Assert.True(deleted.Ok, $"Deleting {key} failed: {deleted.Status}");
        }

        /// <summary>
        /// The dictionary tree item at <paramref name="path"/> (root first), nested under each parent in the tree.
        /// </summary>
        public ILocator TreeItem(params string[] path)
        {
            var locator = Page.Locator($"uui-menu-item[label=\"{path[0]}\"]");
            foreach (var label in path.Skip(1))
            {
                locator = locator.Locator($"uui-menu-item[label=\"{label}\"]");
            }

            return locator.First;
        }

        /// <summary>Expands the tree down to <paramref name="path"/> (reloading first, so the tree is current).</summary>
        public async Task ExpandTreeAsync(params string[] path)
        {
            await Page.ReloadAsync();
            for (var i = 1; i < path.Length; i++)
            {
                var parent = TreeItem(path[..i]);
                var child = TreeItem(path[..(i + 1)]);
                await parent.WaitForAsync();

                // A caret clicked while the tree is still loading can be ignored, so retry a few times.
                for (var attempt = 1; ; attempt++)
                {
                    if (await parent.GetAttributeAsync("show-children") is null)
                    {
                        await parent.Locator("#caret-button").First.ClickAsync();
                    }

                    try
                    {
                        await child.WaitForAsync(new LocatorWaitForOptions { Timeout = 5_000 });
                        break;
                    }
                    catch (TimeoutException) when (attempt < 3)
                    {
                    }
                }
            }
        }

        /// <summary>Opens the dictionary editor for the item at <paramref name="path"/> in the tree.</summary>
        public async Task OpenEditorAsync(params string[] path)
        {
            await ExpandTreeAsync(path);
            await TreeItem(path).Locator("#label-button").First.ClickAsync();
            await Translation("en-US").WaitForAsync();
        }

        /// <summary>A translation's textarea in the open dictionary editor.</summary>
        public ILocator Translation(string isoCode) => Page.Locator($"uui-textarea[name=\"{isoCode}\"]");

        /// <summary>Replaces the whole dictionary with <paramref name="csv"/>.</summary>
        public async Task ResetAsync(string csv)
        {
            await GotoAsync();
            await ImportAsync(csv, deleteMissing: true, blankClears: true);
            await GotoAsync();
        }
    }
}
