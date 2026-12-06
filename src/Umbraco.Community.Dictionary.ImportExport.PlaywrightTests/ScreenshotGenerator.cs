using Microsoft.Playwright;

namespace Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
{
    /// <summary>
    /// Not a test: takes the screenshots in docs/screenshots used by the READMEs and the marketplace
    /// listing. Does nothing unless DICTIONARY_SCREENSHOTS=1.
    /// <code>DICTIONARY_SCREENSHOTS=1 DICTIONARY_TEST_SITE=v18 dotnet test --filter FullyQualifiedName~ScreenshotGenerator</code>
    /// </summary>
    [Collection(SiteCollection.Name)]
    public sealed class ScreenshotGenerator(SiteFixture site)
    {
        [Fact]
        public async Task Take()
        {
            if (Environment.GetEnvironmentVariable("DICTIONARY_SCREENSHOTS") != "1")
            {
                return;
            }

            var repository = SiteFixture.FindRepositoryDirectory();
            var output = Path.Combine(repository, "docs", "screenshots");
            Directory.CreateDirectory(output);
            string Sample(string name) => File.ReadAllText(Path.Combine(repository, "samples", name));

            await using var context = await site.NewContextAsync();
            var page = await context.NewPageAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce }); // no smooth scrolling
            var dashboard = new DashboardPage(page, site);

            const string Edited = "Blog,,Blog,Blog,Blog\r\nBlog.Post,Blog,Post,Beitrag,Article\r\n";

            // The dashboard with a file chosen, ready to analyse.
            await dashboard.ResetAsync(Sample("baseline.csv"));
            await dashboard.ChooseFileAsync(Sample("update.csv") + Edited, "dictionary.csv");
            await dashboard.TreeItem("Account").WaitForAsync();
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle); // header icons
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(output, "dashboard.png") });

            // A dry run of that file, scrolled to the summary and planned changes.
            await dashboard.SetOptionsAsync(dryRun: true);
            await dashboard.AnalyseAsync();
            await dashboard.Summary.EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
            await HideUnchangedAsync(dashboard);
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(output, "dry-run.png") });

            // The same file applied.
            await dashboard.GotoAsync();
            await dashboard.ChooseFileAsync(Sample("update.csv") + Edited, "dictionary.csv");
            await dashboard.SetOptionsAsync(dryRun: false);
            await dashboard.AnalyseAsync();
            await dashboard.ApplyAsync();
            await page.WaitForTimeoutAsync(1500); // let the progress bar's transition finish
            await dashboard.Summary.EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
            await HideUnchangedAsync(dashboard);
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(output, "applied.png") });

            // A file that's rejected, with the reasons.
            await dashboard.GotoAsync();
            await dashboard.ChooseFileAsync(Sample("duplicate-key.csv") + ",,Missing key,,\r\n", "dictionary.csv");
            await dashboard.AnalyseAsync();
            await dashboard.FileErrors.EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(output, "rejected.png") });

            // Leave the site as it was seeded.
            await dashboard.ResetAsync(Sample("baseline.csv"));
        }

        // Unchanged rows would fill the screenshot; show only the rows that change.
        private static async Task HideUnchangedAsync(DashboardPage dashboard) =>
            await dashboard.Results.Locator("uui-table-row[data-action=\"Unchanged\"]")
                .EvaluateAllAsync<object>("rows => { rows.forEach(r => r.style.display = 'none'); return null; }");
    }
}
