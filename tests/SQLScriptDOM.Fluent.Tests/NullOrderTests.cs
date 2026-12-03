using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent.Tests;

/// <summary>
/// The null rule: every public method checks its reference arguments for null first, in declared parameter order (the receiver first), before any
/// other check, and throws <see cref="ArgumentNullException"/> naming that parameter. A refusal of a bad name or a cycle therefore never hides a null
/// argument. The reflection test covers every public static method with two or more reference parameters; the explicit cases are the places where a
/// refusal used to win over a later null.
/// </summary>
public class NullOrderTests
{
    private static bool IsReference(ParameterInfo parameter) => !parameter.ParameterType.IsByRef && !parameter.ParameterType.IsValueType;

    /// <summary>A parameter the method accepts as null (declared nullable), so the method is not required to refuse null for it.</summary>
    private static bool AcceptsNull(ParameterInfo parameter) =>
        new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable;

    /// <summary>The argument for a parameter in an all-null call: null for a reference or nullable, the default for a value, and null for an out.</summary>
    private static object? NullOrDefault(ParameterInfo parameter) =>
        parameter.ParameterType.IsValueType && !parameter.ParameterType.IsByRef ? Activator.CreateInstance(parameter.ParameterType) : null;

    [Fact]
    public void EveryPublicStaticMethodWithTwoReferenceParametersRefusesTheFirstNullFirst()
    {
        var assembly = typeof(Sql).Assembly;
        var failures = new List<string>();
        var checkedCount = 0;
        foreach (var type in assembly.GetExportedTypes().Where(t => t.IsAbstract && t.IsSealed))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.IsGenericMethodDefinition || method.IsSpecialName) continue;
                var parameters = method.GetParameters();
                var references = parameters.Where(p => !p.IsOut && IsReference(p)).ToList();
                if (references.Count < 2 || AcceptsNull(references[0])) continue;
                checkedCount++;

                var signature = $"{type.Name}.{method.Name}({string.Join(", ", parameters.Select(p => p.ParameterType.Name + " " + p.Name))})";
                var arguments = parameters.Select(NullOrDefault).ToArray();
                try
                {
                    method.Invoke(null, arguments);
                    failures.Add($"{signature}: no exception for an all-null call");
                }
                catch (TargetInvocationException wrapped) when (wrapped.InnerException is ArgumentNullException nullArgument)
                {
                    if (nullArgument.ParamName != references[0].Name)
                        failures.Add($"{signature}: reported '{nullArgument.ParamName}', expected '{references[0].Name}'");
                }
                catch (TargetInvocationException wrapped)
                {
                    failures.Add($"{signature}: threw {wrapped.InnerException?.GetType().Name}: {wrapped.InnerException?.Message}");
                }
            }
        }

        // The count guards the test itself: if reflection found nothing, the test would pass for the wrong reason.
        Assert.True(checkedCount >= 40, $"Only {checkedCount} methods were checked.");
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
