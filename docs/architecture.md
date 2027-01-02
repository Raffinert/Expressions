# Architecture

## Shared expression abstraction

`IExpr<TSource,out TResult>` is the covariant public consumption contract used by the LINQ extensions.
`Expr<TSource,TResult>` is the **single public representation** for reusable predicates and value/result expressions.
It owns expansion and compiled-delegate caching. Forward composition and Boolean combinators accept the covariant `IExpr<TSource,out TResult>` contract; source/result structural adaptation remains on the concrete type, while member-initializer binding and mapping operations live in `MemberInitializationExtensions`.
`Expr.Create(...)` infers both types from an existing expression or an explicitly typed lambda; `Expr<TSource>.Create(...)` infers the result type; `Expr<TSource,TResult>.Create(...)` is explicitly typed.
Boolean composition (`And`, `Or`, `Not`) is exposed for `IExpr<TSource,bool>` through extensions.
Mapping-only caches are attached on demand through a `ConditionalWeakTable`, so ordinary predicates do not allocate mapping state. The mapping APIs require a reference-type destination; other expression-shape requirements (such as member-initializer roots for merging or result adaptation) are checked at runtime. The engine continues to use the internal `IExpressionExpansionSource` contract.

Custom semantic wrappers can inherit `Expr<TSource,TResult>` to get native expansion and compiled-delegate caching. External `IExpr<TSource,TResult>` implementations also support nested `Invoke` markers and method-group expansion through the non-generic `IExpr` expansion contract. They must supply a compatible, single-parameter lambda from `GetExpandedLambdaExpression()`; cycles are rejected. External implementations manage their own persistent caching, if needed.

Implementations of `GetExpression()` are assumed stable for the lifetime of a wrapper after its first expansion or compilation request.

`PredicateBuilder<T>` is a mutable, non-thread-safe construction helper with `Create(bool defaultWhenEmpty = false)`, `And/Or/Not` and `Build(bool balanced = true)`. It uses immutable private AST nodes and O(1) appends, then lowers once to a standalone `Expr<T,bool>` snapshot. Seed-free `Create()` omits the first Boolean seed, with an empty-chain fallback of `false` or the configured value. Use `Expr<T>.Create(_ => true/false)` for standalone constants. `Build()` by default balances only builder-owned homogeneous short-circuiting operator groups without reordering operands or crossing opaque expression leaves; `Build(balanced: false)` retains left-associative shape. Ordinary `IExpr<T,bool>.And/Or/Not` remain immutable composition methods. `Expr<T>` is now solely an expression factory, with no Boolean starter or constants.

## Invocation expansion

`ExpressionExpander` recognizes only two methods on Raffinert expression objects, `Invoke` and `InvokeOrDefault`, and the static `Expr.Invoke(expression, ...)`, which calls an ordinary lambda with one to four parameters. The static form has no wrapper: its lambda is expanded on every use, all arguments are substituted in one pass before its body is visited. Cycle detection compares the lambda together with the expressions it receives as arguments, so a reusable combinator can be nested. When `Expr.Invoke` runs in memory, calls of an expression that is known only at run time, such as a parameter, stay in the compiled delegate. `ExpressionTransforms.Expand` runs the same expansion on an ordinary expression.

Targets may be constants, captured/static field or property chains, directly constructed expression objects, or any other expression that creates a wrapper, such as `left.Or(right)` or a factory call. Resolution evaluates a target only if nothing in it depends on a lambda parameter or a provider-specific node. Once resolved, the engine expands the referenced lambda, substitutes its sole parameter with the visited call argument, and recursively visits the result. The argument runs wherever the referenced lambda uses it, which can be several times or never, so it must not have side effects. If the argument creates an object, reading a member that only stores its value is replaced with the assigned value, and the object is not created for it.

Method-group delegate nodes whose target is a Raffinert wrapper are replaced with the corresponding expanded lambda. Unrelated methods named `Invoke` or `Map` are ignored.

A reference-identity stack detects cycles and produces an `InvalidOperationException`. It cannot see a factory, constructor or getter that returns a new wrapper on every call, so the nesting of such wrappers is limited to 64. When a conditional expression guards a created wrapper and its test does not depend on a lambda parameter, the test is evaluated and only the chosen branch is expanded, which lets a recursive factory end. Recognized calls that cannot be resolved fail rather than leaking a partially expanded marker to a provider.

`LinqOperatorMap` maps the library's own LINQ operators that take an `IExpr` to their `Enumerable` or `Queryable` counterparts. When such a call appears inside an expression, its wrapper arguments are expanded to lambdas. These calls are not markers: if a wrapper cannot be resolved, is already being expanded (a recursive wrapper), or exceeds the nesting limit, the call is left unchanged, because it is still valid for in-memory evaluation.

## Parameter substitution

`ReplaceExpressionVisitor` replaces one exact expression node with an arbitrary expression. When the source is a parameter declared by a nested lambda, that lambda is treated as a scope boundary. Composition therefore preserves deliberately shadowed nested scopes.

The engine never introduces `Expression.Invoke`.

An inlined body keeps its declared result type through a `Convert` node when it becomes an operand, so operators such as reference equality keep their meaning. When it becomes the whole body of a lambda, a narrower reference type is returned as is, like the C# compiler does; EF Core does not translate a collection selector wrapped in an upcast.

