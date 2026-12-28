using System.Reflection;

namespace Raffinert.Expressions;

// Binding identity is contextual: inherited reflection instances, virtual overrides and
// interface aliases for the same property must compare equal on the constructed result.
// Hidden members retain their distinct accessor slots.
internal sealed class MemberIdentityComparer(Type constructedType) : IEqualityComparer<MemberInfo>
{
    private readonly Type _constructedType = constructedType;

    public bool Equals(MemberInfo? x, MemberInfo? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x == null || y == null) return false;
        var left = Identity(x);
        var right = Identity(y);
        return SameDeclaration(left, right);
    }

    public int GetHashCode(MemberInfo member)
    {
        var identity = Identity(member);
        return (identity.DeclaringType, identity.Module, identity.MetadataToken).GetHashCode();
    }

    private MemberInfo Identity(MemberInfo member)
    {
        if (member is not PropertyInfo property)
            return member;

        // Prefer the getter, so an interface exposing only a getter has the same
        // identity as the corresponding concrete property.
        var accessor = property.GetGetMethod(nonPublic: true) ?? property.GetSetMethod(nonPublic: true);
        if (accessor == null) return member;

        var declaringType = accessor.DeclaringType;
        if (declaringType is { IsInterface: true } &&
            !_constructedType.IsInterface &&
            _constructedType.GetInterfaces().Contains(declaringType))
        {
            var map = _constructedType.GetInterfaceMap(declaringType);
            for (var i = 0; i < map.InterfaceMethods.Length; i++)
            {
                if (!SameDeclaration(map.InterfaceMethods[i], accessor))
                    continue;
                accessor = map.TargetMethods[i];
                break;
            }
        }

        return accessor.IsVirtual ? accessor.GetBaseDefinition() : accessor;
    }

    private static bool SameDeclaration(MemberInfo left, MemberInfo right) =>
        left.DeclaringType == right.DeclaringType &&
        left.Module.Equals(right.Module) &&
        left.MetadataToken == right.MetadataToken;
}
