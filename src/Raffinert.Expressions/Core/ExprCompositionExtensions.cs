using System.Linq.Expressions;

namespace Raffinert.Expressions;

/// <summary>Forward composition for interface-typed reusable expressions.</summary>
public static class ExprCompositionExtensions
{
    /// <summary>Applies the second expression to the result of the first, inlining both bodies.</summary>
    public static Expr<TSource, TNext> Then<TSource, TResult, TNext>(
        this IExpr<TSource, TResult> first, IExpr<TResult, TNext> next)
    {
        if (first == null) throw new ArgumentNullException(nameof(first));
        if (next == null) throw new ArgumentNullException(nameof(next));
        return Expr<TSource, TNext>.Create(ExpressionTransforms.Then(
            ExprAdapter.GetExpandedExpression(first), ExprAdapter.GetExpandedExpression(next)));
    }

    /// <summary>Applies a lambda to the result of the first expression, inlining both bodies.</summary>
    public static Expr<TSource, TNext> Then<TSource, TResult, TNext>(
        this IExpr<TSource, TResult> first, Expression<Func<TResult, TNext>> next)
    {
        if (next == null) throw new ArgumentNullException(nameof(next));
        return first.Then(Expr<TResult, TNext>.Create(next));
    }
}
