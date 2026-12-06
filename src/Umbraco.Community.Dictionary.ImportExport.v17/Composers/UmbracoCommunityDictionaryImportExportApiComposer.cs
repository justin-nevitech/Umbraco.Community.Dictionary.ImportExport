using Asp.Versioning;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Umbraco.Cms.Api.Common.OpenApi;
using Umbraco.Cms.Api.Management.OpenApi;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;

namespace Umbraco.Community.Dictionary.ImportExport.Composers
{
    // Umbraco 17 variant: registers the package's own Swagger document with Swashbuckle. Umbraco 18 replaced
    // Swashbuckle with Microsoft.AspNetCore.OpenApi, so the .v18 project has its own version of this composer;
    // everything else is shared.
    // https://docs.umbraco.com/umbraco-cms/tutorials/creating-a-backoffice-api/adding-a-custom-swagger-document
    public class UmbracoCommunityDictionaryImportExportApiComposer : IComposer
    {
        public void Compose(IUmbracoBuilder builder)
        {
            builder.Services.AddSingleton<IOperationIdHandler, CustomOperationHandler>();

            builder.Services.Configure<SwaggerGenOptions>(opt =>
            {
                // The document the TypeScript client is generated from (Client: npm run generate-client).
                opt.SwaggerDoc(Constants.ApiName, new OpenApiInfo
                {
                    Title = "Dictionary Import/Export Backoffice API",
                    Version = "1.0",
                });

                // Back-office authentication for the document's operations.
                opt.OperationFilter<UmbracoCommunityDictionaryImportExportOperationSecurityFilter>();
            });
        }

        public class UmbracoCommunityDictionaryImportExportOperationSecurityFilter : BackOfficeSecurityRequirementsOperationFilterBase
        {
            protected override string ApiName => Constants.ApiName;
        }

        // Gives the package's operations Management API style ids (GetExport, PostAnalyse, ...), so the
        // generated TypeScript client gets readable function names.
        // https://docs.umbraco.com/umbraco-cms/tutorials/creating-a-backoffice-api/umbraco-schema-and-operation-ids#operation-ids
        public class CustomOperationHandler : OperationIdHandler
        {
            public CustomOperationHandler(IOptions<ApiVersioningOptions> apiVersioningOptions) : base(apiVersioningOptions)
            {
            }

            protected override bool CanHandle(ApiDescription apiDescription, ControllerActionDescriptor controllerActionDescriptor)
            {
                return controllerActionDescriptor.ControllerTypeInfo.Namespace?.StartsWith("Umbraco.Community.Dictionary.ImportExport.Controllers", comparisonType: StringComparison.InvariantCultureIgnoreCase) is true;
            }
        }
    }
}
