---
name: raffinert-expressions
description: Use Raffinert.Expressions correctly in C#/.NET applications. Activate when composing reusable business rules, predicates, conditions, projections, DTO mappings, dynamic filters, LINQ or EF Core queries; migrating expression composition from LINQKit; or choosing between the Core, EntityFrameworkCore, and QuerySyntax packages. Covers Invoke expansion boundaries, native EF parameterization, and common API pitfalls.
license: MIT
metadata:
  author: Raffinert
  project: https://github.com/Raffinert/Expressions
---

# Raffinert.Expressions — application integration

Use this skill to implement **consumer code** with Raffinert.Expressions. Model Boolean rules and value projections using the same reusable, composable expression type, not as a set of unrelated expression-tree helpers. Do not introduce the library into an application merely to replace a simple inline lambda used once.

## Workflow

1. Identify the target framework, query provider (if any), EF Core version, and whether the code runs in memory or in an `IQueryable` pipeline.
2. Select **only the package(s) needed** from the table below; inspect the installed version and adapt examples to its actual API. Do not blindly upgrade EF or add optional packages.
3. Express reusable Boolean rules as `Expr<T, bool>` and reusable value/DTO transformations as `Expr<TSource, TResult>` (or `Expr<T>.Create(...)` with inferred result type; on Core 2.6.0+, `Expr.Create(existingExpression)` infers both types).
4. Compose independent rules before consumption (`And`/`Or`/`Not`, `Then`, or nested `Invoke`). Ordinary expression composition is immutable. For pre-existing native expression trees on Core 2.3.0 or later, use static `ExpressionTransforms` operations directly when wrapping in `Expr` is unnecessary. For inherited DTOs on Core 2.2.0 or later, use `Extend` to add derived member bindings to a base projection rather than `AdaptResult().MergeBindings()`. For dynamic predicates, use mutable `PredicateBuilder<T>` and call `Build()` to obtain a reusable immutable snapshot.
5. Choose the correct expansion boundary for the **specific** query form. Do not leave an unexpanded Raffinert invocation for a provider to translate.
6. Test observable results. For `IQueryable`, execute against the actual provider (SQLite/SQL Server as appropriate) and inspect SQL/parameters where material. Do not mistake passing `IEnumerable` tests for proof of database translation.

## Package and expansion decision table

| Need | Choose | Invocation rules |
|---|---|---|
| Independent composition; in-memory use; direct `Where(condition)` / `Select(projection)` | `Raffinert.Expressions` (Core, `netstandard2.0`) | Core's direct LINQ overloads expand their wrapper arguments. Nested `Invoke` inside an **outer Raffinert wrapper** is recursively expanded when that wrapper is consumed. |
| EF Core 10/11 query lambdas, ordinary C# `from` syntax, or async condition overloads | `Raffinert.Expressions.EntityFrameworkCore` (`net10.0`, `net11.0`) | Configure `UseRaffinertExpressions()` after the EF provider for invocation inside **ordinary EF-facing lambdas**. The adapter brings Core transitively and does **not** need QuerySyntax. Direct wrapper operators and adapter async condition overloads do not need registration. |
| Provider-independent C# query-syntax facade without the EF adapter | `Raffinert.Expressions.QuerySyntax` (`netstandard2.1`) | Opt in explicitly with `source.AsRaffinertQuery()`. Simply referencing the package does nothing. The package brings Core transitively. |

EF adapter compatibility for the documented 2.2.2 release: .NET 10 with EF Core/EF Core Relational `>= 10.0.0` and `< 11.0.0`, or .NET 11 with EF Core/EF Core Relational `>= 11.0.0` and `< 12.0.0`. Adapters before 2.2.0 require EF Core 10.0.11 or later, and adapter 2.0.0 supports only EF Core 10. Check the installed package's dependency range rather than assuming support for EF Core 7–9 or 12.

EF adapter 2.2.2 and QuerySyntax 2.1.2 bring Core 2.9.0 or later transitively. If retaining older optional packages, reference Core 2.4.0 or later explicitly to use the native `ExpressionTransforms` API.

