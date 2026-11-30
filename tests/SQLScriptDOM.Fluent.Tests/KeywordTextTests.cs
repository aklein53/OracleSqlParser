using Microsoft.SqlServer.TransactSql.ScriptDom;
using SQLScriptDOM.Fluent;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Keyword spelling is compared ignoring case. These tests pin the closed list in <c>FragmentShape.KeywordTextRules</c>
/// to real parsed syntax, and check that everything outside the list stays case-sensitive.
/// </summary>
public class KeywordTextTests
{
    /// <summary>One parsed example per rule: the SQL, the owner type it must produce, and the keyword text it must hold.</summary>
    public static IEnumerable<object[]> Examples() =>
    [
        ["CREATE TABLE t (c int)", typeof(SqlDataTypeReference), "int"],
        ["CREATE TABLE t (c xml)", typeof(XmlDataTypeReference), "xml"],
        ["DECLARE @v vector(3)", typeof(VectorDataTypeReference), "vector"],
        ["SELECT NULL", typeof(NullLiteral), "NULL"],
        ["UPDATE t SET c = DEFAULT", typeof(DefaultLiteral), "DEFAULT"],
        ["DECLARE @x varchar(MAX)", typeof(MaxLiteral), "MAX"],
        ["ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'x', RANK = HIGH)", typeof(SensitivityClassificationOption), "HIGH"],
    ];

    [Fact]
    public void KeywordTextListIsExact()
    {
        // Each rule has exactly one example, and the example's owner holds the expected keyword text.
        var examples = Examples().Select(e => (Owner: (Type)e[1], Text: (string)e[2])).ToList();
        var ownersOfRules = FragmentShape.KeywordTextRules.Select(r => r.Owner).ToList();
        Assert.Equal(ownersOfRules.Count, examples.Count);
        Assert.Equal(examples.Select(e => e.Owner).OrderBy(t => t.Name), ownersOfRules.OrderBy(t => t.Name));

        foreach (var e in Examples())
        {
            var sql = (string)e[0];
            var owner = (Type)e[1];
            var expected = (string)e[2];
            var rule = FragmentShape.KeywordTextRules.Single(r => r.Owner == owner);
            var tree = CorpusScripts.TryParse(sql);
            Assert.NotNull(tree);

            var node = CorpusScripts.Nodes(tree).Single(n => n.GetType() == owner && rule.When(n));
            Assert.Equal(expected, KeywordTextOf(node));
        }

        // No rule may name a user object, a plain identifier, or a name that is not a keyword.
        foreach (var rule in FragmentShape.KeywordTextRules)
        {
            Assert.False(typeof(Identifier).IsAssignableFrom(rule.Owner), rule.Owner.Name);
            Assert.False(typeof(SchemaObjectName).IsAssignableFrom(rule.Owner), rule.Owner.Name);
            Assert.NotEqual(typeof(UserDataTypeReference), rule.Owner);
        }
    }

    /// <summary>Keyword spelling that differs only in case is equal, the way T-SQL keywords are.</summary>
    [Theory]
    [InlineData("CREATE TABLE t (c int)", "CREATE TABLE t (c INT)")]
    [InlineData("CREATE TABLE t (c xml)", "CREATE TABLE t (c XML)")]
    [InlineData("DECLARE @v vector(3)", "DECLARE @v VECTOR(3)")]
    [InlineData("SELECT NULL", "select null")]
    [InlineData("UPDATE t SET c = DEFAULT", "UPDATE t SET c = default")]
    [InlineData("DECLARE @x varchar(MAX)", "DECLARE @x varchar(max)")]
    [InlineData("ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'x', RANK = HIGH)", "ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'x', RANK = high)")]
    public void CaseOnlyKeywordDifferenceIsEqual(string left, string right)
    {
        Assert.True(FragmentComparer.StructurallyEqual(Parse(left), Parse(right)), FragmentComparer.FirstDifference(Parse(left), Parse(right)));
    }

    /// <summary>Different keyword spelling is unequal, whatever the case.</summary>
    [Theory]
    [InlineData("CREATE TABLE t (c int)", "CREATE TABLE t (c bigint)")]
    [InlineData("CREATE TABLE t (c Int)", "CREATE TABLE t (c BIGINT)")]
    [InlineData("ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'x', RANK = HIGH)", "ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'x', RANK = LOW)")]
    public void DifferentKeywordSpellingIsUnequal(string left, string right)
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse(left), Parse(right)));
    }

    [Fact]
    public void NullLiteralTextThatIsNotNullIsUnequal()
    {
        var a = (SelectStatement)Parse("SELECT NULL");
        var b = (SelectStatement)Parse("SELECT NULL");
        var literal = (NullLiteral)((SelectScalarExpression)((QuerySpecification)a.QueryExpression).SelectElements[0]).Expression;
        literal.Value = "NULLX";

        Assert.False(FragmentComparer.StructurallyEqual(a, b));
    }

    [Fact]
    public void UserTypeNameStaysCaseSensitive()
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c MyType)"), Parse("CREATE TABLE t (c mytype)")));
        Assert.True(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c MyType)"), Parse("CREATE TABLE t (c MyType)")));
    }

    [Fact]
    public void QuotedBuiltInTypeNameStaysCaseSensitive()
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c [Int])"), Parse("CREATE TABLE t (c [int])")));
    }

    [Fact]
    public void StringLiteralContentStaysCaseSensitive()
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse("SELECT 'abc'"), Parse("SELECT 'ABC'")));
        Assert.False(FragmentComparer.StructurallyEqual(Parse("ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'Hi')"), Parse("ADD SENSITIVITY CLASSIFICATION TO t.c WITH (LABEL = 'HI')")));
    }

    [Fact]
    public void QualifierOfBuiltInTypeNameStaysCaseSensitive()
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c sys.int)"), Parse("CREATE TABLE t (c SYS.int)")));
        Assert.False(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c sys.xml)"), Parse("CREATE TABLE t (c SYS.xml)")));
    }

    [Fact]
    public void BaseNameOfQualifiedBuiltInTypeIsCaseInsensitive()
    {
        Assert.True(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c sys.int)"), Parse("CREATE TABLE t (c sys.INT)")));
        Assert.True(FragmentComparer.StructurallyEqual(Parse("CREATE TABLE t (c sys.xml)"), Parse("CREATE TABLE t (c sys.XML)")));
    }

    [Fact]
    public void IdentifierCaseStaysSensitive()
    {
        Assert.False(FragmentComparer.StructurallyEqual(Parse("SELECT a FROM t"), Parse("SELECT A FROM t")));
    }

    private static TSqlFragment Parse(string sql)
    {
        var tree = CorpusScripts.TryParse(sql);
        Assert.NotNull(tree);
        var statement = tree.Batches[0].Statements[0];
        return statement;
    }

    private static string KeywordTextOf(TSqlFragment node) => node switch
    {
        DataTypeReference dt => dt.Name.BaseIdentifier.Value,
        NullLiteral n => n.Value,
        DefaultLiteral d => d.Value,
        MaxLiteral m => m.Value,
        SensitivityClassificationOption s => ((Literal)s.Value).Value,
        _ => throw new InvalidOperationException(node.GetType().Name),
    };
}
