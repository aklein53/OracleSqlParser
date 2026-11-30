using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>How <see cref="FragmentComparer"/> and <c>DeepClone</c> treat one fragment property.</summary>
internal enum PropertyKind
{
    /// <summary>A <see cref="TSqlFragment"/> (or a subclass), possibly null.</summary>
    Fragment,

    /// <summary>An <c>IList&lt;T&gt;</c> where T is a <see cref="TSqlFragment"/>.</summary>
    FragmentList,

    /// <summary>A <see cref="string"/>, compared ordinally.</summary>
    Text,

    /// <summary>An enum, a bool, a number, or a Nullable of one of those, compared with <c>Equals</c>.</summary>
    Value,

    /// <summary>Any other type. The comparer and clone throw <see cref="NotSupportedException"/> for it.</summary>
    Unsupported,
}

/// <summary>
/// The public instance properties of a ScriptDom fragment type that carry syntax: the set the comparer compares and the
/// clone copies. Cached per type.
/// </summary>
internal static class FragmentShape
{
    /// <summary>
    /// Position and token properties. They describe where a node sits in the source text, not what it means, so the
    /// comparer and the clone skip them. Every other property is compared. This is the full set that ScriptDom declares on
    /// <see cref="TSqlFragment"/>; the probe test checks that no other position or token property exists.
    /// </summary>
    internal static readonly IReadOnlySet<string> IgnoredProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "StartOffset",
        "FragmentLength",
        "StartLine",
        "StartColumn",
        "FirstTokenIndex",
        "LastTokenIndex",
        "ScriptTokenStream",
    };

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyInfo>> Cache = new();

    /// <summary>
    /// The compared properties of a fragment type, sorted by name, without <see cref="IgnoredProperties"/> and without
    /// indexers (<c>Item</c>), which are views over a list and hold no data of their own.
    /// </summary>
    internal static IReadOnlyList<PropertyInfo> Properties(Type fragmentType) =>
        Cache.GetOrAdd(fragmentType, static t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && !IgnoredProperties.Contains(p.Name))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToArray());

    internal static PropertyKind Classify(PropertyInfo property)
    {
        var type = property.PropertyType;
        if (typeof(TSqlFragment).IsAssignableFrom(type))
        {
            return PropertyKind.Fragment;
        }

        if (type == typeof(string))
        {
            return PropertyKind.Text;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IList<>))
        {
            return typeof(TSqlFragment).IsAssignableFrom(type.GetGenericArguments()[0])
                ? PropertyKind.FragmentList
                : PropertyKind.Unsupported;
        }

        if (IsValueType(type))
        {
            return PropertyKind.Value;
        }

        return PropertyKind.Unsupported;
    }

    private static bool IsValueType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || underlying == typeof(bool) || underlying == typeof(decimal) || underlying.IsPrimitive;
    }

    /// <summary>One place where a property holds keyword spelling, and the condition under which it does.</summary>
    internal sealed record KeywordRule(Type Owner, string Property, string Description, Func<TSqlFragment, bool> When);

    /// <remarks>
    /// T-SQL keywords are case-insensitive, and the generator's KeywordCasing option re-cases them by design, so the same
    /// tree can print as <c>int</c> or <c>INT</c>. ScriptDom stores the spelling it read, so the comparer must not treat a
    /// change of keyword case as a difference. Only the properties below hold keyword spelling. Identifiers of user
    /// objects (for example a user-defined type <c>MyType</c>), quoted identifiers and string literal contents stay
    /// case-sensitive. Spelling differences are always compared.
    /// </remarks>
    internal static readonly IReadOnlyList<KeywordRule> KeywordTextRules =
    [
        new(typeof(SqlDataTypeReference), "Name", "built-in data type name, when SqlDataTypeOption is not None",
            n => ((SqlDataTypeReference)n).SqlDataTypeOption != SqlDataTypeOption.None),
        new(typeof(XmlDataTypeReference), "Name", "xml data type name", _ => true),
        new(typeof(VectorDataTypeReference), "Name", "vector data type name", _ => true),
        new(typeof(NullLiteral), "Value", "NULL literal text", _ => true),
        new(typeof(DefaultLiteral), "Value", "DEFAULT literal text", _ => true),
        new(typeof(MaxLiteral), "Value", "MAX literal text", _ => true),
        new(typeof(SensitivityClassificationOption), "Value", "RANK option value (for example HIGH)",
            n => ((SensitivityClassificationOption)n).Type == SensitivityClassification.OptionType.Rank),
    ];

    /// <summary>True when <paramref name="property"/> of <paramref name="owner"/> holds keyword spelling (see <see cref="KeywordTextRules"/>).</summary>
    internal static bool IsKeywordText(TSqlFragment owner, PropertyInfo property) =>
        KeywordTextRules.Any(rule => rule.Owner == owner.GetType() && rule.Property == property.Name && rule.When(owner));

    internal static NotSupportedException Unsupported(Type fragmentType, PropertyInfo property) =>
        new($"{fragmentType.Name}.{property.Name} of type {property.PropertyType}");
}
