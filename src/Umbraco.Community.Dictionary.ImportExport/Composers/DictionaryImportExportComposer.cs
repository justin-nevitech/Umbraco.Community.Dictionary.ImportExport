using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Community.Dictionary.ImportExport.Extensions;

namespace Umbraco.Community.Dictionary.ImportExport.Composers
{
    /// <summary>
    /// Registers the dictionary import/export services.
    /// </summary>
    public class DictionaryImportExportComposer : IComposer
    {
        public void Compose(IUmbracoBuilder builder) => builder.AddDictionaryImportExport();
    }
}
