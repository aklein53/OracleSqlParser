using System.Collections;
using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The null rule: every public method checks its reference arguments for null first, in declared parameter order (the receiver first), before any
/// other check, and throws <see cref="ArgumentNullException"/> naming that parameter. A refusal of a bad name or a cycle therefore never hides a null
/// argument. The reflection tests call each public method once per reference position with a null there, and the other arguments valid or, in a second
/// pass, values the method would refuse (a bad name, a cyclic query). The explicit cases are the places where a refusal used to win over a later null.
/// </summary>
public class NullOrderTests
{
    // ---- the reflection harness ----

    /// <summary>Public static methods, and the public instance methods of CaseBuilder, that take at least one reference argument.</summary>
    private static IEnumerable<MethodInfo> PublicMethods()
    {
        var assembly = typeof(Sql).Assembly;
        foreach (var type in assembly.GetExportedTypes().Where(t => t.IsAbstract && t.IsSealed))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (!method.IsGenericMethodDefinition && !method.IsSpecialName) yield return method;
            }
        }

        foreach (var method in typeof(CaseBuilder).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (!method.IsSpecialName) yield return method;
        }
    }

    private static bool IsReference(ParameterInfo parameter) => !parameter.ParameterType.IsByRef && !parameter.ParameterType.IsValueType;

    /// <summary>A reference parameter that is checked for null: an out parameter is not an input, and a parameter declared nullable may be null.</summary>
    private static bool IsCheckedReference(ParameterInfo parameter) =>
        !parameter.IsOut && IsReference(parameter) && new NullabilityInfoContext().Create(parameter).WriteState != NullabilityState.Nullable;

    /// <summary>Calls a method with the given arguments for the instance (null for static methods).</summary>
    private static object? InvokeWith(MethodInfo method, object?[] arguments) =>
        method.Invoke(method.IsStatic ? null : Sql.Case(), arguments);

    /// <summary>
    /// A sample value of a type. A valid one builds a query, a condition or an expression that the builders accept. A refusable one is a fragment
    /// the builders refuse when it is attached: a bad name, or a query that contains itself. Null is returned for a type the harness does not know,
    /// and the caller then fails, so no method is skipped silently.
    /// </summary>
    private static object? Sample(Type type, bool refusable)
    {
        if (type == typeof(string)) return refusable ? "bad name!" : "u";
        if (type == typeof(SelectStatement) || type == typeof(TSqlFragment) || type == typeof(TSqlStatement))
            return refusable ? Cyclic() : Sql.Select("a").From("t");
        if (type == typeof(TableReference) || type == typeof(NamedTableReference))
            return refusable ? new QueryDerivedTable { QueryExpression = Cyclic().QueryExpression, Alias = Sql.Id("d") } : Sql.Table("dbo.U");
        if (type == typeof(BooleanExpression)) return refusable ? Sql.Exists(Cyclic()) : Sql.Col("x").Eq(Sql.Lit(1));
        if (type == typeof(ScalarExpression)) return refusable ? Sql.Subquery(Cyclic()) : Sql.Col("x");
        if (type == typeof(Identifier)) return Sql.Id("u");
        if (type == typeof(SelectElement)) return Sql.Col("x").As("u");
        if (type == typeof(OverClause)) return Sql.Window();
        if (type == typeof(SqlScriptGeneratorOptions)) return new SqlScriptGeneratorOptions();
        if (type.IsArray)
        {
            var array = Array.CreateInstance(type.GetElementType()!, 1);
            array.SetValue(Sample(type.GetElementType()!, refusable), 0);
            return array;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()[0]))!;
            list.Add(Sample(type.GetGenericArguments()[0], refusable));
            return list;
        }

        return null;
    }

    /// <summary>A query that contains itself, through its own WHERE. Its own cycle makes every attach of it refused.</summary>
    private static SelectStatement Cyclic()
    {
        var query = Sql.Select("a").From("t");
        ((QuerySpecification)query.QueryExpression!).WhereClause = new WhereClause { SearchCondition = Sql.Exists(query) };
        return query;
    }

    /// <summary>The arguments of a call: a sample for each reference parameter, null at <paramref name="nullAt"/>, and a default for each value.</summary>
    private static object?[] Arguments(MethodInfo method, int? nullAt, bool refusable, List<string> unknown)
    {
        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (parameter.IsOut) continue;
            if (!IsReference(parameter))
            {
                arguments[i] = parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
                continue;
            }

            if (i == nullAt) continue;
            arguments[i] = Sample(parameter.ParameterType, refusable);
            if (arguments[i] is null && new NullabilityInfoContext().Create(parameter).WriteState != NullabilityState.Nullable)
                unknown.Add($"{method.DeclaringType!.Name}.{method.Name} parameter {parameter.Name} ({parameter.ParameterType.Name})");
        }

        return arguments;
    }

    private static string Signature(MethodInfo method) =>
        $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})";

    /// <summary>Runs one call with a null at <paramref name="position"/>, and returns a failure line, or null when the call names that parameter.</summary>
    private static string? CheckNullAt(MethodInfo method, int position, bool refusable, List<string> unknown)
    {
        var parameter = method.GetParameters()[position];
        var arguments = Arguments(method, position, refusable, unknown);
        try
        {
            InvokeWith(method, arguments);
            return $"{Signature(method)}: no exception with null {parameter.Name}";
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is ArgumentNullException nullArgument)
        {
            return nullArgument.ParamName == parameter.Name
                ? null
                : $"{Signature(method)}: null {parameter.Name} reported as '{nullArgument.ParamName}'";
        }
        catch (TargetInvocationException wrapped)
        {
            return $"{Signature(method)}: null {parameter.Name} threw {wrapped.InnerException?.GetType().Name}: {wrapped.InnerException?.Message}";
        }
    }

    // ---- the tests ----

    [Fact]
    public void SingleReferenceParameterIsNamedInItsOwnNullArgument()
    {
        var failures = new List<string>();
        var unknown = new List<string>();
        var checkedCount = 0;
        foreach (var method in PublicMethods())
        {
            var parameters = method.GetParameters();
            var positions = Enumerable.Range(0, parameters.Length).Where(i => IsCheckedReference(parameters[i])).ToList();
            if (positions.Count != 1) continue;
            checkedCount++;
            if (CheckNullAt(method, positions[0], refusable: false, unknown) is { } failure) failures.Add(failure);
        }

        Assert.Empty(unknown);
        Assert.True(checkedCount >= 30, $"Only {checkedCount} single-reference methods were checked.");
        Assert.Empty(failures);
    }

    [Fact]
    public void EveryReferenceParameterIsCheckedFirstWhenItIsNullWithValidValuesElsewhere()
    {
        AssertEveryPositionNamed(refusable: false);
    }

    [Fact]
    public void EveryReferenceParameterIsCheckedFirstWhenTheOthersWouldBeRefused()
    {
        // A bad name, or a query that contains itself, in every other position. A refusal must not come before a null.
        AssertEveryPositionNamed(refusable: true);
    }

    private static void AssertEveryPositionNamed(bool refusable)
    {
        var failures = new List<string>();
        var unknown = new List<string>();
        var methods = 0;
        var positions = 0;
        foreach (var method in PublicMethods())
        {
            var parameters = method.GetParameters();
            var checkedPositions = Enumerable.Range(0, parameters.Length).Where(i => IsCheckedReference(parameters[i])).ToList();
            if (checkedPositions.Count < 2) continue;
            methods++;
            foreach (var position in checkedPositions)
            {
                positions++;
                if (CheckNullAt(method, position, refusable, unknown) is { } failure) failures.Add(failure);
            }
        }

        Assert.Empty(unknown);
        Assert.True(methods >= 40, $"Only {methods} methods with two or more reference parameters were checked.");
        Assert.True(positions >= 100, $"Only {positions} positions were checked.");
        Assert.Empty(failures);
    }

    [Fact]
    public void ANullItemInAnArrayIsNamedByTheArray()
    {
        // An array argument whose item is null is refused under the array's name, and no other check runs first.
        var failures = new List<string>();
        foreach (var method in PublicMethods())
        {
            var parameters = method.GetParameters();
            for (var position = 0; position < parameters.Length; position++)
            {
                var parameter = parameters[position];
                if (!IsCheckedReference(parameter) || !parameter.ParameterType.IsArray) continue;
                var unknown = new List<string>();
                var arguments = Arguments(method, null, refusable: true, unknown);
                var nullItem = Array.CreateInstance(parameter.ParameterType.GetElementType()!, 1);
                arguments[position] = nullItem;
                try
                {
                    InvokeWith(method, arguments);
                    failures.Add($"{Signature(method)}: no exception for a null item in {parameter.Name}");
                }
                catch (TargetInvocationException wrapped) when (wrapped.InnerException is ArgumentNullException nullArgument)
                {
                    if (nullArgument.ParamName != parameter.Name)
                        failures.Add($"{Signature(method)}: null item in {parameter.Name} reported as '{nullArgument.ParamName}'");
                }
                catch (TargetInvocationException wrapped)
                {
                    failures.Add($"{Signature(method)}: null item in {parameter.Name} threw {wrapped.InnerException?.GetType().Name}: {wrapped.InnerException?.Message}");
                }
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void CaseBuilderInstanceMethodsRefuseTheFirstNullFirst()
    {
        var when = Assert.Throws<ArgumentNullException>(() => Sql.Case().When((BooleanExpression)null!, Sql.Lit(1)));
        Assert.Equal("when", when.ParamName);
        var then = Assert.Throws<ArgumentNullException>(() => Sql.Case().When((ScalarExpression)null!, (ScalarExpression)null!));
        Assert.Equal("when", then.ParamName);
    }

    // ---- where a refusal used to win over a later null, the null now wins ----

    private static SelectStatement Joined() => Sql.Select("a.x").From("dbo.Assets", "a");

    /// <summary>A table reference that holds the receiver's query block, which the join would refuse as a cycle.</summary>
    private static TableReference CyclicTable(SelectStatement receiver) => new QueryDerivedTable { QueryExpression = receiver.QueryExpression, Alias = Sql.Id("d") };

    [Fact]
    public void ABadTableNameDoesNotHideANullConditionOnAnyNamedJoin()
    {
        var statement = Joined();
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.Join("bad name!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.RightJoin("bad name!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.FullJoin("bad name!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.LeftJoin("bad name!", (BooleanExpression)null!)).ParamName);
    }

    [Fact]
    public void ABadAliasDoesNotHideANullConditionOnAliasedJoins()
    {
        var statement = Joined();
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.Join("dbo.U", "bad alias!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.RightJoin("dbo.U", "bad alias!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.FullJoin("dbo.U", "bad alias!", (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.LeftJoin("dbo.U", "bad alias!", (BooleanExpression)null!)).ParamName);
    }

    [Fact]
    public void ABadTableOrAliasIsNamedAsItsParameterInEveryStringJoin()
    {
        // The string-table joins name a bad table "table" and a bad alias "alias", as the TableReference-free overloads always have.
        var on = Sql.Col("x").Eq(Sql.Lit(1));
        var statement = Joined();
        Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => statement.Join("bad name!", on)).ParamName);
        Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => statement.RightJoin("bad name!", on)).ParamName);
        Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => statement.FullJoin("bad name!", on)).ParamName);
        Assert.Equal("table", Assert.ThrowsAny<ArgumentException>(() => statement.LeftJoin("bad name!", on)).ParamName);
        Assert.Equal("alias", Assert.ThrowsAny<ArgumentException>(() => statement.Join("dbo.U", "bad alias!", on)).ParamName);
        Assert.Equal("alias", Assert.ThrowsAny<ArgumentException>(() => statement.RightJoin("dbo.U", "bad alias!", on)).ParamName);
        Assert.Equal("alias", Assert.ThrowsAny<ArgumentException>(() => statement.FullJoin("dbo.U", "bad alias!", on)).ParamName);
        Assert.Equal("alias", Assert.ThrowsAny<ArgumentException>(() => statement.LeftJoin("dbo.U", "bad alias!", on)).ParamName);
    }

    [Fact]
    public void ACyclicTableDoesNotHideANullConditionOnTheTableJoins()
    {
        var statement = Joined();
        var table = CyclicTable(statement);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.Join(table, (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.LeftJoin(table, (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.RightJoin(table, (BooleanExpression)null!)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.FullJoin(table, (BooleanExpression)null!)).ParamName);
    }

    [Fact]
    public void ThePredicatesThrowTheNullRatherThanReportIt()
    {
        // A Can* predicate throws for a null argument, as its method does, and does not return a refusal for it.
        var statement = Joined();
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.CanLeftJoin("bad name!", (BooleanExpression)null!, out _)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.CanLeftJoin("dbo.U", "bad alias!", (BooleanExpression)null!, out _)).ParamName);
        Assert.Equal("on", Assert.Throws<ArgumentNullException>(() => statement.CanLeftJoin(CyclicTable(statement), (BooleanExpression)null!, out _)).ParamName);
    }

    [Fact]
    public void ANullItemInAListIsRefusedBeforeACyclicItemBeforeIt()
    {
        var statement = Sql.Select("a").From("t");
        var cyclic = new ScalarSubquery { QueryExpression = statement.QueryExpression };
        Assert.Equal("expressions", Assert.Throws<ArgumentNullException>(() => statement.GroupBy(new ScalarExpression[] { cyclic, null! })).ParamName);
    }

    [Fact]
    public void ASetOperationWithANullOtherIsNamedBeforeAnythingElse()
    {
        var statement = Sql.Select("a").From("t");
        Assert.Equal("other", Assert.Throws<ArgumentNullException>(() => statement.Union((SelectStatement)null!)).ParamName);
        Assert.Equal("statement", Assert.Throws<ArgumentNullException>(() => ((SelectStatement)null!).Union(statement)).ParamName);
    }
}
