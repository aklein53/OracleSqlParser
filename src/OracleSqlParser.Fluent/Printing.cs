using System.Diagnostics.CodeAnalysis;

namespace OracleSqlParser.Fluent;

/// <summary>
/// <c>Validate</c> and <c>ToSql</c> for built and parsed trees. They check the tree is complete, print it with
/// <see cref="SqlScriptGenerator"/>, and check the printed SQL for a target Oracle version.
/// </summary>
/// <remarks>
/// For a <see cref="SqlScript"/>, a <see cref="Statement"/>, an <see cref="Expression"/> or a <see cref="TableReference"/> the printed text is parsed again with
/// the target version. Any diagnostic is an error, and the reparsed tree must be <see cref="SqlNodeComparer.StructurallyEqual"/>
/// to the node, so a tree that would print as different SQL is refused.
/// <para>
/// <b>A null target.</b> An application that serves several Oracle versions may not know which one it is printing for. Pass
/// <c>target: null</c> to check the round trip only: the completeness checks run, the SQL is printed, and it is reparsed with the
/// newest version the core parser defines (the largest value of <c>OracleVersion</c>). The reparsed tree must still equal the node,
/// so a tree that would read back differently is refused. The printed text is the generator's canonical form, so it is not always
/// byte-identical to a parsed template (keywords are upper-cased, LEFT JOIN is written LEFT OUTER JOIN). Nothing checks the version,
/// so SQL that Oracle 19c rejects is printed
/// when it reads back. The builders still refuse 19c-invalid SQL when they are called, whatever the target.
/// The completeness checks do not depend on the target, so they are the same under null.
/// </para>
/// <para>
/// The default target is Oracle 19c, so <c>ToSql()</c> refuses SQL that needs 23ai (for example <c>SELECT 1</c>).
/// </para>
/// <para>
/// A table reference is checked as the only item of <c>SELECT * FROM</c>, since no statement reads it alone. The text
/// <see cref="ToSql"/> returns for it is the reference's own text, such as <c>(SELECT x FROM t) s</c>.
/// </para>
/// <para>
/// Other node types (a <c>WHERE</c> clause, a <c>FROM</c> clause, a select item) are not statements, so
/// <see cref="Validate{T}"/> checks their completeness only. <see cref="ToSql"/> hands them to <see cref="SqlScriptGenerator"/>,
/// which throws <see cref="NotSupportedException"/> for a node it cannot print on its own; that exception is not caught.
/// </para>
/// </remarks>
public static class SqlNodeFluentExtensions
{
    /// <summary>
    /// Checks that the node is complete and that its printed SQL parses for <paramref name="target"/> and reads back as the same
    /// tree. The check prints with the default generator options.
    /// </summary>
    /// <typeparam name="T">The node type.</typeparam>
    /// <param name="node">The node to check.</param>
    /// <param name="target">
    /// The Oracle version the SQL must parse for. Defaults to Oracle 19c. Null checks only the round trip: the SQL is reparsed with the newest
    /// version the core parser knows, so it is refused only when it does not read back as the same tree. See the remarks. Passing
    /// <c>target: default</c> is the same as null, since the default of a nullable type is null.
    /// </param>
    /// <returns>The same node.</returns>
    /// <exception cref="InvalidOperationException">
    /// A part is missing (for example an UPDATE with no SET items), the printed SQL does not parse for <paramref name="target"/>,
    /// or it does not read back as the same tree (statements, scripts and expressions only).
    /// </exception>
    public static T Validate<T>(this T node, OracleVersion? target = OracleVersion.Oracle19) where T : SqlNode
    {
        ArgumentNullException.ThrowIfNull(node);
        Validation.Check(node, target);
        return node;
    }

    /// <summary>
    /// Checks the node as <see cref="Validate{T}"/> does, then prints it with <see cref="SqlScriptGenerator"/>. The text returned is
    /// the text that was checked.
    /// </summary>
    /// <param name="node">The node to print.</param>
    /// <param name="options">The generator options, or null for the defaults. They change layout and casing only, not the tree.</param>
    /// <param name="target">
    /// The Oracle version the SQL must parse for. Defaults to Oracle 19c. Null checks only the round trip (see the remarks on
    /// <see cref="Validate{T}"/>): the SQL is printed and refused only when it does not read back as the same tree. Passing
    /// <c>target: default</c> is the same as null, since the default of a nullable type is null.
    /// </param>
    /// <returns>The SQL text.</returns>
    /// <exception cref="InvalidOperationException">
    /// A part is missing, the printed SQL does not parse for <paramref name="target"/> (for example <c>Lit(true)</c> on Oracle 19), or
    /// it does not read back as the same tree.
    /// </exception>
    public static string ToSql(this SqlNode node, SqlScriptGeneratorOptions? options = null, OracleVersion? target = OracleVersion.Oracle19)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Validation.Print(node, options ?? new SqlScriptGeneratorOptions(), target);
    }

    /// <summary>
    /// The non-throwing form of <see cref="Validate{T}"/>. Returns true exactly when <see cref="Validate{T}"/> with the same target would
    /// not throw <see cref="InvalidOperationException"/>; otherwise false, with that exception's message in <paramref name="error"/>.
    /// </summary>
    /// <param name="node">The node to check. A null node throws <see cref="ArgumentNullException"/>, as <see cref="Validate{T}"/> does.</param>
    /// <param name="error">The message of the refusal, or null when the node is valid.</param>
    /// <param name="target">The Oracle version, as for <see cref="Validate{T}"/>. Null checks only the round trip.</param>
    /// <returns>True when the node is valid for the target.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is null.</exception>
    public static bool TryValidate(this SqlNode node, [NotNullWhen(false)] out string? error, OracleVersion? target = OracleVersion.Oracle19)
    {
        ArgumentNullException.ThrowIfNull(node);
        try
        {
            Validation.Check(node, target);
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// The non-throwing form of <see cref="ToSql"/>. Returns true exactly when <see cref="ToSql"/> with the same arguments would not throw
    /// <see cref="InvalidOperationException"/>. On success <paramref name="sql"/> is the text <see cref="ToSql"/> returns; otherwise
    /// <paramref name="error"/> holds that exception's message and <paramref name="sql"/> is null.
    /// </summary>
    /// <param name="node">The node to print. A null node throws <see cref="ArgumentNullException"/>, as <see cref="ToSql"/> does.</param>
    /// <param name="sql">The SQL text, when the node is valid.</param>
    /// <param name="error">The message of the refusal, when it is not.</param>
    /// <param name="options">The generator options, or null for the defaults.</param>
    /// <param name="target">The Oracle version, as for <see cref="ToSql"/>. Null checks only the round trip.</param>
    /// <returns>True when the node prints as valid SQL for the target.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is null.</exception>
    public static bool TryToSql(this SqlNode node, [NotNullWhen(true)] out string? sql, [NotNullWhen(false)] out string? error,
        SqlScriptGeneratorOptions? options = null, OracleVersion? target = OracleVersion.Oracle19)
    {
        ArgumentNullException.ThrowIfNull(node);
        try
        {
            sql = Validation.Print(node, options ?? new SqlScriptGeneratorOptions(), target);
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            sql = null;
            error = ex.Message;
            return false;
        }
    }
}
