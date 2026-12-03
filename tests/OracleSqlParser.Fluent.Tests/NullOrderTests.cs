using System.Reflection;
using OracleSqlParser;
using OracleSqlParser.Fluent;

namespace OracleSqlParser.Fluent.Tests;

/// <summary>
/// The order of the null checks. Every public method checks its arguments for null first, in declared parameter order (the receiver
/// first), before any other check, so a call with several nulls names the first of them. A null that is reported after a refusal would
/// hide the caller's bug behind a message about the data, which is why this order is pinned here.
/// </summary>
public class NullOrderTests
{
    private static readonly Type[] PublicTypes = typeof(SelectExtensions).Assembly.GetExportedTypes()
        .Where(t => t.Namespace == "OracleSqlParser.Fluent")
        .ToArray();

    /// <summary>A reference parameter that a null can be passed for. An out parameter is not an argument the caller supplies.</summary>
    private static bool IsReference(ParameterInfo p) => !p.ParameterType.IsByRef && !p.ParameterType.IsValueType;

    /// <summary>Every public method of the library's public types that takes at least two reference arguments.</summary>
    private static List<MethodInfo> MethodsWithTwoReferenceArguments() => PublicTypes
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName && !m.IsGenericMethodDefinition && m.GetParameters().Count(IsReference) >= 2)
        .ToList();

    /// <summary>
    /// The receiver for an instance method. The only public instance methods of the library are on <see cref="CaseBuilder"/>, and
    /// the constructor is internal, so a builder comes from <c>Sql.Case()</c>.
    /// </summary>
    private static object? Receiver(MethodInfo method) => method.IsStatic ? null : Sql.Case();

    /// <summary>The arguments with every reference parameter null, and a default value for every value parameter.</summary>
    private static object?[] AllNullArguments(MethodInfo method) => method.GetParameters()
        .Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
        .ToArray();

    /// <summary>
    /// A valid receiver for an extension method, by the type of its first parameter, or null when the type is not one the test builds.
    /// The receiver is valid, so a null argument is the first problem the method can find.
    /// </summary>
    private static object? ValidReceiver(Type type)
    {
        if (type == typeof(SelectStatement)) return Sql.Select("a").From("t");
        if (type == typeof(InsertStatement)) return Sql.InsertInto("t");
        if (type == typeof(UpdateStatement)) return Sql.Update("t");
        if (type == typeof(DeleteStatement)) return Sql.DeleteFrom("t");
        if (type == typeof(MergeStatement)) return Sql.MergeInto("t");
        if (type == typeof(WindowSpec)) return Sql.Window();
        if (type == typeof(FunctionCall)) return Sql.Func("f");
        if (type == typeof(SqlNode) || type == typeof(Expression)) return Sql.Lit(1);
        return null;
    }

    [Fact]
    public void EveryExtensionMethodWithAValidReceiverReportsItsFirstNullArgument()
    {
        // The receiver is valid and every other argument is null. The first required argument after it must be the one reported,
        // so a refusal that depends on the receiver's state cannot come before a null argument. Optional arguments (with a default,
        // such as ToSql's options) are not required, so a null there is a value, not a missing argument, and are not checked.
        var violations = new List<string>();
        var checkedCount = 0;
        foreach (var method in MethodsWithTwoReferenceArguments().Where(m => m.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)))
        {
            var parameters = method.GetParameters();
            var receiver = ValidReceiver(parameters[0].ParameterType);
            var required = parameters.Skip(1).FirstOrDefault(p => IsReference(p) && !p.HasDefaultValue);
            if (receiver is null || required is null) continue;
            checkedCount++;

            var args = AllNullArguments(method);
            args[0] = receiver;
            var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, args));
            if (ex.InnerException is not ArgumentNullException inner || inner.ParamName != required.Name)
                violations.Add($"{method.DeclaringType!.Name}.{method.Name}: expected '{required.Name}', got {ex.InnerException?.GetType().Name} '{(ex.InnerException as ArgumentNullException)?.ParamName ?? ex.InnerException?.Message}'");
        }
        Assert.True(checkedCount >= 60, $"Only {checkedCount} methods were checked.");
        Assert.True(violations.Count == 0, "A refusal comes before a null argument:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void EveryPublicMethodWithTwoReferenceArgumentsReportsItsFirstNullParameter()
    {
        var methods = MethodsWithTwoReferenceArguments();
        // The count is a guard against the reflection finding nothing; a new method only needs this file to be looked at if it drops out.
        Assert.True(methods.Count >= 80, $"Only {methods.Count} methods were found.");

        var violations = new List<string>();
        foreach (var method in methods)
        {
            var expected = method.GetParameters()[0].Name;
            var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(Receiver(method), AllNullArguments(method)));
            if (ex.InnerException is not ArgumentNullException inner || inner.ParamName != expected)
                violations.Add($"{method.DeclaringType!.Name}.{method.Name}: expected '{expected}', got {ex.InnerException?.GetType().Name} '{(ex.InnerException as ArgumentNullException)?.ParamName ?? ex.InnerException?.Message}'");
        }
        Assert.True(violations.Count == 0, "Null checks out of order:\n" + string.Join("\n", violations));
    }

    // ---- a null argument wins over a refusal that the same call would otherwise report first ----

    private static void AssertNullArgument(Action action, string paramName)
    {
        var ex = Assert.Throws<ArgumentNullException>(action);
        Assert.Equal(paramName, ex.ParamName);
    }

    [Fact]
    public void NullAliasWinsOverFromSubqueryWithForUpdate()
    {
        var locked = Sql.Select("id").From("t").ForUpdate();
        var statement = Sql.Select("*");
        AssertNullArgument(() => statement.From(locked, null!), "alias");
        AssertNullArgument(() => statement.CanFrom(locked, null!, out _), "alias");
        // The refusal itself is unchanged when the alias is given.
        Assert.Throws<InvalidOperationException>(() => statement.From(locked, "s"));
    }

    [Fact]
    public void NullConditionWinsOverAJoinOnAnUnparseableTableName()
    {
        var statement = Sql.Select("a").From("t");
        AssertNullArgument(() => statement.Join("level", null!), "on");
        AssertNullArgument(() => statement.LeftJoin("level", null!), "on");
        AssertNullArgument(() => statement.RightJoin("", null!), "on");
        AssertNullArgument(() => statement.FullJoin("t", "a b", null!), "on");
        AssertNullArgument(() => statement.LeftJoin("t", "a b", null!), "on");
    }

    [Fact]
    public void NullConditionWinsOverAJoinWithNoFromItem()
    {
        var noFrom = Sql.Select("a");
        AssertNullArgument(() => noFrom.Join(Sql.Table("t"), null!), "on");
        AssertNullArgument(() => noFrom.Join("t", null!), "on");
        AssertNullArgument(() => noFrom.CanLeftJoin(Sql.Table("t"), null!, out _), "on");
    }

    [Fact]
    public void NullConditionWinsOverAMissingWhenClause()
    {
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenMatchedUpdateWhere(null!), "condition");
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenMatchedDeleteWhere(null!), "condition");
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenNotMatchedWhere(null!), "condition");
    }

    [Fact]
    public void NullConditionWinsOverWhereCurrentOf()
    {
        var update = Sql.Update("t").Where(new CurrentOfExpression { Cursor = Sql.Id("c") });
        AssertNullArgument(() => update.AndWhere(null!), "condition");
        AssertNullArgument(() => update.OrWhere(null!), "condition");
        var delete = Sql.DeleteFrom("t").Where(new CurrentOfExpression { Cursor = Sql.Id("c") });
        AssertNullArgument(() => delete.AndWhere(null!), "condition");
        AssertNullArgument(() => delete.OrWhere(null!), "condition");
    }

    [Fact]
    public void NullColumnNameWinsOverAValueCountRefusal()
    {
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenNotMatchedInsert(new string[] { null! }, []), "columns");
        AssertNullArgument(() => Sql.MergeInto("t").Using("s").WhenNotMatchedInsert(new string[] { "a", "b" }, [Sql.Lit(1), null!]), "values");
    }

    [Fact]
    public void NullValueWinsOverAWidthRefusal()
    {
        var insert = Sql.InsertInto("t").Values(Sql.Lit(1));
        AssertNullArgument(() => insert.Values(Sql.Lit(1), null!), "values");
    }

    [Fact]
    public void NullAssignmentWinsOverAnInvalidColumnName()
    {
        var merge = Sql.MergeInto("t").Using("s");
        AssertNullArgument(() => merge.WhenMatchedUpdate(("a b", Sql.Lit(1)), (null!, Sql.Lit(1))), "set");
        AssertNullArgument(() => merge.WhenMatchedUpdate(("a b", Sql.Lit(1)), ("c", null!)), "set");
    }

    [Fact]
    public void NullTableNameWinsOverAnAliasRefusal()
    {
        AssertNullArgument(() => Sql.InsertInto(null!, "a b"), "table");
        AssertNullArgument(() => Sql.Update(null!, "a b"), "table");
        AssertNullArgument(() => Sql.DeleteFrom(null!, "a b"), "table");
        AssertNullArgument(() => Sql.MergeInto(null!, "a b"), "table");
        AssertNullArgument(() => Sql.Table(null!, "a b"), "name");
    }

    [Fact]
    public void NullRightOperandWinsOverAConditionOperand()
    {
        // A condition is refused as an operand of a comparison, so the null must be reported before the refusal.
        var condition = Sql.Lit(1).Eq(Sql.Lit(1));
        AssertNullArgument(() => condition.Eq(null!), "right");
        AssertNullArgument(() => condition.Between(null!, null!), "low");
        AssertNullArgument(() => condition.Between(Sql.Lit(1), null!), "high");
        AssertNullArgument(() => condition.Like(null!), "pattern");
        AssertNullArgument(() => condition.In((Expression[])null!), "list");
        AssertNullArgument(() => condition.In((SelectStatement)null!), "query");
    }

    [Fact]
    public void NullNameWinsOverNullQueryInWith()
    {
        var statement = Sql.Select("a").From("t");
        AssertNullArgument(() => statement.With(null!, null!), "name");
        AssertNullArgument(() => statement.CanWith(null!, null!, out _), "name");
    }

    [Fact]
    public void NullWindowWinsOverNullColumnName()
    {
        AssertNullArgument(() => ((WindowSpec)null!).OrderBy((string)null!), "window");
        AssertNullArgument(() => ((WindowSpec)null!).OrderByDesc((string)null!, NullsOrdering.First), "window");
    }

    [Fact]
    public void AnInvalidTableNameIsReportedAsTheTableParameter()
    {
        // The table name is checked where the caller's table parameter is known, so the refusal names it and not Sql.Table's "name".
        var statement = Sql.Select("a").From("t");
        var on = Sql.Lit(1).Eq(Sql.Lit(1));
        foreach (var act in new Action[]
        {
            () => Sql.InsertInto("level"),
            () => Sql.Update("level"),
            () => Sql.DeleteFrom("level"),
            () => Sql.MergeInto("level"),
            () => Sql.MergeInto("t").Using("level"),
            () => statement.From("level"),
            () => statement.Join("level", on),
            () => statement.LeftJoin("level", on),
            () => statement.RightJoin("level", on),
            () => statement.FullJoin("level", on),
            () => statement.CrossJoin("level"),
            () => statement.Join("level", "x", on),
            () => statement.LeftJoin("level", "x", on),
            () => statement.RightJoin("level", "x", on),
            () => statement.FullJoin("level", "x", on),
            () => statement.CrossJoin("level", "x"),
        })
        {
            var ex = Assert.Throws<ArgumentException>(act);
            Assert.Equal("table", ex.ParamName);
        }
    }

    // ---- every method with a reference argument names that argument, and a null at any position is reported there ----

    /// <summary>
    /// Every public method of the library's public types that takes at least one reference argument. A method with a single one
    /// (such as <c>Sql.InsertInto(string table)</c>) must name it too, not the name of a method it delegates to.
    /// </summary>
    private static List<MethodInfo> MethodsWithAReferenceArgument() => PublicTypes
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName && !m.IsGenericMethodDefinition && m.GetParameters().Any(IsReference))
        .ToList();

    [Fact]
    public void EveryPublicMethodWithAReferenceArgumentNamesThatArgumentWhenItIsNull()
    {
        var methods = MethodsWithAReferenceArgument();
        Assert.True(methods.Count >= 100, $"Only {methods.Count} methods were found.");

        var violations = new List<string>();
        foreach (var method in methods)
        {
            var expected = method.GetParameters().First(IsReference).Name;
            var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(Receiver(method), AllNullArguments(method)));
            if (ex.InnerException is not ArgumentNullException inner || inner.ParamName != expected)
                violations.Add($"{method.DeclaringType!.Name}.{method.Name}: expected '{expected}', got {ex.InnerException?.GetType().Name} '{(ex.InnerException as ArgumentNullException)?.ParamName ?? ex.InnerException?.Message}'");
        }
        Assert.True(violations.Count == 0, "A null argument is not named:\n" + string.Join("\n", violations));
    }

    /// <summary>A valid value of a reference type, or null when this test cannot build one (the method is then not scanned).</summary>
    private static object? ValidValue(Type type)
    {
        if (type.IsArray)
        {
            var element = ValidValue(type.GetElementType()!);
            if (element is null) return null;
            var array = Array.CreateInstance(type.GetElementType()!, 1);
            array.SetValue(element, 0);
            return array;
        }
        if (type == typeof(string)) return "a";
        if (type == typeof(Identifier)) return new Identifier { Value = "a", Text = "a" };
        if (type == typeof(SelectItem)) return Sql.Lit(1).As("x");
        if (type == typeof(SelectStatement)) return Sql.Select("a").From("t");
        if (type == typeof(TableReference)) return Sql.Table("t");
        if (type == typeof(WindowSpec)) return Sql.Window();
        if (type == typeof(FunctionCall)) return Sql.Func("f");
        if (type == typeof(ColumnReference)) return Sql.Col("a");
        if (type == typeof(InsertStatement)) return Sql.InsertInto("t");
        if (type == typeof(UpdateStatement)) return Sql.Update("t");
        if (type == typeof(DeleteStatement)) return Sql.DeleteFrom("t");
        if (type == typeof(MergeStatement)) return Sql.MergeInto("t");
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            var element = ValidValue(type.GetGenericArguments()[0]);
            if (element is null) return null;
            var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()[0]))!;
            list.Add(element);
            return list;
        }
        if (type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal))
        {
            var items = type.GetGenericArguments().Select(ValidValue).ToArray();
            return items.Any(i => i is null) ? null : Activator.CreateInstance(type, items);
        }
        if (type.IsAssignableFrom(typeof(Expression))) return Sql.Lit(1);
        return null;
    }

    private static bool IsExtension(MethodInfo method) => method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false);

    [Fact]
    public void ANullAtAnyReferencePositionIsNamedWhileTheOtherArgumentsAreValid()
    {
        // Each required reference position in turn is null, and every other one holds a valid value, so the only null is the one named.
        // A refusal caused by a valid argument must not come before the null, so a violation here is a null checked too late.
        var violations = new List<string>();
        var scanned = 0;
        foreach (var method in MethodsWithAReferenceArgument())
        {
            var parameters = method.GetParameters();
            var required = parameters.Where(p => IsReference(p) && !p.HasDefaultValue).ToList();
            if (required.Count == 0) continue;
            var values = parameters.Select(p => IsReference(p) && !p.HasDefaultValue ? ValidValue(p.ParameterType) : null).ToArray();
            if (required.Any(p => ValidValue(p.ParameterType) is null)) continue;
            // An extension method's receiver is a statement or node the builder changes: the valid receiver is built from its type.
            var receiver = method.IsStatic ? (IsExtension(method) ? ValidReceiver(parameters[0].ParameterType) : null) : Receiver(method);
            if (method.IsStatic && IsExtension(method) && receiver is null) continue;
            scanned++;
            foreach (var position in required)
            {
                var args = AllNullArguments(method);
                for (int i = 0; i < parameters.Length; i++)
                    if (values[i] is not null) args[i] = values[i];
                if (IsExtension(method)) args[0] = receiver;
                args[Array.IndexOf(parameters, position)] = null;
                var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(method.IsStatic ? null : receiver, args));
                if (ex.InnerException is not ArgumentNullException inner || inner.ParamName != position.Name)
                    violations.Add($"{method.DeclaringType!.Name}.{method.Name} at '{position.Name}': got {ex.InnerException?.GetType().Name} '{(ex.InnerException as ArgumentNullException)?.ParamName ?? ex.InnerException?.Message}'");
            }
        }
        Assert.True(scanned >= 60, $"Only {scanned} methods could be scanned.");
        Assert.True(violations.Count == 0, "A null is not reported at its own position:\n" + string.Join("\n", violations));
    }
}
