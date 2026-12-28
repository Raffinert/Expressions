using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions;

/// <summary>Collects type-safe, ordered edits to the top-level bindings of a projection.</summary>
/// <remarks>
/// Used by EditBindings. Each Set replaces or appends a binding; Remove omits it.
/// Edits are applied in registration order with a single final initializer construction.
/// </remarks>
public sealed class BindingEditBuilder<TSource, TResult>
{
    private readonly bool _expandValues;
    private readonly List<(MemberInfo Target, LambdaExpression? Value)> _edits = new();

    internal BindingEditBuilder(bool expandValues) => _expandValues = expandValues;

    internal IReadOnlyList<(MemberInfo Target, LambdaExpression? Value)> Edits => _edits;

    /// <summary>Adds or replaces a selected writable member with the supplied value lambda.</summary>
    public BindingEditBuilder<TSource, TResult> Set<TValue>(
        Expression<Func<TResult, TValue>> member, Expression<Func<TSource, TValue>> value)
    {
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        var target = ProjectionBindingEditor.GetTarget(member, requireWritable: true);
        _edits.Add((target, _expandValues ? Expr<TSource, TValue>.Create(value).GetExpandedExpression() : value));
        return this;
    }

    /// <summary>Adds or replaces a selected member using a compatible, more specifically typed value lambda.</summary>
    /// <remarks>The exact-type overload is preferred for ordinary lambdas; this overload also accepts pre-built narrower expressions.</remarks>
    public BindingEditBuilder<TSource, TResult> Set<TMember, TValue>(
        Expression<Func<TResult, TMember>> member, in Expression<Func<TSource, TValue>> value)
        where TValue : TMember
    {
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        var target = ProjectionBindingEditor.GetTarget(member, requireWritable: true);
        _edits.Add((target, _expandValues ? Expr<TSource, TValue>.Create(value).GetExpandedExpression() : value));
        return this;
    }

    /// <summary>Adds or replaces a selected writable member using an explicitly supplied reusable expression.</summary>
    /// <remarks>The supplied wrapper is expanded even when editing a native projection.</remarks>
    public BindingEditBuilder<TSource, TResult> Set<TValue>(
        Expression<Func<TResult, TValue>> member, IExpr<TSource, TValue> value)
    {
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        var target = ProjectionBindingEditor.GetTarget(member, requireWritable: true);
        _edits.Add((target, ExprAdapter.GetExpandedExpression(value)));
        return this;
    }

    /// <summary>Adds or replaces a binding only when condition is true.</summary>
    /// <remarks>A false condition does not validate or expand the supplied expressions, or register an edit.</remarks>
    public BindingEditBuilder<TSource, TResult> SetIf<TValue>(
        bool condition, Expression<Func<TResult, TValue>> member, Expression<Func<TSource, TValue>> value) =>
        condition ? Set(member, value) : this;

    /// <summary>Adds or replaces a binding from a compatible narrower value lambda only when condition is true.</summary>
    public BindingEditBuilder<TSource, TResult> SetIf<TMember, TValue>(
        bool condition, Expression<Func<TResult, TMember>> member, in Expression<Func<TSource, TValue>> value)
        where TValue : TMember =>
        condition ? Set(member, in value) : this;

    /// <summary>Adds or replaces a binding from a reusable value expression only when condition is true.</summary>
    public BindingEditBuilder<TSource, TResult> SetIf<TValue>(
        bool condition, Expression<Func<TResult, TValue>> member, IExpr<TSource, TValue> value) =>
        condition ? Set(member, value) : this;

    /// <summary>Omits the selected member's binding; removing an absent binding has no effect.</summary>
    public BindingEditBuilder<TSource, TResult> Remove<TValue>(Expression<Func<TResult, TValue>> member)
    {
        if (member == null) throw new ArgumentNullException(nameof(member));
        _edits.Add((ProjectionBindingEditor.GetTarget(member, requireWritable: false), null));
        return this;
    }

    /// <summary>Omits the selected member's binding only when condition is true.</summary>
    /// <remarks>A false condition does not validate the selector or register an edit.</remarks>
    public BindingEditBuilder<TSource, TResult> RemoveIf<TValue>(
        bool condition, Expression<Func<TResult, TValue>> member) =>
        condition ? Remove(member) : this;
}
