using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions;

internal static class SafeValueEvaluator
{
    /// <summary>
    /// Evaluates an expression that produces a wrapper, or a condition that guards one. Unlike
    /// <see cref="TryEvaluate"/>, this runs any code the expression calls, such as a factory method,
    /// provided that nothing in it depends on a lambda parameter or a provider-specific node.
    /// </summary>
    public static bool TryEvaluateClosed(Expression expression, out object? value)
    {
        if (IsDirect(expression)) return TryEvaluate(expression, out value);

        if (!ClosedExpressionChecker.IsClosed(expression))
        {
            value = null;
            return false;
        }

        try
        {
            value = Expression.Lambda<Func<object?>>(Expression.Convert(expression, typeof(object)))
                .Compile(preferInterpretation: true)();
            return true;
        }
        catch (Exception exception) when (exception is not WrapperNestingException)
        {
            throw new InvalidOperationException(
                $"Unable to evaluate '{Describe(expression)}' while expanding an expression.", exception);
        }
    }

    /// <summary>Whether nothing in the expression depends on a lambda parameter or a provider-specific node.</summary>
    public static bool IsClosed(Expression expression) => ClosedExpressionChecker.IsClosed(expression);

    /// <summary>Names an expression for diagnostics without including captured values.</summary>
    public static string Describe(Expression expression) => StripConversions(expression) switch
    {
        MemberExpression member => member.Member.Name,
        MethodCallExpression call => $"{call.Method.DeclaringType?.Name}.{call.Method.Name}(...)",
        NewExpression created => $"new {created.Type.Name}(...)",
        { } other => other.NodeType.ToString(),
        null => "null"
    };

    /// <summary>Whether reading the expression runs no user code: a constant or a chain of fields.</summary>
    public static bool IsFieldOnlyAccess(Expression? node) => node switch
    {
        null or ConstantExpression => true,
        MemberExpression { Member: FieldInfo } member => IsFieldOnlyAccess(member.Expression),
        UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } conversion =>
            IsFieldOnlyAccess(conversion.Operand),
        _ => false
    };

    /// <summary>Whether <see cref="TryEvaluate"/> supports every node without changing a value.</summary>
    public static bool IsDirect(Expression? expression) => expression switch
    {
        ConstantExpression or DefaultExpression => true,
        MemberExpression member => member.Expression == null || IsDirect(member.Expression),
        NewExpression created => created.Arguments.All(IsDirect),
        UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } conversion =>
            IsDirect(conversion.Operand) &&
            (conversion.Type.IsAssignableFrom(conversion.Operand.Type) ||
             conversion.NodeType != ExpressionType.TypeAs && conversion.Method == null &&
             !conversion.Type.IsValueType && !conversion.Operand.Type.IsValueType),
        _ => false
    };

    public static bool TryEvaluate(Expression? expression, out object? value)
    {
        expression = StripConversions(expression);

        switch (expression)
        {
            case null:
                value = null;
                return false;

            case ConstantExpression constant:
                value = constant.Value;
                return true;

            case DefaultExpression @default:
                value = @default.Type.IsValueType ? Activator.CreateInstance(@default.Type) : null;
                return true;

            case MemberExpression member:
                return TryEvaluateMember(member, out value);

            case NewExpression created:
                return TryEvaluateNew(created, out value);

            default:
                value = null;
                return false;
        }
    }

    private static bool TryEvaluateMember(MemberExpression expression, out object? value)
    {
        object? instance = null;
        if (expression.Expression != null && !TryEvaluate(expression.Expression, out instance))
        {
            value = null;
            return false;
        }

        try
        {
            switch (expression.Member)
            {
                case FieldInfo field:
                    value = field.GetValue(instance);
                    return true;
                case PropertyInfo property when property.GetIndexParameters().Length == 0 && property.GetMethod != null:
                    value = property.GetValue(instance, null);
                    return true;
                default:
                    value = null;
                    return false;
            }
        }
        catch (TargetInvocationException exception) when (exception.InnerException is WrapperNestingException nesting)
        {
            throw new WrapperNestingException(nesting.Message);
        }
        catch (TargetInvocationException exception)
        {
            throw new InvalidOperationException(
                $"Unable to read closure member '{expression.Member.DeclaringType?.FullName}.{expression.Member.Name}' while expanding an expression.",
                exception.InnerException ?? exception);
        }
    }

    private static bool TryEvaluateNew(NewExpression expression, out object? value)
    {
        var arguments = new object?[expression.Arguments.Count];
        for (var index = 0; index < arguments.Length; index++)
        {
            if (!TryEvaluate(expression.Arguments[index], out arguments[index]))
            {
                value = null;
                return false;
            }
        }

        try
        {
            value = expression.Constructor != null
                ? expression.Constructor.Invoke(arguments)
                : Activator.CreateInstance(expression.Type);
            return true;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is WrapperNestingException nesting)
        {
            throw new WrapperNestingException(nesting.Message);
        }
        catch (TargetInvocationException exception)
        {
            throw new InvalidOperationException(
                $"Unable to construct expression instance of type '{expression.Type.FullName}' while expanding an invocation marker.",
                exception.InnerException ?? exception);
        }
    }

    private static Expression? StripConversions(Expression? expression)
    {
        while (expression is UnaryExpression unary &&
               (unary.NodeType == ExpressionType.Convert ||
                unary.NodeType == ExpressionType.ConvertChecked ||
                unary.NodeType == ExpressionType.TypeAs))
        {
            expression = unary.Operand;
        }

        return expression;
    }

    private sealed class ClosedExpressionChecker : ExpressionVisitor
    {
        private readonly HashSet<ParameterExpression> _bound = [];
        private bool _closed = true;

        public static bool IsClosed(Expression expression)
        {
            var checker = new ClosedExpressionChecker();
            checker.Visit(expression);
            return checker._closed;
        }

        public override Expression? Visit(Expression? node)
        {
            // Extension nodes, such as EF Core query parameters, have a value only inside their provider.
            if (node is { NodeType: ExpressionType.Extension }) _closed = false;
            return _closed ? base.Visit(node) : node;
        }

        protected override Expression VisitLambda<T>(Expression<T> node)
        {
            _bound.UnionWith(node.Parameters);
            return base.VisitLambda(node);
        }

        protected override Expression VisitBlock(BlockExpression node)
        {
            _bound.UnionWith(node.Variables);
            return base.VisitBlock(node);
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            _closed &= _bound.Contains(node);
            return node;
        }
    }
}

/// <summary>Stops the expansion of a wrapper that keeps creating further wrappers.</summary>
internal sealed class WrapperNestingException(string message) : InvalidOperationException(message);
