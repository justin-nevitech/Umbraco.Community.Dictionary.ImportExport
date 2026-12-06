using System.Text;
using Umbraco.Community.Dictionary.ImportExport.Models;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    public class DictionaryCsvExporterTests
    {
        [Fact]
        public async Task Starts_with_a_utf8_bom()
        {
            var site = new TestSite();
            using var stream = new MemoryStream();

            await site.Exporter.ExportAsync(stream);

            Assert.Equal(Encoding.UTF8.Preamble.ToArray(), stream.ToArray().Take(3).ToArray());
        }

        [Fact]
        public async Task Header_is_key_parent_default_language_then_others_alphabetically()
        {
            var site = new TestSite("fr-FR", "en-GB", "de-DE");

            var csv = await site.ExportAsync();

            Assert.StartsWith("﻿Key,Parent,fr-FR,de-DE,en-GB\r\n", csv);
        }

        [Fact]
        public async Task Rows_are_parent_before_children_and_siblings_by_key()
        {
            var site = new TestSite("en-US");
            site.Add("Zeta");
            site.Add("Alpha");
            site.Add("Alpha.Child2", "Alpha");
            site.Add("Alpha.Child1", "Alpha");
            site.Add("Alpha.Child1.Grandchild", "Alpha.Child1");

            var lines = (await site.ExportAsync()).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(
                ["Key,Parent,en-US", "Alpha,,", "Alpha.Child1,Alpha,", "Alpha.Child1.Grandchild,Alpha.Child1,", "Alpha.Child2,Alpha,", "Zeta,,"],
                lines);
        }

        [Fact]
        public async Task Values_are_quoted_only_when_needed_and_written_verbatim()
        {
            var site = new TestSite("en-US", "fr-FR");
            site.Add("Plain", null, "en-US=Hello", "fr-FR=Bonjour");
            site.Add("Special", null, "en-US=a, \"b\"\nc", "fr-FR==SUM(A1) ");

            var csv = await site.ExportAsync();

            Assert.Contains("\r\nPlain,,Hello,Bonjour\r\n", csv);
            Assert.Contains("\r\nSpecial,,\"a, \"\"b\"\"\nc\",\"=SUM(A1) \"\r\n", csv);
        }

        [Fact]
        public async Task Missing_translations_are_blank()
        {
            var site = new TestSite("en-US", "fr-FR");
            site.Add("OnlyEnglish", null, "en-US=Hi");

            var csv = await site.ExportAsync();

            Assert.Contains("\r\nOnlyEnglish,,Hi,\r\n", csv);
        }

        [Fact]
        public async Task Round_trip_reports_no_changes()
        {
            var site = new TestSite();
            site.Add("Footer", null, "en-US=Footer", "fr-FR=Pied de page", "de-DE=Fußzeile");
            site.Add("Footer.Copyright", "Footer", "en-US=© 2026, \"Nevitech\"", "fr-FR=© 2026", "de-DE=");
            site.Add("Footer.Copyright.Line", "Footer.Copyright", "en-US=Line 1\nLine 2", "fr-FR=Ligne 1\r\nLigne 2");
            site.Add("Emoji", null, "en-US=🎉 Party", "de-DE=  leading and trailing  ");
            site.Add("Empty");

            var plan = await site.PlanAsync(await site.ExportAsync(), deleteMissing: true, blankClears: true);

            Assert.Equal(5, plan.Items.Count);
            Assert.All(plan.Items, i => Assert.Equal(DictionaryImportAction.Unchanged, i.Action));
        }
    }
}
