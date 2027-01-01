using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions.UnitTests;

public class NestedOperatorTests
{
    private static readonly Type[] OperatorClasses =
    [
        typeof(PredicateEnumerableExtensions), typeof(SelectorEnumerableExtensions),
        typeof(PredicateQueryableExtensions), typeof(SelectorQueryableExtensions)
    ];

    public static TheoryData<string, string> Operators()
    {
        var data = new TheoryData<string, string>();
        foreach (var type in OperatorClasses)
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                data.Add(type.Name, method.ToString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Operators))]
    public void EveryOperatorExpandsToItsStandardCounterpart(string typeName, string signature)
    {
        var type = OperatorClasses.Single(x => x.Name == typeName);
        var open = type.GetMethods().Single(x => x.ToString() == signature);
        // Object elements make FirstOrDefault(source, defaultValue) a tempting wrong overload.
        var method = open.MakeGenericMethod(open.GetGenericArguments().Select(_ => typeof(object)).ToArray());
        var parameters = method.GetParameters();
        var source = Expression.Parameter(parameters[0].ParameterType, "source");
        var wrappers = parameters.Skip(1).Select(x => Wrapper(x.ParameterType.GetGenericArguments())).ToArray();
        var call = Expression.Call(method, [source, .. wrappers.Select(Expression.Constant)]);

        var expanded = (MethodCallExpression)Wrap(Expression.Lambda(call, source)).GetExpandedLambdaExpression().Body;

        Assert.Equal(typeName.Contains("Queryable") ? typeof(Queryable) : typeof(Enumerable), expanded.Method.DeclaringType);
        Assert.Equal(method.Name, expanded.Method.Name);
        Assert.Equal(call.Type, expanded.Type);
        Assert.Equal(wrappers.Select(x => x.GetExpandedLambdaExpression()),
            expanded.Arguments.Skip(1).Select(x => x is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : x));
    }

    [Fact]
    public void CapturedWrappersAreInlinedAndKeepCurrentCaptures()
    {
        var minimum = 2;
        var large = Expr<int>.Create(value => value >= minimum);
        var label = Expr<int>.Create(value => "#" + value);
        var labels = Expr<Node>.Create(node => node.Values.Where(large).OrderByDescending(Expr<int>.Create(x => x)).Select(label).ToList());

        Assert.DoesNotContain(nameof(PredicateEnumerableExtensions), Methods(labels.GetExpandedExpression()));
        var node = new Node { Values = [1, 2, 3] };
        Assert.Equal(["#3", "#2"], labels.Invoke(node));
        minimum = 3;
        Assert.Equal(["#3"], labels.Invoke(node));
    }

    [Fact]
    public void ContravariantWrapperIsAdaptedToTheElementType()
    {
        IExpr<object, bool> any = Expr<object>.Create(value => value != null);
        var expression = Expr<Node>.Create(node => node.Children.Any(any));

        Assert.DoesNotContain(nameof(PredicateEnumerableExtensions), Methods(expression.GetExpandedExpression()));
        Assert.True(expression.Invoke(new Node { Children = [new Node()] }));
        Assert.False(expression.Invoke(new Node()));
    }

    [Fact]
    public void WrappersThatCannotBeResolvedStillWorkInMemory()
    {
        var factory = Expr<Node>.Create(node => node.Values.Any(AtLeast(2)));
        var rowDependent = Expr<Node>.Create(node => node.Values.Any(AtLeast(node.Limit)));

        Assert.Contains(nameof(PredicateEnumerableExtensions), Methods(factory.GetExpandedExpression()));
        Assert.True(factory.Invoke(new Node { Values = [1, 2] }));
        Assert.False(rowDependent.Invoke(new Node { Values = [1, 2], Limit = 3 }));
    }

    [Fact]
    public void RecursiveWrapperStillWorksInMemory()
    {
        var root = new Node { Children = [new Node { Children = [new Node { Values = [1] }] }] };

        Assert.True(Node.HasValues.Invoke(root));
        Assert.False(Node.HasValues.Invoke(new Node { Children = [new Node()] }));
    }

    private static Expr<int, bool> AtLeast(int minimum) => Expr<int>.Create(value => value >= minimum);

    private static IExpr Wrapper(Type[] types)
    {
        var parameter = Expression.Parameter(types[0], "x");
        return Wrap(Expression.Lambda(Expression.Default(types[1]), parameter));
    }

    private static IExpr Wrap(LambdaExpression lambda) =>
        (IExpr)typeof(Expr<,>).MakeGenericType(lambda.Parameters[0].Type, lambda.ReturnType)
            .GetMethod(nameof(Expr<int, int>.Create))!.Invoke(null, [lambda])!;

    private static string Methods(Expression expression)
    {
        var collector = new MethodCollector();
        collector.Visit(expression);
        return string.Join(",", collector.Types);
    }

    private sealed class MethodCollector : ExpressionVisitor
    {
        public List<string> Types { get; } = [];
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            Types.Add(node.Method.DeclaringType!.Name);
            return base.VisitMethodCall(node);
        }
    }

    private sealed class Node
    {
        public static readonly Expr<Node, bool> HasValues =
            Expr<Node>.Create(node => node.Values.Count > 0 || node.Children.Any(HasValues!));

        public List<int> Values { get; set; } = [];
        public List<Node> Children { get; set; } = [];
        public int Limit { get; set; }
    }
}
