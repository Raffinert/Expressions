[![Stand With Ukraine](https://raw.githubusercontent.com/vshymanskyy/StandWithUkraine/main/banner2-direct.svg)](https://stand-with-ukraine.pp.ua)

# Raffinert.Expressions

![Raffinert.Expressions icon](https://raw.githubusercontent.com/Raffinert/Expressions/main/assets/raffinert-expressions-icon.png)

**Stop duplicating query logic. Start composing it.**

Define reusable, strongly typed expressions once, then combine them into predicates, calculations, and projections. Use the same expressions in memory or in LINQ queries without compiling delegates or introducing a custom query provider.

`Expr<TSource, TResult>` represents any single-input expression: a Boolean condition, a scalar calculation, or an object projection. Expressions can be written inline or as named classes, and nested calls are expanded into ordinary expression trees before reaching the LINQ provider.

[![Core NuGet](https://img.shields.io/nuget/v/Raffinert.Expressions.svg?label=Core)](https://www.nuget.org/packages/Raffinert.Expressions)
[![EF Core NuGet](https://img.shields.io/nuget/v/Raffinert.Expressions.EntityFrameworkCore.svg?label=EF%20Core)](https://www.nuget.org/packages/Raffinert.Expressions.EntityFrameworkCore)
[![QuerySyntax NuGet](https://img.shields.io/nuget/v/Raffinert.Expressions.QuerySyntax.svg?label=QuerySyntax)](https://www.nuget.org/packages/Raffinert.Expressions.QuerySyntax)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

## Quick start

```shell
dotnet add package Raffinert.Expressions
```

Define a calculation once and reuse it inside both a condition and a projection:

```csharp
using Raffinert.Expressions;

var lineTotal = Expr<OrderLine>.Create(line => line.Price * line.Quantity);

var orderTotal = Expr<Order>.Create(order =>
    order.Lines.Sum(line => lineTotal.Invoke(line)));

var expensive = Expr<Order>.Create(order =>
    orderTotal.Invoke(order) > 1000m);

var summary = Expr<Order>.Create(order => new OrderDto
{
    Id = order.Id,
    Total = orderTotal.Invoke(order)
});

var rows = await db.Orders
    .Where(expensive)
    .Select(summary)
    .ToListAsync();
```

`Where(expensive)` and `Select(summary)` use Raffinert's LINQ overloads, which recursively inline nested `Invoke` calls. EF Core receives provider-translatable expression trees, not compiled delegates. The core package needs no EF-specific registration for this usage.

Prefer to keep plain `Expression<Func<...>>` in your code? See [Use it without `Expr`](#use-it-without-expr).

*Examples use illustrative models and assume an existing `DbContext` and the usual provider-specific LINQ imports. The resulting expression must still be supported by the LINQ provider.*

## How it differs from LINQKit

Both libraries let one expression call another. The difference is who has to expand the result:

```csharp
// LINQKit: a plain expression that still contains the call
Expression<Func<Order, bool>> needsReview = order =>
    isOpen.Invoke(order) && order.Total > 1000m;

db.Orders.Where(needsReview);                 // EF Core cannot translate it
db.Orders.AsExpandable().Where(needsReview);  // works
```

```csharp
// Raffinert.Expressions: the rule expands itself
var needsReview = Expr<Order>.Create(order =>
    isOpen.Invoke(order) && order.Total > 1000m);

db.Orders.Where(needsReview);                 // works
```

- **Nest rules at any depth.** The code that writes the query does not need to know what a rule is made of.
- **The type tells you what you have.** Composition methods belong to `Expr`; they do not appear on every `Expression<...>` in your project.
- **The same rule works in memory.** `needsReview.Invoke(order)` runs a cached delegate.
- **Projections compose too.** [Extend a base DTO projection](#extend-a-base-projection) or [replace individual bindings](#edit-individual-projection-bindings).

LINQKit may suit you better if you rely on its `[Expandable]` methods, or want calls expanded inside ordinary query lambdas on EF Core versions before 10. LINQKit can enable that for a whole `DbContext` with `WithExpressionExpanding()`. The equivalent here, [`UseRaffinertExpressions()`](#packages-and-ef-core-integration), supports EF Core 10 and 11; you need it only when `Invoke` is written directly in a query lambda, as in `db.Orders.Where(order => isOpen.Invoke(order))`.

The [comparison example](examples/LinqKitComparison/README.md) runs the same queries with both libraries.

## Define expressions inline or as classes

Create expressions with `Expr<T>.Create(...)` for concise, local definitions:

```csharp
var available = Expr<Product>.Create(p => p.Stock > 0);
var affordable = Expr<Product>.Create(p => p.Price < 100m);
var eligible = available.And(affordable);
bool matches = eligible.Invoke(product);
```

For named, parameterized business rules, inherit `Expr<TSource, TResult>` and override `GetExpression()`:

```csharp
using System.Linq.Expressions;
using Raffinert.Expressions;

public sealed class ProductNameExpression(string name) : Expr<Product, bool>
{
    public override Expression<Func<Product, bool>> GetExpression()
        => product => product.Name == name;
}

public sealed class ProductSummaryExpression : Expr<Product, ProductDto>
{
    public override Expression<Func<Product, ProductDto>> GetExpression()
        => product => new ProductDto
        {
            Name = product.Name,
            Price = product.Price
        };
}

var filter = new ProductNameExpression("Banana")
    .And(p => p.Price < 100m);

var products = await db.Products
    .Where(filter)
    .Select(new ProductSummaryExpression())
    .ToListAsync();
```

Class-based expressions and inline expressions have the same composition, expansion, and LINQ capabilities. Keep the structure returned by `GetExpression()` stable once the expression has been expanded or evaluated, because expanded trees and compiled delegates are cached per instance.

## Compose expressions

- **`And` / `Or` / `Not`:** combine Boolean expressions without changing the originals.
- **`AndIf` / `OrIf`:** include an operand in a Boolean expression or predicate builder only when the first argument is `true`.
- **`Invoke`:** reuse conditions, calculations, or projections inside other expressions.
- **`Then`:** compose one projection with the next.
- **`PredicateBuilder<T>`:** dynamically build predicates with **balanced `And`/`Or` expression trees by default**, unlike ordinary `And`/`Or` chaining.
- **`InvokeOrDefault`:** return the default result for a null input.
- **`AdaptSource` / `AdaptResult` / `Adapt`:** adapt expressions to compatible source/result types.
- **`Extend`:** extend a base DTO projection with derived DTO bindings, without structurally adapting the base result first.
- **`SetBinding` / `RemoveBinding` / `EditBindings`:** add, replace or omit individual destination members; batch several changes in one pass.
- **`MergeBindings` / `MapToExisting`:** combine object initializers or update existing destination objects.

For example, dynamically combine search terms:

```csharp
var builder = PredicateBuilder<Product>.Create();

foreach (var term in searchTerms)
    builder.Or(p => p.Name.Contains(term));

var predicate = builder.Build(); // Balances the OR tree by default.
var query = db.Products.Where(predicate);
```

`Build()` balances homogeneous, builder-owned `And`/`Or` groups instead of producing a deeply left-nested tree for long dynamic chains. It preserves operand order and short-circuit behavior, and does not rebalance inside existing expressions passed to the builder. Use `Build(balanced: false)` if you need the original left-associative tree.

## Use it without `Expr`

If your code already passes `Expression<Func<TSource, TResult>>` around, you can keep those signatures. The static `ExpressionTransforms` class takes ordinary expressions and returns ordinary expressions:

```csharp
using System.Linq.Expressions;
using Raffinert.Expressions;

Expression<Func<Order, bool>> isOpen = order => !order.IsClosed;
Expression<Func<Order, Customer>> toCustomer = order => order.Customer;
Expression<Func<Customer, bool>> isVip = customer => customer.IsVip;

// order => !order.IsClosed && order.Customer.IsVip
Expression<Func<Order, bool>> openVipOrders = ExpressionTransforms.And(
    isOpen,
    ExpressionTransforms.Then(toCustomer, isVip));

var orders = await db.Orders.Where(openVipOrders).ToListAsync();
```

No parameter replacement visitors, no `Expression.Invoke`, and no registration: any LINQ provider sees a plain lambda.

| Goal | Methods | Since Core |
| --- | --- | --- |
| Call one expression inside another | `Expr.Invoke(rule, x, ...)`, then `Expand(expression)` | 2.8.0 |
| Combine predicates | `And(left, right)`, `Or(left, right)`, `Not(expression)` | 2.5.0 |
| Apply one expression to the result of another | `Then(first, next)` | 2.5.0 |
| Change individual DTO members | `SetBinding`, `RemoveBinding`, `EditBindings` | 2.4.0 |
| Combine DTO projections | `MergeBindings`, `Extend` | 2.3.0 |
| Move an expression to compatible types | `AdaptSource`, `AdaptResult`, `Adapt` | 2.3.0 |

For example, `Extend` adds the fields of a derived DTO to an existing projection:

```csharp
Expression<Func<Document, DocumentSummaryDto>> summary = document => new DocumentSummaryDto
{
    Id = document.Id,
    Name = document.Name
};

var detail = ExpressionTransforms.Extend(summary, document => new DocumentDetailDto
{
    Id = document.Id,
    Description = document.Description
});

var rows = await db.Documents.Select(detail).ToListAsync();
```

These methods share their rules and restrictions with the `Expr` methods described below. They never compile delegates, and only `Expand` replaces `Invoke` calls: apply it before the other methods if an expression contains such calls.

```csharp
Expression<Func<Customer, bool>> hasOpenOrders = customer =>
    customer.Orders.Any(order => Expr.Invoke(isOpen, order));

var customers = await db.Customers
    .Where(ExpressionTransforms.Expand(hasOpenOrders))
    .ToListAsync();
```

A lambda written in place needs only its parameter type (since Core 2.9.0). This replaces hand-written parameter visitors in methods that bind one expression to the result of another:

```csharp
static Expression<Func<Order, TKey>> WithLocalDay<TKey>(
    Expression<Func<Order, DateTime, TKey>> key,
    Expression<Func<Order, DateTime>> localDay) =>
    ExpressionTransforms.Expand((Order order) =>
        Expr.Invoke(key, order, Expr.Invoke(localDay, order)));
```

Choose `Expr` when you do not want to think about expansion, or to evaluate an expression in memory with a cached delegate. You can switch at any point: `Expr<Order>.Create(isOpen)` wraps an ordinary expression (since Core 2.6.0, `Expr.Create(isOpen)` infers both types), and `GetExpandedExpression()` returns one.

For optional filters, chain `AndIf`/`OrIf` on `Expr` or use `PredicateBuilder<T>`; both accept ordinary lambdas:

```csharp
Expression<Func<Order, bool>> filter = Expr<Order>.Create(isOpen)
    .AndIf(customerId is not null, order => order.CustomerId == customerId)
    .AndIf(onlyVip, order => order.Customer.IsVip)
    .GetExpandedExpression();
```

## Edit individual projection bindings

Use `SetBinding` to insert or replace a member (the last edit wins), and `RemoveBinding` to omit it. The original projection remains unchanged.

```csharp
Expression<Func<Document, DocumentSummaryDto>> summary = document => new DocumentSummaryDto
{
    Id = document.Id,
    Name = document.Name
};

var renamed = ExpressionTransforms.SetBinding(summary, dto => dto.Name,
    document => document.Name + " (copy)");
var idOnly = ExpressionTransforms.RemoveBinding(renamed, dto => dto.Name);

// Or use the fluent Expr API, including reusable value expressions:
var wrapped = Expr<Document>.Create(summary)
    .SetBinding(dto => dto.Name, document => document.Name + " (copy)")
    .RemoveBinding(dto => dto.Name);
```

Both APIs are available in Core 2.4.0. For Set, select a direct writable instance property or field; Remove also accepts readable getter-only collection and nested-member bindings. Base-class and implemented-interface upcasts select the corresponding virtual slot; hidden base and derived members remain distinct. A compatible pre-built value expression returning a more specific type (such as `List<string>` for an `IEnumerable<string>` member) can be passed directly. A direct object initializer or constructor expression is supported, including constructors with arguments. Other shapes, such as conditional projections, are not supported. Removal leaves the constructor/property initializer value intact; it is not assignment to `null` or `default`. When mapping into an existing object, an omitted assignment leaves that member untouched. Be mindful of required-member contracts when removing a binding.

For multiple changes, use `EditBindings` with the type-safe builder. The callback executes once, and edits are applied in order (a removal followed by setting the same member appends it):

```csharp
var batch = Expr<Document>.Create(summary).EditBindings(b => b
    .Set(dto => dto.Id, document => document.Id + 100)
    .Remove(dto => dto.Name));

var nativeBatch = ExpressionTransforms.EditBindings(summary, b => b
    .Set(dto => dto.Id, document => document.Id + 100)
    .Remove(dto => dto.Name));
```

Use `SetIf(condition, member, value)` and `RemoveIf(condition, member)` to conditionally register edits when building the projection. A false condition skips validation and expansion of that edit; it is not a SQL conditional.

This constructs a single final initializer regardless of the number of edits; no intermediate projections are built. An empty or absent-removal-only batch returns the original native expression or concrete `Expr`, preserving the latter's caches; an empty fluent batch does not expand the original `Expr`. The fluent API expands value lambdas, while the native API preserves raw value trees. Explicitly supplying an `IExpr` value opts into expansion of that value in either builder.

## Extend a base projection

For a `DocumentDetailDto : DocumentSummaryDto`, reuse the inherited bindings and add only detail fields:

```csharp
var summary = Expr<Document>.Create(document => new DocumentSummaryDto
{
    Id = document.Id,
    Name = document.Name
});

var detail = summary.Extend(document => new DocumentDetailDto
{
    Id = document.Id, // Restate if the inherited member is required.
    Description = document.Description
});

var rows = await db.Documents.Select(detail).ToListAsync();
```

`Extend` constructs the derived DTO directly using the existing base member bindings. Both projections need supported parameterless member-initializer shapes. Direct member initializers can include assignments, collection initializers (`Items = { ... }`) and nested member initializers (`Child = { ... }`). Conflicts select the whole binding, not a concatenation or recursive merge. Conditional shapes still require assignments. Repeated bindings use `BindingConflictBehavior.UseLast` by default; `UseFirst` and `Throw` are also available. Use `AdaptResult` instead when rebinding to unrelated, structurally compatible destination types.

## Generate expressions from ordinary methods

If you already have mapping methods or rules in ordinary C#, you don't have to rewrite them as expressions. Our companion source generator [AlephMapper](https://github.com/Raffinert/AlephMapper) generates the expression from the method at compile time, and Raffinert.Expressions composes it at runtime:

```csharp
using AlephMapper;
using Raffinert.Expressions;

public static partial class OrderMapper
{
    [Projectable]
    public static bool IsOpen(Order order) => !order.IsClosed;

    [Projectable]
    public static OrderDto ToDto(Order order) => new()
    {
        Id = order.Id,
        Total = order.Lines.Sum(LineTotal)
    };

    private static decimal LineTotal(OrderLine line) => line.Price * line.Quantity;
}

var filter = Expr<Order>.Create(OrderMapper.IsOpenExpression())
    .AndIf(customerId is not null, order => order.CustomerId == customerId);

var projection = Expr<Order>.Create(OrderMapper.ToDtoExpression())
    .EditBindings(b => b.RemoveIf(!canSeeTotals, dto => dto.Total));

var rows = await db.Orders
    .Where(filter)
    .Select(projection)
    .ToListAsync();
```

`IsOpen` and `ToDto` can still be called in memory as they are. Use AlephMapper alone when the whole mapping is known at compile time.

## Reuse expressions in nested collections

The same line condition can filter parent orders and the projected child collection:

```csharp
var validLine = Expr<OrderLine>.Create(line =>
    !line.IsCancelled && line.Quantity > 0);

var hasValidLines = Expr<Order>.Create(order =>
    order.Lines.Any(line => validLine.Invoke(line)));

var lineDto = Expr<OrderLine>.Create(line => new OrderLineDto
{
    Id = line.Id,
    Quantity = line.Quantity
});

var orderDto = Expr<Order>.Create(order => new OrderDto
{
    Id = order.Id,
    Lines = order.Lines
        .Where(line => validLine.Invoke(line))
        .Select(line => lineDto.Invoke(line))
        .ToList()
});

var results = await db.Orders
    .Where(hasValidLines)
    .Select(orderDto)
    .ToListAsync();
```

Nested `Invoke` calls are inlined before query translation. Since Core 2.5.0 you can also pass the wrappers to the nested operators directly: `order.Lines.Any(validLine)` and `order.Lines.Where(validLine).Select(lineDto)` expand to the same query. The query excludes orders with no valid lines and includes only valid line DTOs. This projects a filtered collection; it does not partially load or modify the tracked navigation.

## Expressions with several inputs

`Expr<TSource, TResult>` has one input. If a rule needs more, choose by where the other values come from.

**The value is known before the query runs:** pass it to a method that creates the expression.

```csharp
static Expr<Order, bool> TotalAbove(decimal limit) =>
    Expr<Order>.Create(order => order.Total > limit);

var largeOrders = await db.Orders.Where(TotalAbove(60m)).ToListAsync();
```

Since Core 2.7.0 you can also call it inside another expression: `TotalAbove(60m).Invoke(order)`.

**The values come from the query:** write an ordinary expression with up to four parameters and call it with `Expr.Invoke` (since Core 2.8.0).

```csharp
Expression<Func<Customer, Order, bool>> exceedsLimit = (customer, order) =>
    order.Total > customer.CreditLimit;

var overLimit = Expr<Customer>.Create(customer =>
    customer.Orders.Any(order => Expr.Invoke(exceedsLimit, customer, order)));

var customers = await db.Customers.Where(overLimit).ToListAsync();
```

EF Core translates this to a direct comparison of the two columns. The called expression can itself use `Expr.Invoke` or call an `Expr`.

On earlier versions, or to get `And`, `Or` and the other `Expr` methods for such a rule, put the values in a small class and pass it with an object initializer: `rule.Invoke(new CustomerOrder { Customer = customer, Order = order })`. EF Core could not translate the same query with a tuple or a record created through its constructor.

## Packages and EF Core integration

| Package | Use it for |
| --- | --- |
| [Raffinert.Expressions](https://www.nuget.org/packages/Raffinert.Expressions) | Core composition and direct LINQ overloads; targets `netstandard2.0`. |
| [Raffinert.Expressions.EntityFrameworkCore](https://www.nuget.org/packages/Raffinert.Expressions.EntityFrameworkCore) | EF Core 10 and 11 async predicate operators and expansion inside ordinary query lambdas; targets `net10.0` (EF Core 10) and `net11.0` (EF Core 11). |
| [Raffinert.Expressions.QuerySyntax](https://www.nuget.org/packages/Raffinert.Expressions.QuerySyntax) | Provider-independent C# query-syntax expansion via `AsRaffinertQuery()`; targets `netstandard2.1`. |

With the core package, pass an expression directly: `db.Products.Where(filter)` or `db.Products.Select(projection)`. No special registration is necessary.

If you need `Invoke` inside an **ordinary EF Core LINQ lambda** (for example, `db.Products.Where(p => filter.Invoke(p))`), install the EF Core package and enable the adapter on the queried context:

```shell
dotnet add package Raffinert.Expressions.EntityFrameworkCore
```

```csharp
var options = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite(connectionString)
    .UseRaffinertExpressions()
    .Options;
```

The adapter also enables standard C# query syntax with nested `Invoke` calls, without requiring the QuerySyntax package. For independent provider/query-syntax scenarios, use `AsRaffinertQuery()` instead. See the [EF Core integration guide](docs/efcore-integration.md) for compatibility, complete setup, and limitations.

## AI agent skill

Install the portable skill to help coding agents use Raffinert.Expressions correctly in your projects:

```shell
npx skills add Raffinert/Expressions
```

The skill lives in [`.agents/skills/raffinert-expressions/`](.agents/skills/raffinert-expressions/).

## More documentation

- [Architecture and supported expression shapes](docs/architecture.md)
- [EF Core integration, examples, and troubleshooting](docs/efcore-integration.md)
- [LINQKit comparison example](examples/LinqKitComparison/README.md)
- [Migration guide](docs/migration.md)
- [AlephMapper](https://github.com/Raffinert/AlephMapper): generate expressions from ordinary C# methods

Questions or ideas? [Open an issue](https://github.com/Raffinert/Expressions/issues).

## Project lineage

Raffinert.Expressions is the successor to [Raffinert.Spec](https://github.com/Raffinert/Raffinert.Spec) and [Raffinert.Proj](https://github.com/Raffinert/Raffinert.Proj), unifying reusable predicates and projections in a single expression-composition library.
