# EF Core integration

User guide for `Raffinert.Expressions.EntityFrameworkCore` **2.2.2**.
The optional adapter provides async composable-condition operators and invocation expansion for ordinary EF LINQ queries.

## 1. Installation and compatibility

Install the adapter and your database provider:

```shell
dotnet add package Raffinert.Expressions.EntityFrameworkCore --version 2.2.2
dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version 11.0.0
```

| Requirement | Supported contract |
| --- | --- |
| EF Core and EF Core Relational on .NET 10 (`net10.0`) | `>= 10.0.0` and `< 11.0.0` (`[10.0.0,11.0.0)`) |
| EF Core and EF Core Relational on .NET 11 (`net11.0`) | `>= 11.0.0` and `< 12.0.0` (`[11.0.0,12.0.0)`) |
| Core dependency | `Raffinert.Expressions` 2.9.0 |
| Public namespace | `Raffinert.Expressions` |

Adapter 2.2.2 brings Core 2.9.0 or later transitively, including the static `ExpressionTransforms` API. If staying on an older adapter version, explicitly reference Core 2.4.0 or later to use that API.

EF Core 7, 8, 9 and 12 are outside the adapter's range. EF Core 11 requires .NET 11, so .NET 10 applications stay on EF Core 10 and install a 10.0.x provider instead of the 11.0.0 shown above. Install the appropriate provider for your database. QuerySyntax is optional; Core (`netstandard2.0`) and QuerySyntax (`netstandard2.1`) are independent of EF.

## 2. Quick start

This complete SQLite example creates an in-memory database and queries a seeded order. Keep the connection open while using an in-memory database.

```csharp
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Raffinert.Expressions;

await using var connection = new SqliteConnection("Data Source=:memory:");
await connection.OpenAsync();
var options = new DbContextOptionsBuilder<OrdersContext>()
    .UseSqlite(connection)
    .UseRaffinertExpressions()
    .Options;

await using var db = new OrdersContext(options);
await db.Database.EnsureCreatedAsync();
db.Orders.Add(new Order { Id = 1, TotalCents = 2000, Active = true, Name = "Desk" });
await db.SaveChangesAsync();

var expensive = Expr<Order>.Create(x => x.TotalCents > 1000);
var rows = await db.Orders
    .Where(x => expensive.Invoke(x))
    .Select(x => new { x.Id, x.TotalCents })
    .ToListAsync();

public sealed class OrdersContext(DbContextOptions<OrdersContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class Order
{
    public int Id { get; set; }
    public int TotalCents { get; set; }
    public bool Active { get; set; }
    public string Name { get; set; } = "";
}
```

The following snippets use this context and model.

## 3. Direct operators and asynchronous methods

Pass wrappers directly to Raffinert's LINQ overloads:

```csharp
var expensive = Expr<Order>.Create(x => x.TotalCents > 1000);
var summary = Expr<Order>.Create(x => new { x.Id, x.Name });
var rows = await db.Orders.Where(expensive).Select(summary).ToArrayAsync();
bool exists = await db.Orders.AnyAsync(expensive, cancellationToken);
```

Direct `.Where(condition)` and `.Select(projection)` expand their wrapper arguments without registration. The adapter's condition overloads also work without `UseRaffinertExpressions()`:

| Async condition methods | Result |
| --- | --- |
| `AnyAsync`, `AllAsync` | Boolean |
| `CountAsync`, `LongCountAsync` | Matching element count |
| `FirstAsync`, `FirstOrDefaultAsync` | First matching element |
| `SingleAsync`, `SingleOrDefaultAsync` | Single matching element |
| `LastAsync`, `LastOrDefaultAsync` | Last matching element |

They accept `IExpr<T, bool>` and an optional cancellation token. EF determines empty-sequence, single-element and ordering semantics. Order a query before a last-element operator. EF's ordinary lambda and predicate-less overloads work as usual. Use EF's `ToListAsync`/`ToArrayAsync` for materialization.

## 4. Opt-in invocation expansion

Call `UseRaffinertExpressions()` after configuring the provider when ordinary EF-facing lambdas contain Raffinert invocations:

```csharp
var options = new DbContextOptionsBuilder<OrdersContext>()
    .UseSqlite(connection)
    .UseRaffinertExpressions()
    .Options;

await using var configuredDb = new OrdersContext(options);
var query = configuredDb.Orders.Where(x => expensive.Invoke(x) && x.Active);
```

Registration applies only to contexts configured with it; repeated calls are harmless. It supports nested conditions/projections, native wrappers referenced through `IExpr<,>`, `InvokeOrDefault`, and Raffinert method-group/captured-delegate callbacks.

