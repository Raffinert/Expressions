# Changelog

## Raffinert.Expressions 2.9.0

- `ExpressionTransforms.Expand` infers its types from a lambda written in place with one to four typed parameters: `Expand((Order order) => ...)` instead of `Expand<Func<Order, TKey>>(order => ...)`. Existing calls work as before.

## Raffinert.Expressions.EntityFrameworkCore 2.2.2

- Updated the minimum Core dependency to 2.9.0.

## Raffinert.Expressions.QuerySyntax 2.1.2

- Updated the minimum Core dependency to 2.9.0.

## Raffinert.Expressions 2.8.0

- Added `Expr.Invoke`, which calls an ordinary expression with one to four parameters inside another expression: `Expr.Invoke(exceedsLimit, customer, order)`. A rule that needs several values from a query no longer requires a class that carries them.
- Added `ExpressionTransforms.Expand`, which replaces `Invoke` calls in an ordinary expression so that any LINQ provider can translate it.

## Raffinert.Expressions.EntityFrameworkCore 2.2.1

- `UseRaffinertExpressions()` expands `Expr.Invoke` in ordinary query lambdas.
- Updated the minimum Core dependency to 2.8.0.

## Raffinert.Expressions.QuerySyntax 2.1.1

- `AsRaffinertQuery()` expands `Expr.Invoke` in query syntax.
- Updated the minimum Core dependency to 2.8.0.

## Raffinert.Expressions 2.7.0

- Wrappers can be created inside an expression: `order.Lines.Any(cheap.Or(expensive))`, `Rules.PlacedAfter(cutoff).Invoke(order)`, or a conditional that picks a wrapper. Their arguments must not depend on a lambda parameter. Previously `Invoke` on such a target failed, and EF Core could not translate the operator call.
- **Behavior change:** a factory call passed to an operator inside a wrapper, such as `Expr<Order>.Create(order => order.Lines.Any(AmountAbove(limit)))`, now runs once, when the enclosing wrapper is first expanded. Previously it ran on every in-memory evaluation and read the current `limit`. Constructor calls and properties already worked this way.
- A factory can call itself if a conditional expression that does not depend on the row ends the recursion, such as `depth < 3 ? ... : null`. Only the branch that applies is expanded.
- A factory, constructor or property that refers to itself without an end now fails with an explanation instead of a stack overflow. Operator calls such as `Any(wrapper)` keep working in memory.
- When the target of `Invoke` is null, the error says so and names the variable.
- Members of an object created as an `Invoke` argument, such as `rule.Invoke(new Input { Limit = order.Limit })`, are replaced with the assigned values when the member only stores its value. Entity Framework 6 no longer adds a `CASE` expression for Boolean members.

## Raffinert.Expressions.EntityFrameworkCore 2.2.0

- Lowered the minimum EF Core 10 version from 10.0.11 to 10.0.0.
- Updated the minimum Core dependency to 2.7.0.

## Raffinert.Expressions.QuerySyntax 2.1.0

- `ToListAsync`, `ToArrayAsync` and `await foreach` work on Entity Framework 6 queries after `AsRaffinertQuery()`. Previously they compiled but failed.
- Entity Framework 6 `Include` and `AsNoTracking` work after `AsRaffinertQuery()`. Previously they were silently ignored.
- Updated the minimum Core dependency to 2.7.0.

## Raffinert.Expressions 2.6.0

- Added `Expr.Create`, which infers both types when wrapping an existing expression: `Expr.Create(isOpen)` instead of `Expr<Order>.Create(isOpen)`. It also accepts a lambda with a typed parameter: `Expr.Create((Order order) => order.Total)`.

## Raffinert.Expressions.EntityFrameworkCore 2.1.6

- Updated the minimum Core dependency to 2.6.0. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.6

- Updated the minimum Core dependency to 2.6.0.

## Raffinert.Expressions 2.5.0

- Wrappers passed to this library's LINQ operators inside another expression, such as `order.Lines.Any(validLine)` or `order.Lines.Where(validLine).Select(lineDto)`, are now expanded to the standard `Enumerable` or `Queryable` operators, so providers can translate them. Previously EF Core rejected such queries. Wrappers that cannot be resolved during expansion (factory calls, row-dependent targets) and self-referencing wrappers stay unexpanded and keep working in memory.
- `Then` accepts a lambda: `price.Then(value => value * 2)`.
- Added `And`, `Or`, `Not` and `Then` for native `Expression<Func<...>>` trees to `ExpressionTransforms`.

## Raffinert.Expressions.EntityFrameworkCore 2.1.5

- Updated the minimum Core dependency to 2.5.0, which expands wrappers passed to nested LINQ operators. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.5

- Updated the minimum Core dependency to 2.5.0.

## Raffinert.Expressions 2.4.1

