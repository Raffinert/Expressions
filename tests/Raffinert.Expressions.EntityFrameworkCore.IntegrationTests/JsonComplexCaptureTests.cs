using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Raffinert.Expressions.EntityFrameworkCore.IntegrationTests;

public class JsonComplexCaptureTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ComposedJsonComplexComparisonsPreserveNativeMappingAndCurrentValues(bool sameCapture)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<JsonContext>()
            .UseSqlite(connection)
            .UseRaffinertExpressions()
            .Options;
        await using var db = new JsonContext(options);
        await db.Database.EnsureCreatedAsync();

        db.Customers.AddRange(
            Customer(1, "A", "A"),
            Customer(2, "A", "B"),
            Customer(3, "B", "A"),
            Customer(4, "B", "B"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await using var nativeDb = new JsonContext(new DbContextOptionsBuilder<JsonContext>()
            .UseSqlite(connection).Options);

        var details = new Details { City = "A" };
        var otherDetails = new Details { City = "B" };
        var billing = Expr<JsonCustomer>.Create(x => x.Billing == details);
        var shipping = sameCapture
            ? Expr<JsonCustomer>.Create(x => x.Shipping == details)
            : Expr<JsonCustomer>.Create(x => x.Shipping == otherDetails);
        var both = billing.And(shipping);
        var nested = Expr<JsonCustomer>.Create(x => both.Invoke(x));

        Expression<Func<JsonCustomer, bool>> flat = sameCapture
            ? x => x.Billing == details && x.Shipping == details
            : x => x.Billing == details && x.Shipping == otherDetails;
        var native = nativeDb.Customers.Where(flat).OrderBy(x => x.Id).Select(x => x.Id);
        var direct = db.Customers.Where(both).OrderBy(x => x.Id).Select(x => x.Id);
        var composed = db.Customers.Where(x => nested.Invoke(x)).OrderBy(x => x.Id).Select(x => x.Id);

        foreach (var city in new[] { "A", "B", "A" })
        {
            details = new Details { City = city };
            otherDetails = new Details { City = city == "A" ? "B" : "A" };

            // Controls prove that each comparison against its own JSON mapping works.
            var billingIds = city == "A" ? new[] { 1, 2 } : new[] { 3, 4 };
            var shippingIds = (sameCapture ? details : otherDetails).City == "A" ? new[] { 1, 3 } : new[] { 2, 4 };
            Assert.Equal(billingIds, await db.Customers.Where(billing).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
            Assert.Equal(shippingIds, await db.Customers.Where(shipping).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());

            var expected = billingIds.Intersect(shippingIds).ToArray();
            var nativeIds = await native.ToArrayAsync();
            Assert.Equal(nativeIds, await direct.ToArrayAsync());
            Assert.Equal(nativeIds, await composed.ToArrayAsync());

            if (!sameCapture)
                Assert.Equal(expected, nativeIds);
            else if (!expected.SequenceEqual(nativeIds))
                output.WriteLine("Native provider has the shared-capture/different-JSON-mapping limitation (EF Core #39976); adapter preserves native behavior.");
        }
    }

    private static JsonCustomer Customer(int id, string billingCity, string shippingCity) => new()
    {
        Id = id,
        Billing = new Details { City = billingCity },
        Shipping = new Details { City = shippingCity }
    };

    private sealed class JsonContext(DbContextOptions<JsonContext> options) : DbContext(options)
    {
        public DbSet<JsonCustomer> Customers => Set<JsonCustomer>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<JsonCustomer>(builder =>
            {
                builder.Property(x => x.Id).ValueGeneratedNever();
                builder.ComplexProperty(x => x.Billing, property =>
                {
                    property.ToJson();
                    property.Property(x => x.City).HasJsonPropertyName("billingCity");
                });
                builder.ComplexProperty(x => x.Shipping, property =>
                {
                    property.ToJson();
                    property.Property(x => x.City).HasJsonPropertyName("shippingCity");
                });
            });
        }
    }

    private sealed class JsonCustomer
    {
        public int Id { get; set; }
        public Details Billing { get; set; } = new();
        public Details Shipping { get; set; } = new();
    }

    private sealed class Details
    {
        public string City { get; set; } = "";
    }
}
