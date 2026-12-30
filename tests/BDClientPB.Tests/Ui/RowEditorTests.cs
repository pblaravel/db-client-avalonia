using BDClientPB.Core.Sql;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

public sealed class RowEditorTests : IDisposable
{
    private readonly Workbench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Only_changed_columns_are_saved()
    {
        var tab = await OpenRowAsync();
        Assert.Equal("id = 2", tab.Editor.Caption);
        Assert.False(tab.Editor.SaveCommand.CanExecute(null));

        Field(tab, "name").Text = "Мария";
        await tab.Editor.SaveCommand.ExecuteAsync(null);

        var (changes, key) = Assert.Single(_bench.Database.Updates);
        Assert.Equal([new ColumnValue(FakeDatabase.Name, "Мария")], changes);
        Assert.Equal([new ColumnValue(FakeDatabase.Id, "2")], key);
        Assert.Equal("Мария", tab.Grid.Rows[1].Values[1]);
        Assert.Equal("Строка сохранена: id = 2", _bench.Main.StatusText);
        Assert.True(tab.Editor.IsOpen);
        Assert.False(tab.HasUnsavedChanges);
    }

    [Fact]
    public async Task Server_error_keeps_the_form_and_marks_the_field()
    {
        var tab = await OpenRowAsync();
        RowFieldViewModel? focused = null;
        tab.Editor.FocusRequested += field => focused = field;
        Field(tab, "age").Text = "старый";
        _bench.Database.Failure = FakeDatabase.Error("22P02", "invalid input syntax for type integer", "age");

        await tab.Editor.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Значение не подходит под тип колонки", tab.Editor.Error);
        Assert.True(tab.Editor.IsOpen);
        Assert.Equal("старый", Field(tab, "age").Text);
        Assert.True(Field(tab, "age").HasError);
        Assert.Same(Field(tab, "age"), focused);

        Field(tab, "age").Text = "41";
        Assert.False(Field(tab, "age").HasError);
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Null(tab.Editor.Error);
        Assert.Equal("41", _bench.Database.Rows[1][2]);
    }

    [Fact]
    public async Task Row_deleted_by_someone_else_is_reported()
    {
        var tab = await OpenRowAsync();
        _bench.Database.Rows.RemoveAt(1);
        Field(tab, "name").Text = "Мария";

        await tab.Editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(tab.Editor.Error);
        Assert.True(tab.HasUnsavedChanges);
    }

    [Fact]
    public async Task New_row_leaves_defaults_to_the_server_and_is_selected()
    {
        _bench.Database.AddUsers(2);
        var tab = await _bench.OpenTableAsync();
        await tab.AddRowCommand.ExecuteAsync(null);
        Assert.Equal([FieldState.Default, FieldState.Missing, FieldState.Null], tab.Editor.Fields.Select(field => field.State));
        Assert.Equal(["следующий номер", "обязательное поле", "NULL"], tab.Editor.Fields.Select(field => field.Placeholder));

        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Заполните обязательные поля: name", tab.Editor.Error);
        Assert.Empty(_bench.Database.Inserts);

        Field(tab, "name").Text = "Анна";
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal([new ColumnValue(FakeDatabase.Name, "Анна")], Assert.Single(_bench.Database.Inserts));
        Assert.Equal("3", Assert.Single(tab.Grid.SelectedRows).Values[0]);
        Assert.Equal("1–3 из 3", tab.RangeText);
        Assert.Equal("Строка добавлена: id = 3", _bench.Main.StatusText);
        Assert.Equal("id = 3", tab.Editor.Caption);
        Assert.False(tab.HasUnsavedChanges);
    }

    [Fact]
    public async Task Empty_text_and_null_are_different_values()
    {
        _bench.Database.Columns = [FakeDatabase.Id, FakeDatabase.Name, new ColumnRef("note", "text", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0)];
        _bench.Database.Rows.Add(["1", "Анна", "текст"]);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = tab.Grid.Rows;
        await tab.OpenRowCommand.ExecuteAsync(null);

        Field(tab, "note").Text = "";
        Assert.Equal(("", "пустая строка"), (Field(tab, "note").Value, Field(tab, "note").Placeholder));
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal("", _bench.Database.Rows[0][2]);

        Field(tab, "note").SetNullCommand.Execute(null);
        Assert.True(tab.Editor.IsDirty);
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Null(_bench.Database.Rows[0][2]);

        await tab.AddRowCommand.ExecuteAsync(null);
        Field(tab, "name").Text = "x";
        Field(tab, "name").Text = "";
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal([new ColumnValue(FakeDatabase.Name, "")], Assert.Single(_bench.Database.Inserts));
        Assert.Null(_bench.Database.Rows[1][2]);
    }

    [Fact]
    public async Task Cleared_number_becomes_null_or_required()
    {
        var tab = await OpenRowAsync();
        Field(tab, "age").Text = "";
        Field(tab, "id").Text = "";

        Assert.Equal(FieldState.Null, Field(tab, "age").State);
        Assert.Equal(FieldState.Missing, Field(tab, "id").State);
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Заполните обязательные поля: id", tab.Editor.Error);
        Assert.Empty(_bench.Database.Updates);

        tab.Editor.ResetCommand.Execute(null);
        Assert.Equal(["2", "user 2", "22"], tab.Editor.Fields.Select(field => field.Text));
        Assert.False(tab.HasUnsavedChanges);
        Assert.Null(tab.Editor.Error);
    }

    [Fact]
    public async Task Copy_of_a_row_gets_its_own_key()
    {
        var tab = await OpenRowAsync();
        await tab.DuplicateRowCommand.ExecuteAsync(null);
        Assert.Equal(FieldState.Default, Field(tab, "id").State);

        await tab.Editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("4, user 2, 22", string.Join(", ", _bench.Database.Rows[3]));
    }