- Fixed `Invoke`, `InvokeOrDefault` and `Then` adding a reference upcast around a lambda body whose type is narrower than the declared result. EF Core rejected such a selector, for example `SelectMany(x => lines.Invoke(x), ...)` with `Expr<Order, IEnumerable<Line>>` over a `List<Line>` navigation or a `DefaultIfEmpty()` left join. Operands inside an expression keep the declared type.

## Raffinert.Expressions.EntityFrameworkCore 2.1.4

- Updated the minimum Core dependency to 2.4.1, which fixes collection selectors. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.4

- Updated the minimum Core dependency to 2.4.1.

## Raffinert.Expressions 2.4.0

- Added `SetBinding` and `RemoveBinding` to the fluent `IExpr` API and the native static `ExpressionTransforms` API. Edit a single writable result member without constructing a second projection, compiling a delegate, or invoking a value expression.
- No-op removal and batch binding edits return the original concrete `Expr`, preserving its expansion, evaluation and update caches; an empty batch skips base expansion.
- Added conditional `SetIf` and `RemoveIf` builder operations. Disabled operations do not validate or expand the value, or register an edit.
- Added `EditBindings` and `BindingEditBuilder<TSource, TResult>` for ordered, heterogeneous `Set`/`Remove` edits with one final initializer construction and no intermediate projection trees.
- Removal also supports getter-only collection and nested-member bindings. Binding identity resolves virtual overrides and implemented interface properties, while hidden members remain distinct. Compatible pre-built value expressions (e.g. List<T> for IEnumerable<T>) can be supplied directly.
- `MergeBindings` and `Extend` now preserve whole assignment, collection-initializer and nested-member bindings for direct member initializers. Conflicts select the whole binding; conditional projections still require assignments.
- Replacing a binding preserves its position, adding appends it, and removal omits the binding instead of assigning a default value. Constructor arguments and unrelated bindings are preserved; selecting inherited members uses contextual member identity.

## Raffinert.Expressions.EntityFrameworkCore 2.1.3

- Updated the minimum Core dependency to 2.4.0. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.3

- Updated the minimum Core dependency to 2.4.0.

## Raffinert.Expressions 2.3.0

- Added the public static `ExpressionTransforms` API for structural source/result adaptation, binding merges and derived DTO extension of native `Expression<Func<...>>` trees, without creating an `Expr` wrapper.
- The fluent wrapper API shares the same transformation pipeline; existing expansion and caching behavior is unchanged.

## Raffinert.Expressions.EntityFrameworkCore 2.1.2

- Updated the minimum Core dependency to 2.3.0 to expose the native projection transformation API transitively. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.2

- Updated the minimum Core dependency to 2.3.0.

## Raffinert.Expressions 2.2.0

- Fixed `MergeBindings` conflict detection for inherited members with different reflected types. Distinct hidden members retain independent bindings.
- Added `Extend` for composing base and derived DTO member-initializer projections without an intermediate structural result adaptation.

## Raffinert.Expressions.EntityFrameworkCore 2.1.1

- Updated the minimum Core dependency to 2.2.0 so consumers receive `Extend` and the inherited-member binding fix transitively. EF Core compatibility is unchanged.

## Raffinert.Expressions.QuerySyntax 2.0.1

- Updated the minimum Core dependency to 2.2.0 so consumers receive `Extend` and the inherited-member binding fix transitively.

## Raffinert.Expressions 2.1.0

- Added `AndIf` and `OrIf` to Boolean expressions and `PredicateBuilder<T>`. Both methods accept a reusable expression or a lambda and include it only when the first argument is `true`.

## Raffinert.Expressions.EntityFrameworkCore 2.1.0

- Added EF Core 11 support: the adapter now also targets `net11.0` with EF Core/Relational >= 11.0.0 and < 12.0.0. The `net10.0` target keeps EF Core/Relational >= 10.0.11 and < 11.0.0.
- The internal `IQueryCompiler` contract that the adapter decorates is unchanged in EF Core 11. The SQLite, SQL Server LocalDB and isolated package-consumer suites run against both EF Core 10 and 11.
- The repository now builds with the .NET 11 SDK. Core and QuerySyntax are unchanged and stay at 2.0.0.

## 2.0.0 (breaking)

