using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

/// <summary>Ordinary expressions called with <c>Expr.Invoke</c> and expanded with <c>ExpressionTransforms.Expand</c>.</summary>
public class StaticInvokeTests
{
    private static readonly Expression<Func<Customer, Order, bool>> Exceeds = (customer, order) => order.Total > customer.Limit;
    private static readonly Expression<Func<int, int, int>> Endless = (x, y) => Expr.Invoke(Endless!, y, x);

    [Fact]
    public void CallsWithOneToFourArgumentsAreReplacedWithTheirBodies()
    {
        Expression<Func<int, int>> one = a => a + 1;
        Expression<Func<int, int, int>> two = (a, b) => a - b;
        Expression<Func<int, int, int, int>> three = (a, b, c) => a - b * c;
        Expression<Func<int, int, int, int, int>> four = (a, b, c, d) => a - b * c / d;

        var all = Expr<int>.Create(x => new[]
        {
            Expr.Invoke(one, x), Expr.Invoke(two, x, 2), Expr.Invoke(three, x, 2, 3), Expr.Invoke(four, x, 2, 6, 4)
        });

        Assert.Equal("x => new [] {(x + 1), (x - 2), (x - (2 * 3)), (x - ((2 * 6) / 4))}", all.GetExpandedExpression().ToString());
        Assert.Equal([11, 8, 4, 7], all.Invoke(10));
        Assert.Equal([11, 8, 4, 7], new[] { Expr.Invoke(one, 10), Expr.Invoke(two, 10, 2), Expr.Invoke(three, 10, 2, 3), Expr.Invoke(four, 10, 2, 6, 4) });
    }

    [Fact]
    public void ArgumentsCanComeFromDifferentLambdas()
    {
        var overLimit = Expr<Customer>.Create(customer => customer.Orders.Any(order => Expr.Invoke(Exceeds, customer, order)));

        Assert.Equal("customer => customer.Orders.Any(order => (order.Total > customer.Limit))", overLimit.GetExpandedExpression().ToString());
        Assert.True(overLimit.Invoke(new Customer { Limit = 1, Orders = [new Order { Total = 2 }] }));
        Assert.False(overLimit.Invoke(new Customer { Limit = 2, Orders = [new Order { Total = 2 }] }));
    }

    [Fact]
    public void ArgumentsAreSubstitutedAtOnce()
    {
        var a = Expression.Parameter(typeof(int), "a");
        var b = Expression.Parameter(typeof(int), "b");
        var subtract = Expression.Lambda<Func<int, int, int>>(Expression.Subtract(a, b), a, b);
        var invoke = ((MethodCallExpression)((Expression<Func<int>>)(() => Expr.Invoke(subtract, 1, 2))).Body).Method;

        // The enclosing lambda uses the same parameter objects in the opposite order.
        var swapped = Expression.Lambda<Func<int, int, int>>(Expression.Call(invoke, Expression.Constant(subtract), b, a), a, b);

        Assert.Equal("(a, b) => (b - a)", ExpressionTransforms.Expand(swapped).ToString());
    }

    [Fact]
    public void NestedLambdaHidesOnlyTheParametersItDeclares()
    {
        var a = Expression.Parameter(typeof(int), "a");
        var b = Expression.Parameter(typeof(int), "b");
        var nested = Expression.Lambda<Func<int, int>>(Expression.Subtract(a, b), a);
        var create = Expression.Lambda<Func<int, int, Func<int, int>>>(nested, a, b);

        var expanded = ExpressionTransforms.Expand((Expression<Func<int, Func<int, int>>>)(x => Expr.Invoke(create, 100, x)));

        Assert.Equal(7, expanded.Compile()(3)(10));
    }

    [Fact]
    public void OrdinaryExpressionsAndWrappersCallEachOther()
    {
        var open = Expr<Order>.Create(order => !order.Closed);
        Expression<Func<Customer, Order, int, bool>> rule = (customer, order, extra) =>
            open.Invoke(order) && Expr.Invoke(Exceeds, customer, order) && order.Total > extra;

        Expression<Func<Customer, IEnumerable<Order>>> source = customer =>
            customer.Orders.Where(order => Expr.Invoke(rule, customer, order, 5));
        var expanded = ExpressionTransforms.Expand(source);

        Assert.Equal(
            "customer => customer.Orders.Where(order => ((Not(order.Closed) AndAlso (order.Total > customer.Limit)) AndAlso (order.Total > 5)))",
            expanded.ToString());
    }

