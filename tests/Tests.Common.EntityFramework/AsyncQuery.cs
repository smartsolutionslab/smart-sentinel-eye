using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;

namespace SmartSentinelEye.Tests.Common.EntityFramework;

/// <summary>
/// Makes EF Core's async operators (<c>ToListAsync</c>, <c>CountAsync</c>) work on a collection in memory, so a
/// query handler runs without a <c>DbContext</c>. LINQ to Objects answers the query: whether EF can translate it
/// to SQL stays unproven.
/// </summary>
public static class AsyncQuery
{
    public static IQueryable<T> Over<T>(IEnumerable<T> items) => new TestAsyncEnumerable<T>(items);
}

internal sealed class TestAsyncEnumerable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
{
    public TestAsyncEnumerable(IEnumerable<T> items)
        : base(items) { }

    // Not evaluated here: an ordered result then stays ordered, and a ThenBy can follow an OrderBy.
    public TestAsyncEnumerable(Expression expression)
        : base(expression) { }

    IAsyncEnumerator<T> IAsyncEnumerable<T>.GetAsyncEnumerator(CancellationToken cancellationToken) =>
        new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());

    IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
}

internal sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
{
    public T Current => inner.Current;

    public ValueTask DisposeAsync()
    {
        inner.Dispose();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> MoveNextAsync() => new(inner.MoveNext());
}

internal sealed class TestAsyncQueryProvider<TEntity>(IQueryProvider inner) : IAsyncQueryProvider
{
    public IQueryable CreateQuery(Expression expression) =>
        new TestAsyncEnumerable<TEntity>(expression);

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
        new TestAsyncEnumerable<TElement>(expression);

    public object? Execute(Expression expression) => inner.Execute(expression);

    public TResult Execute<TResult>(Expression expression) => inner.Execute<TResult>(expression);

    // EF asks for a Task<TSource>; LINQ to Objects has the plain result.
    public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
    {
        var result = inner.Execute(expression);

        return (TResult)typeof(Task)
            .GetMethod(nameof(Task.FromResult))!
            .MakeGenericMethod(typeof(TResult).GetGenericArguments()[0])
            .Invoke(null, [result])!;
    }
}