- Replaced the separate public `Condition<T>` and `Projection<TSource,TResult>` types with one `Expr<TSource,TResult>` abstraction.
- Added `Expr<TSource>.Create(...)` with inferred result types and `Expr<TSource,TResult>.Create(...)` for explicitly typed expressions.
- Boolean-valued expressions now support fluent `.And(...)`, `.Or(...)`, and `.Not()`; removed the `&`, `|`, `!`, `&&` and `||` operators.
- Added mutable `PredicateBuilder<T>` with `Create`, `And/Or/Not` and snapshot-producing `Build(bool balanced = true)`. Uses an internal composition AST with default-on associative balancing (adapted from PR #15). Removed the Boolean `Start/True/False` factory members and starter sentinel from `Expr<T>`. Constant predicates now use `Expr<T>.Create(_ => true/false)` directly; `PredicateBuilder<T>` has no `True/False` factories.
- Unified forward composition and structural adaptation. `IExpr<TSource, out TResult>` supports Boolean combinators and `Then` directly; member-initializer merging and mapping moved into extensions with lazily allocated, weak-keyed per-expression mapping caches.
- Renamed the condition/projection LINQ extension classes to predicate/selector names (including EF Core async predicate extensions) and their named arguments. Public LINQ method names and behavior are unchanged.
- Updated LINQ, EF Core, QuerySyntax, docs, examples and tests for the new API; no legacy wrapper compatibility is provided. Mapping to existing objects requires a reference-type result; unsupported shapes continue to fail descriptively.


## 1.2.0

- Added the optional `Raffinert.Expressions.EntityFrameworkCore` package for .NET 10 and EF Core/Relational >= 10.0.11 and < 11.0.0.
- Added composable-condition async overloads for Any, All, Count, LongCount, First, FirstOrDefault, Single, SingleOrDefault, Last and LastOrDefault, with cancellation support and no registration requirement.
- Added opt-in `UseRaffinertExpressions()` expansion for conditions, projections, nested invocations, typed interfaces and Raffinert delegate callbacks in ordinary EF LINQ queries.
- Supports native EF parameterization and caching, current captured values, computed operands, `EF.Parameter`, `EF.Constant` and `EF.MultipleParameters`.
- Supports stable closed wrappers and scalar parameters in EF compiled queries. Runtime captures in compiled wrapper bodies and Raffinert invocation expansion in precompiled queries are unsupported.
- Follows native `ToQueryString()` behavior, which can include parameter values even with sensitive-data logging disabled.
- Added SQLite and real Windows SQL Server LocalDB integration coverage and isolated package consumers on Windows and Linux.
- Updated Core and QuerySyntax package versions together to 1.2.0; their provider-independent APIs and target frameworks are unchanged.


## Raffinert.Expressions.QuerySyntax 1.1.0 - 2026-10-05

- Bumped the satellite package alongside `Raffinert.Expressions` so the packaged dependency points to the 1.1.0 core release. The query-syntax API is unchanged.

## 1.1.0 - 2026-10-05

- Added `Condition<T>.Start()` for dynamic condition chains without a Boolean seed in the first composed expression. Empty chains return `false` by default or `true` with `defaultWhenEmpty: true`.
- Added unit and EF Core SQLite coverage for starter conditions.

## Raffinert.Expressions.QuerySyntax 1.0.3 - 2026-08-25

- Added the opt-in `AsRaffinertQuery()` facade for expanding reusable conditions and projections throughout C# LINQ query syntax without replacing the underlying provider.
- Added full query-expression-pattern support, including multiple `from` clauses, joins, group joins, ordering, grouping, continuations, and explicit range types.
- Added provider-independent `ToListAsync` and `ToArrayAsync` forwarding on `netstandard2.1`.
- Added query-syntax unit tests and EF Core SQLite translation and async tests.

## 1.0.3 - 2026-08-25

- Added the internal expression-expansion seam used by `Raffinert.Expressions.QuerySyntax` while keeping the core package public API focused on expression composition and LINQ method-style extensions.
- Kept the core package on `netstandard2.0` with no new runtime dependency.
- Added queryable and enumerable composable-expression overloads for condition terminals, ordering, grouping, and flattening.
- Added unit coverage for the full extension surface and EF Core SQLite coverage for expression expansion and translation.

## 1.0.1 - 2026-08-24

- Added `Projection<TSource>.Create(...)` for inferring projection result types from the expression, including anonymous types.
- Updated unit and EF Core integration coverage to use the inferred projection factory.

## 1.0.0 - 2026-08-18

- Aggregated reusable condition and projection APIs in `Raffinert.Expressions`.
- Renamed `Spec<T>` and `Proj<TIn,TOut>` to `Condition<T>` and `Projection<TSource,TResult>`.
- Renamed `Expr<TIn,TOut>` to `Expr<TSource,TResult>` and clarified the internal expression-expansion contract.
- Added a shared expression expansion engine and canonical `Invoke` composition API.
- Added mixed `Condition`/`Projection` composition and typed `Then` composition.
- Added a single canonical `Invoke` API, shared `InvokeOrDefault` null/default lifting, LINQ extensions, method-group expansion, and debugger views.
- Removed the legacy `IsSatisfiedBy`, `Map`, and `MapIfNotNull` aliases in favor of the canonical methods.
- Changed constant `Condition<T>.True` and `Condition<T>.False` factories into cached static properties.
- Added deterministic binding conflict policies and safer map-to-existing behavior.
- Added direct structural source adaptation for conditions and source/result adaptation for projections.
- Added `MapToExisting` clear-and-refill semantics for mutable collections, collection-initializer bindings, null/empty handling, missing writable collections, and aliased source/destination collections.
- Kept replacement behavior for arrays, writable `IEnumerable<T>` members, and known read-only collection wrappers.
- Added unit and EF Core SQLite integration coverage.
