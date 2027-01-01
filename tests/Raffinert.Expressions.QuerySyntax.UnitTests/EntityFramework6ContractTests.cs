using System.Collections;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Linq.Expressions;

namespace Raffinert.Expressions.QuerySyntax.UnitTests;

/// <summary>Entity Framework 6 behavior that depends only on its contracts, without a database.</summary>
public class EntityFramework6ContractTests
{
    [Fact]
    public async Task AsynchronousEnumerationUsesTheEntityFramework6Contract()
    {
        var source = new Ef6Query<string>(new[] { "a", "b" }.AsQueryable());
        using var cancellation = new CancellationTokenSource();

        Assert.Equal(["a", "b"], await source.AsRaffinertQuery().ToListAsync(cancellation.Token));
        Assert.Equal(["a", "b"], await source.AsRaffinertQuery().ToArrayAsync());
        Assert.Equal([cancellation.Token, default], source.Tokens.Distinct());
        Assert.Equal(2, source.Disposed);
    }

    [Fact]
    public async Task ProviderFailureIsNotWrapped()
    {
        var query = new Ef6Query<string>(new[] { "a" }.AsQueryable()) { Failure = new TimeoutException() }.AsRaffinertQuery();

        await Assert.ThrowsAsync<TimeoutException>(() => query.ToListAsync());
    }

    [Fact]
    public void IncludeAndNoTrackingReachTheUnderlyingQuery()
    {
        var source = new Ef6Query<string>(new[] { "a" }.AsQueryable());
        var query = source.AsRaffinertQuery();

        var result = query.Include(text => text.Length).Include("Path").AsNoTracking();

        Assert.IsType<RaffinertQueryable<string>>(result, exactMatch: false);
        Assert.Equal(["Include(Length)", "Include(Path)", "AsNoTracking()"], source.Calls);
    }

    [Fact]
    public void OrderedQueryForwardsInclude()
    {
        var source = new Ef6Query<string>(new[] { "b", "a" }.AsQueryable());
        IQueryable<string> ordered = from text in source.AsRaffinertQuery() orderby text select text;

        Assert.IsType<RaffinertOrderedQueryable<string>>(ordered, exactMatch: false);
        Assert.Equal(["a", "b"], ordered.Include("Path"));
        Assert.Equal(["Include(Path)"], source.Calls);
    }

    [Fact]
    public void OtherProvidersIgnoreIncludeAsBefore()
    {
        var query = new[] { "a" }.AsQueryable().AsRaffinertQuery();

        Assert.Equal(["a"], query.Include("Path").AsNoTracking());
    }

    // Like DbQuery<T>: Include and AsNoTracking are public, asynchronous enumeration is explicit,
    // and every query that the provider creates has the same type.
    private sealed class Ef6Query<T>(IQueryable<T> inner) : IOrderedQueryable<T>, IDbAsyncEnumerable<T>, IQueryProvider
    {
        public List<string> Calls { get; init; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public int Disposed { get; private set; }
        public Exception? Failure { get; init; }

        public Type ElementType => inner.ElementType;
        public Expression Expression => inner.Expression;
        public IQueryProvider Provider => this;
        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public Ef6Query<T> Include(string path) => Record($"Include({path})");
        public Ef6Query<T> AsNoTracking() => Record("AsNoTracking()");

        private Ef6Query<T> Record(string call)
        {
            Calls.Add(call);
            return this;
        }

        public IQueryable CreateQuery(Expression expression) => inner.Provider.CreateQuery(expression);
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
            new Ef6Query<TElement>(inner.Provider.CreateQuery<TElement>(expression)) { Calls = Calls };
        public object? Execute(Expression expression) => inner.Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => inner.Provider.Execute<TResult>(expression);

        IDbAsyncEnumerator IDbAsyncEnumerable.GetAsyncEnumerator() => new Enumerator(this, GetEnumerator());
        IDbAsyncEnumerator<T> IDbAsyncEnumerable<T>.GetAsyncEnumerator() => new Enumerator(this, GetEnumerator());

        private sealed class Enumerator(Ef6Query<T> query, IEnumerator<T> rows) : IDbAsyncEnumerator<T>
        {
            public T Current => rows.Current;
            object? IDbAsyncEnumerator.Current => Current;
            public void Dispose() => query.Disposed++;

            public Task<bool> MoveNextAsync(CancellationToken cancellationToken)
            {
                query.Tokens.Add(cancellationToken);
                return query.Failure == null ? Task.FromResult(rows.MoveNext()) : Task.FromException<bool>(query.Failure);
            }
        }
    }
}
