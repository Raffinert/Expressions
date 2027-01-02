using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Raffinert.Expressions;

// Substitutes the arguments of an invocation in one pass, so that they cannot affect one another. A member read from an object created in the argument,
// as in rule.Invoke(new Input { Limit = x.Limit }), becomes the assigned value itself: Entity Framework 6
// otherwise translates a Boolean member to a CASE expression.
internal sealed class InvocationArgumentBinder(
    IReadOnlyDictionary<ParameterExpression, Expression> arguments) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) =>
        arguments.TryGetValue(node, out var argument) ? argument : base.VisitParameter(node);

    protected override Expression VisitLambda<T>(Expression<T> node)
    {
        if (!node.Parameters.Any(arguments.ContainsKey)) return base.VisitLambda(node);

        // A nested lambda that declares the same parameter object hides the outer one.
        var visible = arguments.Where(pair => !node.Parameters.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
        return node.Update(new InvocationArgumentBinder(visible).Visit(node.Body)!, node.Parameters);
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        var visited = base.VisitMember(node);

        // Only accesses produced by this substitution are simplified; the rest is the author's own code.
        return visited is MemberExpression { Expression: { } created } member &&
               node.Expression is not (MemberInitExpression or NewExpression) &&
               FindAssignedValue(created, member.Member) is { } value && value.Type == member.Type
            ? value
            : visited;
    }

    private static Expression? FindAssignedValue(Expression created, MemberInfo member) => created switch
    {
        MemberInitExpression { NewExpression.Arguments.Count: 0 } initializer =>
            FindAssignedValue(initializer, member),
        NewExpression { Members: { } members } anonymous when
            anonymous.Type.IsDefined(typeof(CompilerGeneratedAttribute), false) =>
            anonymous.Arguments.Where((_, index) => members[index].Name == member.Name).FirstOrDefault(),
        _ => null
    };

    private static Expression? FindAssignedValue(MemberInitExpression initializer, MemberInfo member)
    {
        var comparer = new MemberIdentityComparer(initializer.Type);

        // Going back from the last binding, every one must only store its value: a setter that
        // runs after the assignment could change the member again.
        foreach (var binding in initializer.Bindings.Reverse())
        {
            if (binding is not MemberAssignment assignment || !StoresAssignedValue(initializer.Type, binding.Member))
                return null;
            if (comparer.Equals(binding.Member, member)) return assignment.Expression;
        }

        return null;
    }

    // A property with its own accessor code may return something else than what was assigned to it.
    // The compiler marks the accessors of automatic properties; a backing field alone proves nothing,
    // because an accessor that uses the field keyword has one as well.
    private static bool StoresAssignedValue(Type createdType, MemberInfo member) =>
        member is FieldInfo ||
        member is PropertyInfo { GetMethod: { } getter, SetMethod: { } setter } &&
        (!getter.IsVirtual || getter.IsFinal || member.DeclaringType == createdType) &&
        getter.IsDefined(typeof(CompilerGeneratedAttribute), false) &&
        setter.IsDefined(typeof(CompilerGeneratedAttribute), false);
}
