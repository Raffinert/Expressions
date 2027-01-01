using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class NativeCompositionTests
{
    private static readonly Expression<Func<string, bool>> Long = text => text.Length > 2;
    private static readonly Expression<Func<string, bool>> StartsWithA = value => value.StartsWith("A");

    [Theory]
    [InlineData("Ada", true, true, false)]
    [InlineData("Al", false, true, true)]
    [InlineData("Bob", false, true, false)]
    [InlineData("Bo", false, false, true)]
    public void NativePredicatesCompose(string text, bool and, bool or, bool not)
    {
        Assert.Equal(and, ExpressionTransforms.And(Long, StartsWithA).Compile()(text));
        Assert.Equal(or, ExpressionTransforms.Or(Long, StartsWithA).Compile()(text));
        Assert.Equal(not, ExpressionTransforms.Not(Long).Compile()(text));
    }

    [Fact]
    public void NativeCompositionUsesOneParameterAndShortCircuits()
    {
        var and = ExpressionTransforms.And(Long, StartsWithA);

        Assert.Equal(ExpressionType.AndAlso, and.Body.NodeType);
        Assert.Equal(ExpressionType.OrElse, ExpressionTransforms.Or(Long, StartsWithA).Body.NodeType);
        Assert.Equal("text => ((text.Length > 2) AndAlso text.StartsWith(\"A\"))", and.ToString());
    }

    [Fact]
    public void ConditionalCompositionCombinesOnlyWhenEnabled()
    {
        Assert.Equal(ExpressionTransforms.And(Long, StartsWithA).ToString(),
            ExpressionTransforms.AndIf(Long, true, StartsWithA).ToString());
        Assert.Equal(ExpressionTransforms.Or(Long, StartsWithA).ToString(),
            ExpressionTransforms.OrIf(Long, true, StartsWithA).ToString());

        Assert.Same(Long, ExpressionTransforms.AndIf(Long, false, StartsWithA));
        Assert.Same(Long, ExpressionTransforms.OrIf(Long, false, StartsWithA));
    }

    [Fact]
    public void NativeThenInlinesBothBodies()
    {
        Expression<Func<string, int>> length = text => text.Length;

        var composed = ExpressionTransforms.Then(length, value => value * value);

        Assert.Equal("text => (text.Length * text.Length)", composed.ToString());
        Assert.Equal(9, composed.Compile()("Ada"));
    }

    [Fact]
    public void ThenAcceptsLambdaOnWrappersAndInterfaces()
    {
        var length = Expr<string>.Create(text => text.Length);
        IExpr<string, int> view = length;
        var even = Expr<int>.Create(value => value % 2 == 0);

        var fromWrapper = length.Then(value => value + 1);
        var fromInterface = view.Then(value => even.Invoke(value));

        Assert.Equal(4, fromWrapper.Invoke("Ada"));
        Assert.True(fromInterface.Invoke("Adam"));
        Assert.Equal("text => ((text.Length % 2) == 0)", fromInterface.GetExpandedExpression().ToString());
    }

    [Fact]
    public void NullArgumentsAreRejected()
    {
        var length = Expr<string>.Create(text => text.Length);
        Expression<Func<string, bool>> missing = null!;

        Assert.Equal("next", Assert.Throws<ArgumentNullException>(() => length.Then((Expression<Func<int, int>>)null!)).ParamName);
        Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.And(missing, Long)).ParamName);
        Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.Or(Long, missing)).ParamName);
        Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.AndIf(missing, false, Long)).ParamName);
        Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.OrIf(missing, false, Long)).ParamName);
        Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.AndIf(Long, true, missing)).ParamName);
        Assert.Equal("expression", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.Not(missing)).ParamName);
        Assert.Equal("first", Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.Then(missing, x => x)).ParamName);
    }
}
