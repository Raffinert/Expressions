using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class SemanticEquivalenceTests
{
    [Theory]
    [InlineData("abcdef")]
    [InlineData("aaaaa")]
    [InlineData("xxxxa")]
    [InlineData("xxxxxx")]
    public void ExpansionPreservesIndexOfOverloadIdentityAndBehavior(string text)
    {
        var offset = Expr<string>.Create(x => x.IndexOf("a", 4));
        var ordinal = Expr<string>.Create(x => x.IndexOf("a", StringComparison.Ordinal));
        var composed = Expr<string>.Create(x => offset.Invoke(x) - ordinal.Invoke(x));

        var expanded = composed.GetExpandedExpression();
        var subtraction = Assert.IsAssignableFrom<BinaryExpression>(expanded.Body);
        var offsetCall = Assert.IsAssignableFrom<MethodCallExpression>(subtraction.Left);
        var ordinalCall = Assert.IsAssignableFrom<MethodCallExpression>(subtraction.Right);

        Assert.Equal(typeof(string).GetMethod(nameof(string.IndexOf), [typeof(string), typeof(int)]), offsetCall.Method);
        Assert.Equal(typeof(string).GetMethod(nameof(string.IndexOf), [typeof(string), typeof(StringComparison)]), ordinalCall.Method);
        Assert.NotEqual(offsetCall.Method, ordinalCall.Method);

        var expected = text.IndexOf("a", 4) - text.IndexOf("a", StringComparison.Ordinal);
        Assert.Equal(expected, composed.GetExpression().Compile()(text));
        Assert.Equal(expected, expanded.Compile()(text));
        Assert.Equal(expected, composed.Invoke(text));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void BooleanExpansionPreservesShortCircuitGuards(int value)
    {
        var nonZero = Expr<int>.Create(x => x != 0);
        var positiveQuotient = Expr<int>.Create(x => 10 / x > 0);
        var and = nonZero.And(positiveQuotient);
        var or = nonZero.Not().Or(positiveQuotient);

        Assert.Equal(value != 0 && 10 / value > 0, and.GetExpandedExpression().Compile()(value));
        Assert.Equal(value == 0 || 10 / value > 0, or.GetExpandedExpression().Compile()(value));
    }
}
