using System.Diagnostics;
using System.Net;
using Microsoft.Playwright;

namespace Umbraco.Community.Dictionary.ImportExport.PlaywrightTests
{
    /// <summary>
    /// The test site and a signed-in browser. Starts the site with <c>dotnet run</c> if it isn't
    /// responding (and stops it again afterwards), and signs in once, sharing the session between tests.
    /// </summary>
    public sealed class SiteFixture : IAsyncLifetime
    {
        // Test-site credentials from the unattended install (test data only).
        private const string UserEmail = "admin@example.com";
        private const string UserPassword = "1234567890";

        private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _siteOutput = new();
        private Process? _siteProcess;
        private IPlaywright? _playwright;
        private string? _storageStatePath;

        public string Site { get; } = Environment.GetEnvironmentVariable("DICTIONARY_TEST_SITE") is { Length: > 0 } site ? site : "v17";

        public string BaseUrl => Site switch
        {
            "v17" => "https://localhost:44383",
            "v18" => "https://localhost:44385",
            "v19" => "https://localhost:44386",
            _ => throw new InvalidOperationException($"Unknown DICTIONARY_TEST_SITE \"{Site}\". Use v17, v18 or v19."),
        };

        public string DashboardUrl => $"{BaseUrl}/umbraco/section/translation/dashboard/dictionary-import-export";

        public string ApiUrl => $"{BaseUrl}/umbraco/umbracocommunitydictionaryimportexport/api/v1";

        public IBrowser Browser { get; private set; } = null!;

        /// <summary>Whether this fixture started the site (rather than finding it already running).</summary>
        public bool StartedSite => _siteProcess is not null;

        /// <summary>Seeding mode (DICTIONARY_SEED=1): the site is started with uSync exporting on save.</summary>
        public static bool Seeding => Environment.GetEnvironmentVariable("DICTIONARY_SEED") == "1";

        public async Task InitializeAsync()
        {
            if (!await IsRunningAsync())
            {
                StartSite();
                await WaitUntilRunningAsync();
            }

            _playwright = await Playwright.CreateAsync();
            Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = Environment.GetEnvironmentVariable("HEADED") != "1",
            });

            _storageStatePath = Path.Combine(Path.GetTempPath(), $"dictionary-import-export-{Site}-auth.json");
            await SignInAsync();
        }

        /// <summary>A new signed-in browser context, with downloads enabled.</summary>
        public async Task<IBrowserContext> NewContextAsync() =>
            await Browser.NewContextAsync(new BrowserNewContextOptions
            {
                IgnoreHTTPSErrors = true,
                AcceptDownloads = true,
                StorageStatePath = _storageStatePath,
                ViewportSize = new ViewportSize { Width = 1600, Height = 1000 },
            });

        public async Task DisposeAsync()
        {
            if (Browser is not null)
            {
                await Browser.CloseAsync();
            }

            _playwright?.Dispose();

            if (_siteProcess is { HasExited: false })
            {
                _siteProcess.Kill(entireProcessTree: true);
                await _siteProcess.WaitForExitAsync();
            }

            _siteProcess?.Dispose();
        }

        private async Task SignInAsync()
        {
            await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions { IgnoreHTTPSErrors = true });
            var page = await context.NewPageAsync();
            await page.GotoAsync($"{BaseUrl}/umbraco");

            await page.Locator("[name=\"username\"]").FillAsync(UserEmail);
            await page.Locator("[name=\"password\"]").FillAsync(UserPassword);
            await page.Locator("[name=\"password\"]").PressAsync("Enter");
            await page.WaitForURLAsync("**/umbraco/section/**", new PageWaitForURLOptions { Timeout = 60_000 });

            await context.StorageStateAsync(new BrowserContextStorageStateOptions { Path = _storageStatePath });
        }

        private async Task<bool> IsRunningAsync()
        {
            using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
            try
            {
                var response = await client.GetAsync($"{BaseUrl}/umbraco/management/api/v1/server/status");
                return response.StatusCode == HttpStatusCode.OK && (await response.Content.ReadAsStringAsync()).Contains("Run");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return false;
            }
        }

        private void StartSite()
        {
            var project = Path.Combine(FindSourceDirectory(), $"Umbraco.Community.Dictionary.ImportExport.TestSite.{Site}");
            _siteProcess = new Process
            {
                StartInfo = new ProcessStartInfo("dotnet", ["run", "--launch-profile", "Umbraco.Web.UI"])
                {
                    WorkingDirectory = project,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };

            // The test sites only import from uSync. When seeding, export on save too, so the seeded
            // languages and dictionary are written to the site's uSync folder.
            if (Seeding)
            {
                _siteProcess.StartInfo.Environment["uSync__Settings__ExportOnSave"] = "All";
            }

            // Drain the output so the site never blocks on a full pipe; keep the tail for start-up errors.
            _siteProcess.OutputDataReceived += (_, e) => KeepOutput(e.Data);
            _siteProcess.ErrorDataReceived += (_, e) => KeepOutput(e.Data);
            _siteProcess.Start();
            _siteProcess.BeginOutputReadLine();
            _siteProcess.BeginErrorReadLine();
        }

        private async Task WaitUntilRunningAsync()
        {
            var deadline = DateTime.UtcNow + StartTimeout;
            while (DateTime.UtcNow < deadline)
            {
                if (_siteProcess is { HasExited: true })
                {
                    throw new InvalidOperationException(
                        $"The {Site} test site exited with code {_siteProcess.ExitCode} while starting. Last output:{Environment.NewLine}{string.Join(Environment.NewLine, _siteOutput)}");
                }

                if (await IsRunningAsync())
                {
                    return;
                }

                await Task.Delay(1000);
            }

            throw new TimeoutException(
                $"The {Site} test site didn't start within {StartTimeout.TotalMinutes} minutes ({BaseUrl}). Last output:{Environment.NewLine}{string.Join(Environment.NewLine, _siteOutput)}");
        }

        private void KeepOutput(string? line)
        {
            if (line is null)
            {
                return;
            }

            _siteOutput.Enqueue(line);
            while (_siteOutput.Count > 40 && _siteOutput.TryDequeue(out _))
            {
            }
        }

        /// <summary>The repository root (the folder above src).</summary>
        public static string FindRepositoryDirectory() => Directory.GetParent(FindSourceDirectory())!.FullName;

        private static string FindSourceDirectory()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Umbraco.Community.Dictionary.ImportExport.slnx")))
                {
                    return dir.FullName;
                }
            }

            throw new DirectoryNotFoundException("Couldn't find the src folder (Umbraco.Community.Dictionary.ImportExport.slnx) above the test output.");
        }
    }

    [CollectionDefinition(Name)]
    public sealed class SiteCollection : ICollectionFixture<SiteFixture>
    {
        public const string Name = "Site";
    }
}
