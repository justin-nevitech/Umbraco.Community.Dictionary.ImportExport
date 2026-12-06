using Umbraco.Community.Dictionary.ImportExport.Models;
using static Umbraco.Community.Dictionary.ImportExport.Models.DictionaryImportAction;

namespace Umbraco.Community.Dictionary.ImportExport.Tests
{
    public class DictionaryImportPlannerTests
    {
        private readonly TestSite _site = new("en-US", "fr-FR");

        private static DictionaryImportPlanItem Item(DictionaryImportPlan plan, string key) =>
            plan.Items.Single(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));

        private static string Keys(DictionaryImportPlan plan, params DictionaryImportAction[] actions) =>
            string.Join(",", plan.Items.Where(i => actions.Length == 0 || actions.Contains(i.Action)).Select(i => i.Key));

        // ---- Values ----

        [Fact]
        public async Task New_existing_changed_and_unchanged_items()
        {
            _site.Add("Same", null, "en-US=Same", "fr-FR=Pareil");
            _site.Add("Changed", null, "en-US=Old", "fr-FR=Vieux");

            var plan = await _site.PlanAsync("Key,Parent,en-US,fr-FR\nSame,,Same,Pareil\nChanged,,New,Vieux\nNew,,Hello,\n");

            Assert.Equal(Unchanged, Item(plan, "Same").Action);

            var changed = Item(plan, "Changed");
            Assert.Equal(Update, changed.Action);
            var change = Assert.Single(changed.Changes);
            Assert.Equal(("en-US", "Old", "New"), (change.IsoCode, change.OldValue, change.NewValue));

            var added = Item(plan, "New");
            Assert.Equal(Add, added.Action);
            Assert.Equal(("en-US", "", "Hello"), (Assert.Single(added.Changes).IsoCode, added.Changes[0].OldValue, added.Changes[0].NewValue));
        }

        [Fact]
        public async Task Values_are_compared_exactly()
        {
            _site.Add("Greeting", null, "en-US=Hello");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nGreeting,,hello \n");

            Assert.Equal(Update, Item(plan, "Greeting").Action);
        }

        [Fact]
        public async Task Blank_cell_leaves_the_value_unchanged_by_default()
        {
            _site.Add("Greeting", null, "en-US=Hello", "fr-FR=Bonjour");

            var plan = await _site.PlanAsync("Key,Parent,en-US,fr-FR\nGreeting,,Hello,\n");

            Assert.Equal(Unchanged, Item(plan, "Greeting").Action);
        }

        [Fact]
        public async Task Blank_cell_clears_the_value_when_blank_clears_is_on()
        {
            _site.Add("Greeting", null, "en-US=Hello", "fr-FR=Bonjour");
            _site.Add("AlreadyBlank", null, "en-US=Hi");

            var plan = await _site.PlanAsync("Key,Parent,en-US,fr-FR\nGreeting,,Hello,\nAlreadyBlank,,Hi,\n", blankClears: true);

            var change = Assert.Single(Item(plan, "Greeting").Changes);
            Assert.Equal(("fr-FR", "Bonjour", ""), (change.IsoCode, change.OldValue, change.NewValue));
            Assert.Equal(Unchanged, Item(plan, "AlreadyBlank").Action);
        }

        [Fact]
        public async Task Language_without_a_column_is_untouched()
        {
            _site.Add("Greeting", null, "en-US=Hello", "fr-FR=Bonjour");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nGreeting,,Hello\n", blankClears: true);

            Assert.Equal(Unchanged, Item(plan, "Greeting").Action);
        }

        [Fact]
        public async Task Keys_match_ignoring_case_and_keep_the_site_casing()
        {
            _site.Add("Footer.Title", null, "en-US=Old");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nFOOTER.title,,New\n");

            var item = Assert.Single(plan.Items);
            Assert.Equal(("Footer.Title", Update), (item.Key, item.Action));
        }

        [Fact]
        public async Task Planning_saves_nothing()
        {
            _site.Add("Old");

            await _site.PlanAsync("Key,Parent,en-US\nNew,,Hello\n", deleteMissing: true);

            Assert.Equal(0, _site.Dictionary.SaveCount);
            Assert.Equal("Old", Assert.Single(_site.Dictionary.Items).ItemKey);
        }

        // ---- Hierarchy: adds ----

        [Fact]
        public async Task New_child_under_existing_parent()
        {
            _site.Add("Footer");

            var plan = await _site.PlanAsync("Key,Parent\nFooter,\nFooter.Title,footer\n");

            var item = Item(plan, "Footer.Title");
            Assert.Equal((Add, "Footer"), (item.Action, item.ParentKey));
        }

