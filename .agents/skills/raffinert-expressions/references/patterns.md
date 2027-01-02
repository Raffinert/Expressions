# Application usage patterns

Use examples with real business intent. These are illustrative models, not types shipped by Raffinert. Import `Raffinert.Expressions` and the chosen LINQ provider's usual namespaces.

## Dynamic conditions

```csharp
var nameMatches = PredicateBuilder<Product>.Create();
foreach (var keyword in keywords)
    nameMatches.Or(p => p.Name.Contains(keyword));

var products = db.Products.Where(nameMatches.Build());
```

An empty builder builds `false` by default. For an optional AND-filter pipeline in which no filters means accept all, use `PredicateBuilder<Product>.Create(defaultWhenEmpty: true)` and `And` instead. The builder is mutable; each `Build()` returns an independent immutable expression with balanced homogeneous groups by default.

## Composition across different types

```csharp
var customer = Expr<Order>.Create(o => o.Customer);
var customerName = Expr<Customer>.Create(c => c.Name);
var orderCustomerName = customer.Then(customerName);

var names = await db.Orders.Select(orderCustomerName).ToListAsync();
```

`Then` composes by type-safe parameter substitution. It can also compose a projection followed by a Boolean expression on the intermediate type.

## Optional export fields without duplicate base mapping

For an `OrderExportRow` with a parameterless constructor and `decimal? Total`, a line's `VatRate` represented as a decimal fraction, and navigable `Order.Lines`:

```csharp
var netAmount = Expr<OrderLine>.Create(l => l.Quantity * l.UnitPrice);
var grossAmount = Expr<OrderLine>.Create(l => netAmount.Invoke(l) * (1m + l.VatRate));

var export = Expr<Order>.Create(o => new OrderExportRow
{
    Number = o.Number,
    Customer = o.Customer.Name
});

if (includeAmounts)
{
    var lineAmount = includeVat ? grossAmount : netAmount;
    var total = Expr<Order>.Create(o => o.Lines.Sum(l => lineAmount.Invoke(l)));
    export = export.MergeBindings(Expr<Order>.Create(o => new OrderExportRow
    {
        Total = total.Invoke(o)
    }));
}

var rows = await db.Orders.Select(export).ToListAsync();
```

When `includeAmounts` is false, the final expanded initializer has **no `Total` member assignment**. It is not a SQL ternary, not a `null` assignment, and not a claim that a non-existent `Splice.Select` API exists. `MergeBindings` combines compatible initializer assignments; duplicate destination members use `BindingConflictBehavior.UseLast` by default (`UseFirst`/`Throw` are options).

## Editing a single projected member

Core 2.4.0 provides `SetBinding` and `RemoveBinding` when only one destination member needs a change.

```csharp
var baseExport = Expr<Order>.Create(order => new OrderExportRow
{
    Number = order.Number,
    Customer = order.Customer.Name,
    Total = order.Lines.Sum(line => line.Quantity * line.UnitPrice)
});

var grossTotal = Expr<Order>.Create(order =>
    (decimal?)order.Lines.Sum(line => line.Quantity * line.UnitPrice * (1m + line.VatRate)));

var export = baseExport;
if (!includeAmounts)
    export = export.RemoveBinding(row => row.Total);
else if (includeVat)
    export = export.SetBinding(row => row.Total, grossTotal);
```

The default projection contains the net total. Omitting amounts removes the binding; including VAT replaces it with the gross total; otherwise the original projection is reused.

For an ordinary typed expression use `ExpressionTransforms.SetBinding(projection, row => row.Total, valueExpression)` and `ExpressionTransforms.RemoveBinding(projection, row => row.Total)`. These are static methods, not native expression extensions. Set requires a direct writable property or field; Remove also supports a readable getter-only collection or nested-member initializer. Compatible narrower value lambdas can be passed directly; edits preserve constructor arguments and unrelated bindings, not conditional projection branches. Removal is omission, not assigning a default. Use the wrapper overload for reusable values containing Raffinert markers.

