using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Raffinert.Expressions.EntityFrameworkCore.IntegrationTests;

public class SqliteSemanticEquivalenceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndexOfOverloadsRetainNativeProviderBehavior(bool ordinal)
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        await using var nativeFixture = await SqliteFixture.CreateAsync(intercept: false);
        var rows = fixture.Db.Orders;
        Expression<Func<OrderRow, bool>> predicate = ordinal
            ? x => x.Name.IndexOf("e", StringComparison.Ordinal) == 1
            : x => x.Name.IndexOf("e", 1) == 1;

        var inner = Expr<OrderRow>.Create(predicate);
        var outer = Expr<OrderRow>.Create(x => inner.Invoke(x));
        var native = nativeFixture.Db.Orders.Where(predicate).OrderBy(x => x.Id).Select(x => x.Id);
        var composed = rows.Where(x => outer.Invoke(x)).OrderBy(x => x.Id).Select(x => x.Id);

        // SQLite versions differ in support for IndexOf overloads (EF Core #39754).
        // An unsupported native predicate must not become executable after expansion.
        int[]? nativeIds = null;
        var nativeError = await Record.ExceptionAsync(async () => { nativeIds = await native.ToArrayAsync(); });
        if (nativeError is not null)
        {
            Assert.IsType<InvalidOperationException>(nativeError);
            Assert.Empty(nativeFixture.Commands.Executed);
            await Assert.ThrowsAsync<InvalidOperationException>(() => composed.ToArrayAsync());
            Assert.Empty(fixture.Commands.Executed);
            output.WriteLine("Native provider rejects this overload; composed form rejects it before SQL too.");
            return;
        }

        var nativeCommand = Assert.Single(nativeFixture.Commands.Executed);
        Assert.Equal(nativeIds!, await composed.ToArrayAsync());
        Assert.Equal(nativeCommand.Sql, fixture.Commands.Executed.Last().Sql);
        if (!ordinal)
            Assert.Equal(new[] { 1, 2 }, nativeIds!);
        else if (!nativeIds!.SequenceEqual([1, 2]))
            output.WriteLine("Native provider differs from CLR for StringComparison (EF Core #39754); adapter preserves provider behavior.");
    }

    [Theory]
    [InlineData("LeftJoin", false)]
    [InlineData("LeftJoin", true)]
    [InlineData("RightJoin", false)]
    [InlineData("RightJoin", true)]
    [InlineData("DefaultIfEmpty", false)]
    [InlineData("DefaultIfEmpty", true)]
    public async Task NullableSideProjectionRetainsNativeJoinSemantics(string operation, bool constant)
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        await using var nativeFixture = await SqliteFixture.CreateAsync(intercept: false);
        var rows = fixture.Db.Orders;
        var memory = (await rows.AsNoTracking().ToArrayAsync()).AsQueryable();
        Expression<Func<OrderRow, string>> selector = constant ? x => "match" : x => x.Name;
        var inner = Expr<OrderRow>.Create(selector);
        var projection = Expr<OrderRow>.Create(x => inner.Invoke(x));

        var expected = new string?[] { null, constant ? "match" : "Desk", null, null };
        Assert.Equal(expected, Join(memory, memory.Where(x => x.Id == 2).Select(selector), operation).ToArray());
        Assert.Equal(expected, Join(memory, memory.Where(x => x.Id == 2).Select(projection.GetExpandedExpression()), operation).ToArray());

        var nativeRows = nativeFixture.Db.Orders;
        var native = Join(nativeRows, nativeRows.Where(x => x.Id == 2).Select(selector), operation);
        var composed = Join(rows, rows.Where(x => x.Id == 2).Select(x => projection.Invoke(x)), operation);

        var nativeValues = await native.ToArrayAsync();
        var nativeCommand = Assert.Single(nativeFixture.Commands.Executed);
        Assert.Equal(nativeValues, await composed.ToArrayAsync());
        Assert.Equal(nativeCommand.Sql, fixture.Commands.Executed.Last().Sql);

#if NET10_0
        // EF Core 10.0.11 was observed to discard unmatched rows in this
        // row-dependent RightJoin shape. Keep this narrow provider allowance
        // separate from the constant-projection issue and expose its SQL.
        if (!constant && operation == "RightJoin" && nativeValues.SequenceEqual(["Desk"]))
        {
            output.WriteLine("Native EF Core 10 RightJoin returned only the matched row; adapter matches native behavior.");
            output.WriteLine(nativeCommand.Sql);
            return;
        }
#endif
        if (!constant)
            Assert.Equal(expected, nativeValues);
        else if (!expected.SequenceEqual(nativeValues))
            output.WriteLine("Native constant projection differs from LINQ to Objects (EF Core #40032); adapter matches the native provider.");
    }

    private static IQueryable<string?> Join(IQueryable<OrderRow> rows, IQueryable<string> projected, string operation) =>
        operation switch
        {
            "LeftJoin" => rows.LeftJoin(projected, row => row.Id, value => 2, (row, value) => new { row.Id, Value = value })
                .OrderBy(x => x.Id).Select(x => x.Value),
            "RightJoin" => projected.RightJoin(rows, value => 2, row => row.Id, (value, row) => new { row.Id, Value = value })
                .OrderBy(x => x.Id).Select(x => x.Value),
            "DefaultIfEmpty" => from row in rows
                                join value in projected on row.Id equals 2 into matches
                                from value in matches.DefaultIfEmpty()
                                orderby row.Id
                                select value,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
}
