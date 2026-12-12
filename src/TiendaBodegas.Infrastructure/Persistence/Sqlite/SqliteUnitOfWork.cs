using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

/// <summary>
/// SQLite implementation of <see cref="IUnitOfWork"/> using immediate write transactions on <see cref="SqliteDataContext"/>.
/// </summary>
public sealed class SqliteUnitOfWork : IUnitOfWork
{
    private readonly SqliteDataContext _context;

    /// <summary>
    /// Initializes a new instance of <see cref="SqliteUnitOfWork"/>.
    /// </summary>
    public SqliteUnitOfWork(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public void ExecuteInTransaction(Action work) => _context.ExecuteInTransaction(work);

    /// <inheritdoc />
    public T ExecuteInTransaction<T>(Func<T> work) => _context.ExecuteInTransaction(work);
}
