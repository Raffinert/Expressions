using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Raffinert.Expressions;

/// <summary>Member-initializer transformations and update operations for reusable expressions.</summary>
/// <remarks>Member-binding operations validate the expression shape at runtime; arbitrary lambdas cannot be mapped into an existing object.</remarks>
public static class MemberInitializationExtensions
{
    /// <summary>Merges member-initializer bindings, with later bindings taking precedence.</summary>
    public static Expr<TSource, TResult> MergeBindings<TSource, TResult>(
        this IExpr<TSource, TResult> expression, IExpr<TSource, TResult> other) =>
        expression.MergeBindings(other, BindingConflictBehavior.UseLast);

    /// <summary>Merges member-initializer bindings using the specified duplicate-member policy.</summary>
    public static Expr<TSource, TResult> MergeBindings<TSource, TResult>(
        this IExpr<TSource, TResult> expression, IExpr<TSource, TResult> other,
        BindingConflictBehavior conflictBehavior)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (other == null) throw new ArgumentNullException(nameof(other));
        return Expr<TSource, TResult>.Create(ExpressionTransforms.MergeBindings(
            ExprAdapter.GetExpandedExpression(expression),
            ExprAdapter.GetExpandedExpression(other),
            conflictBehavior));
    }

    /// <summary>Merges member-initializer bindings from a lambda, with later bindings taking precedence.</summary>
    public static Expr<TSource, TResult> MergeBindings<TSource, TResult>(
        this IExpr<TSource, TResult> expression, Expression<Func<TSource, TResult>> other) =>
        expression.MergeBindings(other, BindingConflictBehavior.UseLast);

    /// <summary>Merges member-initializer bindings from a lambda using the specified duplicate-member policy.</summary>
    public static Expr<TSource, TResult> MergeBindings<TSource, TResult>(
        this IExpr<TSource, TResult> expression, Expression<Func<TSource, TResult>> other,
        BindingConflictBehavior conflictBehavior)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (other == null) throw new ArgumentNullException(nameof(other));
        return expression.MergeBindings(Expr<TSource, TResult>.Create(other), conflictBehavior);
    }

    /// <summary>Adds or replaces a top-level result binding using an expanded reusable value expression.</summary>
    public static Expr<TSource, TResult> SetBinding<TSource, TResult, TValue>(
        this IExpr<TSource, TResult> expression,
        Expression<Func<TResult, TValue>> member,
        IExpr<TSource, TValue> value)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        return Expr<TSource, TResult>.Create(ExpressionTransforms.SetBinding(
            ExprAdapter.GetExpandedExpression(expression), member,
            ExprAdapter.GetExpandedExpression(value)));
    }

    /// <summary>Adds or replaces a top-level result binding using a lambda.</summary>
    public static Expr<TSource, TResult> SetBinding<TSource, TResult, TValue>(
        this IExpr<TSource, TResult> expression,
        Expression<Func<TResult, TValue>> member,
        Expression<Func<TSource, TValue>> value)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        return expression.SetBinding(member, Expr<TSource, TValue>.Create(value));
    }

    /// <summary>Adds or replaces a binding from a compatible, more specifically typed value lambda.</summary>
    public static Expr<TSource, TResult> SetBinding<TSource, TResult, TMember, TValue>(
        this IExpr<TSource, TResult> expression,
        Expression<Func<TResult, TMember>> member,
        in Expression<Func<TSource, TValue>> value)
        where TValue : TMember
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        var expanded = Expr<TSource, TValue>.Create(value).GetExpandedExpression();
        return Expr<TSource, TResult>.Create(ExpressionTransforms.SetBinding(
            ExprAdapter.GetExpandedExpression(expression), member, in expanded));
    }

    /// <summary>Omits a top-level result binding, leaving constructor and property initializers intact.</summary>
    /// <remarks>If the binding is absent, an existing concrete Expr is returned unchanged.</remarks>
    public static Expr<TSource, TResult> RemoveBinding<TSource, TResult, TValue>(
        this IExpr<TSource, TResult> expression,
        Expression<Func<TResult, TValue>> member)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (member == null) throw new ArgumentNullException(nameof(member));
        var projection = ExprAdapter.GetExpandedExpression(expression);
        var edited = ExpressionTransforms.RemoveBinding(projection, member);
        return ReferenceEquals(projection, edited) && expression is Expr<TSource, TResult> original
            ? original
            : Expr<TSource, TResult>.Create(edited);
    }

    /// <summary>Applies ordered binding edits to an expanded projection in one batch.</summary>
    /// <remarks>
    /// The configure callback executes once; value lambdas and reusable values are expanded.
    /// If no edit is registered, an existing concrete Expr is returned without expanding it.
    /// An absent-removal-only batch also returns the original concrete Expr, preserving its caches.
    /// </remarks>
    public static Expr<TSource, TResult> EditBindings<TSource, TResult>(
        this IExpr<TSource, TResult> expression,
        Action<BindingEditBuilder<TSource, TResult>> configure)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (configure == null) throw new ArgumentNullException(nameof(configure));
        var builder = new BindingEditBuilder<TSource, TResult>(expandValues: true);
        configure(builder);
        var original = expression as Expr<TSource, TResult>;
        if (builder.Edits.Count == 0 && original != null)
            return original;

        var projection = ExprAdapter.GetExpandedExpression(expression);
        var edited = ProjectionBindingEditor.Apply(projection, builder.Edits);
        return ReferenceEquals(projection, edited) && original != null
            ? original
            : Expr<TSource, TResult>.Create(edited);
    }

    /// <summary>Extends a base projection with a projection constructing a derived result, with later bindings taking precedence by default.</summary>
    /// <remarks>Both projections must use supported parameterless member-initializer shapes. Inherited members are reused directly rather than rebound by name.</remarks>
    public static Expr<TSource, TDerived> Extend<TSource, TResult, TDerived>(
        this IExpr<TSource, TResult> expression, IExpr<TSource, TDerived> extension,
        BindingConflictBehavior conflictBehavior = BindingConflictBehavior.UseLast)
        where TDerived : TResult
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        return Expr<TSource, TDerived>.Create(ExpressionTransforms.Extend(
            ExprAdapter.GetExpandedExpression(expression),
            ExprAdapter.GetExpandedExpression(extension),
            conflictBehavior));
    }

    /// <summary>Extends a base projection with a derived member initializer from a lambda.</summary>
    public static Expr<TSource, TDerived> Extend<TSource, TResult, TDerived>(
        this IExpr<TSource, TResult> expression, Expression<Func<TSource, TDerived>> extension,
        BindingConflictBehavior conflictBehavior = BindingConflictBehavior.UseLast)
        where TDerived : TResult
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        return expression.Extend(Expr<TSource, TDerived>.Create(extension), conflictBehavior);
    }

    /// <summary>Builds a cached update expression for an existing reference-type result.</summary>
    public static Expression<Action<TSource, TResult>> GetMapToExistingExpression<TSource, TResult>(
        this IExpr<TSource, TResult> expression) where TResult : class
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        return UpdateCache<TSource, TResult>.Get(expression).Expression.Value;
    }

    /// <summary>Compiles and caches the action updating an existing reference-type result.</summary>
    public static Action<TSource, TResult> GetMapToExistingAction<TSource, TResult>(
        this IExpr<TSource, TResult> expression) where TResult : class
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        return UpdateCache<TSource, TResult>.Get(expression).Action.Value;
    }

    /// <summary>Creates the result if null, otherwise updates its member bindings in place.</summary>
    public static void MapToExisting<TSource, TResult>(
        this IExpr<TSource, TResult> expression, TSource source, ref TResult? destination)
        where TResult : class
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        if (destination is null)
        {
            destination = expression.Invoke(source);
            return;
        }

        expression.GetMapToExistingAction()(source, destination);
    }

    private static class UpdateCache<TSource, TResult> where TResult : class
    {
        // No mapping-specific state or lock is allocated for ordinary expressions.
        private static readonly ConditionalWeakTable<IExpr<TSource, TResult>, UpdateState<TSource, TResult>> Table = new();

        internal static UpdateState<TSource, TResult> Get(IExpr<TSource, TResult> expression) =>
            Table.GetValue(expression, key => new UpdateState<TSource, TResult>(key));
    }

    private sealed class UpdateState<TSource, TResult> where TResult : class
    {
        internal readonly Lazy<Expression<Action<TSource, TResult>>> Expression;
        internal readonly Lazy<Action<TSource, TResult>> Action;

        internal UpdateState(IExpr<TSource, TResult> expression)
        {
            Expression = new Lazy<Expression<Action<TSource, TResult>>>(
                () => MapToExistingBuilder.Build(ExprAdapter.GetExpandedExpression(expression)));
            Action = new Lazy<Action<TSource, TResult>>(() => Expression.Value.Compile());
        }
    }
}
