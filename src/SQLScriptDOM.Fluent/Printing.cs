using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>
/// <c>Validate</c> and <c>ToSql</c> for built and parsed trees. They check that the tree is complete, print it with <see cref="Sql170ScriptGenerator"/>,
/// and check that the printed SQL parses for the target SQL Server version and reads back as the same tree.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is checked.</b> A statement, a script, an expression, a condition or a table reference is printed and parsed again. The reparsed
/// tree must be <see cref="FragmentComparer.StructurallyEqual(TSqlFragment?, TSqlFragment?)"/> to the tree, so a tree that would print as
/// different SQL is refused. A table reference cannot be parsed alone, so it is printed as the FROM item of <c>SELECT * FROM</c>. Expressions are
/// parsed with <c>ParseExpression</c>, and conditions with <c>ParseBooleanExpression</c>. Any other node is checked for completeness only, and
/// <see cref="ToSql"/> hands it to the generator, which throws if it cannot print the node alone.
/// </para>
/// <para>
/// <b>The target.</b> The default target is SQL Server 2019 (<see cref="SqlVersion.Sql150"/>), and the SQL is parsed with that version's parser. Targets
/// before 2019 are refused with <see cref="ArgumentOutOfRangeException"/>. <c>target: null</c> checks the round trip only: the SQL is parsed with the
/// newest parser ScriptDom ships, so the check does not prove the SQL runs on any particular version. The builders still refuse what SQL Server 2019
/// rejects, whatever the target.
/// </para>
/// <para>
/// <b>Printing.</b> The text is the generator's standard form: keywords are upper-cased by default, and layout follows the options. It is not
/// always byte-identical to the text the tree was parsed from. Printing with the default options is the same as printing with
/// <see cref="Sql170ScriptGenerator"/> directly, except that this checks the result first.
/// </para>
/// </remarks>
public static class TSqlFragmentFluentExtensions
{
    /// <summary>
    /// Checks that the fragment is complete and that its printed SQL parses for <paramref name="target"/> and reads back as the same tree. The
    /// check prints with the default generator options.
    /// </summary>
    /// <typeparam name="T">The fragment type.</typeparam>
    /// <param name="fragment">The fragment to check.</param>
    /// <param name="target">The SQL Server version the SQL must parse for. Defaults to 2019. Null checks only the round trip.</param>
    /// <returns>The same fragment.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fragment"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is before SQL Server 2019, or is a version this library does not parse.</exception>
    /// <exception cref="InvalidOperationException">
    /// A part is missing or the tree contains itself, the printed SQL does not parse for <paramref name="target"/>, or it does not read back as the same tree.
    /// </exception>
    public static T Validate<T>(this T fragment, SqlVersion? target = SqlVersion.Sql150) where T : TSqlFragment
    {
        ArgumentNullException.ThrowIfNull(fragment);
        Validation.Check(fragment, target);
        return fragment;
    }

    /// <summary>
    /// Checks the fragment as <see cref="Validate{T}"/> does, then prints it with <see cref="Sql170ScriptGenerator"/>. The text returned is the text
    /// that was checked.
    /// </summary>
    /// <param name="fragment">The fragment to print.</param>
    /// <param name="options">The generator options, or null for the defaults. They change layout and casing, not the tree.</param>
    /// <param name="target">The SQL Server version the SQL must parse for. Defaults to 2019. Null checks only the round trip.</param>
    /// <returns>The SQL text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fragment"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="target"/> is before SQL Server 2019, or is a version this library does not parse.</exception>
    /// <exception cref="InvalidOperationException">
    /// A part is missing or the tree contains itself, the printed SQL does not parse for <paramref name="target"/>, or it does not read back as the same tree.
    /// </exception>
    public static string ToSql(this TSqlFragment fragment, SqlScriptGeneratorOptions? options = null, SqlVersion? target = SqlVersion.Sql150)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        return Validation.Print(fragment, options ?? new SqlScriptGeneratorOptions(), target);
    }
}

public static partial class Sql
{
    /// <summary>A script of statements, printed in the order given, as one batch. Check it with <c>ToSql</c>.</summary>
    /// <param name="statements">The statements, in order. The nodes are used as given.</param>
    /// <returns>A new <see cref="TSqlScript"/> with one batch.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="statements"/> is null, or a statement in it is null.</exception>
    /// <exception cref="ArgumentException">No statement is given.</exception>
    public static TSqlScript Script(params TSqlStatement[] statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        if (statements.Length == 0) throw new ArgumentException("A script needs at least one statement.", nameof(statements));
        if (statements.Any(s => s is null)) throw new ArgumentNullException(nameof(statements), "A statement is null.");
        var batch = new TSqlBatch();
        foreach (var statement in statements) batch.Statements.Add(statement);
        var script = new TSqlScript();
        script.Batches.Add(batch);
        return script;
    }
}
