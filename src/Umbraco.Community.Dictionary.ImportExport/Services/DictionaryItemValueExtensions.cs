using Umbraco.Cms.Core.Models;

namespace Umbraco.Community.Dictionary.ImportExport.Services
{
    internal static class DictionaryItemValueExtensions
    {
        /// <summary>The item's translation for a language, or an empty string when it has none.</summary>
        public static string GetValueOrEmpty(this IDictionaryItem item, string isoCode) =>
            item.Translations.FirstOrDefault(t => string.Equals(t.LanguageIsoCode, isoCode, StringComparison.OrdinalIgnoreCase))?.Value
            ?? string.Empty;
    }
}
