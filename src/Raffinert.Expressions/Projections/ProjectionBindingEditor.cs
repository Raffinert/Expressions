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
        var target = GetTarget(member, requireWritable: true);
        var body = new ReplaceExpressionVisitor(value.Parameters[0], projection.Parameters[0])
            .Visit(value.Body)!;
        return Edit(projection, target, Bind(target, body));
    }

    public static Expression<Func<TSource, TResult>> Remove<TSource, TResult, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TValue>> member) =>
        Edit(projection, GetTarget(member, requireWritable: false), null);

    private static Expression<Func<TSource, TResult>> Edit<TSource, TResult>(
        Expression<Func<TSource, TResult>> projection, MemberInfo target, MemberAssignment? replacement)
    {
        var (creation, original) = GetShape(projection.Body);
        EnsureTarget(creation, target);

        var comparer = new MemberIdentityComparer(creation.Type);
        var index = -1;
        for (var i = 0; i < original.Count; i++)
        {
            if (!comparer.Equals(original[i].Member, target))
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
            bindings[index] = Bind(ReplacementMember(original[index].Member, target), replacement.Expression);

        return projection.Update(Expression.MemberInit(creation, bindings), projection.Parameters);
    }

    // Apply commands in registration order, using declaration identity to look up members.
    // Tombstones keep removal/re-addition semantics without shifting indices on each edit.
    public static Expression<Func<TSource, TResult>> Apply<TSource, TResult>(
        Expression<Func<TSource, TResult>> projection,
        IReadOnlyList<(MemberInfo Target, LambdaExpression? Value)> edits)
    {
        if (edits.Count == 0)
            return projection;

        var (creation, original) = GetShape(projection.Body);
        var indices = new Dictionary<MemberInfo, int>(new MemberIdentityComparer(creation.Type));
        var bindings = new List<MemberBinding?>(original.Count);
        foreach (var binding in original)
        {
            if (indices.ContainsKey(binding.Member))
                indices[binding.Member] = -2;
            else
                indices.Add(binding.Member, bindings.Count);

            bindings.Add(binding);
        }

        var changed = false;
        foreach (var (target, value) in edits)
        {
            EnsureTarget(creation, target);
            var exists = indices.TryGetValue(target, out var index);
            if (exists && index == -2)
                throw new InvalidOperationException($"The projection binds member '{target.Name}' more than once.");

            if (value == null)
            {
                if (!exists)
                    continue;
                bindings[index] = null;
                indices.Remove(target);
            }
            else
            {
                var body = new ReplaceExpressionVisitor(value.Parameters[0], projection.Parameters[0])
                    .Visit(value.Body)!;
                var replacement = Bind(exists ? ReplacementMember(bindings[index]!.Member, target) : target, body);
                if (exists)
                    bindings[index] = replacement;
                else
                {
                    indices.Add(target, bindings.Count);
                    bindings.Add(replacement);
                }
            }
            changed = true;
        }

        return changed
            ? projection.Update(Expression.MemberInit(creation, bindings.OfType<MemberBinding>()), projection.Parameters)
            : projection;
    }

    private static (NewExpression Creation, IReadOnlyList<MemberBinding> Bindings) GetShape(Expression body) =>
        body switch
        {
            MemberInitExpression initializer => (initializer.NewExpression, initializer.Bindings),
            NewExpression constructor => (constructor, Array.Empty<MemberBinding>()),
            _ => throw new NotSupportedException("Binding edits require a direct MemberInitExpression or NewExpression.")
        };

    private static void EnsureTarget(NewExpression creation, MemberInfo target)
    {
        if (target.DeclaringType == null || !target.DeclaringType.IsAssignableFrom(creation.Type))
            throw new ArgumentException("The selected member does not belong to the constructed result type.", "member");
    }

    public static Expression<Func<TSource, TResult>> SetCompatible<TSource, TResult, TMember, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TMember>> member,
        Expression<Func<TSource, TValue>> value)
        where TValue : TMember
    {
        var target = GetTarget(member, requireWritable: true);
        var body = new ReplaceExpressionVisitor(value.Parameters[0], projection.Parameters[0])
            .Visit(value.Body)!;
        return Edit(projection, target, Bind(target, body));
    }

    private static MemberInfo ReplacementMember(MemberInfo existing, MemberInfo selected) =>
        IsWritable(existing) && GetMemberType(existing) == GetMemberType(selected) ? existing : selected;

    private static MemberAssignment Bind(MemberInfo member, Expression value)
    {
        var type = GetMemberType(member);
        if (value.Type != type && value.Type.IsValueType && type.IsAssignableFrom(value.Type))
            value = Expression.Convert(value, type);
        return Expression.Bind(member, value);
    }

    private static Type GetMemberType(MemberInfo member) => member switch
    {
        PropertyInfo property => property.PropertyType,
        FieldInfo field => field.FieldType,
        _ => throw new ArgumentException("Select a property or field.", nameof(member))
    };

    private static bool IsWritable(MemberInfo member) => member switch
    {
        PropertyInfo property => property.GetSetMethod(nonPublic: true) is { IsStatic: false },
        FieldInfo field => !field.IsStatic && !field.IsInitOnly && !field.IsLiteral,
        _ => false
    };

    internal static MemberInfo GetTarget<TResult, TValue>(Expression<Func<TResult, TValue>> member, bool requireWritable)
    {
        if (member.Body is not MemberExpression access || access.Expression == null ||
            !IsDirectReceiver(access.Expression, member.Parameters[0]) ||
            access.Type != typeof(TValue))
            throw new ArgumentException("Select a direct instance property or field of the result.", nameof(member));

        if (requireWritable && !IsWritable(access.Member))
            throw new ArgumentException("Select a writable instance property or field of the result.", nameof(member));

        if (access.Member is PropertyInfo property &&
            property.GetGetMethod(nonPublic: true) is { IsStatic: false } &&
            property.GetIndexParameters().Length == 0)
            return property;

        if (access.Member is FieldInfo { IsStatic: false, IsLiteral: false } field)
            return field;

        throw new ArgumentException("Select a readable instance property or field of the result.", nameof(member));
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
