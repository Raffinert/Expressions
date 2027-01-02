using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Raffinert.Expressions;

/// <summary>Creates typed expressions while inferring both types, and calls ordinary expressions inside other ones.</summary>
public static class Expr
{
    private static readonly ConditionalWeakTable<LambdaExpression, Delegate> Compiled = new();

    /// <summary>Wraps an existing expression, or a lambda with an explicitly typed parameter.</summary>
    public static Expr<TSource, TResult> Create<TSource, TResult>(
        Expression<Func<TSource, TResult>> expression) =>
        Expr<TSource, TResult>.Create(expression);

    /// <summary>Calls an ordinary expression inside another expression.</summary>
    /// <remarks>
    /// The call is replaced with the body of <paramref name="expression"/> when the enclosing expression is expanded:
    /// by an <see cref="Expr{TSource,TResult}"/>, by <see cref="ExpressionTransforms.Expand{TDelegate}"/>, or by the
    /// EF Core adapter. Outside an expression it evaluates a compiled delegate, cached per expression instance.
    /// The expression must not depend on a lambda parameter, unless it is written in place as a lambda.
    /// </remarks>
    public static TResult Invoke<T, TResult>(
        Expression<Func<T, TResult>> expression, T arg) =>
        GetCompiled(expression)(arg);

    /// <inheritdoc cref="Invoke{T,TResult}" />
    public static TResult Invoke<T1, T2, TResult>(
        Expression<Func<T1, T2, TResult>> expression, T1 arg1, T2 arg2) =>
        GetCompiled(expression)(arg1, arg2);

    /// <inheritdoc cref="Invoke{T,TResult}" />
    public static TResult Invoke<T1, T2, T3, TResult>(
        Expression<Func<T1, T2, T3, TResult>> expression, T1 arg1, T2 arg2, T3 arg3) =>
        GetCompiled(expression)(arg1, arg2, arg3);

    /// <inheritdoc cref="Invoke{T,TResult}" />
    public static TResult Invoke<T1, T2, T3, T4, TResult>(
        Expression<Func<T1, T2, T3, T4, TResult>> expression, T1 arg1, T2 arg2, T3 arg3, T4 arg4) =>
        GetCompiled(expression)(arg1, arg2, arg3, arg4);

    private static TDelegate GetCompiled<TDelegate>(Expression<TDelegate> expression) where TDelegate : Delegate
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        return (TDelegate)Compiled.GetValue(
            expression, static key => ExpressionExpander.ExpandForCompilation((Expression<TDelegate>)key).Compile());
    }
}

/// <summary>Creates typed expressions while inferring the result type from a lambda.</summary>
public static class Expr<TSource>
{
    /// <summary>Creates an expression and infers the result type from its lambda.</summary>
    public static Expr<TSource, TResult> Create<TResult>(
        Expression<Func<TSource, TResult>> expression) =>
        Expr<TSource, TResult>.Create(expression);
}
