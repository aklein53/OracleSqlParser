using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The statement-level clauses that a builder keeping only the query body would drop: WITH XMLNAMESPACES, WITH CHANGE_TRACKING_CONTEXT,
/// OPTION, COMPUTE and SELECT INTO. Each builder that takes a query, and each Can* predicate that guards one, is checked with each clause:
/// the clause is refused and named, the arguments are left unchanged, and a plain query is still accepted.
/// </summary>
/// <remarks>
/// Where each clause can be written, as ScriptDom's grammar shows. The 170 parser rejects each nested form: <c>SELECT a FROM (WITH XMLNAMESPACES
/// ...) s</c>, <c>SELECT a FROM (SELECT ... OPTION (...)) s</c>, <c>SELECT a FROM (SELECT a INTO t2 ...) s</c>, and OPTION and INTO inside an IN
/// subquery. WITH XMLNAMESPACES and WITH CHANGE_TRACKING_CONTEXT come only before a statement, so a subquery, derived table or CTE cannot hold
/// them. OPTION (...) is a statement's query hint, written after the whole query. SELECT INTO (with its ON filegroup) is a statement form.
/// COMPUTE is not parsed by the 150, 160 or 170 parsers at all (a syntax error), so its case is built with the object model; the check still
/// covers it, as a tree may carry one. CHANGE_TRACKING_CONTEXT is rejected by those parsers for a SELECT ("cannot be used with a SELECT
/// statement"), so that case is built too. Each builder names the first such clause it finds, in the order <c>Sql.DroppedClause</c> checks them.
/// </remarks>
public class DroppedClauseTests
{
    /// <summary>One row per clause: the name a refusal must give. Each name is built by <see cref="Build"/>.</summary>
    public static TheoryData<string> Clauses => new()
    {
        "WITH XMLNAMESPACES",
        "WITH CHANGE_TRACKING_CONTEXT",
        "OPTION (...)",
        "COMPUTE",
        "INTO",
    };

    private const string Plain = "SELECT b FROM u";

    private static SelectStatement Parse(string sql) => (SelectStatement)RoundTrip.ParseStatement(sql);

    private static SelectStatement Receiver() => Sql.Select("a").From("t");

    private static Identifier Raw(string value) => new() { Value = value, QuoteType = QuoteType.NotQuoted };

    /// <summary>A query that carries the clause named by <paramref name="clause"/>, and nothing else that is dropped.</summary>
    private static SelectStatement Build(string clause) => clause switch
    {
        "WITH XMLNAMESPACES" => Parse("WITH XMLNAMESPACES ('urn:x' AS x) SELECT a FROM t"),
        "OPTION (...)" => Parse("SELECT a FROM t OPTION (RECOMPILE)"),
        "INTO" => Parse("SELECT a INTO t2 FROM t"),
        "COMPUTE" => WithComputeClause(Parse("SELECT a FROM t")),
        "WITH CHANGE_TRACKING_CONTEXT" => WithChangeTrackingContext(Parse("SELECT a FROM t")),
        _ => throw new ArgumentOutOfRangeException(nameof(clause)),
    };

    private static SelectStatement WithComputeClause(SelectStatement statement)
    {
        var compute = new ComputeClause();
        compute.ComputeFunctions.Add(new ComputeFunction { ComputeFunctionType = ComputeFunctionType.Sum, Expression = Sql.Col("a") });
        statement.ComputeClauses.Add(compute);
        return statement;
    }

    private static SelectStatement WithChangeTrackingContext(SelectStatement statement)
    {
        statement.WithCtesAndXmlNamespaces ??= new WithCtesAndXmlNamespaces();
        statement.WithCtesAndXmlNamespaces.ChangeTrackingContext = new IntegerLiteral { Value = "1" };
        return statement;
    }

    // ---- Sql builders that take a query (ArgumentException, named after the parameter) ----

