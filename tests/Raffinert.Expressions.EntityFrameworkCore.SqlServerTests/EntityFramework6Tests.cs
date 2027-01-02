using System.Data.Entity;
using Microsoft.Data.SqlClient;

namespace Raffinert.Expressions.EntityFrameworkCore.SqlServerTests;

/// <summary>Query syntax and composition on Entity Framework 6, which has no adapter of its own.</summary>
public sealed class EntityFramework6Tests : IClassFixture<EntityFramework6Tests.DatabaseFixture>, IDisposable
{
    private readonly Ef6Context _db;
    private string _sql = "";

    public EntityFramework6Tests(DatabaseFixture database)
    {
        _db = new Ef6Context(database.Connection);
        _db.Database.Log = text => _sql += text;
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task QuerySyntaxResultIsEnumeratedAsynchronously()
    {
        var named = Expr<Ef6Order>.Create(order => order.Name == "Desk");
        var query = from order in _db.Orders.AsRaffinertQuery() where named.Invoke(order) orderby order.Id select order.Id;

        var ids = await query.ToListAsync();

        Assert.Single(ids);
        Assert.Equal(ids, await query.ToArrayAsync());
        Assert.Contains("WHERE", _sql);
    }

    [Fact]
    public async Task IncludeAndNoTrackingWorkAfterAsRaffinertQuery()
    {
        var order = await _db.Orders.AsRaffinertQuery().Where(x => x.Owner == 7)
            .Include(x => x.Lines).AsNoTracking().AsRaffinertQuery().ToListAsync();

        Assert.Contains("JOIN", _sql);
        Assert.Equal(2, Assert.Single(order).Lines.Count);
        Assert.Empty(_db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task ArgumentObjectDoesNotAddACaseExpression()
    {
        var visible = Expr<Viewer>.Create(viewer => viewer.Order.Lines.Count(line => !line.Hidden || viewer.IsOwner));
        var user = 7;

        var counts = await _db.Orders.OrderBy(order => order.Id).Select(Expr.Create((Ef6Order order) =>
            visible.Invoke(new Viewer { Order = order, IsOwner = order.Owner == user && order.Lines.Any() }))).ToListAsync();

        Assert.Equal([2, 0], counts);
        Assert.DoesNotContain("CASE", _sql);
    }

    [Fact]
    public async Task CompositionInsideANestedOperatorIsTranslated()
    {
        var hidden = Expr<Ef6Line>.Create(line => line.Hidden);

        var names = await _db.Orders
            .Where(Expr.Create((Ef6Order order) => order.Lines.Any(hidden.And(AmountAbove(4)))))
            .Select(order => order.Name).ToListAsync();

        Assert.Equal(["Desk"], names);
    }

    [Fact]
    public async Task OrdinaryExpressionWithTwoParametersIsTranslated()
    {
        System.Linq.Expressions.Expression<Func<Ef6Order, Ef6Line, bool>> visible =
            (order, line) => !line.Hidden || order.Owner == 7;
        System.Linq.Expressions.Expression<Func<Ef6Order, bool>> filter =
            order => order.Lines.Any(line => Expr.Invoke(visible, order, line));

        var byWrapper = await _db.Orders.Where(Expr.Create(filter))
            .Select(order => order.Name).ToListAsync();
        var byExpand = await _db.Orders.Where(ExpressionTransforms.Expand(filter))
            .Select(order => order.Name).ToListAsync();

        Assert.Equal(["Desk"], byWrapper);
        Assert.Equal(byWrapper, byExpand);
    }

    private static Expr<Ef6Line, bool> AmountAbove(int limit) => Expr<Ef6Line>.Create(line => line.Amount > limit);

    public sealed class Viewer
    {
        public Ef6Order Order { get; set; } = null!;
        public bool IsOwner { get; set; }
    }

    public class Ef6Order
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Owner { get; set; }
        public ICollection<Ef6Line> Lines { get; set; } = [];
    }

    public class Ef6Line
    {
        public int Id { get; set; }
        public int Amount { get; set; }
        public bool Hidden { get; set; }
    }

    public sealed class DatabaseFixture : IDisposable
    {
        private readonly string _name = "Raffinert_Ef6Tests_" + Guid.NewGuid().ToString("N");
        private readonly string _master;

        public string Connection { get; }

        public DatabaseFixture()
        {
            var master = LocalDbFixture.ValidateMasterConnection(
                Environment.GetEnvironmentVariable("RAFFINERT_LOCALDB_MASTER_CONNECTION") ?? LocalDbFixture.DefaultMasterConnection);
            _master = master.ConnectionString;
            Connection = $"Server={master.DataSource};Database={_name};Integrated Security=True";

            // Entity Framework 6 waits about ten seconds when it has to find out that a database is missing.
            Execute($"CREATE DATABASE [{_name}]");
            using var db = new Ef6Context(Connection);
            db.Orders.Add(new Ef6Order { Name = "Desk", Owner = 7, Lines = [new Ef6Line { Amount = 1 }, new Ef6Line { Amount = 5, Hidden = true }] });
            db.Orders.Add(new Ef6Order { Name = "Pen", Owner = 8 });
            db.SaveChanges();
        }

        public void Dispose() =>
            Execute($"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]");

        private void Execute(string sql)
        {
            using var connection = new SqlConnection(_master);
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }

    private sealed class Ef6Context(string connection) : DbContext(connection)
    {
        static Ef6Context() => Database.SetInitializer(new CreateDatabaseIfNotExists<Ef6Context>());
        public DbSet<Ef6Order> Orders { get; set; } = null!;
    }
}
