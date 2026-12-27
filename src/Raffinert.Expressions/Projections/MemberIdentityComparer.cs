using System.Reflection;

namespace Raffinert.Expressions;

// Reflection can return different MemberInfo instances for the same inherited
// member depending on ReflectedType. Identify the actual declaration instead,
// retaining the declaring type to distinguish constructed generic types.
internal sealed class MemberIdentityComparer : IEqualityComparer<MemberInfo>
{
    public static readonly MemberIdentityComparer Instance = new();

    public bool Equals(MemberInfo? x, MemberInfo? y) =>
        ReferenceEquals(x, y) ||
        (x != null && y != null &&
         x.DeclaringType == y.DeclaringType &&
         x.Module.Equals(y.Module) &&
         x.MetadataToken == y.MetadataToken);

    public int GetHashCode(MemberInfo member) =>
        (member.DeclaringType, member.Module, member.MetadataToken).GetHashCode();
}
