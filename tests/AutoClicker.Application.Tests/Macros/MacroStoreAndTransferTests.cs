using AutoClicker.Application.Macros;
using AutoClicker.Core.Automation;
using AutoClicker.Core.Macros;

namespace AutoClicker.Application.Tests.Macros;

public sealed class MacroStoreAndTransferTests
{
    private static MacroDocument SampleDoc(string name = "Alpha") => new()
    {
        Name = name,
        Actions =
        [
            new MacroAction { Type = MacroActionType.MouseClick, Button = MouseButton.Left, Position = new ScreenPoint(10, 20), DelayBefore = TimeSpan.FromMilliseconds(50), Duration = TimeSpan.FromMilliseconds(15) }
        ]
    };

    [Fact]
    public void Store_preserves_stable_id_on_save_and_rename_and_creates_new_id_on_save_as_and_duplicate()
    {
        var store = new InMemoryMacroStore();
        var created = store.Create(SampleDoc("First"));
        var second = store.Create(SampleDoc("Second"));

        var renamed = store.Rename(created.Id, "First Renamed");
        Assert.Equal(created.Id, renamed.Id);
        Assert.Equal("First Renamed", renamed.Document.Name);

        var editedDoc = new MacroDocument
        {
            Name = "First Renamed",
            CreatedUtc = renamed.Document.CreatedUtc,
            Actions =
            [
                .. renamed.Document.Actions,
                new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(100) }
            ]
        };
        var saved = store.Save(new StoredMacro(created.Id, editedDoc, DateTimeOffset.UtcNow));
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(2, store.Load(created.Id)!.Document.Actions.Count);
        Assert.Single(store.Load(second.Id)!.Document.Actions);

        var savedAs = store.SaveAs(created.Id, "First Copy");
        Assert.NotEqual(created.Id, savedAs.Id);
        Assert.Equal(2, savedAs.Document.Actions.Count);

        var duplicated = store.Duplicate(created.Id);
        Assert.NotEqual(created.Id, duplicated.Id);
        Assert.NotEqual(savedAs.Id, duplicated.Id);

        Assert.Equal(3, store.ListSummaries("first").Count);
        Assert.True(store.ExistsByName("First Renamed"));
        Assert.False(store.ExistsByName("First Renamed", excludeId: created.Id));

        Assert.True(store.Delete(second.Id));
        Assert.Null(store.Load(second.Id));
    }

    [Fact]
    public void Transfer_exports_and_imports_v1_json_and_rejects_invalid_documents()
    {
        var transfer = new MacroTransferService();
        var doc = SampleDoc("Exported");

        var json = transfer.ExportJson(doc);
        var imported = transfer.ParseAndValidateImport(json);

        Assert.Equal("Exported", imported.Name);
        Assert.Equal(doc.Actions, imported.Actions);

        Assert.Throws<MacroFormatException>(() => transfer.ParseAndValidateImport("{bad json"));
        Assert.Throws<MacroFormatException>(() => transfer.ParseAndValidateImport(MacroSerializer.Serialize(new MacroDocument { Name = "Empty" })));
    }
}
