using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions;

internal static class ProjectionBindingEditor
{
    public static Expression<Func<TSource, TResult>> Set<TSource, TResult, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TValue>> member,
        Expression<Func<TSource, TValue>> value)
    {
        var target = GetTarget(member);
        var body = new ReplaceExpressionVisitor(value.Parameters[0], projection.Parameters[0])
            .Visit(value.Body)!;
        return Edit(projection, target, Expression.Bind(target, body));
    }

    public static Expression<Func<TSource, TResult>> Remove<TSource, TResult, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TValue>> member) =>
        Edit(projection, GetTarget(member), null);

    private static Expression<Func<TSource, TResult>> Edit<TSource, TResult>(
        Expression<Func<TSource, TResult>> projection, MemberInfo target, MemberAssignment? replacement)
    {
        NewExpression creation;
        IReadOnlyList<MemberBinding> original;
        switch (projection.Body)
        {
            case MemberInitExpression initializer:
                creation = initializer.NewExpression;
                original = initializer.Bindings;
                break;
            case NewExpression constructor:
                creation = constructor;
                original = Array.Empty<MemberBinding>();
                break;
            default:
                throw new NotSupportedException(
                    "Binding edits require a direct MemberInitExpression or NewExpression.");
        }

        if (target.DeclaringType == null || !target.DeclaringType.IsAssignableFrom(creation.Type))
            throw new ArgumentException("The selected member does not belong to the constructed result type.", "member");

        var index = -1;
        for (var i = 0; i < original.Count; i++)
        {
            if (!MemberIdentityComparer.Instance.Equals(original[i].Member, target))
                continue;
            if (index >= 0)
                throw new InvalidOperationException($"The projection binds member '{target.Name}' more than once.");
            index = i;
        }

        if (index < 0 && replacement == null)
            return projection;

        var bindings = new List<MemberBinding>(original);
        if (index < 0)
            bindings.Add(replacement!);
        else if (replacement == null)
            bindings.RemoveAt(index);
        else
            bindings[index] = replacement;

        return projection.Update(Expression.MemberInit(creation, bindings), projection.Parameters);
    }

    private static MemberInfo GetTarget<TResult, TValue>(Expression<Func<TResult, TValue>> member)
    {
        if (member.Body is not MemberExpression access || access.Expression == null ||
            !IsDirectReceiver(access.Expression, member.Parameters[0]) ||
            access.Type != typeof(TValue))
            throw new ArgumentException("Select a direct instance property or field of the result.", nameof(member));

        if (access.Member is PropertyInfo property &&
            property.GetSetMethod(nonPublic: true) is { IsStatic: false } &&
            property.GetIndexParameters().Length == 0)
            return property;

        if (access.Member is FieldInfo { IsStatic: false, IsInitOnly: false, IsLiteral: false } field)
            return field;

        throw new ArgumentException("Select a writable instance property or field of the result.", nameof(member));
    }

    // A reference upcast selects an inherited member explicitly, including a hidden base member.
    // Do not accept nested access, downcasts, boxing, numeric or user-defined conversions.
    private static bool IsDirectReceiver(Expression receiver, ParameterExpression parameter)
    {
        while (receiver is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } conversion &&
            !conversion.Operand.Type.IsValueType && !conversion.Type.IsValueType &&
            conversion.Type.IsAssignableFrom(conversion.Operand.Type))
            receiver = conversion.Operand;

        return ReferenceEquals(receiver, parameter);
    }
}