    [Fact]
    public async Task Unsaved_changes_are_not_lost_without_asking()
    {
        var tab = await OpenRowAsync();
        Field(tab, "name").Text = "черновик";

        tab.Grid.SelectedRows = [tab.Grid.Rows[0]];
        Assert.Equal("id = 2", tab.Editor.Caption);

        _bench.Dialogs.Confirmations.Enqueue(false);
        await tab.OpenRowCommand.ExecuteAsync(null);
        _bench.Dialogs.Confirmations.Enqueue(false);
        await tab.CloseCommand.ExecuteAsync(null);
        _bench.Dialogs.Confirmations.Enqueue(false);
        _bench.Dialogs.Edits.Enqueue(draft =>
        {
            draft.Database = "archive";
            return draft;
        });
        await _bench.Connection.EditCommand.ExecuteAsync(null);
        _bench.Dialogs.Confirmations.Enqueue(false);
        Assert.False(await _bench.Main.ConfirmExitAsync());
        Assert.Equal("черновик", Field(tab, "name").Text);
        Assert.Contains(tab, _bench.Connection.Tabs);
        Assert.Equal("shop", _bench.Connection.Profile.Database);

        _bench.Dialogs.Confirmations.Enqueue(true);
        await tab.OpenRowCommand.ExecuteAsync(null);
        Assert.Equal("id = 1", tab.Editor.Caption);
        Assert.False(tab.HasUnsavedChanges);
    }

    [Fact]
    public async Task Draft_survives_a_reconnect()
    {
        var tab = await OpenRowAsync();
        Field(tab, "name").Text = "черновик";
        await _bench.Connection.CloseConnectionCommand.ExecuteAsync(null);
        await tab.Editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Подключение закрыто.", tab.Editor.Error);

        await _bench.Connection.SelectCommand.ExecuteAsync(null);
        await tab.Editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("черновик", _bench.Database.Rows[1][1]);
        Assert.Null(tab.Editor.Error);
    }

    [Fact]
    public async Task Panel_follows_the_selected_row()
    {
        var tab = await OpenRowAsync();
        tab.Grid.SelectedRows = [tab.Grid.Rows[2]];
        Assert.Equal("id = 3", tab.Editor.Caption);

        await tab.Editor.RequestCloseCommand.ExecuteAsync(null);
        tab.Grid.SelectedRows = [tab.Grid.Rows[0]];
        Assert.False(tab.Editor.IsOpen);
    }

    [Fact]
    public void Choices_are_offered_for_boolean_and_enum()
    {
        var active = Field(new ColumnRef("active", "boolean", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0), "true");
        Assert.Equal(["true", "false"], active.Choices);
        active.Choice = "false";
        Assert.Equal("false", active.Value);
        active.SetNullCommand.Execute(null);
        Assert.Null(active.Choice);

        var status = new ColumnRef("status", "order_status", IsNullable: false, IsPrimaryKey: false, PrimaryKeyOrdinal: 0) { EnumLabels = ["new", "paid"] };
        Assert.Equal(["new", "paid"], Field(status, "new").Choices);
    }

    [Fact]
    public void Json_is_shown_with_indents_and_is_not_changed_by_showing_it()
    {
        var field = Field(new ColumnRef("data", "jsonb", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0), """{"a":[1],"b":"я"}""");
        Assert.Equal("{\n  \"a\": [\n    1\n  ],\n  \"b\": \"я\"\n}", field.Text);
        Assert.False(field.IsChanged);
        Assert.True(field.IsMultiline);
    }

    [Fact]
    public void Huge_and_binary_values_are_not_editable()
    {
        var text = new ColumnRef("body", "text", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0);
        var huge = Field(text, new string('a', RowFieldViewModel.MaxEditableLength + 1));
        Assert.True(huge.IsReadOnly);
        Assert.False(huge.IsChanged);
        Assert.Contains("50\u00a0001", huge.Note);
        Assert.False(Field(text, new string('a', RowFieldViewModel.MaxEditableLength)).IsReadOnly);

        var computed = new ColumnRef("total", "numeric", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0) { Generation = ColumnGeneration.Computed };
        Assert.True(Field(computed, "10").IsReadOnly);
    }

    [Theory]
    [InlineData("date", @"^\d{4}-\d\d-\d\d$")]
    [InlineData("timestamp without time zone", @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d$")]
    [InlineData("timestamp(3) with time zone", @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d[+-]\d\d:\d\d$")]
    [InlineData("time without time zone", @"^\d\d:\d\d:\d\d$")]
    public void Current_time_is_written_in_the_format_of_the_column(string dataType, string pattern)
    {
        var field = Field(new ColumnRef("at", dataType, IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0), null);
        Assert.True(field.CanBeNow);
        field.SetNowCommand.Execute(null);
        Assert.Matches(pattern, field.Value);
    }

    private static RowFieldViewModel Field(ColumnRef column, string? value)
    {
        var field = new RowFieldViewModel(column, () => { });
        field.ShowValue(value, canEdit: true);
        return field;
    }

    private static RowFieldViewModel Field(TableTabViewModel tab, string name) => tab.Editor.Fields.Single(field => field.Name == name);

    private async Task<TableTabViewModel> OpenRowAsync()
    {
        _bench.Database.AddUsers(3);
        var tab = await _bench.OpenTableAsync();
        tab.Grid.SelectedRows = [tab.Grid.Rows[1]];
        await tab.OpenRowCommand.ExecuteAsync(null);
        return tab;
    }
}