For several edits, use the same builder in either API:

```csharp
var adjusted = baseExport.EditBindings(b => b
    .RemoveIf(!includeCustomer, row => row.Customer)
    .RemoveIf(!includeAmounts, row => row.Total)
    .SetIf(includeAmounts && includeVat, row => row.Total, grossTotal));
```

The conditions are evaluated when composing the expression; disabled edits are not registered or expanded. Call `ExpressionTransforms.EditBindings(rawProjection, b => ...)` for native trees. The callback runs once; commands are applied sequentially to one binding list with no intermediate projections. A remove followed by set appends the binding. Passing a reusable `IExpr` value explicitly expands it; native raw lambdas are not expanded.

## Extending inherited DTO projections

For Core 2.2.0 or later and a `DocumentDetailDto : DocumentSummaryDto` with parameterless constructors:

```csharp
var summary = Expr<Document>.Create(d => new DocumentSummaryDto
{
    Id = d.Id,
    Name = d.Name
});

var detail = summary.Extend(d => new DocumentDetailDto
{
    Id = d.Id, // Restate an inherited required member if necessary.
    Description = d.Description
});

var docs = await db.Documents.Select(detail).ToListAsync();
```

`Extend` preserves the base member bindings, constructs the derived result, and applies the selected `BindingConflictBehavior` (default `UseLast`). For unrelated compatible result types, use `AdaptResult` and `MergeBindings` instead. Direct initializers support assignment, collection-initializer and nested-member bindings; conflicts use the whole binding (no recursive merge or concatenation). Conditional branches must use assignments.

## Native expression interoperability

On Core 2.3.0 or later, when an application already stores ordinary typed expression trees, preserve that design:

```csharp
Expression<Func<Document, DocumentSummaryDto>> summary = d => new DocumentSummaryDto
{
    Id = d.Id,
    Name = d.Name
};

var detail = ExpressionTransforms.Extend(summary, d => new DocumentDetailDto
{
    Id = d.Id,
    Description = d.Description
});

var docs = await db.Documents.Select(detail).ToListAsync();
```

Use the static methods `ExpressionTransforms.MergeBindings(first, second)`, `AdaptSource<TSource, TResult, TNewSource>(expression)`, `AdaptResult<TSource, TResult, TNewResult>(expression)` and `Adapt<TSource, TResult, TNewSource, TNewResult>(expression)` for the corresponding transformations. These are not extension methods, and do not expand marker calls or compile delegates. If inputs contain Raffinert markers, expand them first: with `ExpressionTransforms.Expand(expression)` on Core 2.8.0+, or through an `Expr`.

## Adapting compatible structures

```csharp
Expr<Product, bool> productRule = Expr<Product>.Create(p => p.Stock > 0);
Expr<InventoryItem, bool> inventoryRule = productRule.AdaptSource<InventoryItem>();
```

This requires a compatible public `Stock` member on the adapted source. Projection adaptation offers `AdaptSource`, `AdaptResult`, and `Adapt` for supported shapes.

## Null-safe nested projection

```csharp
var category = Expr<Category>.Create(c => new CategoryDto { Name = c.Name });
var product = Expr<Product>.Create(p => new ProductDto
{
    Category = category.InvokeOrDefault(p.Category)
});
```

`InvokeOrDefault` returns `default(TResult)` for null input: for value types that can be `0` or `false`, not necessarily `null`. Ordinary `Invoke` does not implicitly add a null guard.

## Mapping to an existing object

```csharp
var mapping = Expr<Order>.Create(o => new OrderDto
{
    Status = o.Status,
    Total = o.Total
});

OrderDto? destination = existingDto;
mapping.MapToExisting(order, ref destination);
```

`MapToExisting` is a runtime mapping capability; do not treat it as a SQL UPDATE generator. It preserves the destination instance when present, assigns members represented in the mapping, and handles nested objects/collections according to its documented semantics. Existing mutable collections are cleared and refilled, not matched by item ID.