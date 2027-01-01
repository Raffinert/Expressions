using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class ExprFactoryTests
{
    [Fact]
    public void CreateWrapsExistingExpression()
    {
        Expression<Func<string, bool>> isLong = text => text.Length > 2;

        Expr<string, bool> wrapped = Expr.Create(isLong);

        Assert.Same(isLong, wrapped.GetExpression());
        Assert.True(wrapped.And(text => text.StartsWith("A")).Invoke("Ada"));
    }

    [Fact]
    public void CreateInfersTypesFromExplicitlyTypedLambda()
    {
        Expr<string, int> length = Expr.Create((string text) => text.Length);
        var summary = Expr.Create((string text) => new { Text = text, Length = length.Invoke(text) });

        Assert.DoesNotContain("Invoke", summary.GetExpandedExpression().ToString());
        Assert.Equal(new { Text = "Ada", Length = 3 }, summary.Invoke("Ada"));
    }

    [Fact]
    public void CreateRejectsNull()
    {
        Expression<Func<string, bool>> missing = null!;

        Assert.Equal("expression", Assert.Throws<ArgumentNullException>(() => Expr.Create(missing)).ParamName);
    }
}