    [Fact]
    public void AnExpressionCanBeAnArgumentOrACallArgument()
    {
        Expression<Func<int, int>> increment = value => value + 1;
        Expression<Func<Expression<Func<int, int>>, int, int>> twice = (f, value) => Expr.Invoke(f, Expr.Invoke(f, value));

        Expression<Func<int, int>> source = x => Expr.Invoke(twice, increment, x);

        Assert.Equal("x => ((x + 1) + 1)", ExpressionTransforms.Expand(source).ToString());
        Assert.Equal(7, Expr.Invoke(source, 5));
    }

    [Fact]
    public void CallsOfRuntimeParametersWorkInMemory()
    {
        Expression<Func<int, int>> increment = value => value + 1;
        Expression<Func<Expression<Func<int, int>>, int, int>> twice = (f, value) => Expr.Invoke(f, Expr.Invoke(f, value));
        Expression<Func<Expression<Func<int, int>>, int, int>> four = (f, value) => Expr.Invoke(twice, f, Expr.Invoke(twice, f, value));
        Expression<Func<Expr<int, int>, int, int>> wrapped = (rule, value) => rule.Invoke(value) * 2;
        Expression<Func<Holder, int, int>> fromRow = (holder, value) => Expr.Invoke(holder.Rule, value);

        Assert.Equal(7, Expr.Invoke(twice, increment, 5));
        Assert.Equal(9, Expr.Invoke(four, increment, 5));
        Assert.Equal(12, Expr.Invoke(wrapped, Expr.Create(increment), 5));
        Assert.Equal(6, Expr.Invoke(fromRow, new Holder { Rule = increment }, 5));
        Assert.Equal(5, Expr.Invoke(fromRow, new Holder(), 5));
    }

    [Fact]
    public void TheSameCombinatorCanBeNested()
    {
        Expression<Func<Expression<Func<int, int>>, int, int>> apply = (f, x) => Expr.Invoke(f, x);
        Expression<Func<int, int>> increment = x => x + 1;
        Expression<Func<int, int>> nested = x => Expr.Invoke(apply, increment, x);
        Expression<Func<int, int>> source = x => Expr.Invoke(apply, nested, x);
        Expression<Func<int, int>> inPlace = x => Expr.Invoke(apply, y => Expr.Invoke(apply, increment, y), x);

        Assert.Equal("x => (x + 1)", ExpressionTransforms.Expand(source).ToString());
        Assert.Equal("x => (x + 1)", ExpressionTransforms.Expand(inPlace).ToString());
        Assert.Equal(6, Expr.Invoke(source, 5));
    }

    [Fact]
    public void ALambdaWrittenInPlaceCanTakeAnExpression()
    {
        Expression<Func<int, int>> increment = x => x + 1;
        Expression<Func<Expression<Func<Expression<Func<int, int>>, int, int>>, int, int>> withIncrement =
            (combine, x) => Expr.Invoke(combine, increment, x);
        Expression<Func<int, int>> source = x => Expr.Invoke(withIncrement, (f, y) => Expr.Invoke(f, y) * 2, x);

        Assert.Equal("x => ((x + 1) * 2)", ExpressionTransforms.Expand(source).ToString());
        Assert.Equal(12, Expr.Invoke(source, 5));
    }

    [Fact]
    public void AFactoryArgumentRunsOnce()
    {
        var factory = new Factory();
        Expression<Func<Expression<Func<Order, int, bool>>, Order, bool>> both = (f, order) =>
            Expr.Invoke(f, order, 1) && Expr.Invoke(f, order, 2);
        Expression<Func<Order, bool>> source = order => Expr.Invoke(both, factory.Above(3), order);

        ExpressionTransforms.Expand(source);

        Assert.Equal(1, factory.Calls);
    }

