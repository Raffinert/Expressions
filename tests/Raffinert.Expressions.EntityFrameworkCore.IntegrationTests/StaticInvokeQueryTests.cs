using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Raffinert.Expressions.EntityFrameworkCore.IntegrationTests;

/// <summary>Ordinary expressions with several parameters called with <c>Expr.Invoke</c> in EF Core queries.</summary>
public class StaticInvokeQueryTests
{
    private static readonly Expression<Func<OrderRow, LineRow, int, bool>> AboveShare =
        (order, line, divisor) => line.AmountCents > order.TotalCents / divisor;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpandedExpressionsNeedNoRegistration(bool useWrapper)
    {
        await using var fixture = await SqliteFixture.CreateAsync(intercept: false);

        Expression<Func<OrderRow, bool>> filter = order => order.Lines.Any(line => Expr.Invoke(AboveShare, order, line, 3));

        var query = useWrapper
            ? fixture.Db.Orders.Where(Expr.Create(filter))
            : fixture.Db.Orders.Where(ExpressionTransforms.Expand(filter));
        var ids = await query.Select(order => order.Id).ToListAsync();

        Assert.Equal([1], ids);
        Assert.Contains("EXISTS", Assert.Single(fixture.Commands.Executed).Sql);
    }

    [Fact]
    public async Task AdapterExpandsCallsInOrdinaryQueriesAndKeepsValuesAsParameters()
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        foreach (var (divisor, expected) in new[] { (3, new[] { 1 }), (100, [1, 2]) })
        {
            Assert.Equal(expected, await fixture.Db.Orders
                .Where(order => order.Lines.Any(line => Expr.Invoke(AboveShare, order, line, divisor)))
                .OrderBy(order => order.Id).Select(order => order.Id).ToListAsync());
        }

        Assert.Equal(1, fixture.QueryCompilations);
        Assert.Equal([3, 100], fixture.Commands.Executed.Select(command => Convert.ToInt32(Assert.Single(command.Values))));
    }

    [Fact]
    public async Task JoinedRowsArePassedAsSeparateArguments()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        Expression<Func<OrderRow, LineRow, string>> label = (order, line) => order.Name + ":" + line.AmountCents;

        var labels = await (from order in fixture.Db.Orders
                            from line in order.Lines
                            where Expr.Invoke(AboveShare, order, line, 80)
                            orderby line.AmountCents
                            select Expr.Invoke(label, order, line)).ToListAsync();

        Assert.Equal(["Pencil:100", "Desk:300"], labels);
    }

    [Fact]
    public async Task CompiledQueryPassesItsParameters()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var compiled = EF.CompileQuery((OrdersContext db, int divisor) => db.Orders
            .Where(order => order.Lines.Any(line => Expr.Invoke(AboveShare, order, line, divisor)))
            .OrderBy(order => order.Id).Select(order => order.Id));

        Assert.Equal([1], compiled(fixture.Db, 3));
        Assert.Equal([1, 2], compiled(fixture.Db, 100));
    }
}
