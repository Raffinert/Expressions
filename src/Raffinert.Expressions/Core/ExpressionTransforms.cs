using System.Linq.Expressions;

namespace Raffinert.Expressions;

/// <summary>Structural transformations for ordinary, strongly typed LINQ expression trees.</summary>
/// <remarks>
/// These methods take and return native expression trees without creating an Expr wrapper or
/// compiling delegates. Only <see cref="Expand{TDelegate}"/> expands Raffinert invocation markers;
/// apply it before the other methods if an input contains such markers. The EditBindings builder also
/// accepts explicitly supplied IExpr values, which opt into expansion for those values only.
/// The shape requirements and binding-conflict semantics are the same as the corresponding Expr operations.
/// </remarks>
public static class ExpressionTransforms
{
    /// <summary>
    /// Replaces calls of other expressions, such as <c>Expr.Invoke(rule, x, y)</c> and <c>wrapper.Invoke(x)</c>,
    /// with their bodies, so that any LINQ provider can translate the result.
    /// </summary>
    /// <remarks>Factory methods that create a called expression run once, during this call.</remarks>
    public static Expression<TDelegate> Expand<TDelegate>(Expression<TDelegate> expression)
        where TDelegate : Delegate
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        return ExpressionExpander.Expand(expression);
    }

    // C# cannot infer a delegate type from a lambda written in place. These overloads let it infer
    // the separate types, so that Expand((Order order) => ...) compiles.

    /// <inheritdoc cref="Expand{TDelegate}" />
    public static Expression<Func<T, TResult>> Expand<T, TResult>(
        Expression<Func<T, TResult>> expression) =>
        Expand<Func<T, TResult>>(expression);

    /// <inheritdoc cref="Expand{TDelegate}" />
    public static Expression<Func<T1, T2, TResult>> Expand<T1, T2, TResult>(
        Expression<Func<T1, T2, TResult>> expression) =>
        Expand<Func<T1, T2, TResult>>(expression);

    /// <inheritdoc cref="Expand{TDelegate}" />
    public static Expression<Func<T1, T2, T3, TResult>> Expand<T1, T2, T3, TResult>(
        Expression<Func<T1, T2, T3, TResult>> expression) =>
        Expand<Func<T1, T2, T3, TResult>>(expression);

    /// <inheritdoc cref="Expand{TDelegate}" />
    public static Expression<Func<T1, T2, T3, T4, TResult>> Expand<T1, T2, T3, T4, TResult>(
        Expression<Func<T1, T2, T3, T4, TResult>> expression) =>
        Expand<Func<T1, T2, T3, T4, TResult>>(expression);

    /// <summary>Combines two predicates using short-circuiting AND.</summary>
    public static Expression<Func<T, bool>> And<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return BooleanExpressionComposer.And(left, right);
    }

    /// <summary>Combines two predicates using short-circuiting OR.</summary>
    public static Expression<Func<T, bool>> Or<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return BooleanExpressionComposer.Or(left, right);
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
