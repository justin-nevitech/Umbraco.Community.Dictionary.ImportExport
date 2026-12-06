using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Community.Dictionary.ImportExport.Models;
using static Umbraco.Community.Dictionary.ImportExport.Models.DictionaryImportAction;
using static Umbraco.Community.Dictionary.ImportExport.Models.DictionaryImportApplyStatus;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    public class DictionaryImportApplierTests
    {
        private readonly TestSite _site = new("en-US", "fr-FR");

        private Task<IReadOnlyList<DictionaryImportApplyResult>> ApplyAsync(params DictionaryImportApplyItem[] items) =>
            _site.Applier.ApplyAsync(items, TestSite.UserKey);

        private static DictionaryImportApplyItem Change(DictionaryImportAction action, string key, string? parent = null, params (string Iso, string Value)[] values) =>
            new() { Key = key, Action = action, ParentKey = parent, Values = values.ToDictionary(v => v.Iso, v => v.Value) };

        [Fact]
        public async Task Importing_a_file_then_planning_it_again_reports_no_changes()
        {
            _site.Add("Footer", null, "en-US=Footer");
            _site.Add("Footer.Old", "Footer", "en-US=Remove me");
            _site.Add("Header", null, "en-US=Header");
            _site.Add("Header.Title", "Header", "en-US=Old title", "fr-FR=Ancien titre");
            const string csv = "Key,Parent,en-US,fr-FR\n" +
                "Footer,,Footer,Pied de page\n" +
                "Header,,Header,En-tête\n" +
                "Header.Title,Footer,New title,\n" +
                "Nav,,Navigation,\n" +
                "Nav.Main,Nav,Main,Principal\n" +
                "Nav.Main.Home,Nav.Main,Home,Accueil\n";

            var (_, results) = await _site.ImportAsync(csv, deleteMissing: true, blankClears: true);

            Assert.All(results, r => Assert.Equal(Succeeded, r.Status));
            Assert.Equal("Footer", _site.ParentOf("Header.Title"));
            Assert.Equal("", _site.Get("Header.Title").Translations.Single(t => t.LanguageIsoCode == "fr-FR").Value);
            Assert.Equal("Nav.Main", _site.ParentOf("Nav.Main.Home"));
            Assert.DoesNotContain(_site.Dictionary.Items, i => i.ItemKey == "Footer.Old");

            var replan = await _site.PlanAsync(csv, deleteMissing: true, blankClears: true);
            Assert.All(replan.Items, i => Assert.Equal(Unchanged, i.Action));
        }

        [Fact]
        public async Task Swapping_parent_and_child_applies_in_plan_order()
        {
            _site.Add("A");
            _site.Add("B", "A");

            var (_, results) = await _site.ImportAsync("Key,Parent\nA,B\nB,\n");

            Assert.All(results, r => Assert.Equal(Succeeded, r.Status));
            Assert.Equal((null, "B"), (_site.ParentOf("B"), _site.ParentOf("A")));
        }

        [Fact]
        public async Task One_failure_does_not_stop_the_rest()
        {
            _site.Dictionary.FailingKeys["Bad"] = Umbraco.Cms.Core.Services.OperationStatus.DictionaryItemOperationStatus.CancelledByNotification;

            var results = await ApplyAsync(Change(Add, "Good1"), Change(Add, "Bad"), Change(Add, "Good2"));

            Assert.Equal([Succeeded, Failed, Succeeded], results.Select(r => r.Status));
            Assert.Contains("cancelled", results[1].Message);
            Assert.Equal(["Good1", "Good2"], _site.Dictionary.Items.Select(i => i.ItemKey));
        }

        [Fact]
        public async Task Unknown_language_fails_only_that_item()
        {
            var results = await ApplyAsync(Change(Add, "Item", null, ("en-US", "Hi")), Change(Update, "Item", null, ("xx-XX", "Boom")));

            Assert.Equal([Succeeded, Failed], results.Select(r => r.Status));
            Assert.Contains("xx-XX", results[1].Message);
        }

        [Fact]
        public async Task Add_sets_non_blank_values_under_the_parent()
        {
            _site.Add("Group");

            var results = await ApplyAsync(Change(Add, "Group.Item", "Group", ("en-US", "Hello"), ("fr-FR", "")));

            Assert.Equal(Succeeded, Assert.Single(results).Status);
            var item = _site.Get("Group.Item");
            Assert.Equal("Group", _site.ParentOf("Group.Item"));
            Assert.Equal("Hello", Assert.Single(item.Translations).Value);
        }

        [Fact]
        public async Task Add_fails_when_the_key_already_exists_or_the_parent_is_missing()
        {
            _site.Add("Existing");

            var results = await ApplyAsync(Change(Add, "existing"), Change(Add, "Orphan", "Nowhere"));

            Assert.All(results, r => Assert.Equal(Failed, r.Status));
            Assert.Single(_site.Dictionary.Items);
        }

        [Fact]
        public async Task Update_fails_when_the_item_has_gone()
        {
            var results = await ApplyAsync(Change(Update, "Gone", null, ("en-US", "Hi")));

            Assert.Equal(Failed, Assert.Single(results).Status);
        }

        [Fact]
        public async Task Move_into_own_descendant_fails_without_saving_values()
        {
            _site.Add("A", null, "en-US=Old");
            _site.Add("A.Child", "A");

            var results = await ApplyAsync(Change(Move, "A", "A.Child", ("en-US", "New")));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Equal((null, "Old"), (_site.ParentOf("A"), _site.Get("A").Translations.Single().Value));
            Assert.Equal(0, _site.Dictionary.SaveCount);
        }

        [Fact]
        public async Task Delete_of_an_item_already_gone_is_skipped()
        {
            _site.Add("Parent");
            _site.Add("Child", "Parent");

            // Deleting the parent first removes the child with it.
            var results = await ApplyAsync(Change(Delete, "Parent"), Change(Delete, "Child"));

            Assert.Equal([Succeeded, DictionaryImportApplyStatus.Skipped], results.Select(r => r.Status));
            Assert.Empty(_site.Dictionary.Items);
        }

        [Theory]
        [InlineData(Unchanged)]
        [InlineData(DictionaryImportAction.Skipped)]
        [InlineData(Error)]
        public async Task Non_actionable_items_fail(DictionaryImportAction action)
        {
            _site.Add("Item");

            var results = await ApplyAsync(Change(action, "Item"));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Equal(0, _site.Dictionary.SaveCount);
        }

        [Fact]
        public async Task An_exception_fails_only_that_item()
        {
            _site.Dictionary.ThrowingKeys.Add("Boom");

            var results = await ApplyAsync(Change(Add, "Boom"), Change(Add, "Fine"));

            Assert.Equal([Failed, Succeeded], results.Select(r => r.Status));
            Assert.StartsWith("Unexpected error", results[0].Message);
        }

        [Fact]
        public async Task Add_with_an_unknown_language_fails_without_saving()
        {
            var results = await ApplyAsync(Change(Add, "Item", null, ("xx-XX", "Hi")));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Contains("xx-XX", results[0].Message);
            Assert.Empty(_site.Dictionary.Items);
        }

        [Fact]
        public async Task Move_to_a_missing_parent_fails()
        {
            _site.Add("Item");

            var results = await ApplyAsync(Change(Move, "Item", "Nowhere"));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Contains("Nowhere", results[0].Message);
        }

        [Fact]
        public async Task Move_to_the_current_parent_saves_nothing()
        {
            _site.Add("Group");
            _site.Add("Item", "Group");

            var results = await ApplyAsync(Change(Move, "Item", "Group"));

            Assert.Equal(Succeeded, Assert.Single(results).Status);
            Assert.Equal(0, _site.Dictionary.SaveCount);
        }

        [Fact]
        public async Task Failed_update_is_reported()
        {
            _site.Add("Item", null, "en-US=Old");
            _site.Dictionary.FailingKeys["Item"] = DictionaryItemOperationStatus.CancelledByNotification;

            var results = await ApplyAsync(Change(Update, "Item", null, ("en-US", "New")));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Contains("cancelled", results[0].Message);
        }

        [Fact]
        public async Task Failed_move_says_whether_the_values_were_saved()
        {
            _site.Add("Group");
            _site.Add("WithValues", null, "en-US=Old");
            _site.Add("WithoutValues");
            _site.Dictionary.FailingMoveKeys.UnionWith(["WithValues", "WithoutValues"]);

            var results = await ApplyAsync(
                Change(Move, "WithValues", "Group", ("en-US", "New")),
                Change(Move, "WithoutValues", "Group"));

            Assert.All(results, r => Assert.Equal(Failed, r.Status));
            Assert.StartsWith("The values were saved but the move failed", results[0].Message);
            Assert.Equal("The parent isn't valid for this item.", results[1].Message);
            Assert.Equal("New", _site.Get("WithValues").Translations.Single().Value);
            Assert.Null(_site.ParentOf("WithValues"));
        }

        [Fact]
        public async Task Failed_delete_is_reported()
        {
            _site.Add("Item");
            _site.Dictionary.FailingKeys["Item"] = DictionaryItemOperationStatus.CancelledByNotification;

            var results = await ApplyAsync(Change(Delete, "Item"));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Single(_site.Dictionary.Items);
        }

        [Theory]
        [InlineData(DictionaryItemOperationStatus.CancelledByNotification, "cancelled by a notification handler")]
        [InlineData(DictionaryItemOperationStatus.DuplicateItemKey, "already exists")]
        [InlineData(DictionaryItemOperationStatus.DuplicateKey, "already exists")]
        [InlineData(DictionaryItemOperationStatus.ItemNotFound, "The item wasn't found")]
        [InlineData(DictionaryItemOperationStatus.ParentNotFound, "The parent wasn't found")]
        [InlineData(DictionaryItemOperationStatus.InvalidParent, "The parent isn't valid")]
        [InlineData(DictionaryItemOperationStatus.InvalidId, "id isn't valid")]
        [InlineData((DictionaryItemOperationStatus)99, "Umbraco reported 99")]
        public async Task Umbraco_statuses_are_described(DictionaryItemOperationStatus status, string expected)
        {
            _site.Dictionary.FailingKeys["Item"] = status;

            var results = await ApplyAsync(Change(Add, "Item"));

            Assert.Equal(Failed, Assert.Single(results).Status);
            Assert.Contains(expected, results[0].Message);
        }
    }
}
