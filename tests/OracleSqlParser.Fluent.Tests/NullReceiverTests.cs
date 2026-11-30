using System.Reflection;
using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// Every public extension method on a statement must refuse a null receiver with <see cref="ArgumentNullException"/> that names
/// the receiver, before it looks at any argument. The methods are found by reflection, so a new method is covered without a
/// new test; the count below is there so that a method cannot be added or dropped without this file being looked at.
/// </summary>
public class NullReceiverTests
{
    /// <summary>
    /// Calls the method with a null receiver and every other argument null (or default for a value type). Passing nulls is
    /// deliberate: the receiver check must come first, so the reported parameter is always the receiver.
    /// </summary>
    private static void AssertNullReceiverRejected(MethodInfo method)
    {
        var args = method.GetParameters()
            .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
            .ToArray();
        var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, args));
        var inner = Assert.IsType<ArgumentNullException>(ex.InnerException);
        Assert.True(inner.ParamName == "statement",
            $"{method.DeclaringType!.Name}.{method.Name} reported '{inner.ParamName}' for a null receiver.");
    }

    private static List<MethodInfo> PublicMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.DeclaringType == type && m.GetParameters().Length > 0 && m.GetParameters()[0].Name == "statement")
            .ToList();

    [Fact]
    public void EverySelectExtensionMethodRejectsANullReceiver()
    {
        var methods = PublicMethods(typeof(SelectExtensions));
        Assert.Equal(54, methods.Count);
        foreach (var method in methods) AssertNullReceiverRejected(method);
    }

    [Fact]
    public void EveryDmlExtensionMethodRejectsANullReceiver()
    {
        var methods = PublicMethods(typeof(DmlExtensions));
        Assert.Equal(24, methods.Count);
        foreach (var method in methods) AssertNullReceiverRejected(method);
    }

    [Fact]
    public void NullReceiverIsReportedAsStatementForChainedCalls()
    {
        SelectStatement? none = null;
        var ex = Assert.Throws<ArgumentNullException>(() => none!.Where(Sql.Lit(1)).OrderBy("x"));
        Assert.Equal("statement", ex.ParamName);
    }

    // ---- null elements and name arguments report the caller's parameter ----

    private static void AssertNullArgument(Action action, string paramName)
    {
        var ex = Assert.Throws<ArgumentNullException>(action);
        Assert.Equal(paramName, ex.ParamName);
    }

    [Fact]
    public void NullElementInGroupByNamesColumns() =>
        AssertNullArgument(() => Sql.Select("a").From("t").GroupBy(new string[] { null! }), "columns");

    [Fact]
    public void NullElementInAddColumnsNamesColumns() =>
        AssertNullArgument(() => Sql.Select("a").From("t").AddColumns(new string[] { null! }), "columns");

    [Fact]
    public void NullElementInForUpdateOfNamesColumns() =>
        AssertNullArgument(() => Sql.Select("a").From("t").ForUpdateOf(new string[] { null! }), "columns");

    [Fact]
    public void NullNameInOrderByNamesColumn() =>
        AssertNullArgument(() => Sql.Select("a").From("t").OrderBy((string)null!), "column");

    [Fact]
    public void NullNameInOrderByDescWithNullsNamesColumn() =>
        AssertNullArgument(() => Sql.Select("a").From("t").OrderByDesc((string)null!, NullsOrdering.First), "column");

    [Fact]
    public void NullTableInFromNamesTable() =>
        AssertNullArgument(() => Sql.Select("a").From((string)null!), "table");

    [Fact]
    public void NullTableInJoinNamesTable() =>
        AssertNullArgument(() => Sql.Select("a").From("t").Join((string)null!, null, Sql.Lit(1).Eq(Sql.Lit(1))), "table");

    [Fact]
    public void NullElementInInsertColumnsNamesColumns() =>
        AssertNullArgument(() => Sql.InsertInto("t").Columns(new string[] { null! }), "columns");

    [Fact]
    public void NullColumnInSetNamesColumn() =>
        AssertNullArgument(() => Sql.Update("t").Set((string)null!, Sql.Lit(1)), "column");

    [Fact]
    public void NullElementInReturningColumnsNamesColumns() =>
        AssertNullArgument(() => Sql.InsertInto("t").Returning(new string[] { null! }, [":x"]), "columns");

    [Fact]
    public void NullElementInReturningIntoNamesInto() =>
        AssertNullArgument(() => Sql.InsertInto("t").Returning(["id"], new string[] { null! }), "into");

    [Fact]
    public void NullColumnInWhenMatchedUpdateNamesSet() =>
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenMatchedUpdate(((string)null!, Sql.Lit(1))), "set");

    [Fact]
    public void NullColumnInWhenNotMatchedInsertNamesColumns() =>
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenNotMatchedInsert(new string[] { null! }, [Sql.Lit(1)]), "columns");

    [Fact]
    public void NullTableInUsingNamesTable() =>
        AssertNullArgument(() => Sql.MergeInto("t").Using((string)null!), "table");
}
