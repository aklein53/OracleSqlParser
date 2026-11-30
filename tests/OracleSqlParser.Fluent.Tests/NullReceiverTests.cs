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
}
