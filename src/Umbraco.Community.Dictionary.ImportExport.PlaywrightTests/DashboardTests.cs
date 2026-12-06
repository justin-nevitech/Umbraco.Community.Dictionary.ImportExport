using Microsoft.Playwright;

namespace Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
{
    /// <summary>
    /// The dashboard end to end, on the files in <c>samples/</c>. Every test that changes the dictionary
    /// first resets it to <c>samples/baseline.csv</c> (the seeded state of the test sites).
    /// </summary>
    [Collection(SiteCollection.Name)]
    public sealed class DashboardTests : IAsyncLifetime
    {
        private static readonly string Samples = Path.Combine(SiteFixture.FindRepositoryDirectory(), "samples");

        private readonly SiteFixture _site;
        private IBrowserContext _context = null!;
        private DashboardPage _dashboard = null!;

        public DashboardTests(SiteFixture site)
        {
            _site = site;
        }

        // Read without the BOM; the dashboard upload sends the text as UTF-8.
        private static string Sample(string name) => File.ReadAllText(Path.Combine(Samples, name));

        private static string Baseline => Sample("baseline.csv");

        public async Task InitializeAsync()
        {
            _context = await _site.NewContextAsync();
            _dashboard = new DashboardPage(await _context.NewPageAsync(), _site);
        }

        public async Task DisposeAsync() => await _context.CloseAsync();

        private Task ExpectCount(string id, int count) => Assertions.Expect(_dashboard.Count(id)).ToHaveTextAsync(count.ToString());

        private async Task AnalyseAsync(string sample, bool dryRun, bool deleteMissing = false, bool blankClears = false)
        {
            await _dashboard.ChooseFileAsync(Sample(sample), sample);
            await _dashboard.SetOptionsAsync(dryRun, deleteMissing, blankClears);
            await _dashboard.AnalyseAsync();
        }

        [Fact]
        public async Task Dashboard_is_in_the_translation_section_and_lists_the_languages()
        {
            await _dashboard.GotoAsync();

            await Assertions.Expect(_dashboard.Page.GetByRole(AriaRole.Tab, new() { Name = "Import / Export" })).ToBeVisibleAsync();

            // The details are collapsed so the download and upload forms are on the first screen.
            var details = _dashboard.Dashboard.Locator("#instructions-details");
            var toggle = _dashboard.Dashboard.Locator("#toggle-instructions");
            await Assertions.Expect(details).ToBeHiddenAsync();
            await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");

            await toggle.ClickAsync();
            await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            foreach (var isoCode in new[] { "en-US", "de-DE", "fr-FR" })
            {
                await Assertions.Expect(details).ToContainTextAsync(isoCode);
            }

            await toggle.ClickAsync();
            await Assertions.Expect(details).ToBeHiddenAsync();
        }

        [Fact]
        public async Task Analyse_scrolls_to_the_result_and_focuses_apply()
        {
            await _dashboard.ResetAsync(Baseline);
            await _dashboard.Page.SetViewportSizeAsync(1280, 720);

            await AnalyseAsync("update.csv", dryRun: false);
            await Assertions.Expect(_dashboard.Summary).ToBeInViewportAsync(new() { Ratio = 1 });
            await Assertions.Expect(_dashboard.ApplyButton).ToBeFocusedAsync();

            await _dashboard.Page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(_dashboard.Dashboard.Locator("#summary[headline=\"Import complete\"]")).ToBeInViewportAsync();

            await _dashboard.GotoAsync();

            await AnalyseAsync("malformed.csv", dryRun: true);
            await Assertions.Expect(_dashboard.FileErrors).ToBeInViewportAsync();
        }

        [Fact]
        public async Task Download_matches_the_baseline_byte_for_byte()
        {
            await _dashboard.ResetAsync(Baseline);

            Assert.Equal("\uFEFF" + Baseline, await _dashboard.DownloadCsvAsync());
            Assert.Matches(@"^dictionary-\d{4}-\d{2}-\d{2}\.csv$", _dashboard.LastDownloadName);
        }

