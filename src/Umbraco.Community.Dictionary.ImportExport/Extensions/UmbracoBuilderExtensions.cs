using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Community.Dictionary.ImportExport.Services;
using Umbraco.Extensions;

namespace Umbraco.Community.Dictionary.ImportExport.Extensions
{
    public static class UmbracoBuilderExtensions
    {
        public static IUmbracoBuilder AddDictionaryImportExport(this IUmbracoBuilder builder)
        {
            builder.Services.AddUnique<IDictionaryCsvExporter, DictionaryCsvExporter>();
            builder.Services.AddUnique<IDictionaryCsvParser, DictionaryCsvParser>();
            builder.Services.AddUnique<IDictionaryImportPlanner, DictionaryImportPlanner>();
            builder.Services.AddUnique<IDictionaryImportApplier, DictionaryImportApplier>();

            return builder;
        }
    }
}
