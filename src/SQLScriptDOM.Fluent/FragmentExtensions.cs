using System.Collections;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SQLScriptDOM.Fluent;

/// <summary>Copies of ScriptDom trees.</summary>
public static class FragmentExtensions
{
    /// <summary>
    /// Returns a deep copy of the tree. The copy is structurally equal to the original, shares no node with it, and has no
    /// token stream, so it prints through the generator rather than from source text. A node referenced from two places in
    /// the original is copied once per place, so the copy is a tree.
    /// </summary>
    /// <remarks>
    /// A tree that contains itself (a node reached again from its own subtree, such as a query placed inside its own WHERE) has no finite copy. It is
    /// refused before anything is copied, so the call does not overflow the stack.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="fragment"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="fragment"/> contains itself, so it cannot be copied.</exception>
    /// <exception cref="NotSupportedException">A copied property has a type the copy does not model.</exception>
    public static T DeepClone<T>(this T fragment) where T : TSqlFragment
    {
        ArgumentNullException.ThrowIfNull(fragment);
        if (Validation.CycleRefusal(fragment) is { } cycle) throw cycle;
        return (T)CloneFragment(fragment);
    }

    private static TSqlFragment CloneFragment(TSqlFragment source)
    {
        var type = source.GetType();
        var target = (TSqlFragment)Activator.CreateInstance(type)!;
        foreach (var property in FragmentShape.Properties(type))
        {
            var kind = FragmentShape.Classify(property);
            if (kind == PropertyKind.Unsupported)
            {
                throw FragmentShape.Unsupported(type, property);
            }

            if (kind == PropertyKind.FragmentList)
            {
                CopyList(type, property, source, target);
                continue;
            }

            // A property without a setter is derived from other state (for example Count, or a base identifier that is a
            // view over the Identifiers list). Setting the stored properties rebuilds it, so there is nothing to copy.
            if (property.SetMethod is null)
            {
                continue;
            }

            var value = property.GetValue(source);
            property.SetValue(target, kind == PropertyKind.Fragment && value is not null
                ? CloneFragment((TSqlFragment)value)
                : value);
        }

        return target;
    }

    private static void CopyList(Type type, System.Reflection.PropertyInfo property, TSqlFragment source, TSqlFragment target)
    {
        var sourceItems = (IEnumerable?)property.GetValue(source)
            ?? throw new InvalidOperationException($"{type.Name}.{property.Name} is null and cannot be copied.");
        var targetItems = (IList?)property.GetValue(target)
            ?? throw new InvalidOperationException($"{type.Name}.{property.Name} is not a list the clone can fill.");

        // The ScriptDom list is get-only, so it is filled in place: cleared, then given a copy of each item.
        targetItems.Clear();
        foreach (var item in sourceItems)
        {
            targetItems.Add(item is null ? null : CloneFragment((TSqlFragment)item));
        }
    }
}
