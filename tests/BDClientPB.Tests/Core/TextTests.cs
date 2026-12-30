using BDClientPB.Core.Data;
using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Core;

public class TextTests
{
    [Fact]
    public void Preview_is_a_short_single_line()
    {
        Assert.Equal("NULL", CellText.Preview(null));
        Assert.Equal("a b", CellText.Preview("a\r\nb"));
        Assert.Equal(new string('я', CellText.PreviewLength) + "…", CellText.Preview(new string('я', 5000)));
    }

    [Fact]
    public void Preview_does_not_cut_a_surrogate_pair()
    {
        var text = new string('a', CellText.PreviewLength - 1) + "😀😀";
        Assert.Equal(new string('a', CellText.PreviewLength - 1) + "…", CellText.Preview(text));
    }

    [Fact]
    public void Csv_quotes_special_cells_and_tells_null_from_empty_text()
    {
        var csv = DelimitedText.Csv(["id", "note"], [["1", "a,b"], ["2", "say \"hi\""], ["3", null], ["4", ""]]);
        Assert.Equal("id,note\n1,\"a,b\"\n2,\"say \"\"hi\"\"\"\n3,\n4,\"\"", csv);
    }

    [Fact]
    public void Tsv_quotes_cells_that_would_break_the_table()
    {
        Assert.Equal("a\tb\n\"1\t2\"\t\"x\ny\"\n\t", DelimitedText.Tsv(["a", "b"], [["1\t2", "x\ny"], [null, ""]]));
    }

    [Fact]
    public void Numbers_are_compared_by_value_and_nulls_stay_last()
    {
        string?[] values = ["10", null, "9.5", "NaN", "1e400", "-3"];

        Assert.Equal(["NaN", "-3", "9.5", "10", "1e400", null], values.Order(new CellComparer(DataTypeKind.Number, descending: false)));
        Assert.Equal(["1e400", "10", "9.5", "-3", "NaN", null], values.Order(new CellComparer(DataTypeKind.Number, descending: true)));
        Assert.Equal(["10", "9.5"], new[] { "9.5", "10" }.Order(new CellComparer(DataTypeKind.Text, descending: false)));
    }

    [Fact]
    public void Duration_uses_milliseconds_then_seconds()
    {
        Assert.Equal("250 мс", DurationText.Format(TimeSpan.FromMilliseconds(250)));
        Assert.Equal("1.50 с", DurationText.Format(TimeSpan.FromMilliseconds(1500)));
    }

    [Theory]
    [InlineData(1, "строка")]
    [InlineData(2, "строки")]
    [InlineData(5, "строк")]
    [InlineData(11, "строк")]
    [InlineData(21, "строка")]
    [InlineData(22, "строки")]
    public void Russian_rows(int count, string word)
    {
        Assert.Equal(word, Russian.Rows(count));
    }

    [Fact]
    public void Large_numbers_are_split_into_groups()
    {
        Assert.Equal("1\u00a0240", Russian.Number(1240));
        Assert.Equal("12\u00a0001 строка", Russian.CountRows(12001));
    }

    [Fact]
    public void Json_is_indented_and_broken_json_is_left_alone()
    {
        Assert.Equal("{\n  \"город\": \"Кишинёв\",\n  \"n\": 1.50\n}", JsonText.Indent("""{"город":"Кишинёв","n":1.50}"""));
        Assert.Equal("{не json", JsonText.Indent("{не json"));
    }

    [Theory]
    [InlineData("nextval('users_id_seq'::regclass)", "следующий номер")]
    [InlineData("now()", "текущее время")]
    [InlineData("CURRENT_DATE", "сегодняшняя дата")]
    [InlineData("gen_random_uuid()", "новый UUID")]
    [InlineData("'new'::order_status", "new")]
    [InlineData("'it''s'::character varying(20)", "it's")]
    [InlineData("''::text", "пустая строка")]
    [InlineData("0", "0")]
    [InlineData("lower('A'::text)", "lower('A'::text)")]
    public void Default_value_is_described(string expression, string text)
    {
        Assert.Equal(text, DefaultValueText.Describe(new ColumnRef("value", "text", IsNullable: true, IsPrimaryKey: false, PrimaryKeyOrdinal: 0, expression)));
    }

    [Theory]
    [InlineData(ColumnGeneration.Computed, "вычислит сервер")]
    [InlineData(ColumnGeneration.IdentityAlways, "следующий номер")]
    [InlineData(ColumnGeneration.IdentityByDefault, "следующий номер")]
    public void Generated_value_is_described(ColumnGeneration generation, string text)
    {
        var column = new ColumnRef("value", "integer", IsNullable: false, IsPrimaryKey: false, PrimaryKeyOrdinal: 0) { Generation = generation };
        Assert.Equal(text, DefaultValueText.Describe(column));
    }

    [Theory]
    [InlineData("character varying(120)", "varchar(120)")]
    [InlineData("character varying[]", "varchar[]")]
    [InlineData("character(2)", "char(2)")]
    [InlineData("timestamp with time zone", "timestamptz")]
    [InlineData("timestamp(3) without time zone", "timestamp(3)")]
    [InlineData("time with time zone[]", "timetz[]")]
    [InlineData("numeric(12,2)", "numeric(12,2)")]
    public void Type_names_are_shortened(string dataType, string name)
    {
        Assert.Equal(name, DataTypes.ShortName(dataType));
    }
}