Wrappers can also be passed to operators on nested collections, for example `order.Lines.Any(validLine)` (Core 2.5.0 or later).

Wrappers can also be created inside the query (Core 2.7.0 or later):

```csharp
db.Orders.Where(order => order.Lines.Any(cheap.Or(expensive)));
db.Orders.Where(order => Rules.PlacedAfter(cutoff).Invoke(order));
```

Expansion calls the factory itself, so its arguments must not depend on the row: `Rules.LimitFor(order.Type).Invoke(order)` is rejected. In an ordinary query the factory runs on every execution. Inside another wrapper it runs once, when that wrapper is first expanded, and the result is kept: do not put `Rules.PlacedAfter(DateTime.UtcNow)` in a static wrapper.

A factory can call itself if a condition that does not depend on the row ends the recursion, such as `depth < 3 ? order.Replies.Select(reply => ToDto(depth + 1).Invoke(reply)).ToList() : null`. Only the branch that applies is expanded.

With `UseRaffinertExpressions()`, ordinary C# query syntax also supports embedded Raffinert invocations. `AsRaffinertQuery()` and the QuerySyntax package are not required for this EF Core scenario. The adapter includes Core transitively and does not depend on QuerySyntax.

Passing a wrapper directly to an operator needs no registration. Invocation inside another wrapper also works when that outer wrapper is passed directly to an operator. Register the adapter for invocations in ordinary provider-facing lambdas without such an explicit expansion boundary.

## 5. Conditions, projections and captured values

```csharp
var threshold = 1000;
var amount = Expr<Order>.Create(x => x.TotalCents);
var expensive = Expr<Order>.Create(x => amount.Invoke(x) > threshold);
var summary = Expr<Order>.Create(x => new
{
    x.Id,
    IsExpensive = expensive.Invoke(x)
});
var query = db.Orders.Where(x => expensive.Invoke(x)).Select(summary);

var first = await query.ToArrayAsync();
threshold = 10000;
var second = await query.ToArrayAsync(); // Uses the current threshold.
```

Raffinert expands expressions; **EF owns native parameter extraction, naming, binding, caching and translation**. Ordinary queries use current captured values on every execution, including cache hits. Reassigning an outer captured wrapper is observed on the next ordinary execution.

A wrapper's `GetExpression()` must have stable structure after its first expansion or evaluation. Nested composition is cached per instance; construct a new wrapper when changing that composition. Changing scalar captures needs no new wrapper. Exact generated parameter names and universal SQL-shape stability are not API guarantees; constants and collection cardinality can affect SQL.

`InvokeOrDefault` produces `default(TResult)` for a null input; ordinary `Invoke` adds no null check. Unrelated methods named `Invoke` are ordinary methods. Every expanded expression must still be accepted by the selected provider.

Wrapper and delegate-callback target getters can run during expansion. Keep them simple and free of side effects. EF evaluates ordinary captured expressions and can retry a failing getter; there is no universal getter-read count guarantee.

## 6. EF.Parameter, EF.Constant and EF.MultipleParameters

Use EF's explicit directives inside ordinary conditions and projections:

```csharp
var threshold = 1000;
int[] ids = [1, 3];
var selected = Expr<Order>.Create(x =>
    x.TotalCents > EF.Parameter(threshold + 100) &&
    Enumerable.Contains(EF.MultipleParameters(ids), x.Id));
var query = db.Orders.Where(x => selected.Invoke(x));
```

| Directive | Native EF behavior |
| --- | --- |
| `EF.Parameter(value)` | Requests parameterization; collections use native single-collection parameter translation |
| `EF.Constant(value)` | Requests inline values, which can appear in SQL |
| `EF.MultipleParameters(collection)` | Requests per-element collection parameters; padding and SQL depend on provider/cardinality |

Computed scalars, client methods, arrays and mutable lists follow native semantics. Supported collection cases include empty/duplicate elements and nullable/null collections where the provider accepts them. Ordinary captured collections also use native parameterization. Collection SQL shape and parameter limits are provider-specific. EF rejects row-dependent or nested directive operands; use a native-valid operand.

## 7. Supported provider-specific functionality

```csharp
var prefix = "D";
var named = Expr<Order>.Create(x => EF.Functions.Like(x.Name, prefix + "%"));
var query = db.Orders.Where(x => named.Invoke(x));
```

