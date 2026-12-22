using System.Linq.Expressions;

namespace Raffinert.Expressions;

/// <summary>Boolean composition for any Boolean-valued composable expression.</summary>
public static class BooleanExpressionExtensions
{
    /// <summary>Combines two Boolean expressions using short-circuiting AND.</summary>
    public static Expr<T, bool> And<T>(
        this IExpr<T, bool> left, IExpr<T, bool> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return Expr<T, bool>.Create(BooleanExpressionComposer.And(
            GetComposableExpression(left), GetComposableExpression(right)));
    }

    /// <summary>Combines a Boolean expression and a lambda using short-circuiting AND.</summary>
    public static Expr<T, bool> And<T>(
        this IExpr<T, bool> left, Expression<Func<T, bool>> right)
    {
        if (right == null) throw new ArgumentNullException(nameof(right));
        return left.And(Expr<T, bool>.Create(right));
    }

    /// <summary>Combines two expressions using AND when the condition is true; otherwise returns the left expression.</summary>
    public static Expr<T, bool> AndIf<T>(
        this IExpr<T, bool> left, bool condition, IExpr<T, bool> right) =>
        condition ? left.And(right) : AsExpr(left);

    /// <summary>Combines an expression and a lambda using AND when the condition is true; otherwise returns the left expression.</summary>
    public static Expr<T, bool> AndIf<T>(
        this IExpr<T, bool> left, bool condition, Expression<Func<T, bool>> right) =>
        condition ? left.And(right) : AsExpr(left);

    /// <summary>Combines two Boolean expressions using short-circuiting OR.</summary>
    public static Expr<T, bool> Or<T>(
        this IExpr<T, bool> left, IExpr<T, bool> right)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        if (right == null) throw new ArgumentNullException(nameof(right));
        return Expr<T, bool>.Create(BooleanExpressionComposer.Or(
            GetComposableExpression(left), GetComposableExpression(right)));
    }

    /// <summary>Combines a Boolean expression and a lambda using short-circuiting OR.</summary>
    public static Expr<T, bool> Or<T>(
        this IExpr<T, bool> left, Expression<Func<T, bool>> right)
    {
        if (right == null) throw new ArgumentNullException(nameof(right));
        return left.Or(Expr<T, bool>.Create(right));
    }

    /// <summary>Combines two expressions using OR when the condition is true; otherwise returns the left expression.</summary>
    public static Expr<T, bool> OrIf<T>(
        this IExpr<T, bool> left, bool condition, IExpr<T, bool> right) =>
        condition ? left.Or(right) : AsExpr(left);

    /// <summary>Combines an expression and a lambda using OR when the condition is true; otherwise returns the left expression.</summary>
    public static Expr<T, bool> OrIf<T>(
        this IExpr<T, bool> left, bool condition, Expression<Func<T, bool>> right) =>
        condition ? left.Or(right) : AsExpr(left);

    /// <summary>Negates a Boolean-valued composable expression.</summary>
    public static Expr<T, bool> Not<T>(this IExpr<T, bool> expression)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));
        var lambda = GetComposableExpression(expression);
        return Expr<T, bool>.Create(
            Expression.Lambda<Func<T, bool>>(Expression.Not(lambda.Body), lambda.Parameters));
    }

    private static Expr<T, bool> AsExpr<T>(IExpr<T, bool> left)
    {
        if (left == null) throw new ArgumentNullException(nameof(left));
        return left as Expr<T, bool> ?? Expr<T, bool>.Create(ExprAdapter.GetExpandedExpression(left));
    }

    // Keep native Expr composition lazy: expanding each growing prefix makes dynamic
    // chains quadratic in traversal work. External IExpr implementations already expose
    // an expanded lambda and need the adapter.
    private static Expression<Func<T, bool>> GetComposableExpression<T>(IExpr<T, bool> expression) =>
        expression is Expr<T, bool> native
            ? native.GetExpression()
            : ExprAdapter.GetExpandedExpression(expression);

}

internal static class BooleanExpressionComposer
{
    public static Expression<Func<T, bool>> And<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var body = new ReplaceExpressionVisitor(right.Parameters[0], left.Parameters[0]).Visit(right.Body)!;
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(left.Body, body), left.Parameters);
    }

    public static Expression<Func<T, bool>> Or<T>(
        Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var body = new ReplaceExpressionVisitor(right.Parameters[0], left.Parameters[0]).Visit(right.Body)!;
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(left.Body, body), left.Parameters);
    }
}
