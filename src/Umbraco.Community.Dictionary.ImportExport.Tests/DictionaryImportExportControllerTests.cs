using Umbraco.Community.Dictionary.ImportExport.Services;
using Umbraco.Community.Dictionary.ImportExport.Composers;
using Umbraco.Cms.Core.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Umbraco.Cms.Core.Models.Membership;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Web.Common.Authorization;
using Umbraco.Community.Dictionary.ImportExport.Controllers;
using Umbraco.Community.Dictionary.ImportExport.Models;
using Umbraco.Community.Dictionary.ImportExport.ViewModels;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    public class DictionaryImportExportControllerTests
    {
        private readonly TestSite _site = new("en-US", "fr-FR");

        private DictionaryImportExportController CreateController(bool signedIn = true)
        {
            var security = new Mock<IBackOfficeSecurity>();
            security.Setup(s => s.CurrentUser).Returns(signedIn ? Mock.Of<IUser>(u => u.Key == TestSite.UserKey) : null);
            var accessor = Mock.Of<IBackOfficeSecurityAccessor>(a => a.BackOfficeSecurity == security.Object);

            return new DictionaryImportExportController(_site.Exporter, _site.Parser, _site.Planner, _site.Applier, _site.LanguageService, accessor);
        }

        private static IFormFile CsvFile(string content, string fileName = "dictionary.csv")
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", fileName);
        }

        private static T Body<T>(IActionResult result, int statusCode)
        {
            var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
            Assert.Equal(statusCode, objectResult.StatusCode);
            return Assert.IsType<T>(objectResult.Value);
        }

        [Fact]
        public void Requires_the_same_policy_as_umbracos_dictionary_endpoints()
        {
            var policies = typeof(DictionaryImportExportController)
                .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                .Select(a => a.Policy);

            Assert.Equal([AuthorizationPolicies.TreeAccessDictionary], policies);
            Assert.Empty(typeof(DictionaryImportExportController).GetCustomAttributes<AllowAnonymousAttribute>(inherit: true));
            Assert.All(
                typeof(DictionaryImportExportController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
                m => Assert.Empty(m.GetCustomAttributes<AllowAnonymousAttribute>()));
        }

        [Fact]
        public async Task Export_returns_a_dated_csv_file()
        {
            _site.Add("Greeting", null, "en-US=Hello");

            var file = Assert.IsType<FileContentResult>(await CreateController().Export(CancellationToken.None));

            Assert.Equal("text/csv", file.ContentType);
            Assert.Matches(@"^dictionary-\d{4}-\d{2}-\d{2}\.csv$", file.FileDownloadName);
            Assert.Equal("﻿Key,Parent,en-US,fr-FR\r\nGreeting,,Hello,\r\n", Encoding.UTF8.GetString(file.FileContents));
        }

        [Fact]
        public async Task Languages_are_in_column_order()
        {
            var site = new TestSite("fr-FR", "de-DE", "en-US");
            var controller = new DictionaryImportExportController(site.Exporter, site.Parser, site.Planner, site.Applier, site.LanguageService, Mock.Of<IBackOfficeSecurityAccessor>());

            var languages = Body<List<LanguageResponseModel>>(await controller.Languages(), 200);

            Assert.Equal(["fr-FR", "de-DE", "en-US"], languages.Select(l => l.IsoCode));
            Assert.True(languages[0].IsDefault);
        }

        [Fact]
        public async Task Analyse_without_a_file_is_rejected()
        {
            var body = Body<AnalyseErrorResponseModel>(await CreateController().Analyse(new AnalyseRequestModel(), CancellationToken.None), 400);

            Assert.Equal(DictionaryCsvErrorCode.NoFile, Assert.Single(body.CsvErrors).Code);
        }

        [Fact]
        public async Task Analyse_of_a_non_csv_file_is_rejected()
        {
            var request = new AnalyseRequestModel { File = CsvFile("Key,Parent\n", "dictionary.xlsx") };

            var body = Body<AnalyseErrorResponseModel>(await CreateController().Analyse(request, CancellationToken.None), 400);

            Assert.Equal(DictionaryCsvErrorCode.InvalidFileType, Assert.Single(body.CsvErrors).Code);
        }

        [Fact]
        public async Task Analyse_returns_parse_errors()
        {
            var request = new AnalyseRequestModel { File = CsvFile("Key,Parent,es-ES\nA,,Hola\n") };

            var body = Body<AnalyseErrorResponseModel>(await CreateController().Analyse(request, CancellationToken.None), 400);

            Assert.Equal(DictionaryCsvErrorCode.UnknownLanguageHeader, Assert.Single(body.CsvErrors).Code);
        }

        [Fact]
        public async Task Analyse_returns_the_plan_and_saves_nothing()
        {
            _site.Add("Existing", null, "en-US=Old");
            _site.Add("Missing");
            var request = new AnalyseRequestModel { File = CsvFile("Key,Parent,en-US\nExisting,,New\nAdded,,Hi\n"), DeleteMissing = true };

            var body = Body<AnalyseResponseModel>(await CreateController().Analyse(request, CancellationToken.None), 200);

            Assert.Equal((1, 1, 1), (body.Summary.Add, body.Summary.Update, body.Summary.Delete));
            Assert.Equal(3, body.Items.Count);
            Assert.Equal(0, _site.Dictionary.SaveCount);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(Constants.MaxApplyBatchSize + 1)]
        public async Task Apply_rejects_empty_or_oversized_batches(int count)
        {
            var request = new ApplyRequestModel
            {
                Items = Enumerable.Range(0, count).Select(i => new DictionaryImportApplyItem { Key = $"Item{i}", Action = DictionaryImportAction.Add }).ToList(),
            };

            var result = await CreateController().Apply(request, CancellationToken.None);

            Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
            Assert.Empty(_site.Dictionary.Items);
        }

        [Fact]
        public async Task Apply_without_a_signed_in_user_is_unauthorised()
        {
            var request = new ApplyRequestModel { Items = [new DictionaryImportApplyItem { Key = "Item", Action = DictionaryImportAction.Add }] };

            var result = await CreateController(signedIn: false).Apply(request, CancellationToken.None);

            Assert.IsType<UnauthorizedResult>(result);
            Assert.Empty(_site.Dictionary.Items);
        }

        [Fact]
        public async Task Apply_saves_and_returns_a_result_per_item()
        {
            var request = new ApplyRequestModel
            {
                Items =
                [
                    new DictionaryImportApplyItem { Key = "Parent", Action = DictionaryImportAction.Add },
                    new DictionaryImportApplyItem { Key = "Parent.Child", Action = DictionaryImportAction.Add, ParentKey = "Parent" },
                ],
            };

            var body = Body<ApplyResponseModel>(await CreateController().Apply(request, CancellationToken.None), 200);

            Assert.All(body.Results, r => Assert.Equal(DictionaryImportApplyStatus.Succeeded, r.Status));
            Assert.Equal("Parent", _site.ParentOf("Parent.Child"));
        }

        [Fact]
        public async Task Analyse_of_a_file_over_the_size_limit_is_rejected_before_reading_it()
        {
            var file = new FormFile(new MemoryStream(), 0, Constants.MaxFileSizeBytes + 1, "file", "dictionary.csv");

            var body = Body<AnalyseErrorResponseModel>(await CreateController().Analyse(new AnalyseRequestModel { File = file }, CancellationToken.None), 400);

            Assert.Equal(DictionaryCsvErrorCode.FileTooLarge, Assert.Single(body.CsvErrors).Code);
        }

        [Fact]
        public void The_composer_registers_every_service()
        {
            var services = new ServiceCollection();
            var builder = new Mock<IUmbracoBuilder>();
            builder.Setup(b => b.Services).Returns(services);

            new DictionaryImportExportComposer().Compose(builder.Object);

            Assert.Equal(typeof(DictionaryCsvExporter), Implementation<IDictionaryCsvExporter>(services));
            Assert.Equal(typeof(DictionaryCsvParser), Implementation<IDictionaryCsvParser>(services));
            Assert.Equal(typeof(DictionaryImportPlanner), Implementation<IDictionaryImportPlanner>(services));
            Assert.Equal(typeof(DictionaryImportApplier), Implementation<IDictionaryImportApplier>(services));
        }

        private static Type? Implementation<TService>(IServiceCollection services) =>
            Assert.Single(services, d => d.ServiceType == typeof(TService)).ImplementationType;

        [Fact]
        public void The_openapi_composer_registers_the_package_document()
        {
            var services = new ServiceCollection();
            var builder = new Mock<IUmbracoBuilder>();
            builder.Setup(b => b.Services).Returns(services);

            new UmbracoCommunityDictionaryImportExportApiComposer().Compose(builder.Object);

            Assert.NotEmpty(services);
        }
    }
}
