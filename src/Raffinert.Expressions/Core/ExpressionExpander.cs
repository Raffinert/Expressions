using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions;

internal static class ExpressionExpander
{
    private const int MaxCreatedWrapperDepth = 64;

    // A factory, constructor or getter returns a new wrapper on every call, so the identity-based
    // cycle check cannot see that it refers to itself. The depth is kept per thread because
    // composing wrappers can start another expansion inside the current one.
    [ThreadStatic] private static int _createdWrapperDepth;

    public static Expression<TDelegate> Expand<TDelegate>(Expression<TDelegate> expression)
        where TDelegate : Delegate
        => (Expression<TDelegate>)Expand((Expression)expression);

    /// <summary>
    /// Expands an expression that is only evaluated in memory. Calls of an expression known only at run time,
    /// such as a parameter, stay: the compiled delegate makes them itself.
    /// </summary>
    public static Expression<TDelegate> ExpandForCompilation<TDelegate>(Expression<TDelegate> expression)
        where TDelegate : Delegate
    {
        var stack = new HashSet<object>(ReferenceIdentityComparer.Instance);
        return (Expression<TDelegate>)new Visitor(stack, keepRuntimeCalls: true).Visit(expression)!;
    }

    internal static Expression Expand(Expression expression)
    {
        if (expression == null) throw new ArgumentNullException(nameof(expression));

        var stack = new HashSet<object>(ReferenceIdentityComparer.Instance);
        return new Visitor(stack).Visit(expression)!;
    }

    public static Expression<TDelegate> Expand<TDelegate>(
        IExpressionExpansionSource owner,
        Expression<TDelegate> expression)
        where TDelegate : Delegate
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        if (expression == null) throw new ArgumentNullException(nameof(expression));

