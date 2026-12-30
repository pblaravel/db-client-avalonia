using Npgsql;
using BDClientPB.Core.Postgres;
using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Core;

public class DbErrorsTests
{
    private static readonly ColumnRef Name = new("name", "character varying(5)", true, false, 0);
    private static readonly ColumnRef Email = new("email", "text", false, false, 0);

    [Fact]
    public void Read_only_violation_tells_which_switch_to_turn_off()
    {
        var text = DbErrors.Humanize(Error(PostgresErrorCodes.ReadOnlySqlTransaction));
        Assert.Contains("Только чтение", text);
        Assert.Contains(PostgresErrorCodes.ReadOnlySqlTransaction, text);
    }

    [Fact]
    public void Missing_table_is_not_reported_as_a_missing_database()
    {
        var text = DbErrors.Humanize(Error(PostgresErrorCodes.UndefinedTable, "relation \"my_database\" does not exist"));
        Assert.DoesNotContain("База не найдена", text);
    }

    [Fact]
    public void Only_password_problems_ask_for_a_password()
    {
        Assert.True(DbErrors.RequiresPassword(new NpgsqlException("No password has been provided but the backend requires one (in MD5)")));
        Assert.True(DbErrors.RequiresPassword(Error(PostgresErrorCodes.InvalidPassword)));
        Assert.False(DbErrors.RequiresPassword(Error(PostgresErrorCodes.InvalidCatalogName)));
    }

    [Fact]
    public void Too_long_text_points_at_the_column_that_exceeds_its_limit()
    {
        var column = DbErrors.FindColumn(Error(PostgresErrorCodes.StringDataRightTruncation), [new(Email, "a@example.com"), new(Name, "длинное имя")]);
        Assert.Equal("name", column);
    }

    [Fact]
    public void Position_is_shown_as_a_line_and_a_character()
    {
        var error = new PostgresException("syntax error", "ERROR", "ERROR", PostgresErrorCodes.SyntaxError, position: 12);
        Assert.EndsWith("Строка 2, символ 3", DbErrors.Humanize(error, sql: "select *\nfrm users"));
        Assert.DoesNotContain("Строка", DbErrors.Humanize(error));
        Assert.DoesNotContain("Строка", DbErrors.Humanize(error, sql: "select"));
    }

    private static PostgresException Error(string code, string message = "message") => new(message, "ERROR", "ERROR", code);
}
