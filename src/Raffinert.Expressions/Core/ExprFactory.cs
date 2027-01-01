using System.Linq.Expressions;

namespace Raffinert.Expressions;

/// <summary>Creates typed expressions while inferring both types from an expression.</summary>
public static class Expr
{
    /// <summary>Wraps an existing expression, or a lambda with an explicitly typed parameter.</summary>
    public static Expr<TSource, TResult> Create<TSource, TResult>(
        Expression<Func<TSource, TResult>> expression) =>
        Expr<TSource, TResult>.Create(expression);
}

/// <summary>Creates typed expressions while inferring the result type from a lambda.</summary>
public static class Expr<TSource>
{
    /// <summary>Creates an expression and infers the result type from its lambda.</summary>
    public static Expr<TSource, TResult> Create<TResult>(
        Expression<Func<TSource, TResult>> expression) =>
        Expr<TSource, TResult>.Create(expression);
}
