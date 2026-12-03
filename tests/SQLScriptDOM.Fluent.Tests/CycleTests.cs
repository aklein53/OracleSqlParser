using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Trees that contain themselves. A stack overflow cannot be caught, so the refusal must come before any recursion, and every call on a cyclic tree
/// runs on a task with a time limit: a regression that loops fails the test instead of hanging it. The deep acyclic tree checks that the iterative
/// cycle walk does not cost the library its depth.
/// </summary>
public class CycleTests
{
    private const string ContainsItself =
        "The tree contains itself: a query or expression is inside its own tree, so it has no finite printed form. Build the inner query separately.";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>A Can* predicate with its arguments filled in.</summary>
    private delegate bool CanCall(out string? reason);

    /// <summary>Runs a call that returns a value on a task, and fails the test if it does not return within the limit.</summary>
    private static T RunWithin<T>(Func<T> call)
    {
        // WhenAny does not wrap a fault, so the call's own exception reaches the assertion unchanged (Task.Wait would wrap it).
        var task = Task.Run(call);
        var finished = Task.WhenAny(task, Task.Delay(Limit)).GetAwaiter().GetResult();
        if (finished != task) throw new TimeoutException($"The call did not return within {Limit.TotalSeconds} seconds, so a cyclic tree may be looping.");
        return task.GetAwaiter().GetResult();
    }

    /// <summary>Runs a call with no value on a task, under the same limit.</summary>
    private static void RunVoidWithin(Action call) => RunWithin<bool>(() =>
    {
        call();
        return true;
    });

    /// <summary>Asserts the predicate refuses with the cycle message, and the method throws the same message as an InvalidOperationException.</summary>
    private static void AssertRefused(CanCall can, Action method)
    {
        var (verdict, reason) = RunWithin(() =>
        {
            var ok = can(out var r);
            return (ok, r);
        });
        Assert.False(verdict);
        Assert.Equal(ContainsItself, reason);

        var thrown = Assert.Throws<InvalidOperationException>(() => RunVoidWithin(method));
        Assert.Equal(ContainsItself, thrown.Message);
    }

