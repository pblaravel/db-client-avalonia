using BDClientPB.ViewModels.Schema;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Tests.Ui;

public sealed class SchemaBrowserTests : IDisposable
{
    private readonly Workbench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task Name_opens_the_data_and_the_same_table_is_opened_once()
    {
        _bench.Database.AddUsers(3);
        var tab = await _bench.OpenTableAsync();
        _bench.Node("orders").OpenCommand.Execute(null);
        _bench.Node("users").OpenCommand.Execute(null);

        Assert.Same(tab, _bench.Connection.SelectedTab);
        Assert.Equal(["users", "orders"], _bench.Connection.Tabs.Select(item => item.Title));
        Assert.True(_bench.Node("users").IsActive);
        Assert.False(_bench.Node("orders").IsActive);
        Assert.False(_bench.Node("users").IsExpanded);
    }

    [Fact]
    public async Task Expanding_shows_keys_and_columns_without_opening_the_data()
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        var node = _bench.Node("orders");
        Assert.Equal(0, _bench.Database.ColumnLoads);

        node.IsExpanded = true;

        Assert.Empty(_bench.Connection.Tabs);
        Assert.Equal(["id", "name → users"], node.Details!.Keys.Select(key => key.Columns));
        Assert.Equal(["первичный", "внешний"], node.Details.Keys.Select(key => key.Kind));
        Assert.Equal(["id", "name", "age"], node.Details.Columns.Select(column => column.Name));
        Assert.Equal(["IconKey", "IconLink", null], node.Details.Columns.Select(column => column.Icon));
        Assert.Equal(["age"], node.Details.Indexes.Select(index => index.Columns));
    }

    [Fact]
    public async Task Columns_are_loaded_once_and_again_after_a_failure()
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        var node = _bench.Node("users");
        _bench.Database.Failure = new InvalidOperationException("Сеть пропала");
        node.IsExpanded = true;
        Assert.Equal("Сеть пропала", node.Details!.Error);

        node.IsExpanded = false;
        node.IsExpanded = true;
        Assert.Null(node.Details.Error);
        Assert.Equal(3, node.Details.Columns.Count);

        node.IsExpanded = false;
        node.IsExpanded = true;
        Assert.Equal(1, _bench.Database.ColumnLoads);
    }

    [Fact]
    public async Task Refresh_keeps_expanded_tables_and_the_active_mark()
    {
        await _bench.OpenTableAsync();
        _bench.Node("orders").IsExpanded = true;
        ((SchemaGroupNode)_bench.Connection.Browser.Nodes.Last(node => node is SchemaGroupNode)).IsExpanded = false;

        await _bench.Connection.RefreshCommand.ExecuteAsync(null);

        Assert.True(_bench.Node("orders").IsExpanded);
        Assert.NotEmpty(_bench.Node("orders").Details!.Columns);
        Assert.True(_bench.Node("users").IsActive);
        Assert.DoesNotContain(_bench.Connection.Browser.Nodes, node => node is RelationNode { Name: "report" });
    }

    [Theory]
    [InlineData("USER", "users", null)]
    [InlineData("buyer", "orders", "ключ orders_buyer_fkey")]
    [InlineData("age_idx", "orders", "индекс orders_age_idx")]
    public async Task Search_looks_at_tables_keys_and_indexes(string filter, string table, string? note)
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        _bench.Connection.Browser.FilterText = filter;

        var found = Assert.Single(_bench.Connection.Browser.Nodes.OfType<RelationNode>());
        Assert.Equal(table, found.Name);
        Assert.Equal(note, found.MatchNote);
        Assert.Equal(1, Assert.Single(_bench.Connection.Browser.Nodes.OfType<SchemaGroupNode>()).Count);
    }

    [Fact]
    public async Task Empty_result_is_explained()
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        Assert.Null(_bench.Connection.Browser.EmptyText);

        _bench.Connection.Browser.FilterText = "нет такой";
        Assert.Equal("Ничего не найдено.", _bench.Connection.Browser.EmptyText);

        _bench.Connection.Browser.ClearFilterCommand.Execute(null);
        _bench.Database.Schema = [];
        await _bench.Connection.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("В базе пока нет таблиц.", _bench.Connection.Browser.EmptyText);
    }

    [Fact]
    public async Task Table_can_be_opened_in_sql_and_its_name_copied()
    {
        await _bench.Main.SelectAsync(_bench.Connection);
        _bench.Node("orders").OpenInQueryCommand.Execute(null);
        await _bench.Node("orders").CopyNameCommand.ExecuteAsync(null);

        Assert.Contains("from \"public\".\"orders\"", Assert.IsType<QueryTabViewModel>(_bench.Connection.SelectedTab).Sql);
        Assert.Equal("public.orders", _bench.Clipboard.Text);
    }
}