        var stack = new HashSet<object>(ReferenceIdentityComparer.Instance) { owner };
        return (Expression<TDelegate>)new Visitor(stack).Visit(expression)!;
    }

    private sealed class Visitor(HashSet<object> expansionStack, bool keepRuntimeCalls = false) : ExpressionVisitor
    {
        private static readonly object Unresolved = new();
        private readonly List<StaticCall> _staticCalls = [];
        private bool _keepRuntimeCalls = keepRuntimeCalls;

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (!IsInvocationMarker(node))
            {
                if (LinqOperatorMap.IsExprOperator(node.Method) &&
                    TryExpandOrKeep(node.Arguments.Skip(1), () => ExpandExprOperator(node), out var standardCall))
                    return standardCall;

                // Resolve delegate-typed arguments to preserve callback expansion.
                if (node.Arguments.Any(argument => typeof(Delegate).IsAssignableFrom(argument.Type)))
                    return node.Update(Visit(node.Object), node.Arguments.Select(VisitDelegateOperand));
                return base.VisitMethodCall(node);
            }

            return ExpandMarker(node);
        }

        protected override Expression VisitLambda<T>(Expression<T> node)
        {
            // Like C#, let a lambda return a narrower reference type without a Convert node:
            // providers reject an upcast around a collection selector's body.
            if (node.Body is MethodCallExpression call && IsInvocationMarker(call))
                return node.Update(ExpandMarker(call, lambdaReturnType: node.ReturnType), node.Parameters);

            return base.VisitLambda(node);
        }

        // The condition that ends a recursive factory, such as depth < 3, is evaluated together with
        // the factory call it guards: expanding the dead branch as well would never end.
        protected override Expression VisitConditional(ConditionalExpression node)
        {
            if (!CreatedWrapperFinder.Contains(node.IfTrue, node.IfFalse) ||
                !SafeValueEvaluator.TryEvaluateClosed(node.Test, out var test))
                return base.VisitConditional(node);

            var branch = Visit((bool)test! ? node.IfTrue : node.IfFalse)!;
            return branch.Type == node.Type ? branch : Expression.Convert(branch, node.Type);
        }

        // Counts the nesting of wrappers that are created during expansion.
        private static TResult WithCreatedWrapper<TResult>(IEnumerable<Expression> targets, Func<TResult> expand)
        {
            if (targets.All(SafeValueEvaluator.IsFieldOnlyAccess)) return expand();

            if (_createdWrapperDepth == MaxCreatedWrapperDepth)
            {
                throw new WrapperNestingException(
                    $"Expanding an expression created more than {MaxCreatedWrapperDepth} nested expression instances. " +
                    "A factory method, constructor or property probably refers to itself without an end. " +
                    "To limit the recursion, guard the nested call with a conditional expression that does not depend on the row, " +
                    "such as 'depth < 3 ? ... : null'.");
            }

            _createdWrapperDepth++;
            try
            {
                return expand();
            }
            finally
            {
                _createdWrapperDepth--;
            }
        }

        // Calls that also work when the expression is evaluated in memory stay as they are if their
        // wrapper cannot be resolved or never stops creating further wrappers.
        private static bool TryExpandOrKeep<TExpression>(
            IEnumerable<Expression> targets, Func<TExpression?> expand, out TExpression expanded)
            where TExpression : Expression
        {
            // Only the outermost call gives up: trying again at every level would take exponential time.
            var outermost = _createdWrapperDepth == 0;
            try
            {
                expanded = WithCreatedWrapper(targets, expand)!;
                return expanded != null;
            }
            catch (WrapperNestingException) when (outermost)
            {
                expanded = null!;
                return false;
            }
        }

        // source.Any(wrapper) becomes source.Any(x => ...), which providers can translate.
        private Expression? ExpandExprOperator(MethodCallExpression node)
        {
            var wrappers = new IExpr[node.Arguments.Count - 1];
            for (var i = 0; i < wrappers.Length; i++)
            {
                if (!SafeValueEvaluator.TryEvaluateClosed(node.Arguments[i + 1], out var value) ||
                    value is not IExpr wrapper || expansionStack.Contains(wrapper))
                    return null;
                wrappers[i] = wrapper;
            }

            var method = LinqOperatorMap.GetStandardOperator(node.Method);
            var parameters = method.GetParameters();
            var arguments = new Expression[node.Arguments.Count];
            arguments[0] = Visit(node.Arguments[0])!;
            for (var i = 0; i < wrappers.Length; i++)
            {
                var type = parameters[i + 1].ParameterType;
                var quoted = typeof(LambdaExpression).IsAssignableFrom(type);
                var lambda = ExprAdapter.AdaptToDelegate(
                    ExpandNested(wrappers[i]), quoted ? type.GetGenericArguments()[0] : type);
                arguments[i + 1] = quoted ? Expression.Quote(lambda) : lambda;
            }

            return Expression.Call(method, arguments);
        }

        private Expression ExpandMarker(MethodCallExpression node, Type? lambdaReturnType = null)
        {
            var targets = GetMarkerTargets(node);
            if (_keepRuntimeCalls && !targets.All(SafeValueEvaluator.IsClosed))
                return node.Update(Visit(node.Object), node.Arguments.Select(VisitDelegateOperand));

            return WithCreatedWrapper(targets, () => IsStaticMarker(node.Method)
                ? ExpandStaticMarker(node, lambdaReturnType)
                : ExpandMarkerCore(node, lambdaReturnType));
        }

        // Expr.Invoke(rule, x, y) calls an ordinary lambda that has no wrapper and no cache.
        private Expression ExpandStaticMarker(MethodCallExpression node, Type? lambdaReturnType)
        {
            var lambda = ResolveLambda(node.Arguments[0]);
            var arguments = new Dictionary<ParameterExpression, Expression>();
            var calledArguments = new List<object>();
            for (var i = 0; i < lambda.Parameters.Count; i++)
            {
                var parameter = lambda.Parameters[i];
                var argument = IsCallable(parameter.Type)
                    ? ResolveCallableArgument(node.Arguments[i + 1], calledArguments)
                    : Visit(node.Arguments[i + 1])!;
                arguments.Add(parameter, argument.Type == parameter.Type
                    ? argument
                    : Expression.Convert(argument, parameter.Type));
            }

            EnterStaticCall(new StaticCall(lambda, calledArguments));
            try
            {
                // The arguments are substituted first because one of them can be an expression that the body calls.
                return FinishInvocation(new InvocationArgumentBinder(arguments).Visit(lambda.Body)!, node, lambdaReturnType);
            }
            finally
            {
                _staticCalls.RemoveAt(_staticCalls.Count - 1);
            }
        }

        // An expression can take another one and call it, so meeting the same lambda again is a cycle
        // only if it received the same expressions. Arguments that differ every time are limited by depth.
        private void EnterStaticCall(StaticCall call)
        {
            var sameLambda = _staticCalls.Where(active => active.Lambda == call.Lambda).ToList();
            if (sameLambda.Any(active => active.CalledArguments.SequenceEqual(call.CalledArguments, ReferenceIdentityComparer.Instance)))
                throw new InvalidOperationException("Expression composition cycle detected: an expression passed to 'Expr.Invoke' calls itself.");

            if (sameLambda.Count == MaxCreatedWrapperDepth)
            {
                throw new WrapperNestingException(
                    $"An expression passed to 'Expr.Invoke' called itself more than {MaxCreatedWrapperDepth} times, each time with other expressions as arguments. " +
                    "It probably refers to itself without an end.");
            }

            _staticCalls.Add(call);
        }

        private static bool IsCallable(Type type) =>
            typeof(LambdaExpression).IsAssignableFrom(type) || typeof(IExpr).IsAssignableFrom(type);

        // The value is resolved here, so that a factory runs once however often the argument is called.
        // The body of a lambda written in place is expanded where it is called: only then are its arguments known.
        private Expression ResolveCallableArgument(Expression argument, List<object> calledArguments)
        {
            if (argument is UnaryExpression { NodeType: ExpressionType.Quote } inline)
            {
                calledArguments.Add(inline.Operand);
                return argument;
            }

            if (!SafeValueEvaluator.TryEvaluateClosed(argument, out var value) || value == null)
            {
                calledArguments.Add(Unresolved);
                return Visit(argument)!;
            }

            calledArguments.Add(value);
            return Expression.Constant(value, argument.Type);
        }

        private sealed class StaticCall(LambdaExpression lambda, IReadOnlyList<object> calledArguments)
        {
            public LambdaExpression Lambda { get; } = lambda;
            public IReadOnlyList<object> CalledArguments { get; } = calledArguments;
        }

        private static LambdaExpression ResolveLambda(Expression target)
        {
            // A lambda written in place may use parameters of the enclosing lambdas.
            if (target is UnaryExpression { NodeType: ExpressionType.Quote, Operand: LambdaExpression inline }) return inline;

            if (!SafeValueEvaluator.TryEvaluateClosed(target, out var value))
            {
                throw new InvalidOperationException(
                    $"Unable to resolve the expression '{SafeValueEvaluator.Describe(target)}' passed to 'Expr.Invoke'. " +
                    "It must not depend on a lambda parameter, such as the query's row, or on a value known only to the query provider.");
            }

            return value as LambdaExpression ?? throw new InvalidOperationException(
                $"The expression '{SafeValueEvaluator.Describe(target)}' passed to 'Expr.Invoke' is null. " +
                "Expansion needs an instance even if the call is in a branch that is never evaluated.");
        }

        private Expression ExpandMarkerCore(MethodCallExpression node, Type? lambdaReturnType)
        {
            if (!SafeValueEvaluator.TryEvaluateClosed(node.Object!, out var value))
            {
                throw new InvalidOperationException(
                    $"Unable to resolve expression instance for invocation marker '{node.Method.DeclaringType?.FullName}.{node.Method.Name}'. " +
                    "The instance must not depend on a lambda parameter, such as the query's row, or on a value known only to the query provider.");
            }

            if (value == null)
            {
                throw new InvalidOperationException(
                    $"The expression instance '{SafeValueEvaluator.Describe(node.Object!)}' used by invocation marker " +
                    $"'{node.Method.DeclaringType?.FullName}.{node.Method.Name}' is null. " +
                    "Expansion needs an instance even if the call is in a branch that is never evaluated.");
            }

            if (value is not IExpr expansionSource)
            {
                throw new NotSupportedException("Invocation marker target must implement IExpr.");
            }

            if (node.Arguments.Count != 1)
            {
                throw new InvalidOperationException(
                    $"Invocation marker '{node.Method.Name}' must have exactly one argument.");
            }

            var argument = Visit(node.Arguments[0])!;
            var inner = ExpandNested(expansionSource);
            if (inner.Parameters.Count != 1 ||
                !inner.Parameters[0].Type.IsAssignableFrom(argument.Type) ||
                !node.Type.IsAssignableFrom(inner.ReturnType))
            {
                throw new InvalidOperationException(
                    $"Expression instance '{value.GetType().FullName}' returned an incompatible lambda for " +
                    $"the '{node.Method.Name}' invocation marker.");
            }

            var boundArgument = inner.Parameters[0].Type == argument.Type
                ? argument
                : Expression.Convert(argument, inner.Parameters[0].Type);
            var body = new InvocationArgumentBinder(new Dictionary<ParameterExpression, Expression>
            {
                [inner.Parameters[0]] = boundArgument
            }).Visit(inner.Body)!;

            if (node.Method.Name == nameof(Expr<,>.InvokeOrDefault) && CanBeNull(argument.Type))
            {
                body = Expression.Condition(
                    Expression.Equal(argument, Expression.Default(argument.Type)),
                    Expression.Default(body.Type),
                    body);
            }

            return FinishInvocation(body, node, lambdaReturnType);
        }

        private Expression FinishInvocation(Expression body, MethodCallExpression node, Type? lambdaReturnType)
        {
            if (body.Type != node.Type &&
                (lambdaReturnType == null || !ExprAdapter.IsReferenceAssignable(lambdaReturnType, body.Type)))
                body = Expression.Convert(body, node.Type);

            return Visit(body)!;
        }

        protected override Expression VisitUnary(UnaryExpression node)
        {
            if (node.NodeType == ExpressionType.Convert &&
                node.Operand is MethodCallExpression call &&
                GetMethodGroupTarget(call) is { } target &&
                TryExpandOrKeep([target], () => ExpandMethodGroup(target, node.Type), out var lambda))
            {
                return lambda;
            }

            return base.VisitUnary(node);
        }

        protected override Expression VisitConstant(ConstantExpression node)
        {
            return TryExpandDelegate(node.Value, node.Type, out var expression) ? expression : base.VisitConstant(node);
        }

        protected override Expression VisitMember(MemberExpression node)
        {
            // A final field can still have a getter/constructor in its receiver chain.
            if (SafeValueEvaluator.IsFieldOnlyAccess(node) && typeof(Delegate).IsAssignableFrom(node.Type) &&
                SafeValueEvaluator.TryEvaluate(node, out var value) && TryExpandDelegate(value, node.Type, out var expression))
            {
                return expression;
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitInvocation(InvocationExpression node) =>
            node.Update(VisitDelegateOperand(node.Expression), Visit(node.Arguments));

        private Expression VisitDelegateOperand(Expression node)
        {
            // Opaque receiver chains must be read to identify a marker only when used as callbacks.
            // Merely carrying one leaves its evaluation to the eventual execution provider.
            if (node is MemberExpression && !SafeValueEvaluator.IsFieldOnlyAccess(node) && typeof(Delegate).IsAssignableFrom(node.Type) &&
                SafeValueEvaluator.TryEvaluate(node, out var value) && TryExpandDelegate(value, node.Type, out var expression))
                return expression;
            return Visit(node)!;
        }

        // The compiler represents wrapper.Invoke, passed as a delegate, as a CreateDelegate call.
        // The marker is identified from static types BEFORE evaluating the receiver:
        // ordinary method-group receivers may contain getters with side effects.
        private static Expression? GetMethodGroupTarget(MethodCallExpression call) =>
            call.Method.Name == nameof(Delegate.CreateDelegate) &&
            call.Arguments.Count >= 2 &&
            call.Object is ConstantExpression { Value: MethodInfo method } &&
            IsInvocationMarker(method, call.Arguments[1].Type)
                ? call.Arguments[1]
                : null;

        private LambdaExpression? ExpandMethodGroup(Expression target, Type delegateType) =>
            SafeValueEvaluator.TryEvaluateClosed(target, out var value) && value is IExpr expansionSource
                ? ExprAdapter.AdaptToDelegate(ExpandNested(expansionSource), delegateType)
                : null;

        private bool TryExpandDelegate(object? value, Type delegateType, out LambdaExpression expression)
        {
            if (value is Delegate @delegate &&
                @delegate.Target is IExpr expansionSource &&
                (IsInvocationMarker(@delegate.Method) ||
                 ImplementsInvocationMarker(@delegate.Method, expansionSource.GetType())))
            {
                expression = ExprAdapter.AdaptToDelegate(ExpandNested(expansionSource), delegateType);
                return true;
            }

            expression = null!;
            return false;
        }

        private LambdaExpression ExpandNested(IExpr expression)
        {
            // Native wrappers own their expanded-tree cache. External implementations expose
            // an expanded lambda via IExpr but still need visiting and cycle detection.
            var native = expression as IExpressionExpansionSource;
            var cached = native?.GetCachedExpandedExpression();
            if (cached != null) return cached;

            if (!expansionStack.Add(expression))
            {
                throw new InvalidOperationException(
                    $"Expression composition cycle detected while expanding '{expression.GetType().FullName}'.");
            }

            // The result is cached by the wrapper and can reach a provider, so nothing may stay unexpanded.
            var keepRuntimeCalls = _keepRuntimeCalls;
            _keepRuntimeCalls = false;
            try
            {
                var source = native is not null
                    ? native.GetExpression()
                    : expression.GetExpandedLambdaExpression();
                if (source is null)
                {
                    throw new InvalidOperationException(
                        $"Expression instance '{expression.GetType().FullName}' returned a null lambda.");
                }

                var expanded = (LambdaExpression)Visit(source)!;
                return native?.CacheExpandedExpression(expanded) ?? expanded;
            }
            finally
            {
                _keepRuntimeCalls = keepRuntimeCalls;
                expansionStack.Remove(expression);
            }
        }

        // Captured method groups can point to the concrete external implementation
        // rather than IExpr<TSource, TResult>.Invoke. Only expand methods actually
        // mapped to that interface; unrelated delegates on the same object stay intact.
        private static bool ImplementsInvocationMarker(MethodInfo method, Type implementationType)
        {
            foreach (var contract in implementationType.GetInterfaces())
            {
                if (!contract.IsGenericType ||
                    contract.GetGenericTypeDefinition() != typeof(IExpr<,>))
                    continue;

                var mapping = implementationType.GetInterfaceMap(contract);
                for (var i = 0; i < mapping.InterfaceMethods.Length; i++)
                {
                    if (IsInvocationMarker(mapping.InterfaceMethods[i]) &&
                        mapping.TargetMethods[i].GetBaseDefinition() == method.GetBaseDefinition())
                        return true;
                }
            }

            return false;
        }

        private static bool IsInvocationMarker(MethodCallExpression node) =>
            node.Object == null ? IsStaticMarker(node.Method) : IsInvocationMarker(node.Method, node.Object.Type);

        private static bool IsStaticMarker(MethodInfo method) =>
            method.DeclaringType == typeof(Expr) && method.Name == nameof(Expr.Invoke);

        // What has to be evaluated to find the called expression; a lambda written in place needs nothing.
        private static Expression[] GetMarkerTargets(MethodCallExpression node) =>
            node.Object != null ? [node.Object] :
            node.Arguments[0].NodeType == ExpressionType.Quote ? [] : [node.Arguments[0]];

        // Recognize concrete implementations without evaluating the receiver:
        // non-marker methods (including ordinary Invoke methods) must retain their
        // usual side effects and evaluation timing.
        private static bool IsInvocationMarker(MethodInfo method, Type receiverType) =>
            IsInvocationMarker(method) ||
            (!receiverType.IsInterface &&
             typeof(IExpr).IsAssignableFrom(receiverType) &&
             ImplementsInvocationMarker(method, receiverType));

        private static bool IsInvocationMarker(MethodInfo method)
        {
            var declaringType = method.DeclaringType;
            if (declaringType == null || !declaringType.IsGenericType) return false;
            var contract = declaringType.GetGenericTypeDefinition();
            return (contract == typeof(Expr<,>) || contract == typeof(IExpr<,>)) &&
                (method.Name == nameof(Expr<,>.Invoke) ||
                 method.Name == nameof(Expr<,>.InvokeOrDefault)) &&
                method == declaringType.GetMethod(method.Name);
        }

        private static bool CanBeNull(Type type)
        {
            return !type.IsValueType || Nullable.GetUnderlyingType(type) != null;
        }

        // Finds wrappers whose targets run more than getters and constructors, such as factory calls.
        private sealed class CreatedWrapperFinder : ExpressionVisitor
        {
            private bool _found;

            public static bool Contains(params Expression[] nodes)
            {
                var finder = new CreatedWrapperFinder();
                foreach (var node in nodes) finder.Visit(node);
                return finder._found;
            }

            public override Expression? Visit(Expression? node) => _found ? node : base.Visit(node);

            protected override Expression VisitMethodCall(MethodCallExpression node)
            {
                IEnumerable<Expression> targets =
                    IsInvocationMarker(node) ? GetMarkerTargets(node) :
                    LinqOperatorMap.IsExprOperator(node.Method) ? node.Arguments.Skip(1) :
                    GetMethodGroupTarget(node) is { } target ? [target] : [];
                _found = targets.Any(expression => !SafeValueEvaluator.IsDirect(expression));
                return base.VisitMethodCall(node);
            }
        }
    }
}
