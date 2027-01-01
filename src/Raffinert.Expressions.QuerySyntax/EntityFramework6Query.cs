using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Raffinert.Expressions;

// Entity Framework 6 is recognized by its contracts, so this package needs no reference to it.
internal static class EntityFramework6Query
{
    private const string AsyncEnumerableContract = "System.Data.Entity.Infrastructure.IDbAsyncEnumerable`1";

    public static bool TryGetAsyncEnumerator<T>(
        IQueryable<T> query, CancellationToken cancellationToken, [NotNullWhen(true)] out IAsyncEnumerator<T>? enumerator)
    {
        var contract = query.GetType().GetInterfaces().FirstOrDefault(type =>
            type.IsGenericType &&
            type.GetGenericTypeDefinition().FullName == AsyncEnumerableContract &&
            type.GetGenericArguments()[0] == typeof(T));
        if (contract?.GetMethod("GetAsyncEnumerator", Type.EmptyTypes) is not { } getEnumerator)
        {
            enumerator = null;
            return false;
        }

        enumerator = new AsyncEnumerator<T>(
            Bind<Func<object>>(query, getEnumerator)(), getEnumerator.ReturnType, cancellationToken);
        return true;
    }

    /// <summary>Calls a query method if the query has it; Entity Framework 6 does nothing otherwise.</summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, string name, params string[] arguments)
    {
        var method = query.GetType().GetMethod(name, arguments.Select(_ => typeof(string)).ToArray());
        if (method == null || !typeof(IQueryable<T>).IsAssignableFrom(method.ReturnType)) return query;

        return arguments.Length == 0
            ? Bind<Func<IQueryable<T>>>(query, method)()
            : Bind<Func<string, IQueryable<T>>>(query, method)(arguments[0]);
    }

    // Unlike MethodInfo.Invoke, a delegate does not wrap the exceptions of the provider.
    private static TDelegate Bind<TDelegate>(object target, MethodInfo method) where TDelegate : Delegate =>
        (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), target, method);

    private sealed class AsyncEnumerator<T>(object source, Type contract, CancellationToken cancellationToken)
        : IAsyncEnumerator<T>
    {
        private readonly Func<T> _current = Bind<Func<T>>(source, contract.GetProperty("Current")!.GetMethod!);
        private readonly Func<CancellationToken, Task<bool>> _moveNext =
            Bind<Func<CancellationToken, Task<bool>>>(source, contract.GetInterfaces()
                .Select(type => type.GetMethod("MoveNextAsync")).First(method => method != null)!);

        public T Current => _current();

        public ValueTask<bool> MoveNextAsync() => new(_moveNext(cancellationToken));

        public ValueTask DisposeAsync()
        {
            (source as IDisposable)?.Dispose();
            return default;
        }
    }
}
