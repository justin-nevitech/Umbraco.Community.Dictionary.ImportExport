using Umbraco.Cms.Api.Common.OpenApi;
using Umbraco.Cms.Api.Management.OpenApi;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;

namespace Umbraco.Community.Dictionary.ImportExport.Composers
{
    // Umbraco 18 and 19 variants: Swashbuckle was replaced by Microsoft.AspNetCore.OpenApi, so the package's own
    // Swagger document is registered through Umbraco's AddBackOfficeOpenApiDocument. The Umbraco 17 variant
    // lives in the .v17 project; this file is duplicated in .v18 and .v19; everything else is shared.
    public class UmbracoCommunityDictionaryImportExportApiComposer : IComposer
    {
        public void Compose(IUmbracoBuilder builder)
        {
            builder.AddBackOfficeOpenApiDocument(Constants.ApiName, document => document
                .WithTitle("Dictionary Import/Export Backoffice API")
                .WithBackOfficeAuthentication());
        }
    }
}
