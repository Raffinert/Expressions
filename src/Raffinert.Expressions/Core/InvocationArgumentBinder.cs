using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Raffinert.Expressions;

// Substitutes the argument of an invocation. A member read from an object created in the argument,
// as in rule.Invoke(new Input { Limit = x.Limit }), becomes the assigned value itself: Entity Framework 6
// otherwise translates a Boolean member to a CASE expression.
internal sealed class InvocationArgumentBinder(ParameterExpression parameter, Expression argument) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) =>
        node == parameter ? argument : base.VisitParameter(node);

    protected override Expression VisitLambda<T>(Expression<T> node) =>
        node.Parameters.Contains(parameter) ? node : base.VisitLambda(node);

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
        MemberInitExpression { NewExpression.Arguments.Count: 0 } initializer when StoresAssignedValue(created.Type, member) =>
            initializer.Bindings.LastOrDefault(binding => new MemberIdentityComparer(created.Type).Equals(binding.Member, member))
                is MemberAssignment assignment ? assignment.Expression : null,
        NewExpression { Members: { } members } anonymous when
            anonymous.Type.IsDefined(typeof(CompilerGeneratedAttribute), false) =>
            anonymous.Arguments.Where((_, index) => members[index].Name == member.Name).FirstOrDefault(),
        _ => null
    };

    // A property with its own accessor code may return something else than what was assigned to it.
    private static bool StoresAssignedValue(Type createdType, MemberInfo member) =>
        member is FieldInfo ||
        member is PropertyInfo { GetMethod: { } getter } &&
        (!getter.IsVirtual || getter.IsFinal || member.DeclaringType == createdType) &&
        member.DeclaringType?.GetField($"<{member.Name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) != null;
}
