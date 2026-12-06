using Microsoft.Playwright;

namespace Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
{
    /// <summary>
    /// Not a test: seeds a test site's languages and dictionary, so uSync (ExportOnSave) writes the files
    /// that are committed under the site's uSync folder. Does nothing unless DICTIONARY_SEED=1. The site must
    /// not already be running: the fixture starts it with uSync's ExportOnSave turned on (it is off otherwise).
    /// <code>DICTIONARY_SEED=1 DICTIONARY_TEST_SITE=v17 dotnet test --filter FullyQualifiedName~TestSiteSeeder</code>
    /// </summary>
    [Collection(SiteCollection.Name)]
    public sealed class TestSiteSeeder(SiteFixture site)
    {
        private static readonly (string IsoCode, string Name)[] Languages = [("fr-FR", "French (France)"), ("de-DE", "German (Germany)")];

        [Fact]
        public async Task Seed()
        {
            if (!SiteFixture.Seeding)
            {
                return;
            }

            Assert.True(site.StartedSite, $"Stop the {site.Site} test site first: the seeder must start it itself, so uSync exports on save.");

            await using var context = await site.NewContextAsync();
            var dashboard = new DashboardPage(await context.NewPageAsync(), site);
            await dashboard.GotoAsync();

            foreach (var (isoCode, name) in Languages)
            {
                await EnsureLanguageAsync(context.APIRequest, isoCode, name);
            }

            var samples = Path.Combine(SiteFixture.FindRepositoryDirectory(), "samples");
            Directory.CreateDirectory(samples);
            await dashboard.GotoAsync();
            await File.WriteAllTextAsync(Path.Combine(samples, $"site-export-{site.Site}-before-seed.csv"), await dashboard.DownloadCsvAsync());

            var baseline = Path.Combine(samples, "baseline.csv");
            if (File.Exists(baseline))
            {
                var expected = await File.ReadAllTextAsync(baseline);
                await dashboard.ResetAsync(expected);
                var actual = await dashboard.DownloadCsvAsync();
                await File.WriteAllTextAsync(Path.Combine(samples, $"site-export-{site.Site}.csv"), actual);

                // baseline.csv is written exactly as the export writes it, so a seeded site round-trips.
                // (File.ReadAllText drops the BOM; the download keeps it.)
                Assert.Equal("\uFEFF" + expected, actual);
            }
        }

        private async Task EnsureLanguageAsync(IAPIRequestContext api, string isoCode, string name)
        {
            var url = $"{site.BaseUrl}/umbraco/management/api/v1/language";

            // The back office keeps its access token in an HttpOnly cookie; requests carry this placeholder
            // bearer token, which the server swaps for the cookie's token.
            var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer [redacted]" };
            var existing = await api.GetAsync($"{url}/{isoCode}", new APIRequestContextOptions { Headers = headers });
            if (existing.Ok)
            {
                return;
            }

            var created = await api.PostAsync(url, new APIRequestContextOptions
            {
                Headers = headers,
                DataObject = new { isoCode, name, isDefault = false, isMandatory = false, fallbackIsoCode = (string?)null },
            });

            Assert.True(created.Ok, $"Creating {isoCode} failed: {created.Status} {await created.TextAsync()} (GET was {existing.Status})");
        }
    }
}