Read [the usage patterns](references/patterns.md) for composition, inherited DTO projections (`Extend`), and structural mapping. Read [EF Core boundaries](references/ef-core.md) for database integration, parameterization, and tests. Do not load extra references for tasks that do not need them.

## Start with a useful composition, not a mechanical API demo

*Illustrative `Order`, `OrderLine`, and `OrderDto` models; the `OrderDto.Total` type matches the calculation.*

```csharp
using Raffinert.Expressions;

var total = Expr<Order>.Create(o =>
    o.Lines.Sum(l => l.Price * l.Quantity));

var expensive = Expr<Order>.Create(o =>
    total.Invoke(o) > 1000m);

var summary = Expr<Order>.Create(o => new OrderDto
{
    Id = o.Id,
    Total = total.Invoke(o)
});

var rows = await db.Orders.Where(expensive).Select(summary).ToListAsync();
```

`total` is reusable in the condition and the projection. The final provider-facing tree has the expression bodies inlined. Do **not** add `IsExpensive = expensive.Invoke(o)` to a projection following `.Where(expensive)` solely to demonstrate nested calls: it would always be true and obscures the domain intent.

## In-memory invocation versus composition marker

`condition.Invoke(entity)` and `projection.Invoke(entity)` **execute** a lazily compiled, per-wrapper cached delegate in ordinary code. Inside a Raffinert expression being expanded, those same `Invoke` calls are composition markers whose bodies are substituted. They are not arbitrary EF-translatable CLR methods.

```csharp
var active = Expr<Order>.Create(o => o.IsActive);
var expensive = Expr<Order>.Create(o => o.Total > 1000m);
var urgent = Expr<Order>.Create(o => o.IsUrgent);
var eligible = active.And(expensive).Or(urgent);

bool accepted = eligible.Invoke(order); // in-memory execution
var query = db.Orders.Where(eligible); // Core direct operator expands
```

For dynamic `And`/`Or` folds, use `PredicateBuilder<T>.Create()`, append operands, then `Build()` (balanced by default). Empty `Create()` builds `false`, or `true` with `defaultWhenEmpty: true`. For standalone constant predicates, use `Expr<T>.Create(_ => true/false)`; the builder intentionally has no `True()/False()` factories. Builders are mutable and not thread-safe; built `Expr<T,bool>` values are independent snapshots. Use `Build(balanced: false)` for original left-associative structure.

## Stop and check these traps

