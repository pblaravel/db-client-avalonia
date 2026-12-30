using BDClientPB.Core.Sql;

namespace BDClientPB.Tests.Core;

public class SqlScriptTests
{
    [Theory]
    [InlineData("commit; delete from orders")]
    [InlineData("select 1; END")]
    [InlineData("  /* note */ rollback")]
    [InlineData("select 1;\n-- done\nabort")]
    [InlineData("prepare transaction 'x'")]
    [InlineData(@"select 'a\'; commit; --'")]
    [InlineData("select $a$ ; $a$; commit")]
    [InlineData("/* a /* b */ c */ commit")]
    [InlineData("select a$b from t; commit")]
    public void Finds_statements_that_end_the_transaction(string sql)
    {
        Assert.True(SqlScript.EndsTransaction(sql));
    }

    [Theory]
    [InlineData("")]
    [InlineData("select 'commit; rollback'")]
    [InlineData("select 1 as \"; commit\"")]
    [InlineData("select 1 -- ; commit")]
    [InlineData("select 1 /* ; commit /* ; end */ ; abort */")]
    [InlineData("select $$ ; commit $$")]
    [InlineData("select $tag$ ; $$ ; commit $tag$")]
    [InlineData(@"select e'it\'s; commit;'")]
    [InlineData("select case when true then 1 end")]
    [InlineData("prepare find as select 1")]
    [InlineData("select * from commit")]
    [InlineData("select $1; select 2")]
    [InlineData("select 'не закрыта; commit")]
    public void Ignores_words_inside_queries_strings_and_comments(string sql)
    {
        Assert.False(SqlScript.EndsTransaction(sql));
    }

    [Theory]
    [InlineData("create table t (id int)", true)]
    [InlineData("select 1; -- note\nDrop table t", true)]
    [InlineData("alter table t add x int", true)]
    [InlineData("select 'create table t'", false)]
    [InlineData("insert into t values (1)", false)]
    public void Finds_statements_that_change_the_schema(string sql, bool expected)
    {
        Assert.Equal(expected, SqlScript.ChangesSchema(sql));
    }
}
