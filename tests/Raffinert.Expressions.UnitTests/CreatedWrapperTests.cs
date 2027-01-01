using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions.UnitTests;

/// <summary>Wrappers created inside an expression: compositions, factory calls and constructors.</summary>
public class CreatedWrapperTests
{
    private static readonly Expr<int, bool> Small = Expr<int>.Create(value => value < 2);
    private static readonly Expr<int, bool> Large = Expr<int>.Create(value => value > 8);

    public static TheoryData<string, Expr<Node, bool>> Compositions()
    {
        var small = Small;
        var limit = 8;
        return new TheoryData<string, Expr<Node, bool>>
        {
            { "Or", Expr<Node>.Create(node => node.Values.Any(small.Or(Large))) },
            { "Or lambda", Expr<Node>.Create(node => node.Values.Any(small.Or(value => value > limit))) },
            { "Constructors", Expr<Node>.Create(node => node.Values.Any(new Below(2).Or(new Below(limit + 1).Not()))) },
            { "OrIf", Expr<Node>.Create(node => node.Values.Any(small.OrIf(limit > 0, Large))) },
            { "Then", Expr<Node>.Create(node => node.Values.Any(Expr<int>.Create(value => value + 1).Then(value => value < 3 || value > 9))) },
            { "Builder", Expr<Node>.Create(node => node.Values.Any(PredicateBuilder<int>.Create().Or(small).Or(Large).Build(true))) },
            { "Conditional", Expr<Node>.Create(node => node.Values.Any(limit > 0 ? small.Or(Large) : Large)) },
            { "Factory", Expr<Node>.Create(node => node.Values.Any(Outside(limit - 6, limit))) },
            { "Invoke", Expr<Node>.Create(node => node.Values.Any(value => small.Or(Large).Invoke(value))) },
            { "Invoke factory", Expr<Node>.Create(node => node.Values.Any(value => Outside(limit - 6, limit).Invoke(value))) },
            { "Method group", Expr<Node>.Create(node => node.Values.Any(Outside(2, 8).Invoke)) }
        };
    }

    [Theory]
    [MemberData(nameof(Compositions))]
    public void CreatedWrapperIsExpanded(string name, Expr<Node, bool> expression)
    {
        Assert.NotEmpty(name);
        Assert.Empty(LibraryCalls(expression.GetExpandedExpression()));
        Assert.True(expression.Invoke(new Node { Values = [5, 1] }));
        Assert.True(expression.Invoke(new Node { Values = [5, 9] }));
        Assert.False(expression.Invoke(new Node { Values = [2, 8] }));
    }

    [Fact]
    public void FactoryArgumentsAreReadOnceLikeConstructorArguments()
    {
        var minimum = 2;
        var factory = Expr<Node>.Create(node => node.Values.Any(Outside(0, minimum)));
        var constructor = Expr<Node>.Create(node => node.Values.Any(new Below(minimum)));
        var node = new Node { Values = [3] };
        Assert.True(factory.Invoke(node));
        Assert.False(constructor.Invoke(node));

        minimum = 10;

        Assert.True(factory.Invoke(node));
        Assert.False(constructor.Invoke(node));
    }

    [Fact]
    public void FactoryClosureKeepsItsParametersInTheTree()
    {
        var expression = Expr<Node>.Create(node => node.Values.Any(Outside(2, 8)));

        // Providers turn captured variables into query parameters, so values must not become constants.
        Assert.DoesNotContain("8", expression.GetExpandedExpression().ToString());
    }

    [Fact]
    public void ConvertedConstructorArgumentIsEvaluated()
    {
        var limit = 2;
        var expression = Expr<decimal>.Create(value => new BelowDecimal(limit).Invoke(value));
        Assert.True(expression.Invoke(1));
        Assert.False(expression.Invoke(2));
    }

    [Fact]
    public void RowDependentFactoryIsNotCalled()
    {
        var factory = new CountingFactory();
        var invoke = Expr<Node>.Create(node => factory.Create(node.Limit).Invoke(1));
        var nested = Expr<Node>.Create(node => node.Values.Any(factory.Create(node.Limit)));

        Assert.Contains("must not depend on a lambda parameter",
            Assert.Throws<InvalidOperationException>(() => invoke.GetExpandedExpression()).Message);
        Assert.NotEmpty(LibraryCalls(nested.GetExpandedExpression()));
        Assert.Equal(0, factory.Calls);
        Assert.True(nested.Invoke(new Node { Values = [1, 2], Limit = 2 }));
    }