## Cross-composition and `Then`

Because all semantic wrappers implement the same internal contract, nested expansion does not distinguish between conditions and projections. A Boolean output can be inserted into a member initializer, and a scalar/object projection can be inserted into a condition.

`Then` composes already-expanded typed lambdas with direct substitution; a lambda argument is wrapped and expanded first. `Expr<A,B>.Then(Expr<B,C>)` yields `Expr<A,C>`; `Expr<A,B>.Then(Expr<B, bool>)` yields `Expr<A, bool>`.

## Null-safe invocation

`InvokeOrDefault` is rewritten to `argument == default ? default(TOut) : expandedBody` for nullable inputs. It is defined on the shared expression base, so it can explicitly produce defaults such as `false` for conditions and `0` for value projections. Normal invocation has no implicit null semantics.

## Projection transformations

The public static `ExpressionTransforms` API transforms native typed lambda expressions directly. `Expr` and `IExpr` operations expand their input wrappers first, then invoke the same structural adaptation and binding merge implementation and wrap the result. The native API does not allocate temporary `Expr` instances or compile delegates, and expands invocation markers only in `Expand`; inputs of its other methods must already be suitable for structural transformation and provider translation. Its `And`, `Or`, `Not` and `Then` methods share the implementation of the wrapper operations.

`MergeBindings` normalizes member initializers and supported conditional branches into member-keyed assignments. Constructors must be compatible and parameterless. Conflicts follow the selected policy. Member identity is contextual to the constructed result: property accessors resolve interface implementations and virtual base definitions; fields and resulting accessor identities use declaration identity (declaring type, module, metadata token). Hidden members remain distinct. Direct initializers preserve whole assignment, list and nested-member bindings; conditional normalization supports assignments only. Conflict handling does not concatenate list initializers or recursively merge nested members.

`SetBinding` and `RemoveBinding` share the member-identity comparer with the merger but edit the existing initializer directly. They preserve its construction (including constructor arguments), parameter and unrelated bindings. Removal accepts readable getter-only members, while setting requires writable members. The exact typed Set overload remains preferred for ordinary lambdas; the compatible overload accepts narrower pre-built expressions using a generic assignability constraint. Set replaces in place or appends; remove omits the binding and returns the original native lambda if absent. The value expression is rebound to the existing source parameter; the native API does not expand marker calls. Conditional result construction is not normalized by these operations.

`EditBindings` collects ordered type-safe commands in `BindingEditBuilder<TSource, TResult>`. A contextual member-identity index maps original bindings to their positions; tombstones allow removal without shifting other indices, and setting a removed member appends it. The editor scans the original bindings and commands once and creates at most one final member initializer and lambda. Raw native values are rebound without expansion; fluent or explicitly supplied wrapper values are expanded. The callback is run once and later changes to a retained builder cannot change the resulting tree. SetIf/RemoveIf with a false Boolean condition don't register, validate or expand that edit; the condition selects a tree shape at composition time. An empty batch returns an existing concrete Expr before expanding the base; absent removals reuse the same Expr when the native editor returns the same tree, retaining its caches. Custom IExpr implementations still adapt to the declared Expr return type.

`Extend` shares the binding merge pipeline but selects the extension's derived construction and preserves the original inherited member identities. It requires the actual constructed extension type to inherit from or match the base projection's constructed type, and both shapes must have parameterless construction. It avoids the intermediate tree and member-name resolution of `AdaptResult().MergeBindings()`; the resulting query is an ordinary member initializer. Conflict and supported conditional-branch semantics match `MergeBindings`.

`MapToExisting` accepts member-initializer roots and supported conditional branches. Scalar assignments become destination assignments. Nested member initializers recursively update existing nested instances and create missing writable instances from the projection. Missing read-only nested instances fail with a descriptive exception.

Mutable collection assignments follow clear-and-refill semantics. Existing `ICollection<T>` and `IList` instances are preserved, cleared, and populated with the projected elements. A null projected collection clears an existing mutable collection to empty, while a missing writable collection is created. Arrays, writable members exposed only as `IEnumerable<T>`, and known read-only wrappers are replaced. Collection-initializer bindings update getter-only mutable collections. Existing elements are not matched or updated by key.

## Structural adaptation

Existing conditions and projections act as their own structural definitions. `StructuralExpressionAdapter`
rewrites parameter-rooted public property and field paths against a new source type. Projection result adaptation
reconstructs parameterless member initializers against a new result type and recursively handles nested member
initializers and null/default conditional branches. The resulting wrapper contains an ordinary typed expression;
there is no public template abstraction or runtime adaptation during query execution.

## Supported and unsupported shapes

Provider-facing expansion supports any ordinary expression nodes inside a reusable lambda. The restriction applies only to resolving the wrapper object: parameter-dependent code is not executed during expansion.

Advanced projection transforms intentionally support a smaller set:

- merge: parameterless `MemberInitExpression` and compatible conditionals;
- update existing: member initializer roots and supported conditional branches;
- result adaptation: parameterless member initializers, including nested initializers and compatible conditionals.

Unsupported shapes fail descriptively rather than being partially transformed.
