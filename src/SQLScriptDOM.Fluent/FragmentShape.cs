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

    internal static NotSupportedException Unsupported(Type fragmentType, PropertyInfo property) =>
        new($"{fragmentType.Name}.{property.Name} of type {property.PropertyType}");
}