    [Fact]
    public void FactoryFailureKeepsTheOriginalException()
    {
        var expression = Expr<Node>.Create(node => Fail("secret").Invoke(node));

        var error = Assert.Throws<InvalidOperationException>(() => expression.GetExpandedExpression());

        Assert.Contains("CreatedWrapperTests.Fail", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.IsType<NotSupportedException>(error.InnerException);
    }

    [Theory]
    [InlineData(0, "1")]
    [InlineData(2, "1(2(3))")]
    public void RecursiveFactoryStopsAtItsDepthCondition(int depth, string expected)
    {
        var tree = new Node { Values = [1], Children = [new Node { Values = [2], Children = [new Node { Values = [3], Children = [new Node { Values = [4] }] }] }] };

        foreach (var expression in new[] { Text(0, depth), TextWithOperator(0, depth), TextWithMethodGroup(0, depth) })
        {
            Assert.Empty(LibraryCalls(expression.GetExpandedExpression()));
            Assert.Equal(expected, expression.Invoke(tree));
        }
    }

    [Fact]
    public void ConditionWithoutCreatedWrappersStaysInTheTree()
    {
        var useSmall = true;
        var small = Small;
        var large = Large;
        var expression = Expr<int>.Create(value => useSmall ? small.Invoke(value) : large.Invoke(value));
        Assert.True(expression.Invoke(1));

        useSmall = false;

        Assert.False(expression.Invoke(1));
    }

    [Fact]
    public void EndlessInvocationFailsWithAnExplanation()
    {
        foreach (var expression in new[] { EndlessInvoke(0), new EndlessConstructor(), EndlessProperty })
        {
            var error = Assert.ThrowsAny<InvalidOperationException>(() => expression.GetExpandedExpression());
            Assert.Contains("refers to itself without an end", error.Message);
        }
    }

    [Fact]
    public void EndlessOperatorCallsStillWorkInMemory()
    {
        var root = new Node { Children = [new Node(), new Node { Children = [new Node { Values = [1] }] }] };

        foreach (var expression in new[]
                 {
                     HasValues(0), HasValuesComposed(), HasValuesProperty, HasValuesComposedProperty, new HasValuesConstructor()
                 })
        {
            Assert.True(expression.Invoke(root));
            Assert.False(expression.Invoke(new Node { Children = [new Node()] }));
        }
    }

    [Fact]
    public void EndlessBranchingGivesUpInLinearTime()
    {
        var calls = 0;
        Expr<Node, bool> Create(int depth) => new Branching(() => { calls++; return depth; });

        Assert.NotEmpty(LibraryCalls(Create(0).GetExpandedExpression()));
        Assert.InRange(calls, 1, 1000);
    }

    [Fact]
    public void NullWrapperIsReportedAsNull()
    {
        Expr<Node, bool> missing = null!;
        var depth = 1;
        var expression = Expr<Node>.Create(node => depth < 1 ? missing.Invoke(node) : node.Limit > 0);

        var error = Assert.Throws<InvalidOperationException>(() => expression.GetExpandedExpression());

        Assert.Contains("'missing'", error.Message);
        Assert.Contains("is null", error.Message);
        Assert.Contains("is null", Assert.Throws<InvalidOperationException>(
            () => Expr<Node>.Create(node => NoWrapper().Invoke(node)).GetExpandedExpression()).Message);
    }

    private static Expr<int, bool> Outside(int from, int to) => Expr<int>.Create(value => value < from || value > to);
    private static Expr<Node, bool> Fail(string message) => throw new NotSupportedException(message);
    private static Expr<Node, bool> NoWrapper() => null!;

    private static Expr<Node, string> Text(int depth, int limit) => Expr<Node>.Create(node =>
        node.Values[0] + (depth < limit
            ? string.Concat(node.Children.Select(child => "(" + Text(depth + 1, limit).Invoke(child) + ")"))
            : ""));

    private static Expr<Node, string> TextWithOperator(int depth, int limit) => Expr<Node>.Create(node =>
        node.Values[0] + (depth < limit
            ? string.Concat(node.Children.Select(TextWithOperator(depth + 1, limit).Then(text => "(" + text + ")")))
            : ""));

    private static Expr<Node, string> TextWithMethodGroup(int depth, int limit) => Expr<Node>.Create(node =>
        node.Values[0] + (depth < limit
            ? string.Concat(node.Children.Select(TextWithMethodGroup(depth + 1, limit).Invoke).Select(text => "(" + text + ")"))
            : ""));

    private static Expr<Node, bool> EndlessInvoke(int depth) =>
        Expr<Node>.Create(node => node.Limit > 0 || node.Children.Any(child => EndlessInvoke(depth + 1).Invoke(child)));

    private static Expr<Node, bool> EndlessProperty =>
        Expr<Node>.Create(node => node.Limit > 0 || node.Children.Any(child => EndlessProperty.Invoke(child)));

    private sealed class EndlessConstructor : Expr<Node, bool>
    {
        public override Expression<Func<Node, bool>> GetExpression() =>
            node => node.Limit > 0 || node.Children.Any(child => new EndlessConstructor().Invoke(child));
    }

    private static Expr<Node, bool> HasValues(int depth) =>
        Expr<Node>.Create(node => node.Values.Count > 0 || node.Children.Any(HasValues(depth + 1)));

    private static Expr<Node, bool> HasValuesProperty =>
        Expr<Node>.Create(node => node.Values.Count > 0 || node.Children.Any(HasValuesProperty));

    // Then expands its operands at once, which starts an expansion inside the current one.
    private static Expr<Node, bool> HasValuesComposed() => Expr<Node>.Create(node =>
        node.Values.Count > 0 || node.Children.Any(HasValuesComposed().Then(value => value)));

    private static Expr<Node, bool> HasValuesComposedProperty => Expr<Node>.Create(node =>
        node.Values.Count > 0 || node.Children.Any(ComposedProperty));

    private static Expr<Node, bool> ComposedProperty => HasValuesComposedProperty.Then(value => value);

    private sealed class HasValuesConstructor : Expr<Node, bool>
    {
        public override Expression<Func<Node, bool>> GetExpression() =>
            node => node.Values.Count > 0 || node.Children.Any(new HasValuesConstructor());
    }

    private sealed class Branching(Func<int> depth) : Expr<Node, bool>
    {
        private readonly int _depth = depth();

        public override Expression<Func<Node, bool>> GetExpression() => node =>
            node.Children.Any(new Branching(depth)) || node.Children.All(new Branching(depth)) || node.Limit > _depth;
    }

    private sealed class Below(int limit) : Expr<int, bool>
    {
        public override Expression<Func<int, bool>> GetExpression() => value => value < limit;
    }

    private sealed class BelowDecimal(decimal limit) : Expr<decimal, bool>
    {
        public override Expression<Func<decimal, bool>> GetExpression() => value => value < limit;
    }

    private sealed class CountingFactory
    {
        public int Calls { get; private set; }

        public Expr<int, bool> Create(int limit)
        {
            Calls++;
            return new Below(limit);
        }
    }

    private static List<string> LibraryCalls(Expression expression)
    {
        var collector = new LibraryCallCollector();
        collector.Visit(expression);
        return collector.Calls;
    }

    private sealed class LibraryCallCollector : ExpressionVisitor
    {
        public List<string> Calls { get; } = [];

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.DeclaringType!.Assembly == typeof(IExpr).Assembly) Calls.Add(node.Method.Name);
            return base.VisitMethodCall(node);
        }

        // A method group such as wrapper.Invoke is a constant MethodInfo passed to CreateDelegate.
        protected override Expression VisitConstant(ConstantExpression node)
        {
            if (node.Value is MethodInfo method && method.DeclaringType!.Assembly == typeof(IExpr).Assembly) Calls.Add(method.Name);
            return base.VisitConstant(node);
        }
    }

    public sealed class Node
    {
        public List<int> Values { get; set; } = [];
        public List<Node> Children { get; set; } = [];
        public int Limit { get; set; }
    }
}