        [Fact]
        public async Task New_child_under_new_parent_is_ordered_after_the_parent_whatever_the_row_order()
        {
            var plan = await _site.PlanAsync("Key,Parent\nA.B.C,A.B\nA.B,A\nA,\n");

            Assert.Equal("A,A.B,A.B.C", Keys(plan, Add));
            Assert.Equal("A.B", Item(plan, "A.B.C").ParentKey);
        }

        [Fact]
        public async Task Missing_parent_is_an_error_and_cascades_to_new_descendants()
        {
            var plan = await _site.PlanAsync("Key,Parent\nChild,Nowhere\nGrandchild,Child\nGreat,Grandchild\nFine,\n");

            Assert.Equal(Error, Item(plan, "Child").Action);
            Assert.Contains("Nowhere", Item(plan, "Child").Message);
            Assert.Equal(Skipped, Item(plan, "Grandchild").Action);
            Assert.Equal(Skipped, Item(plan, "Great").Action);
            Assert.Equal(Add, Item(plan, "Fine").Action);
        }

        [Fact]
        public async Task Existing_item_moving_under_a_failed_new_item_is_skipped()
        {
            _site.Add("Existing", null, "en-US=Old");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nNewParent,Nowhere,\nExisting,NewParent,New\n");

            Assert.Equal(Error, Item(plan, "NewParent").Action);
            Assert.Equal(Skipped, Item(plan, "Existing").Action);
        }

        [Fact]
        public async Task Existing_child_of_an_existing_failed_item_is_still_planned()
        {
            _site.Add("Parent");
            _site.Add("Child", "Parent", "en-US=Old");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nParent,Nowhere,\nChild,Parent,New\n");

            Assert.Equal(Error, Item(plan, "Parent").Action);
            Assert.Equal(Update, Item(plan, "Child").Action);
        }

        // ---- Hierarchy: moves ----

        [Fact]
        public async Task Move_to_another_parent_with_value_changes()
        {
            _site.Add("A");
            _site.Add("B");
            _site.Add("Item", "A", "en-US=Old");

            var plan = await _site.PlanAsync("Key,Parent,en-US\nA,,\nB,,\nItem,B,New\n");

            var item = Item(plan, "Item");
            Assert.Equal((Move, "B", "A"), (item.Action, item.ParentKey, item.PreviousParentKey));
            Assert.Single(item.Changes);
        }

        [Fact]
        public async Task Move_to_root()
        {
            _site.Add("A");
            _site.Add("Item", "A");

            var plan = await _site.PlanAsync("Key,Parent\nA,\nItem,\n");

            var item = Item(plan, "Item");
            Assert.Equal((Move, null, "A"), (item.Action, item.ParentKey, item.PreviousParentKey));
        }

        [Fact]
        public async Task Move_under_a_new_item_comes_after_the_add()
        {
            _site.Add("Item");

            var plan = await _site.PlanAsync("Key,Parent\nItem,Group\nGroup,\n");

            Assert.Equal("Group,Item", Keys(plan));
            Assert.Equal((Add, Move), (Item(plan, "Group").Action, Item(plan, "Item").Action));
        }

        [Fact]
        public async Task Move_into_own_descendant_is_a_cycle()
        {
            _site.Add("A");
            _site.Add("A.Child", "A");

            var plan = await _site.PlanAsync("Key,Parent\nA,A.Child\n");

            var item = Item(plan, "A");
            Assert.Equal(Error, item.Action);
            Assert.Contains("A → A.Child → A", item.Message);
        }

        [Fact]
        public async Task Swapping_parent_and_child_is_valid_and_ordered()
        {
            _site.Add("A");
            _site.Add("B", "A");

            var plan = await _site.PlanAsync("Key,Parent\nA,B\nB,\n");

            Assert.Equal("B,A", Keys(plan, Move));
        }

