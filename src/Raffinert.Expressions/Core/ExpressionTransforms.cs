using System.Linq.Expressions;

namespace Raffinert.Expressions;

/// <summary>Structural transformations for ordinary, strongly typed LINQ expression trees.</summary>
/// <remarks>
/// These methods take and return native expression trees without creating an Expr wrapper,
/// expanding Raffinert invocation markers, or compiling delegates. Supply already-expanded
/// inputs when composing expressions that contain such markers. The EditBindings builder also
/// accepts explicitly supplied IExpr values, which opt into expansion for those values only.
/// The shape requirements and binding-conflict semantics are the same as the corresponding Expr operations.
/// </remarks>
public static class ExpressionTransforms
{
    /// <summary>Combines two predicates using short-circuiting AND.</summary>
    public static Expression<Func<T, bool>> And<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return BooleanExpressionComposer.And(left, right);
    }

    /// <summary>Combines two predicates using AND when the condition is true; otherwise returns the left predicate.</summary>
    /// <remarks>The condition selects the tree shape while composing; it is not part of the resulting expression.</remarks>
    public static Expression<Func<T, bool>> AndIf<T>(
        Expression<Func<T, bool>> left, bool condition, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        return condition ? And(left, right) : left;
    }

    /// <summary>Combines two predicates using short-circuiting OR.</summary>
    public static Expression<Func<T, bool>> Or<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return BooleanExpressionComposer.Or(left, right);
    }

    /// <summary>Combines two predicates using OR when the condition is true; otherwise returns the left predicate.</summary>
    /// <remarks>The condition selects the tree shape while composing; it is not part of the resulting expression.</remarks>
    public static Expression<Func<T, bool>> OrIf<T>(
        Expression<Func<T, bool>> left, bool condition, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        return condition ? Or(left, right) : left;
    }

    /// <summary>Negates a predicate.</summary>
    public static Expression<Func<T, bool>> Not<T>(Expression<Func<T, bool>> expression)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        return Expression.Lambda<Func<T, bool>>(Expression.Not(expression.Body), expression.Parameters);
    }

    /// <summary>Applies the second expression to the result of the first, inlining both bodies.</summary>
    /// <remarks>
    /// The first body replaces every use of the second expression's parameter, so an expensive
    /// first expression is repeated when the second one reads its parameter more than once.
    /// </remarks>
    public static Expression<Func<TSource, TNext>> Then<TSource, TResult, TNext>(
        Expression<Func<TSource, TResult>> first, Expression<Func<TResult, TNext>> next)
    {
        if (first == null) throw new ArgumentNullException(nameof(first));
        if (next == null) throw new ArgumentNullException(nameof(next));

        // A lambda may have a narrower body type than TResult. Preserve the next expression's
        // declared parameter type when substituting so operators such as reference equality
        // retain their original semantics. A next expression that only returns its input has no
        // operator to protect, and providers reject an upcast around a collection selector's body.
        var nextParameter = next.Parameters[0];
        var result = first.Body.Type == nextParameter.Type ||
                     (next.Body == nextParameter &&
                      ExprAdapter.IsReferenceAssignable(typeof(TNext), first.Body.Type))
            ? first.Body
            : Expression.Convert(first.Body, nextParameter.Type);
        var body = new ReplaceExpressionVisitor(nextParameter, result).Visit(next.Body)!;
        return Expression.Lambda<Func<TSource, TNext>>(body, first.Parameters);
    }

    /// <summary>Rebinds source-member access to a compatible source type.</summary>
    public static Expression<Func<TNewSource, TResult>> AdaptSource<TSource, TResult, TNewSource>(
        Expression<Func<TSource, TResult>> expression) =>
        StructuralExpressionAdapter.AdaptSource<TSource, TResult, TNewSource>(expression);

    /// <summary>Rebinds a supported member initializer to a compatible result type.</summary>
    public static Expression<Func<TSource, TNewResult>> AdaptResult<TSource, TResult, TNewResult>(
        Expression<Func<TSource, TResult>> expression) =>
        StructuralExpressionAdapter.AdaptResult<TSource, TResult, TNewResult>(expression);

    /// <summary>Rebinds both source-member access and result construction to compatible types.</summary>
    public static Expression<Func<TNewSource, TNewResult>> Adapt<TSource, TResult, TNewSource, TNewResult>(
        Expression<Func<TSource, TResult>> expression) =>
        StructuralExpressionAdapter.Adapt<TSource, TResult, TNewSource, TNewResult>(expression);

    /// <summary>Merges compatible member initializers, with later bindings taking precedence by default.</summary>
    public static Expression<Func<TSource, TResult>> MergeBindings<TSource, TResult>(
        Expression<Func<TSource, TResult>> first,
        Expression<Func<TSource, TResult>> second,
        BindingConflictBehavior conflictBehavior = BindingConflictBehavior.UseLast)
    {
        if (first == null) throw new ArgumentNullException(nameof(first));
        if (second == null) throw new ArgumentNullException(nameof(second));
        return ProjectionBindingMerger.Merge(first, second, conflictBehavior);
    }

    /// <summary>Adds or replaces a top-level binding for a selected writable result member.</summary>
    /// <remarks>
    /// The projection must directly construct its result with a member initializer or constructor.
    /// Existing bindings keep their order; a new binding is appended. The value's source parameter
    /// is rebound without invoking or compiling the value expression.
    /// </remarks>
    public static Expression<Func<TSource, TResult>> SetBinding<TSource, TResult, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TValue>> member,
        Expression<Func<TSource, TValue>> value)
    {
        if (projection == null) throw new ArgumentNullException(nameof(projection));
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        return ProjectionBindingEditor.Set(projection, member, value);
    }

    /// <summary>Adds or replaces a binding from a compatible, more specifically typed value expression.</summary>
    /// <remarks>The exact-type overload is preferred for ordinary lambdas; use this overload with pre-built narrower expressions.</remarks>
    public static Expression<Func<TSource, TResult>> SetBinding<TSource, TResult, TMember, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TMember>> member,
        in Expression<Func<TSource, TValue>> value)
        where TValue : TMember
    {
        if (projection == null) throw new ArgumentNullException(nameof(projection));
        if (member == null) throw new ArgumentNullException(nameof(member));
        if (value == null) throw new ArgumentNullException(nameof(value));
        return ProjectionBindingEditor.SetCompatible(projection, member, value);
    }

    /// <summary>Removes a top-level binding for a selected readable result member, including getter-only collections.</summary>
    /// <remarks>
    /// Omission is not assignment to null or default: constructor and property initializers still run.
    /// Required-member contracts are the caller's responsibility. If the binding is absent, the
    /// original projection is returned. The constructor and unrelated bindings are preserved.
    /// </remarks>
    public static Expression<Func<TSource, TResult>> RemoveBinding<TSource, TResult, TValue>(
        Expression<Func<TSource, TResult>> projection,
        Expression<Func<TResult, TValue>> member)
    {
        if (projection == null) throw new ArgumentNullException(nameof(projection));
        if (member == null) throw new ArgumentNullException(nameof(member));
        return ProjectionBindingEditor.Remove(projection, member);
    }

    /// <summary>Applies a batch of ordered, type-safe binding edits to a native projection.</summary>
    /// <remarks>
    /// The configure callback executes once. Edits follow SetBinding and RemoveBinding semantics;
    /// the initializer is constructed only once. Raw value lambdas are not expanded.
    /// An empty batch or a batch containing only absent removals returns the original projection.
    /// </remarks>
    public static Expression<Func<TSource, TResult>> EditBindings<TSource, TResult>(
        Expression<Func<TSource, TResult>> projection,
        Action<BindingEditBuilder<TSource, TResult>> configure)
    {
        if (projection == null) throw new ArgumentNullException(nameof(projection));
        if (configure == null) throw new ArgumentNullException(nameof(configure));
        var builder = new BindingEditBuilder<TSource, TResult>(expandValues: false);
        configure(builder);
        return ProjectionBindingEditor.Apply(projection, builder.Edits);
    }

    /// <summary>Extends a base projection with a derived member initializer.</summary>
    /// <remarks>
    /// Both projections must use supported parameterless member-initializer shapes.
    /// Inherited members are reused directly; later bindings take precedence by default.
    /// </remarks>
    public static Expression<Func<TSource, TDerived>> Extend<TSource, TBase, TDerived>(
        Expression<Func<TSource, TBase>> baseProjection,
        Expression<Func<TSource, TDerived>> extension,
        BindingConflictBehavior conflictBehavior = BindingConflictBehavior.UseLast)
        where TDerived : TBase
    {
        if (baseProjection == null) throw new ArgumentNullException(nameof(baseProjection));
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        return ProjectionBindingMerger.Extend(baseProjection, extension, conflictBehavior);
    }
}