    /// <summary>Asserts a fragment-level call refuses with the cycle message.</summary>
    private static void AssertThrowsCycle(Action call)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => RunVoidWithin(call));
        Assert.Equal(ContainsItself, thrown.Message);
    }

    // ---- cyclic trees ----

    /// <summary>The WHERE of a statement's query block, which is where the cycles below are placed.</summary>
    private static WhereClause WhereOf(SelectStatement statement) => ((QuerySpecification)statement.QueryExpression!).WhereClause;

    /// <summary>
    /// Puts a condition into a statement's WHERE without the builder's check. The builders refuse a cycle when it is made (see AttachCycleTests), so
    /// the cycles below are made by hand, to test the methods that refuse a tree which already contains one.
    /// </summary>
    private static void RawWhere(SelectStatement statement, BooleanExpression condition) =>
        ((QuerySpecification)statement.QueryExpression!).WhereClause = new WhereClause { SearchCondition = condition };

    /// <summary>A statement inside its own WHERE: the cycle <c>s.Where(Sql.Exists(s))</c> refuses at the call.</summary>
    private static SelectStatement SelfCycle()
    {
        var s = Sql.Select("a").From("t");
        RawWhere(s, Sql.Exists(s));
        return s;
    }

    /// <summary>Two statements, each inside the other's WHERE. The second one is made by hand, since <c>b.Where(Sql.Exists(a))</c> refuses at the call.</summary>
    private static (SelectStatement A, SelectStatement B) TwoStatementCycle()
    {
        var a = Sql.Select("a").From("t");
        var b = Sql.Select("b").From("u");
        a.Where(Sql.Exists(b));
        RawWhere(b, Sql.Exists(a));
        return (a, b);
    }

    /// <summary>An acyclic query that can be passed in as a subquery or CTE body.</summary>
    private static SelectStatement Plain() => Sql.Select("b").From("u");

    // ---- CanAsDerivedTable and AsDerivedTable ----

    [Fact]
    public void SelfCycleIsRefusedByBothAsDerivedTableOverloads()
    {
        var s = SelfCycle();
        var where = WhereOf(s);
        AssertRefused((out string? r) => s.CanAsDerivedTable("x", out r), () => s.AsDerivedTable("x"));
        AssertRefused((out string? r) => s.CanAsDerivedTable(Sql.Id("x"), out r), () => s.AsDerivedTable(Sql.Id("x")));
        Assert.Same(where, WhereOf(s));
    }

    [Fact]
    public void TwoStatementCycleIsRefusedByBothAsDerivedTableOverloads()
    {
        var (a, _) = TwoStatementCycle();
        AssertRefused((out string? r) => a.CanAsDerivedTable("x", out r), () => a.AsDerivedTable("x"));
        AssertRefused((out string? r) => a.CanAsDerivedTable(Sql.Id("x"), out r), () => a.AsDerivedTable(Sql.Id("x")));
    }

    // ---- CanFrom with a subquery, and From(subquery, alias) ----

    [Fact]
    public void SelfCycleAsSubqueryOfItselfIsRefusedByFromSubquery()
    {
        // s.From(s, "x"): the subquery is the receiver, so it contains the statement it is added to.
        var s = SelfCycle();
        AssertRefused((out string? r) => s.CanFrom(s, "x", out r), () => s.From(s, "x"));
    }

    [Fact]
    public void AcyclicStatementAsItsOwnSubqueryIsRefusedByFromSubquery()
    {
        // No cycle in the tree, but the subquery is the receiver by reference, so it contains the statement it is added to.
        var s = Plain();
        AssertRefused((out string? r) => s.CanFrom(s, "x", out r), () => s.From(s, "x"));
    }

    [Fact]
    public void AcyclicReceiverRefusesCyclicSubqueryInFromSubquery()
    {
        var s = SelfCycle();
        AssertRefused((out string? r) => Plain().CanFrom(s, "x", out r), () => Plain().From(s, "x"));
    }

    [Fact]
    public void TwoStatementCycleIsRefusedByFromSubquery()
    {
        var (a, b) = TwoStatementCycle();
        AssertRefused((out string? r) => a.CanFrom(b, "x", out r), () => a.From(b, "x"));
        AssertRefused((out string? r) => Sql.Select("c").From("v").CanFrom(a, "x", out r), () => Sql.Select("c").From("v").From(a, "x"));
    }

    // ---- CanWith and With ----

    [Fact]
    public void SelfCycleAsCteOfItselfIsRefusedByWith()
    {
        // s.With("c", s): the query is the receiver.
        var s = SelfCycle();
        AssertRefused((out string? r) => s.CanWith("c", s, out r), () => s.With("c", s));
    }

    [Fact]
    public void AcyclicStatementAsItsOwnCteIsRefusedByWith()
    {
        var s = Plain();
        AssertRefused((out string? r) => s.CanWith("c", s, out r), () => s.With("c", s));
    }

    [Fact]
    public void AcyclicReceiverRefusesCyclicQueryInWith()
    {
        var s = SelfCycle();
        AssertRefused((out string? r) => Plain().CanWith("c", s, out r), () => Plain().With("c", s));
    }

    [Fact]
    public void TwoStatementCycleIsRefusedByWith()
    {
        var (a, b) = TwoStatementCycle();
        AssertRefused((out string? r) => a.CanWith("c", b, out r), () => a.With("c", b));
        AssertRefused((out string? r) => Sql.Select("c").From("v").CanWith("c", a, out r), () => Sql.Select("c").From("v").With("c", a));
    }

    // ---- CanFrom with a table reference, which is added as given ----

    /// <summary>A derived table over a query body, shared rather than copied, as the table reference is used as given.</summary>
    private static QueryDerivedTable DerivedOver(QueryExpression body) => new() { QueryExpression = body, Alias = Sql.Id("d") };

    [Fact]
    public void DerivedTableOverTheReceiverBodyIsRefusedByFromTable()
    {
        // The table holds the receiver's query block. From adds the table to that block's FROM, which would make the block contain itself.
        var s = Plain();
        var table = DerivedOver(s.QueryExpression);
        AssertRefused((out string? r) => s.CanFrom(table, out r), () => s.From(table));
    }

    [Fact]
    public void JoinHoldingTheReceiverBodyIsRefusedByFromTable()
    {
        var s = Plain();
        var join = new QualifiedJoin
        {
            QualifiedJoinType = QualifiedJoinType.Inner,
            FirstTableReference = Sql.Table("dbo.V"),
            SecondTableReference = DerivedOver(s.QueryExpression),
            SearchCondition = Sql.Col("x").Eq(Sql.Lit(1)),
        };
        AssertRefused((out string? r) => s.CanFrom(join, out r), () => s.From(join));
    }

    [Fact]
    public void CyclicTableReferenceIsRefusedByFromTable()
    {
        var table = DerivedOver(SelfCycle().QueryExpression);
        var receiver = Plain();
        AssertRefused((out string? r) => receiver.CanFrom(table, out r), () => receiver.From(table));
    }

    [Fact]
    public void AcyclicDerivedTableIsStillAcceptedByFromTable()
    {
        var receiver = Plain();
        var table = Sql.Select("c").From("v").AsDerivedTable("d");
        Assert.True(receiver.CanFrom(table, out var reason), reason);
        receiver.From(table);
        Assert.Contains("FROM", receiver.ToSql());
    }

    // ---- joins with a table reference, which are added to the statement's FROM as given ----

    [Fact]
    public void DerivedTableOverTheReceiverBodyIsRefusedByLeftJoin()
    {
        var s = Plain();
        var table = DerivedOver(s.QueryExpression);
        var on = Sql.Col("x").Eq(Sql.Lit(1));
        AssertRefused((out string? r) => s.CanLeftJoin(table, on, out r), () => s.LeftJoin(table, on));
    }

    [Fact]
    public void CyclicTableReferenceIsRefusedByLeftJoin()
    {
        var table = DerivedOver(SelfCycle().QueryExpression);
        var receiver = Plain();
        var on = Sql.Col("x").Eq(Sql.Lit(1));
        AssertRefused((out string? r) => receiver.CanLeftJoin(table, on, out r), () => receiver.LeftJoin(table, on));
    }

    [Fact]
    public void DerivedTableOverTheReceiverBodyIsRefusedByCrossJoinAndJoin()
    {
        // These two have no Can* overload, so the method is the only check. Each refuses with the cycle message, before it changes the statement.
        var s = Plain();
        var table = DerivedOver(s.QueryExpression);
        var on = Sql.Col("x").Eq(Sql.Lit(1));
        AssertThrowsCycle(() => s.CrossJoin(table));
        AssertThrowsCycle(() => s.Join(table, on));
    }

    [Fact]
    public void AcyclicTableReferenceIsStillAcceptedByLeftJoin()
    {
        var receiver = Plain();
        var on = Sql.Col("x").Eq(Sql.Lit(1));
        Assert.True(receiver.CanLeftJoin(Sql.Table("dbo.V"), on, out var reason), reason);
        receiver.LeftJoin(Sql.Table("dbo.V"), on);
        Assert.Contains("LEFT", receiver.ToSql());
    }

    // ---- DeepClone, ToSql, Validate, TryToSql and TryValidate ----

    [Fact]
    public void DeepCloneRefusesACyclicTree()
    {
        var s = SelfCycle();
        AssertThrowsCycle(() => s.DeepClone());
        var (a, _) = TwoStatementCycle();
        AssertThrowsCycle(() => a.DeepClone());
    }

    [Fact]
    public void DeepCloneRefusesACyclicExpression()
    {
        // The cycle is reached through an IN subquery, so the root is an expression's owner, not the statement itself.
        var query = Sql.Select("a").From("t");
        RawWhere(query, Sql.Col("x").In(query));
        AssertThrowsCycle(() => query.DeepClone());
        AssertThrowsCycle(() => WhereOf(query).DeepClone());
    }

    [Fact]
    public void ToSqlRefusesACyclicTree()
    {
        var s = SelfCycle();
        AssertThrowsCycle(() => s.ToSql());
        var (a, _) = TwoStatementCycle();
        AssertThrowsCycle(() => a.ToSql());
    }

    [Fact]
    public void ValidateRefusesACyclicTree()
    {
        var s = SelfCycle();
        AssertThrowsCycle(() => s.Validate());
        var (a, _) = TwoStatementCycle();
        AssertThrowsCycle(() => a.Validate());
    }

    [Fact]
    public void TryToSqlReturnsFalseForACyclicTree()
    {
        var s = SelfCycle();
        var (ok, sql, error) = RunWithin(() =>
        {
            var result = s.TryToSql(out var text, out var message);
            return (result, text, message);
        });
        Assert.False(ok);
        Assert.Null(sql);
        Assert.Equal(ContainsItself, error);

        var (a, _) = TwoStatementCycle();
        var (ok2, _, error2) = RunWithin(() =>
        {
            var result = a.TryToSql(out var text, out var message);
            return (result, text, message);
        });
        Assert.False(ok2);
        Assert.Equal(ContainsItself, error2);
    }

    [Fact]
    public void TryValidateReturnsFalseForACyclicTree()
    {
        var s = SelfCycle();
        var (ok, error) = RunWithin(() =>
        {
            var result = s.TryValidate(out var message);
            return (result, message);
        });
        Assert.False(ok);
        Assert.Equal(ContainsItself, error);

        var (a, _) = TwoStatementCycle();
        var (ok2, error2) = RunWithin(() =>
        {
            var result = a.TryValidate(out var message);
            return (result, message);
        });
        Assert.False(ok2);
        Assert.Equal(ContainsItself, error2);
    }

    // ---- acyclic trees stay clean, and the deep case still works ----

    [Fact]
    public void AcyclicTreeWithTheSameSubqueryInTwoPlacesIsNotACycle()
    {
        // A shared subquery is a DAG, not a cycle, so every method that refuses a cycle still accepts it.
        var shared = Plain();
        var outer = Sql.Select("a").From("t").Where(Sql.Exists(shared)).AndWhere(Sql.Exists(shared));
        Assert.True(outer.CanAsDerivedTable("x", out _));
        Assert.True(outer.TryValidate(out _));
        Assert.True(outer.DeepClone() is not null);
    }

    [Fact]
    public void DeepAcyclicTreeStillClonesChecksAndPrints()
    {
        // 2000 nested ANDs. The cycle walk is iterative, and the copy and printer recurse no deeper than the library already does.
        BooleanExpression condition = Sql.Col("x").Eq(Sql.Lit(0));
        for (var i = 1; i < 2000; i++) condition = condition.And(Sql.Col("x").Eq(Sql.Lit(i)));
        var statement = Sql.Select("a").From("t").Where(condition);

        Assert.True(statement.CanAsDerivedTable("d", out _));
        var copy = statement.DeepClone();
        Assert.True(FragmentComparer.StructurallyEqual(statement, copy));
        Assert.True(statement.TryValidate(out _));
        Assert.False(string.IsNullOrEmpty(statement.ToSql()));
    }
}