        [Fact]
        public async Task Cycle_exposed_by_a_failed_existing_item_is_caught()
        {
            // E fails (missing parent) so it stays under X; X then can't move under E.
            _site.Add("X");
            _site.Add("E", "X");

            var plan = await _site.PlanAsync("Key,Parent\nE,Nowhere\nX,E\n");

            Assert.Equal(Error, Item(plan, "E").Action);
            Assert.Equal(Error, Item(plan, "X").Action);
            Assert.Contains("cycle", Item(plan, "X").Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Cycle_between_new_items_is_an_error_and_cascades()
        {
            var plan = await _site.PlanAsync("Key,Parent\nA,B\nB,A\nC,A\n");

            Assert.Equal(Error, Item(plan, "A").Action);
            Assert.Equal(Error, Item(plan, "B").Action);
            Assert.Equal(Skipped, Item(plan, "C").Action);
        }

        [Fact]
        public async Task Self_parent_is_an_error()
        {
            var plan = await _site.PlanAsync("Key,Parent\nA,a\n");

            Assert.Equal(Error, Assert.Single(plan.Items).Action);
        }

        [Fact]
        public async Task Row_leading_into_a_cycle_of_existing_items_is_still_planned()
        {
            _site.Add("A");
            _site.Add("B", "A");

            // A and B form a cycle and both stay put; C can still be added under A.
            var plan = await _site.PlanAsync("Key,Parent\nA,B\nB,A\nC,A\n");

            Assert.Equal(Error, Item(plan, "A").Action);
            Assert.Equal(Error, Item(plan, "B").Action);
            Assert.Equal(Add, Item(plan, "C").Action);
        }

        // ---- Deletes ----

        [Fact]
        public async Task Items_missing_from_the_file_are_not_listed_when_delete_is_off()
        {
            _site.Add("Keep");
            _site.Add("Missing");

            var plan = await _site.PlanAsync("Key,Parent\nKeep,\n");

            Assert.Equal("Keep", Keys(plan));
        }

        [Fact]
        public async Task Items_missing_from_the_file_are_deleted_deepest_first()
        {
            _site.Add("Keep");
            _site.Add("Gone");
            _site.Add("Gone.Child", "Gone");
            _site.Add("Gone.Child.Grandchild", "Gone.Child");
            _site.Add("Other");

            var plan = await _site.PlanAsync("Key,Parent\nKeep,\n", deleteMissing: true);

            Assert.Equal("Gone.Child.Grandchild,Gone.Child,Gone,Other", Keys(plan, Delete));
            Assert.Equal(Delete, plan.Items[^1].Action);
        }

        [Fact]
        public async Task Item_with_a_descendant_in_the_file_is_not_deleted()
        {
            _site.Add("Group");
            _site.Add("Group.Sub", "Group");
            _site.Add("Group.Sub.Leaf", "Group.Sub");

            var plan = await _site.PlanAsync("Key,Parent\nGroup.Sub.Leaf,Group.Sub\n", deleteMissing: true);

            Assert.Equal(Skipped, Item(plan, "Group").Action);
            Assert.Equal(Skipped, Item(plan, "Group.Sub").Action);
            Assert.Empty(Keys(plan, Delete));
        }

        [Fact]
        public async Task Item_that_a_new_row_is_added_under_is_not_deleted()
        {
            _site.Add("Group");

            var plan = await _site.PlanAsync("Key,Parent\nGroup.New,Group\n", deleteMissing: true);

            Assert.Equal(Skipped, Item(plan, "Group").Action);
            Assert.Equal(Add, Item(plan, "Group.New").Action);
        }

        [Fact]
        public async Task Item_whose_child_moves_out_is_still_kept()
        {
            // Deleting Old after the move would be safe, but if the move failed it would delete Child too.
            _site.Add("Old");
            _site.Add("Child", "Old");

            var plan = await _site.PlanAsync("Key,Parent\nChild,\n", deleteMissing: true);

            Assert.Equal(Skipped, Item(plan, "Old").Action);
            Assert.Equal(Move, Item(plan, "Child").Action);
        }

        [Fact]
        public async Task Empty_file_with_delete_on_deletes_everything()
        {
            _site.Add("A");
            _site.Add("B", "A");

            var plan = await _site.PlanAsync("Key,Parent\n", deleteMissing: true);

            Assert.Equal("B,A", Keys(plan, Delete));
        }

        // ---- Site data the planner can't match or trust ----

        [Fact]
        public async Task Keys_matching_more_than_one_site_item_are_errors()
        {
            _site.Add("Dup");
            _site.Add("DUP");

            var plan = await _site.PlanAsync("Key,Parent\ndup,\nChild,dup\n");

            Assert.Equal(Error, Item(plan, "dup").Action);
            Assert.Contains("More than one item", Item(plan, "dup").Message);
            Assert.Equal(Error, Item(plan, "Child").Action);
            Assert.Contains("parent's key", Item(plan, "Child").Message);
        }

        [Fact]
        public async Task A_cycle_in_the_site_data_fails_fast_instead_of_looping()
        {
            var a = _site.Add("A");
            var b = _site.Add("B", "A");
            a.ParentId = b.Key; // corrupt: A and B are each other's parent

            await Assert.ThrowsAsync<InvalidOperationException>(() => _site.PlanAsync("Key,Parent\nC,A\n"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => _site.PlanAsync("Key,Parent\n", deleteMissing: true));
        }
    }
}
