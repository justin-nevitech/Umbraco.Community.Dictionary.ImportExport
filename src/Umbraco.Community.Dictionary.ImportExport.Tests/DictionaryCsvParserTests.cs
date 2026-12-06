using System.Text;
using Umbraco.Community.Dictionary.ImportExport.Models;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    public class DictionaryCsvParserTests
    {
        private readonly TestSite _site = new("en-US", "fr-FR", "de-DE");

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Reads_utf8_with_or_without_bom(bool bom)
        {
            var result = await _site.ParseAsync("Key,Parent,fr-FR\r\nGreeting,,Café\r\n", bom);

            Assert.True(result.Success);
            Assert.Equal("Café", Assert.Single(result.Document!.Rows).Values["fr-FR"]);
        }

        [Fact]
        public async Task Detects_semicolon_delimiter()
        {
            var result = await _site.ParseAsync("Key;Parent;en-US;fr-FR\nGreeting;;Hello, world;Bonjour\n");

            Assert.True(result.Success);
            var row = Assert.Single(result.Document!.Rows);
            Assert.Equal("Hello, world", row.Values["en-US"]);
            Assert.Equal("Bonjour", row.Values["fr-FR"]);
        }

        [Fact]
        public async Task Columns_are_matched_by_name_in_any_order()
        {
            var result = await _site.ParseAsync("de-DE,Key,en-US,Parent\nHallo,Greeting,Hello,Root\n");

            Assert.True(result.Success);
            var row = Assert.Single(result.Document!.Rows);
            Assert.Equal(("Greeting", "Root", "Hello", "Hallo"), (row.Key, row.Parent, row.Values["en-US"], row.Values["de-DE"]));
            Assert.Equal(["de-DE", "en-US"], result.Document.LanguageIsoCodes);
        }

        [Fact]
        public async Task Language_headers_are_case_insensitive_and_use_the_site_casing()
        {
            var result = await _site.ParseAsync("KEY,parent,EN-us\nGreeting,,Hello\n");

            Assert.True(result.Success);
            Assert.Equal(["en-US"], result.Document!.LanguageIsoCodes);
            Assert.Equal("Hello", result.Document.Rows[0].Values["en-US"]);
        }

        [Fact]
        public async Task Missing_language_columns_are_allowed()
        {
            var result = await _site.ParseAsync("Key,Parent\nGreeting,\n");

            Assert.True(result.Success);
            Assert.Empty(result.Document!.LanguageIsoCodes);
        }

        [Fact]
        public async Task Unknown_language_header_rejects_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US,es-ES\nGreeting,,Hello,Hola\n");

            var error = Assert.Single(result.Errors);
            Assert.Equal(DictionaryCsvErrorCode.UnknownLanguageHeader, error.Code);
            Assert.Contains("es-ES", error.Message);
            Assert.Null(result.Document);
        }

        [Theory]
        [InlineData("Parent,en-US\n,Hello\n", DictionaryCsvErrorCode.MissingKeyHeader)]
        [InlineData("Key,en-US\nGreeting,Hello\n", DictionaryCsvErrorCode.MissingParentHeader)]
        [InlineData("Key,Parent,en-US,EN-US\nGreeting,,Hello,Hi\n", DictionaryCsvErrorCode.DuplicateHeader)]
        public async Task Header_problems_reject_the_file(string csv, DictionaryCsvErrorCode code)
        {
            var result = await _site.ParseAsync(csv);

            Assert.False(result.Success);
            Assert.Equal(code, Assert.Single(result.Errors).Code);
        }

        [Fact]
        public async Task Duplicate_keys_ignoring_case_reject_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent\nGreeting,\nother,\nGREETING,\n");

            var error = Assert.Single(result.Errors);
            Assert.Equal(DictionaryCsvErrorCode.DuplicateKey, error.Code);
            Assert.Equal(4, error.Row);
            Assert.Contains("rows 2 and 4", error.Message);
        }

        [Fact]
        public async Task Blank_lines_are_ignored_and_row_numbers_match_the_spreadsheet()
        {
            var result = await _site.ParseAsync("Key,Parent\n\nFirst,\n,\n\"Multi\nline\",\nLast,\n");

            Assert.True(result.Success);
            Assert.Equal([("First", 3), ("Multi\nline", 5), ("Last", 6)], result.Document!.Rows.Select(r => (r.Key, r.Row)));
        }

        [Fact]
        public async Task Values_are_kept_verbatim_and_keys_trimmed()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\n  Greeting  , Root ,\"  spaced \"\"quoted\"\"\r\nnext line  \"\n");

            var row = Assert.Single(result.Document!.Rows);
            Assert.Equal("Greeting", row.Key);
            Assert.Equal("Root", row.Parent);
            Assert.Equal("  spaced \"quoted\"\r\nnext line  ", row.Values["en-US"]);
        }

        [Fact]
        public async Task Blank_cells_are_empty_strings_and_short_rows_are_padded()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US,fr-FR\nGreeting,,,\nShort,\n");

            Assert.True(result.Success);
            Assert.All(result.Document!.Rows, r => Assert.Equal(("", ""), (r.Values["en-US"], r.Values["fr-FR"])));
            Assert.All(result.Document.Rows, r => Assert.Null(r.Parent));
        }

        [Fact]
        public async Task Row_without_a_key_rejects_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\n,,Orphan value\n");

            var error = Assert.Single(result.Errors);
            Assert.Equal((DictionaryCsvErrorCode.MissingKey, 2), (error.Code, error.Row));
        }

        [Fact]
        public async Task Extra_values_beyond_the_header_reject_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\nGreeting,,Hello, world\n");

            var error = Assert.Single(result.Errors);
            Assert.Equal((DictionaryCsvErrorCode.MalformedCsv, 2), (error.Code, error.Row));
        }

        [Fact]
        public async Task Unterminated_quote_rejects_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\nGreeting,,\"Hello\nNext,,Value\n");

            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Code == DictionaryCsvErrorCode.MalformedCsv);
        }

        [Fact]
        public async Task Stray_quote_rejects_the_file()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\nGreeting,,Say \"hi\" now\n");

            Assert.False(result.Success);
            Assert.Contains(result.Errors, e => e.Code == DictionaryCsvErrorCode.MalformedCsv);
        }

        [Fact]
        public async Task Non_utf8_file_is_rejected()
        {
            var latin1 = Encoding.Latin1.GetBytes("Key,Parent,fr-FR\nGreeting,,Café\n");

            var result = await _site.Parser.ParseAsync(new MemoryStream(latin1), _site.IsoCodes);

            Assert.Equal(DictionaryCsvErrorCode.InvalidEncoding, Assert.Single(result.Errors).Code);
        }

        [Theory]
        [InlineData("")]
        [InlineData("\r\n \r\n")]
        public async Task Empty_file_is_rejected(string csv)
        {
            var result = await _site.ParseAsync(csv);

            Assert.Equal(DictionaryCsvErrorCode.EmptyFile, Assert.Single(result.Errors).Code);
        }

        [Fact]
        public async Task Header_only_file_has_no_rows()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\r\n");

            Assert.True(result.Success);
            Assert.Empty(result.Document!.Rows);
        }

        [Fact]
        public async Task File_over_the_size_limit_is_rejected()
        {
            var bytes = new byte[Constants.MaxFileSizeBytes + 1];

            var result = await _site.Parser.ParseAsync(new MemoryStream(bytes), _site.IsoCodes);

            Assert.Equal(DictionaryCsvErrorCode.FileTooLarge, Assert.Single(result.Errors).Code);
        }

        [Fact]
        public async Task File_over_the_row_limit_is_rejected()
        {
            var csv = new StringBuilder("Key,Parent\n");
            for (var i = 0; i <= Constants.MaxRows; i++)
            {
                csv.Append("Item").Append(i).Append(",\n");
            }

            var result = await _site.ParseAsync(csv.ToString());

            Assert.Equal(DictionaryCsvErrorCode.TooManyRows, Assert.Single(result.Errors).Code);
        }

        [Fact]
        public async Task Quoted_headers_are_allowed()
        {
            var result = await _site.ParseAsync("\"Key\";\"Parent\";\"en-US\"\n\"Greeting\";;\"Hello, world\"\n");

            Assert.True(result.Success);
            Assert.Equal("Hello, world", result.Document!.Rows[0].Values["en-US"]);
        }

        [Fact]
        public async Task Empty_columns_without_a_header_are_ignored()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US,\nGreeting,,Hello,\n");

            Assert.True(result.Success);
        }

        [Fact]
        public async Task Values_in_a_column_without_a_header_reject_the_file_once()
        {
            var result = await _site.ParseAsync("Key,Parent,,en-US\nA,,stray,Hello\nB,,stray,Hi\n");

            var error = Assert.Single(result.Errors);
            Assert.Equal((DictionaryCsvErrorCode.MissingHeader, 2), (error.Code, error.Row));
            Assert.Contains("Column 3", error.Message);
        }

        [Fact]
        public async Task Errors_beyond_the_limit_are_summarised()
        {
            var csv = new StringBuilder("Key,Parent,en-US\n");
            for (var i = 0; i < Constants.MaxReportedErrors + 10; i++)
            {
                csv.Append(",,no key\n");
            }

            var result = await _site.ParseAsync(csv.ToString());

            Assert.Equal(Constants.MaxReportedErrors + 1, result.Errors.Count);
            Assert.All(result.Errors.SkipLast(1), e => Assert.Equal(DictionaryCsvErrorCode.MissingKey, e.Code));
            Assert.Equal(DictionaryCsvErrorCode.TooManyErrors, result.Errors[^1].Code);
            Assert.Contains("10 more", result.Errors[^1].Message);
        }

        [Fact]
        public async Task Blank_cells_beyond_the_header_are_ignored()
        {
            var result = await _site.ParseAsync("Key,Parent,en-US\nGreeting,,Hello,, \n");

            Assert.True(result.Success);
            Assert.Equal("Hello", Assert.Single(result.Document!.Rows).Values["en-US"]);
        }
    }
}
