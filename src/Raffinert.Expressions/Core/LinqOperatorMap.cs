using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Raffinert.Expressions;

/// <summary>Maps this library's LINQ operators that accept IExpr to the standard ones that accept lambdas.</summary>
internal static class LinqOperatorMap
{
    // Keyed by open generic method, so the cache is bounded by the number of overloads.
    private static readonly ConcurrentDictionary<MethodInfo, MethodInfo> StandardOperators = new();

    public static bool IsExprOperator(MethodInfo method) =>
        method.IsStatic && method.IsPublic && GetStandardType(method.DeclaringType) != null;

    public static MethodInfo GetStandardOperator(MethodInfo method) =>
        StandardOperators
            .GetOrAdd(method.GetGenericMethodDefinition(), _ => Find(method))
            .MakeGenericMethod(method.GetGenericArguments());

    private static Type? GetStandardType(Type? type) =>
        type == typeof(PredicateEnumerableExtensions) || type == typeof(SelectorEnumerableExtensions)
            ? typeof(Enumerable)
            : type == typeof(PredicateQueryableExtensions) || type == typeof(SelectorQueryableExtensions)
                ? typeof(Queryable)
                : null;

    private static MethodInfo Find(MethodInfo method)
    {
        var standardType = GetStandardType(method.DeclaringType)!;
        var typeArguments = method.GetGenericArguments();
        var expected = method.GetParameters()
            .Select((parameter, index) => index == 0
                ? parameter.ParameterType
                : GetLambdaType(parameter.ParameterType, standardType == typeof(Queryable)))
            .ToArray();

        // Exact parameter types keep apart overloads such as
        // FirstOrDefault(source, predicate) and FirstOrDefault(source, defaultValue).
        return standardType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(candidate =>
                candidate.Name == method.Name &&
                candidate.IsGenericMethodDefinition &&
                candidate.GetGenericArguments().Length == typeArguments.Length &&
                candidate.MakeGenericMethod(typeArguments).GetParameters()
                    .Select(parameter => parameter.ParameterType).SequenceEqual(expected));
    }

    private static Type GetLambdaType(Type expressionType, bool quoted)
    {
        var delegateType = typeof(Func<,>).MakeGenericType(expressionType.GetGenericArguments());
        return quoted ? typeof(Expression<>).MakeGenericType(delegateType) : delegateType;
    }
}
