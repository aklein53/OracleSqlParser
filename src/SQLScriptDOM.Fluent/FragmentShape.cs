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

    /// <summary>A <see cref="string"/>, compared ordinally unless the property is keyword text.</summary>
    Text,

    /// <summary>An enum, a bool, a number, or a Nullable of one of those, compared with <c>Equals</c>.</summary>
    Value,

    /// <summary>Any other type. The comparer and clone throw <see cref="NotSupportedException"/> for it.</summary>
    Unsupported,
}

/// <summary>Where a keyword rule applies.</summary>
internal enum KeywordPlace
{
    /// <summary>The property is itself a string that holds keyword spelling (for example NullLiteral.Value).</summary>
    DirectText,

    /// <summary>
    /// The property is a data type name. Only its last identifier (the base name) is keyword text, and only when that
    /// identifier is unquoted. Qualifiers such as <c>sys</c> stay case-sensitive.
    /// </summary>
    TypeName,

    /// <summary>The property is a literal whose text holds keyword spelling (for example the RANK value HIGH).</summary>
    LiteralText,
}

/// <summary>One place where a property holds keyword spelling, and the condition under which it does.</summary>
internal sealed record KeywordRule(Type Owner, string Property, KeywordPlace Place, string Description, Func<TSqlFragment, bool> When);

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

    /// <summary>
    /// The closed list of keyword spelling. T-SQL keywords are case-insensitive, and the generator's KeywordCasing option
    /// re-cases them by design, so the same tree can print as <c>int</c> or <c>INT</c>. ScriptDom stores the spelling it read,
    /// so the comparer ignores keyword case in these places only. Spelling differences are always compared. Quoted
    /// identifiers, the qualifiers of a type name, user object names (<c>UserDataTypeReference</c>), and string literal
    /// contents stay case-sensitive.
    /// </summary>
    internal static readonly IReadOnlyList<KeywordRule> KeywordTextRules =
    [
        new(typeof(SqlDataTypeReference), "Name", KeywordPlace.TypeName, "built-in data type name, when SqlDataTypeOption is not None",
            n => ((SqlDataTypeReference)n).SqlDataTypeOption != SqlDataTypeOption.None),
        new(typeof(XmlDataTypeReference), "Name", KeywordPlace.TypeName, "xml data type name", _ => true),
        new(typeof(VectorDataTypeReference), "Name", KeywordPlace.TypeName, "vector data type name", _ => true),
        new(typeof(NullLiteral), "Value", KeywordPlace.DirectText, "NULL literal text", _ => true),
        new(typeof(DefaultLiteral), "Value", KeywordPlace.DirectText, "DEFAULT literal text", _ => true),
        new(typeof(MaxLiteral), "Value", KeywordPlace.DirectText, "MAX literal text", _ => true),
        new(typeof(SensitivityClassificationOption), "Value", KeywordPlace.LiteralText, "RANK option value (for example HIGH)",
            n => ((SensitivityClassificationOption)n).Type == SensitivityClassification.OptionType.Rank),
    ];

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

    /// <summary>The keyword rule that applies to <paramref name="property"/> of <paramref name="owner"/>, or null.</summary>
    internal static KeywordRule? KeywordRuleFor(TSqlFragment owner, PropertyInfo property) =>
        KeywordTextRules.FirstOrDefault(rule => rule.Owner == owner.GetType() && rule.Property == property.Name && rule.When(owner));

    private static bool IsValueType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || underlying == typeof(bool) || underlying == typeof(decimal) || underlying.IsPrimitive;
    }

    internal static NotSupportedException Unsupported(Type fragmentType, PropertyInfo property) =>
        new($"{fragmentType.Name}.{property.Name} of type {property.PropertyType}");
}