    [Fact]
    public void EndlessHigherOrderCallsAreExplained()
    {
        Assert.Contains("cycle", Assert.Throws<InvalidOperationException>(
            () => ExpressionTransforms.Expand<Func<int, int>>(x => Expr.Invoke(SameArgument, Increment, x))).Message);
        Assert.Contains("without an end", Assert.ThrowsAny<InvalidOperationException>(
            () => ExpressionTransforms.Expand<Func<int, int>>(x => Expr.Invoke(NewArgument, Increment, x))).Message);
    }

    private static readonly Expression<Func<int, int>> Increment = x => x + 1;
    private static readonly Expression<Func<Expression<Func<int, int>>, int, int>> SameArgument =
        (f, x) => Expr.Invoke(SameArgument!, f, x);
    private static readonly Expression<Func<Expression<Func<int, int>>, int, int>> NewArgument =
        (f, x) => Expr.Invoke(NewArgument!, Copy(f), x);

    private static Expression<Func<int, int>> Copy(Expression<Func<int, int>> f) =>
        Expression.Lambda<Func<int, int>>(f.Body, f.Parameters);

    [Fact]
    public void ALambdaWrittenInPlaceCanUseOuterParameters()
    {
        Expression<Func<Customer, int, bool>> source = (customer, extra) =>
            Expr.Invoke((int total) => total > customer.Limit && total < extra, customer.Orders.Count);

        Assert.Equal("(customer, extra) => ((customer.Orders.Count > customer.Limit) AndAlso (customer.Orders.Count < extra))",
            ExpressionTransforms.Expand(source).ToString());
    }

    [Fact]
    public void FactoryCanCreateTheCalledExpression()
    {
        var factory = new Factory();
        var rule = Expr<Order>.Create(order => Expr.Invoke(factory.Above(3), order, 2));

        Assert.True(rule.Invoke(new Order { Total = 6 }));
        Assert.False(rule.Invoke(new Order { Total = 5 }));
        Assert.Equal(1, factory.Calls);
    }

    [Fact]
    public void RecursiveFactoryStopsAtItsDepthCondition() =>
        Assert.Equal("(x, y) => (x + (x + y))", ExpressionTransforms.Expand(Sum(0)).ToString());

    [Fact]
    public void EndlessFactoryIsExplained() => Assert.Contains("refers to itself without an end",
        Assert.ThrowsAny<InvalidOperationException>(() => ExpressionTransforms.Expand(EndlessFactory())).Message);

    [Fact]
    public void NarrowerCollectionIsReturnedWithoutAConversion()
    {
        Expression<Func<Customer, int, List<Order>>> orders = (customer, _) => customer.Orders;
        Expression<Func<Customer, IEnumerable<Order>>> selector = customer => Expr.Invoke(orders, customer, 1);

        Assert.Equal("customer => customer.Orders", ExpressionTransforms.Expand(selector).ToString());
    }

