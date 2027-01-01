using Microsoft.EntityFrameworkCore;

namespace Raffinert.Expressions.EntityFrameworkCore.IntegrationTests;

/// <summary>Compositions and factory calls written directly inside EF Core queries.</summary>
public class CreatedWrapperQueryTests
{
    private static readonly Expr<LineRow, bool> Cheap = AmountBelow(150);

    [Fact]
    public async Task CompositionInsideANestedOperatorIsTranslated()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var expensive = Expr<LineRow>.Create(line => line.AmountCents > 250);

        Assert.Equal([1, 2], await fixture.Db.Orders
            .Where(order => order.Lines.Any(Cheap.Or(expensive))).OrderBy(order => order.Id).Select(order => order.Id).ToListAsync());
        Assert.Equal([2], await fixture.Db.Orders
            .Where(order => order.Lines.Any(Cheap.Not().And(line => line.AmountCents < 250))).Select(order => order.Id).ToListAsync());
        Assert.All(fixture.Commands.Executed, command => Assert.Contains("EXISTS", command.Sql));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FactoryArgumentsStayParametersOfOneCachedQuery(bool nestedOperator)
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        async Task<List<int>> Find(int limit) => nestedOperator
            ? await fixture.Db.Orders.Where(order => order.Lines.Any(AmountBelow(limit + 1))).Select(order => order.Id).ToListAsync()
            : await fixture.Db.Orders.Where(order => TotalBelow(limit + 1).Invoke(order)).Select(order => order.Id).ToListAsync();

        Assert.Equal([1], await Find(nestedOperator ? 100 : 200));
        Assert.Equal(nestedOperator ? [1, 2] : [1, 3], (await Find(nestedOperator ? 200 : 1500)).Order());

        Assert.Equal(1, fixture.QueryCompilations);
        Assert.Equal(nestedOperator ? [101, 201] : [201, 1501],
            fixture.Commands.Executed.Select(command => Convert.ToInt32(Assert.Single(command.Values))));
    }

    [Fact]
    public async Task RecursiveProjectionStopsAtItsDepthCondition()
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        var totals = await fixture.Db.Orders.OrderBy(order => order.Id).Select(order => Chain(0).Invoke(order)).ToListAsync();

        Assert.Equal([202, 20002, 1502, 9002], totals);
        Assert.Single(fixture.Commands.Executed);
    }

    [Fact]
    public async Task EndlessFactoryFailsBeforeExecutingSql()
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        var error = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            fixture.Db.Orders.Where(order => Endless().Invoke(order)).ToListAsync());

        Assert.Contains("refers to itself without an end", error.Message);
        Assert.Empty(fixture.Commands.Executed);
    }

    [Fact]
    public async Task NullWrapperIsReportedAsNull()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        Expr<OrderRow, bool> missing = null!;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Db.Orders.Where(order => missing.Invoke(order)).ToListAsync());

        Assert.Contains("is null", error.Message);
        Assert.Empty(fixture.Commands.Executed);
    }

    private static Expr<LineRow, bool> AmountBelow(int limit) => Expr<LineRow>.Create(line => line.AmountCents < limit);
    private static Expr<OrderRow, bool> TotalBelow(int limit) => Expr<OrderRow>.Create(order => order.TotalCents < limit);
    private static Expr<OrderRow, bool> Endless() => Expr<OrderRow>.Create(order => order.Active || Endless().Invoke(order));

    private static Expr<OrderRow, int> Chain(int depth) =>
        Expr<OrderRow>.Create(order => depth < 2 ? 1 + Chain(depth + 1).Invoke(order) : order.TotalCents);
}