- With **Core only**, `db.Orders.Where(o => eligible.Invoke(o))` is an ordinary provider-facing lambda; Core cannot expand its marker at that boundary. Pass `.Where(eligible)`, pass an appropriate expanded expression explicitly, or register the compatible EF adapter. Do not prescribe `AsExpandable()`.
- With the EF adapter registered, standard C# `from`/`where`/`select` works **without** QuerySyntax or `AsRaffinertQuery()`.
- A plain C# conditional inside an expression (e.g. `flag ? left.Invoke(o) : right.Invoke(o)`) is not a structural splicing API. Neither `Splice.Select` nor `BindIf` is a released Raffinert API. Choose a wrapper before building another wrapper, or use `SetBinding` / `RemoveBinding` on Core 2.4.0+ when a destination assignment must be added or absent.
- On Core 2.5.0+, a captured or static wrapper can be passed to an operator on a nested collection inside another expression (`o.Lines.Any(validLine)`). On earlier versions, write `o.Lines.Any(l => validLine.Invoke(l))`. Core 2.5.0+ also accepts a lambda in `Then` and provides `And`, `Or`, `Not` and `Then` for native trees in `ExpressionTransforms`.
- On Core 2.7.0+, a wrapper can be created inside the expression: `o.Lines.Any(cheap.Or(expensive))`, `Rules.PlacedAfter(cutoff).Invoke(o)`. Its arguments must not depend on the row. On earlier versions, store it in a variable first. Inside another wrapper the factory runs once and its result is kept, so do not put `Rules.PlacedAfter(DateTime.UtcNow)` in a static wrapper.
- `Expr` has one input. For a second value known before the query, use a factory method that captures it. When the values come from the query, on Core 2.8.0+ declare an ordinary `Expression<Func<Customer, Order, bool>>` (up to four parameters) and call `Expr.Invoke(rule, c, o)`. It follows the same expansion boundaries as `wrapper.Invoke`: inside an `Expr`, inside a query with the EF adapter registered, or through `ExpressionTransforms.Expand`. On earlier versions, pass a small class built with an object initializer: `rule.Invoke(new CustomerOrder { Customer = c, Order = o })`. EF Core does not translate the same call with a tuple or a record constructor.
- `MergeBindings` requires compatible parameterless member-initializer shapes. Omitted bindings remain omitted; assigning `null` or `default` is not the same thing. On mapping into an existing destination, omitted members are not updated.
- `ExpressionTransforms` is a public static class in Core 2.3.0+. It takes and returns native `Expression<Func<...>>` instances; call `ExpressionTransforms.Extend(baseProjection, extension)`, `MergeBindings`, `AdaptSource`, `AdaptResult`, or `Adapt` statically (not as native expression extension methods). It never compiles delegates, and only `ExpressionTransforms.Expand(expression)` (Core 2.8.0+) expands invocation markers. Expand inputs first, or use the `Expr` wrapper API. For a lambda written in place, name the parameter type: `Expand((Order o) => ...)` on Core 2.9.0+, `Expand<Func<Order, TResult>>(o => ...)` on 2.8.0.
- `SetBinding(member, value)` and `RemoveBinding(member)` are available in Core 2.4.0+ as fluent wrapper operations and static `ExpressionTransforms` methods (projection is the first static argument). Set selects a direct writable property/field; Remove also accepts readable getter-only members. Virtual overrides and implemented-interface aliases resolve to the same binding; hidden members remain distinct. Compatible narrower pre-built value lambdas are supported. Supported shapes are a direct constructor or member initializer. Removal omits the assignment, preserves construction, and leaves the member untouched when mapping into an existing object. Required-member contracts remain the caller's responsibility.
- For multiple member edits on Core 2.4.0+, call `projection.EditBindings(b => b.Set(dto => dto.Total, value).Remove(dto => dto.Description))` or `ExpressionTransforms.EditBindings(projection, b => ...)`. The builder is type-safe across heterogeneous members, runs once and applies edits in order with a single final initializer. `SetIf(bool, member, value)` and `RemoveIf(bool, member)` skip disabled edits before validation or expansion; they choose a tree shape, not a SQL CASE. Empty or absent-removal-only edits return the original concrete `Expr`, preserving its caches; an empty batch skips expanding the base. Raw value lambdas in the native form are not expanded; passing an `IExpr` explicitly expands that value. Use the fluent wrapper form if raw value lambdas contain Raffinert markers.
- `Extend` is available in Core 2.2.0+. Both projections must construct compatible base/derived types using supported parameterless member initializers. It preserves contextual member identity (including virtual and interface aliases, not name-only matching). Direct initializers support all three member-binding kinds; conflicts select a whole binding and conditional shapes still require assignments; the default `UseLast` policy replaces overlapping bindings, including restated `required` members. `UseFirst` and `Throw` are also supported. For unrelated structurally compatible DTOs, use `AdaptResult`, not `Extend`.
- `AdaptSource`, `AdaptResult`, and `Adapt` require compatible public member structure. Do not represent them as arbitrary model conversion.
- Provider translation is still the provider's job. Do not call `Compile()` or arbitrary CLR functions inside a provider-facing expression and expect SQL translation.
- A wrapper's structural expression must remain stable once expansion/compilation is first requested; create a new wrapper for changed composition. Scalar captures in ordinary EF queries follow native EF semantics.
- EF's `ToQueryString()` may contain sensitive values even with sensitive-data logging disabled. Do not log it indiscriminately.

## Finish the task

Preserve existing business behavior and package compatibility. Verify the actual code compiles and that relevant provider tests execute. Explain which expansion boundary was chosen and which optional package, if any, was needed. Never invent an API or claim that a hypothetical future feature exists.

Canonical project docs: https://github.com/Raffinert/Expressions (README, `docs/efcore-integration.md`, and `docs/architecture.md`).