        [Theory]
        [InlineData("baseline.csv")]
        [InlineData("columns-reordered.csv")]
        [InlineData("semicolon-delimited.csv")]
        [InlineData("no-bom.csv")]
        public async Task Equivalent_files_report_no_changes(string sample)
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync(sample, dryRun: false, blankClears: true);

            await ExpectCount("unchanged", 60);
            await ExpectCount("add", 0);
            await ExpectCount("update", 0);
            await ExpectCount("move", 0);
            await Assertions.Expect(_dashboard.ApplyButton).ToHaveCountAsync(0);
        }

        [Fact]
        public async Task Dry_run_shows_the_plan_and_saves_nothing()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("add-new.csv", dryRun: true);

            await ExpectCount("add", 4);
            await ExpectCount("unchanged", 60);
            await Assertions.Expect(_dashboard.Dashboard.Locator("#dry-run-notice")).ToBeVisibleAsync();
            await Assertions.Expect(_dashboard.ApplyButton).ToHaveCountAsync(0);
            await Assertions.Expect(_dashboard.Row("Blog.Post.Comments")).ToHaveAttributeAsync("data-outcome", "planned");

            Assert.Equal("\uFEFF" + Baseline, await _dashboard.DownloadCsvAsync());
        }

        [Fact]
        public async Task Update_changes_values_moves_items_and_shows_them_in_the_editor()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("update.csv", dryRun: false);
            await ExpectCount("update", 2);
            await ExpectCount("move", 1);
            await _dashboard.ApplyAsync();

            await Assertions.Expect(_dashboard.Dashboard.Locator("#progress-text")).ToHaveTextAsync("3 of 3");
            await ExpectCount("failed", 0);
            await Assertions.Expect(_dashboard.Row("Shop.Cart.Checkout")).ToHaveAttributeAsync("data-outcome", "succeeded");

            // The blank News.Latest de-DE cell left the value alone.
            await _dashboard.OpenEditorAsync("News", "News.Latest");
            await Assertions.Expect(_dashboard.Translation("de-DE")).ToHaveJSPropertyAsync("value", "Neueste Nachrichten");

            await _dashboard.OpenEditorAsync("Shop", "Shop.Cart", "Shop.Cart.Checkout");
            await Assertions.Expect(_dashboard.Translation("en-US")).ToHaveJSPropertyAsync("value", "Go to checkout");
            await Assertions.Expect(_dashboard.Translation("de-DE")).ToHaveJSPropertyAsync("value", "Zur Kasse");

            // Moved from Shop.Product to Shop.Cart.
            await _dashboard.ExpandTreeAsync("Shop", "Shop.Cart", "Shop.Product.OutOfStock");
            await _dashboard.ExpandTreeAsync("Shop", "Shop.Product");
            await Assertions.Expect(_dashboard.TreeItem("Shop", "Shop.Product", "Shop.Product.OutOfStock")).ToHaveCountAsync(0);
        }

        [Fact]
        public async Task New_nested_items_appear_under_their_parents()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("add-new.csv", dryRun: false);
            await _dashboard.ApplyAsync();

            await ExpectCount("add", 4);
            await ExpectCount("failed", 0);
            await _dashboard.OpenEditorAsync("Blog", "Blog.Post", "Blog.Post.Comments");
            await Assertions.Expect(_dashboard.Translation("fr-FR")).ToHaveJSPropertyAsync("value", "Commentaires");
            await _dashboard.ExpandTreeAsync("Shop", "Shop.Cart", "Shop.Cart.Coupon");
        }

        [Fact]
        public async Task Blank_cells_clear_values_only_when_the_option_is_on()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("blank-cells.csv", dryRun: false);
            await ExpectCount("unchanged", 60);

            await _dashboard.SetToggleAsync("blank-clears", true);
            await Assertions.Expect(_dashboard.Dashboard.Locator("#blank-warning")).ToBeVisibleAsync();
            await _dashboard.AnalyseAsync();
            await ExpectCount("update", 2);
            await _dashboard.ApplyAsync();
            await ExpectCount("failed", 0);

            await _dashboard.OpenEditorAsync("Test", "Test.Comma");
            await Assertions.Expect(_dashboard.Translation("en-US")).ToHaveJSPropertyAsync("value", "Hello, world");
            await Assertions.Expect(_dashboard.Translation("de-DE")).ToHaveJSPropertyAsync("value", "");
            await Assertions.Expect(_dashboard.Translation("fr-FR")).ToHaveJSPropertyAsync("value", "");
        }

        [Theory]
        [InlineData("unknown-language.csv", "UnknownLanguageHeader", "es-ES")]
        [InlineData("duplicate-key.csv", "DuplicateKey", "Account.Login.Button")]
        [InlineData("malformed.csv", "MalformedCsv", "Row 3")]
        public async Task Rejected_files_show_why(string sample, string code, string text)
        {
            await _dashboard.GotoAsync();

            await AnalyseAsync(sample, dryRun: true);

            await Assertions.Expect(_dashboard.FileErrors.Locator($"li[data-code=\"{code}\"]").First).ToContainTextAsync(text);
            await Assertions.Expect(_dashboard.Summary).ToHaveCountAsync(0);
        }

        [Theory]
        [InlineData("missing-parent.csv", "Orphan", "Orphan.Child", "wasn't found on the site or in the file")]
        [InlineData("cycle.csv", "Loop.A", "Loop.B", "Parent cycle")]
        public async Task Hierarchy_problems_fail_only_the_rows_involved(string sample, string errorKey, string otherKey, string message)
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync(sample, dryRun: true);

            await ExpectCount("unchanged", 60);
            await Assertions.Expect(_dashboard.Row(errorKey)).ToHaveAttributeAsync("data-outcome", "error");
            await Assertions.Expect(_dashboard.Row(errorKey)).ToContainTextAsync(message);
            await Assertions.Expect(_dashboard.Row(otherKey)).ToHaveAttributeAsync("data-outcome", new System.Text.RegularExpressions.Regex("^(error|skipped)$"));
        }

        [Fact]
        public async Task Delete_shows_a_warning_needs_confirmation_and_removes_only_missing_items()
        {
            await _dashboard.ResetAsync(Baseline);

            await _dashboard.ChooseFileAsync(Sample("delete-missing.csv"), "delete-missing.csv");
            await _dashboard.SetOptionsAsync(dryRun: false, deleteMissing: true);
            await Assertions.Expect(_dashboard.Dashboard.Locator("#delete-warning")).ToBeVisibleAsync();
            await _dashboard.AnalyseAsync();
            await ExpectCount("delete", 19);
            await ExpectCount("unchanged", 41);

            // Cancelling the confirmation keeps everything.
            await _dashboard.ApplyAsync(confirmDeletes: false);
            Assert.Equal("\uFEFF" + Baseline, await _dashboard.DownloadCsvAsync());

            await _dashboard.ApplyAsync();
            await ExpectCount("delete", 19);
            await ExpectCount("failed", 0);

            var csv = await _dashboard.DownloadCsvAsync();
            Assert.Equal("\uFEFF" + Sample("delete-missing.csv"), csv);
        }

        [Fact]
        public async Task Results_can_be_filtered_and_downloaded()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("add-new.csv", dryRun: true);
            await _dashboard.Dashboard.Locator("#filter").Locator("select").SelectOptionAsync("Add");

            await Assertions.Expect(_dashboard.Results.Locator("uui-table-row")).ToHaveCountAsync(4);
            var download = await _dashboard.Page.RunAndWaitForDownloadAsync(() => _dashboard.Dashboard.Locator("#download-results").ClickAsync());
            Assert.Equal("dictionary-import-results.csv", download.SuggestedFilename);
            await using var stream = await download.CreateReadStreamAsync();
            var lines = (await new StreamReader(stream).ReadToEndAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(5, lines.Length);
        }

        [Fact]
        public async Task Analyse_needs_a_csv_file_and_the_file_can_be_removed()
        {
            await _dashboard.GotoAsync();
            var analyse = _dashboard.Dashboard.Locator("#analyse");
            await Assertions.Expect(analyse).ToHaveJSPropertyAsync("disabled", true);

            // The drop zone only accepts .csv: anything else is not selected.
            await _dashboard.Dashboard.Locator("#dropzone input[type=\"file\"]").SetInputFilesAsync(new FilePayload
            {
                Name = "dictionary.txt",
                MimeType = "text/plain",
                Buffer = System.Text.Encoding.UTF8.GetBytes(Baseline),
            });
            await Assertions.Expect(_dashboard.Dashboard.Locator("#file-name")).ToHaveCountAsync(0);
            await Assertions.Expect(analyse).ToHaveJSPropertyAsync("disabled", true);

            await _dashboard.ChooseFileAsync(Baseline);
            await Assertions.Expect(analyse).ToHaveJSPropertyAsync("disabled", false);

            await _dashboard.Dashboard.GetByRole(AriaRole.Button, new() { Name = "Remove file" }).ClickAsync();
            await Assertions.Expect(_dashboard.Dashboard.Locator("#file-name")).ToHaveCountAsync(0);
            await Assertions.Expect(analyse).ToHaveJSPropertyAsync("disabled", true);
        }

        [Fact]
        public async Task File_over_the_size_limit_is_rejected()
        {
            await _dashboard.GotoAsync();

            await _dashboard.ChooseFileAsync(Baseline + new string('x', 10 * 1024 * 1024));
            await _dashboard.AnalyseAsync();

            await Assertions.Expect(_dashboard.FileErrors.Locator("li[data-code=\"FileTooLarge\"]")).ToContainTextAsync("10 MB");
        }

        [Fact]
        public async Task Large_imports_apply_in_batches_and_page_the_results()
        {
            await _dashboard.ResetAsync(Baseline);

            // 130 new items: six apply requests of up to 25, and 190 result rows over two pages.
            var csv = new System.Text.StringBuilder(Baseline).Append("Bulk,,Bulk,Bulk,Bulk\r\n");
            for (var i = 1; i <= 129; i++)
            {
                csv.Append($"Bulk.Item{i:000},Bulk,Item {i},Eintrag {i},Élément {i}\r\n");
            }

            await _dashboard.ChooseFileAsync(csv.ToString());
            await _dashboard.SetOptionsAsync(dryRun: false);
            await _dashboard.AnalyseAsync();
            await ExpectCount("add", 130);
            // Takes a couple of seconds on a warm site; the headroom is for a site that has only just started.
            await _dashboard.ApplyAsync(timeout: 300_000);

            await Assertions.Expect(_dashboard.Dashboard.Locator("#progress-text")).ToHaveTextAsync("130 of 130");
            await ExpectCount("add", 130);
            await ExpectCount("failed", 0);

            var rows = _dashboard.Results.Locator("uui-table-row");
            await Assertions.Expect(rows).ToHaveCountAsync(100);
            await _dashboard.Results.Locator("uui-pagination").GetByRole(AriaRole.Button, new() { Name = "Go to page 2" }).ClickAsync();
            await Assertions.Expect(rows).ToHaveCountAsync(90);

            Assert.Contains("\r\nBulk.Item129,Bulk,Item 129,Eintrag 129,Élément 129\r\n", await _dashboard.DownloadCsvAsync());
        }

        [Fact]
        public async Task Items_that_fail_while_applying_are_reported_and_can_be_filtered()
        {
            await _dashboard.ResetAsync(Baseline);

            await AnalyseAsync("update.csv", dryRun: false);
            await _dashboard.DeleteThroughManagementApiAsync("Shop.Cart.Checkout"); // the plan is now stale
            await _dashboard.ApplyAsync();

            await ExpectCount("failed", 1);
            await ExpectCount("update", 1);
            await ExpectCount("move", 1);
            var failed = _dashboard.Row("Shop.Cart.Checkout");
            await Assertions.Expect(failed).ToHaveAttributeAsync("data-outcome", "failed");
            await Assertions.Expect(failed).ToContainTextAsync("wasn't found");

            await _dashboard.Dashboard.Locator("#filter").Locator("select").SelectOptionAsync("Failed");
            await Assertions.Expect(_dashboard.Results.Locator("uui-table-row")).ToHaveCountAsync(1);
        }
    }
}