`EF.Functions.Like`, `EF.Property` and `EF.Functions.Collate` are covered on SQLite and SQL Server, including captured metadata and computed Like patterns. SQLite `Glob` and SQL Server `DateDiffDay` are covered on their respective providers. Use property names and collations valid for your provider/model. Raffinert does not add provider functions or make an untranslatable expression valid. Custom `HasDbFunction` mappings are outside the tested scope.

## 8. Compiled-query behavior and limitations

With `UseRaffinertExpressions()`, `EF.CompileQuery` and `EF.CompileAsyncQuery` support stable closed wrappers and scalar parameters to the compiled delegate:

```csharp
var active = Expr<Order>.Create(x => x.Active);
var countActive = EF.CompileQuery((OrdersContext context, int minimum) =>
    context.Orders.Count(x => active.Invoke(x) && x.TotalCents > minimum));

int count = countActive(db, 1000);
```

Keep changing scalar values in delegate parameters, as `minimum` is above. Runtime captures inside compiled wrapper bodies and wrappers passed as compiled delegate parameters are unsupported. A closed wrapper is fixed when EF creates its compiled delegate; use ordinary queries or a new compiled delegate for wrapper changes. Parameterization directives inside compiled wrapper bodies are outside the supported contract; use ordinary queries for those expressions.

Raffinert invocation expansion is unsupported in EF's experimental precompiled-query infrastructure. NativeAOT and actual precompiled-code generation are not certified.

`RaffinertExpressionInterceptor.Instance` is available for standalone registration with closed wrapper targets. For ordinary captured wrappers, configure `UseRaffinertExpressions()` instead of registering the interceptor alone.

## 9. Diagnostics and security considerations

**`ToQueryString()` follows native EF behavior and may expose parameter values even when sensitive-data logging is disabled.** Do not expose rendered SQL containing sensitive information in logs, telemetry or user interfaces.

Parameterized values are bound separately from executed SQL text but are accessible through command parameters. `EF.Constant` requests inline values. EF client-evaluation exceptions can include user exception details. Treat query strings, exception output, sensitive-data logging and custom command interceptors as potential sources of sensitive data.

## 10. Tested providers and compatibility limits

| Provider | Tested boundary |
| --- | --- |
| `Microsoft.EntityFrameworkCore.Sqlite` 10.0.0 (Linux only), 10.0.11 and 11.0.0 | .NET 10 and .NET 11 on Windows and Linux; execution and isolated package consumers |
| `Microsoft.EntityFrameworkCore.SqlServer` 10.0.11 and 11.0.0 | .NET 10 and .NET 11 on Windows; real SQL Server 2025 LocalDB, RTM-CU3 17.0.4025.3 |

Coverage includes expansion, directives, current captures, cache reuse, nullability, cancellation/recovery, compiled-query scope and pooled contexts/context factories. The dependency range does not certify every EF patch; revalidate upgrades in your application. Other providers, Azure SQL, other SQL Server versions/collations, custom mapped functions and NativeAOT are not certified.

## 11. Troubleshooting

| Symptom | Action |
| --- | --- |
| EF cannot translate a Raffinert `Invoke` call | Configure the queried context with `UseRaffinertExpressions()`, or pass the wrapper directly to a Raffinert operator |
| EF cannot translate a nested operator that receives a wrapper, such as `order.Lines.Any(wrapper)` | Configure the context with `UseRaffinertExpressions()`, and check that the wrapper does not depend on the row or refer to itself |
| Wrapper target cannot be resolved | Make the wrapper independent of the row and of compiled-query parameters, and pass such values through `Invoke` instead |
| Wrapper target is null | Create the wrapper before the query; a call in a branch that never runs needs one as well |
| More than 64 nested expression instances | A factory, constructor or property refers to itself; end the recursion with a condition that does not depend on the row |
| EF cannot translate `Invoke` on a tuple or record that carries two query values | Call an ordinary expression with `Expr.Invoke(rule, x, y)`; see [Expressions with several inputs](../README.md#expressions-with-several-inputs) |
| Composition-cycle error | Break cyclic references between wrappers |
| Compiled wrapper throws `NotSupportedException` | Use ordinary queries for captures/directives, or scalar compiled delegate parameters |
| Standalone interceptor cannot expand an ordinary capture | Use `UseRaffinertExpressions()` |
| Provider rejects a function, collation or directive operand | Check that the equivalent native EF expression is supported by your provider/model |
| Last-element operator needs ordering | Apply `OrderBy` before `LastAsync` or `LastOrDefaultAsync` |
| Compiler registration error with custom EF services | Configure the provider first and avoid conflicting query compiler registrations |
| Sensitive values appear in `ToQueryString()` | Treat rendered SQL as sensitive; disabling sensitive-data logging does not hide these values |