    [Theory]
    [MemberData(nameof(Clauses))]
    public void Subquery_refuses_the_clause_and_leaves_the_query_unchanged(string clause)
    {
        var query = Build(clause);
        var before = RoundTrip.Print(query);
        var error = Assert.Throws<ArgumentException>(() => Sql.Subquery(query));
        Assert.Equal("query", error.ParamName);
        Assert.Contains($"cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(query));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void Exists_refuses_the_clause_and_leaves_the_query_unchanged(string clause)
    {
        var query = Build(clause);
        var before = RoundTrip.Print(query);
        var error = Assert.Throws<ArgumentException>(() => Sql.Exists(query));
        Assert.Equal("query", error.ParamName);
        Assert.Contains($"cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(query));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void In_refuses_the_clause_and_leaves_the_query_unchanged(string clause)
    {
        var query = Build(clause);
        var before = RoundTrip.Print(query);
        var error = Assert.Throws<ArgumentException>(() => Sql.Col("a").In(query));
        Assert.Equal("query", error.ParamName);
        Assert.Contains($"cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(query));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void NotIn_refuses_the_clause_and_leaves_the_query_unchanged(string clause)
    {
        var query = Build(clause);
        var before = RoundTrip.Print(query);
        var error = Assert.Throws<ArgumentException>(() => Sql.Col("a").NotIn(query));
        Assert.Equal("query", error.ParamName);
        Assert.Contains($"cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(query));
    }

    [Fact]
    public void Subquery_builders_accept_a_plain_query()
    {
        Assert.NotNull(Sql.Subquery(Parse("SELECT a FROM t")));
        Assert.NotNull(Sql.Exists(Parse("SELECT a FROM t")));
        Assert.NotNull(Sql.Col("a").In(Parse("SELECT a FROM t")));
        Assert.NotNull(Sql.Col("a").NotIn(Parse("SELECT a FROM t")));
    }

    [Fact]
    public void A_select_into_with_a_filegroup_is_refused_as_into()
    {
        // ON filegroup is part of SELECT INTO. INTO is named, since it is the first clause the check finds.
        var error = Assert.Throws<ArgumentException>(() => Sql.Subquery(Parse("SELECT a INTO t2 ON fg FROM t")));
        Assert.Contains("cannot take a query with INTO", error.Message);
    }

    [Fact]
    public void The_first_clause_in_check_order_is_named()
    {
        // WITH XMLNAMESPACES is checked before OPTION, so it is the one named.
        var query = Parse("WITH XMLNAMESPACES ('urn:x' AS x) SELECT a FROM t OPTION (RECOMPILE)");
        var error = Assert.Throws<ArgumentException>(() => Sql.Subquery(query));
        Assert.Contains("cannot take a query with WITH XMLNAMESPACES", error.Message);
    }

    // ---- derived tables: AsDerivedTable and From(subquery) (InvalidOperationException) ----

    [Theory]
    [MemberData(nameof(Clauses))]
    public void AsDerivedTable_by_name_refuses_the_clause_and_leaves_the_statement_unchanged(string clause)
    {
        var statement = Build(clause);
        var before = RoundTrip.Print(statement);
        var error = Assert.Throws<InvalidOperationException>(() => statement.AsDerivedTable("d"));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(statement));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void AsDerivedTable_by_identifier_refuses_the_clause_and_leaves_the_statement_unchanged(string clause)
    {
        var statement = Build(clause);
        var before = RoundTrip.Print(statement);
        var error = Assert.Throws<InvalidOperationException>(() => statement.AsDerivedTable(Raw("d")));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(statement));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void CanAsDerivedTable_by_name_reports_the_clause_without_changing_the_statement(string clause)
    {
        var statement = Build(clause);
        var before = RoundTrip.Print(statement);
        Assert.False(statement.CanAsDerivedTable("d", out var reason));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", reason);
        Assert.Equal(before, RoundTrip.Print(statement));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void CanAsDerivedTable_by_identifier_reports_the_clause_without_changing_the_statement(string clause)
    {
        var statement = Build(clause);
        var before = RoundTrip.Print(statement);
        Assert.False(statement.CanAsDerivedTable(Raw("d"), out var reason));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", reason);
        Assert.Equal(before, RoundTrip.Print(statement));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void From_subquery_refuses_the_clause_and_leaves_the_statement_unchanged(string clause)
    {
        var statement = Receiver();
        var before = RoundTrip.Print(statement);
        var subquery = Build(clause);
        var subBefore = RoundTrip.Print(subquery);
        var error = Assert.Throws<InvalidOperationException>(() => statement.From(subquery, "d"));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(statement));
        Assert.Equal(subBefore, RoundTrip.Print(subquery));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void CanFrom_subquery_reports_the_clause_without_changing_anything(string clause)
    {
        var statement = Receiver();
        var before = RoundTrip.Print(statement);
        var subquery = Build(clause);
        var subBefore = RoundTrip.Print(subquery);
        Assert.False(statement.CanFrom(subquery, "d", out var reason));
        Assert.Contains($"AsDerivedTable cannot take a query with {clause}", reason);
        Assert.Equal(before, RoundTrip.Print(statement));
        Assert.Equal(subBefore, RoundTrip.Print(subquery));
    }

    [Fact]
    public void AsDerivedTable_and_From_subquery_accept_a_plain_query()
    {
        Assert.Equal("d", Parse("SELECT a FROM t").AsDerivedTable("d").Alias.Value);
        Assert.True(Parse("SELECT a FROM t").CanAsDerivedTable("d", out _));
        var statement = Receiver();
        Assert.Same(statement, statement.From(Parse(Plain), "d"));
        Assert.True(Receiver().CanFrom(Parse(Plain), "d", out _));
    }

    // ---- CTE: With (InvalidOperationException) ----

    [Theory]
    [MemberData(nameof(Clauses))]
    public void With_refuses_the_clause_and_leaves_the_statement_unchanged(string clause)
    {
        var statement = Receiver();
        var before = RoundTrip.Print(statement);
        var query = Build(clause);
        var queryBefore = RoundTrip.Print(query);
        var error = Assert.Throws<InvalidOperationException>(() => statement.With("c", query));
        Assert.Contains($"With cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(statement));
        Assert.Equal(queryBefore, RoundTrip.Print(query));
    }

    [Theory]
    [MemberData(nameof(Clauses))]
    public void CanWith_reports_the_clause_without_changing_anything(string clause)
    {
        var statement = Receiver();
        var before = RoundTrip.Print(statement);
        var query = Build(clause);
        var queryBefore = RoundTrip.Print(query);
        Assert.False(statement.CanWith("c", query, out var reason));
        Assert.Contains($"With cannot take a query with {clause}", reason);
        Assert.Equal(before, RoundTrip.Print(statement));
        Assert.Equal(queryBefore, RoundTrip.Print(query));
    }

    [Fact]
    public void With_accepts_a_plain_query()
    {
        var statement = Receiver().With("c", Parse(Plain));
        Assert.Single(statement.WithCtesAndXmlNamespaces.CommonTableExpressions);
        Assert.True(Receiver().CanWith("c", Parse(Plain), out _));
    }

    // ---- set operations: the right side is the other query (InvalidOperationException) ----

    [Theory]
    [MemberData(nameof(Clauses))]
    public void Union_refuses_a_right_side_with_the_clause(string clause) =>
        AssertSetOperationRefused(clause, s => s.Union(Build(clause)), "Union");

    [Theory]
    [MemberData(nameof(Clauses))]
    public void UnionAll_refuses_a_right_side_with_the_clause(string clause) =>
        AssertSetOperationRefused(clause, s => s.UnionAll(Build(clause)), "UnionAll");

    [Theory]
    [MemberData(nameof(Clauses))]
    public void Intersect_refuses_a_right_side_with_the_clause(string clause) =>
        AssertSetOperationRefused(clause, s => s.Intersect(Build(clause)), "Intersect");

    [Theory]
    [MemberData(nameof(Clauses))]
    public void Except_refuses_a_right_side_with_the_clause(string clause) =>
        AssertSetOperationRefused(clause, s => s.Except(Build(clause)), "Except");

    /// <summary>The set operation is refused with the clause named, and the left statement is unchanged.</summary>
    private static void AssertSetOperationRefused(string clause, Func<SelectStatement, SelectStatement> operation, string member)
    {
        var left = Receiver();
        var before = RoundTrip.Print(left);
        var error = Assert.Throws<InvalidOperationException>(() => operation(left));
        Assert.Contains($"{member} cannot take a query with {clause}", error.Message);
        Assert.Equal(before, RoundTrip.Print(left));
    }

    [Fact]
    public void Set_operations_keep_the_left_statement_clauses_and_accept_a_plain_right_side()
    {
        // Only the right side is checked. The left statement keeps its own OPTION, and the plain right side is accepted.
        var left = Parse("SELECT a FROM t OPTION (RECOMPILE)");
        var union = left.Union(Parse(Plain));
        Assert.Same(left, union);
        Assert.Contains("OPTION (RECOMPILE)", RoundTrip.Print(union));
    }
}
