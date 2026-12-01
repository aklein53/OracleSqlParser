using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// Every public extension method must refuse a null receiver with <see cref="ArgumentNullException"/> that names the receiver, before it looks at any
/// argument. The methods are found by reflection, so a new method is covered without a new test. The counts below make a method being added or
/// dropped visible in review.
/// </summary>
public class NullReceiverTests
{
    private static List<MethodInfo> ExtensionMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.DeclaringType == type && !m.IsGenericMethodDefinition && m.GetParameters().Length > 0)
            .Where(m => m.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false))
            .ToList();

    private static void AssertNullReceiverRejected(MethodInfo method)
    {
        var args = method.GetParameters()
            .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
            .ToArray();
        var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, args));
        var inner = Assert.IsType<ArgumentNullException>(ex.InnerException);
        Assert.True(
            inner.ParamName == method.GetParameters()[0].Name,
            $"{method.DeclaringType!.Name}.{method.Name} reported '{inner.ParamName}' for a null receiver; expected '{method.GetParameters()[0].Name}'.");
    }

    [Fact]
    public void EverySelectExtensionMethodRejectsANullReceiver()
    {
        var methods = ExtensionMethods(typeof(SelectExtensions));
        Assert.Equal(66, methods.Count);
        foreach (var method in methods) AssertNullReceiverRejected(method);
    }

    [Fact]
    public void EveryExpressionExtensionMethodRejectsANullReceiver()
    {
        var methods = ExtensionMethods(typeof(ExpressionExtensions));
        Assert.Equal(25, methods.Count);
        foreach (var method in methods) AssertNullReceiverRejected(method);
    }

    [Fact]
    public void EveryFunctionAndWindowExtensionMethodRejectsANullReceiver()
    {
        var methods = ExtensionMethods(typeof(FunctionExtensions)).Concat(ExtensionMethods(typeof(WindowExtensions))).ToList();
        Assert.Equal(9, methods.Count);
        foreach (var method in methods) AssertNullReceiverRejected(method);
    }

    [Fact]
    public void NullReceiverIsReportedAsStatementForChainedCalls()
    {
        SelectStatement? none = null;
        var ex = Assert.Throws<ArgumentNullException>(() => none!.Where(Sql.Lit(1).Eq(Sql.Lit(1))).OrderBy("x"));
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
    public void NullNameInOrderByNamesColumn() =>
        AssertNullArgument(() => Sql.Select("a").From("t").OrderBy((string)null!), "column");

    [Fact]
    public void NullTableInFromNamesTable() =>
        AssertNullArgument(() => Sql.Select("a").From((string)null!), "table");

    [Fact]
    public void NullTableInJoinNamesTable() =>
        AssertNullArgument(() => Sql.Select("a").From("t").Join((string)null!, Sql.Lit(1).Eq(Sql.Lit(1))), "table");

    [Fact]
    public void NullElementInPartitionByNamesColumns() =>
        AssertNullArgument(() => Sql.Window().PartitionBy(new string[] { null! }), "columns");

    [Fact]
    public void NullElementInPartitionByExpressionsNamesExpressions() =>
        AssertNullArgument(() => Sql.Window().PartitionBy(new ScalarExpression[] { null! }), "expressions");

    [Fact]
    public void NullNameInUnionNamesOther() =>
        AssertNullArgument(() => Sql.Select("a").From("t").Union(null!), "other");

    [Fact]
    public void NullQueryInWithNamesQuery() =>
        AssertNullArgument(() => Sql.Select("a").From("t").With("c", null!), "query");
}