    [Fact]
    public void ErrorsNameTheProblem()
    {
        Expression<Func<int, int, int>> missing = null!;
        Expression<Func<int, int>> callsMissing = x => Expr.Invoke(missing, x, x);
        Expression<Func<Holder, int>> dependsOnRow = holder => Expr.Invoke(holder.Rule, 1);

        Assert.Contains("'missing'", Assert.Throws<InvalidOperationException>(() => ExpressionTransforms.Expand(callsMissing)).Message);
        Assert.Contains("'Rule'", Assert.Throws<InvalidOperationException>(() => ExpressionTransforms.Expand(dependsOnRow)).Message);
        Assert.Contains("cycle", Assert.Throws<InvalidOperationException>(() => ExpressionTransforms.Expand(Endless)).Message);
        Assert.Throws<ArgumentNullException>(() => Expr.Invoke(missing, 1, 2));
        Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.Expand<Func<int, int>>(null!));
    }

    [Fact]
    public void CompiledDelegateIsReusedForTheSameExpression()
    {
        var factory = new Factory();
        Expression<Func<Order, int, bool>> rule = (order, extra) => Expr.Invoke(factory.Above(1), order, extra);

        Assert.True(Expr.Invoke(rule, new Order { Total = 4 }, 2));
        Assert.False(Expr.Invoke(rule, new Order { Total = 4 }, 3));
        Assert.Equal(1, factory.Calls);
    }

    [Fact]
    public void ExpandInfersTheTypesOfALambdaWrittenInPlace()
    {
        Expression<Func<int, int, int>> subtract = (a, b) => a - b;

        Expression<Func<int, int>> one = ExpressionTransforms.Expand((int a) => Expr.Invoke(subtract, a, 1));
        Expression<Func<int, int, int>> two = ExpressionTransforms.Expand((int a, int b) => Expr.Invoke(subtract, b, a));
        Expression<Func<int, int, int, int>> three =
            ExpressionTransforms.Expand((int a, int b, int c) => Expr.Invoke(subtract, a, b) * c);
        Expression<Func<int, int, int, int, int>> four =
            ExpressionTransforms.Expand((int a, int b, int c, int d) => Expr.Invoke(subtract, a, b) * Expr.Invoke(subtract, c, d));

        Assert.Equal("a => (a - 1)", one.ToString());
        Assert.Equal("(a, b) => (b - a)", two.ToString());
        Assert.Equal("(a, b, c) => ((a - b) * c)", three.ToString());
        Assert.Equal("(a, b, c, d) => ((a - b) * (c - d))", four.ToString());
    }

    [Fact]
    public void ExpandAcceptsEveryWayToNameTheTypes()
    {
        Expression<Func<Customer, Order, bool>> rule = (customer, order) => customer.Orders.Any(other => Expr.Invoke(Exceeds, customer, other) && other != order);

        Assert.Equal(ExpressionTransforms.Expand(rule).ToString(), ExpressionTransforms.Expand<Func<Customer, Order, bool>>(rule).ToString());
        Assert.Equal("order => order.Total", ExpressionTransforms.Expand<Order, int>(order => Expr.Invoke((Order x) => x.Total, order)).ToString());
        Assert.Equal("order => order.Total", ExpressionTransforms.Expand<Func<Order, int>>(order => Expr.Invoke((Order x) => x.Total, order)).ToString());
        Assert.Equal("order => order.Total", InGenericMethod((order, extra) => order.Total, _ => 1).ToString());
        Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.Expand<Order, int>(null!));
    }

    [Fact]
    public void ExpandStillAcceptsCustomDelegatesAndLongerSignatures()
    {
        Expression<Converter<int, int>> custom = x => Expr.Invoke((int y) => y + 1, x);
        Expression<Func<int, int, int, int, int, int>> five = (a, b, c, d, e) => Expr.Invoke((int y) => y + 1, e);

        Assert.Equal("x => (x + 1)", ExpressionTransforms.Expand(custom).ToString());
        Assert.Equal("(a, b, c, d, e) => (e + 1)", ExpressionTransforms.Expand(five).ToString());
    }

    private static Expression<Func<Order, TKey>> InGenericMethod<TKey>(
        Expression<Func<Order, int, TKey>> key, Expression<Func<Order, int>> extra) =>
        ExpressionTransforms.Expand((Order order) => Expr.Invoke(key, order, Expr.Invoke(extra, order)));

    [Fact]
    public void ExpandKeepsAnExpressionWithoutCalls() => Assert.Same(Exceeds, ExpressionTransforms.Expand(Exceeds));

    private static Expression<Func<int, int, int>> Sum(int depth) =>
        (x, y) => depth < 2 ? x + Expr.Invoke(Sum(depth + 1), x, y) : y;

    private static Expression<Func<int, int>> EndlessFactory() => x => x + Expr.Invoke(EndlessFactory(), x);

    public class Factory
    {
        public int Calls { get; private set; }

        public Expression<Func<Order, int, bool>> Above(int limit)
        {
            Calls++;
            return (order, extra) => order.Total > limit + extra;
        }
    }

    public class Customer
    {
        public int Limit { get; set; }
        public List<Order> Orders { get; set; } = [];
    }

    public class Order
    {
        public int Total { get; set; }
        public bool Closed { get; set; }
    }

    public class Holder
    {
        public Expression<Func<int, int>> Rule { get; set; } = value => value;
    }
}
