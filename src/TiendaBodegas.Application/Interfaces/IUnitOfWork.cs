namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Coordinates multi-repository persistence operations inside a single atomic database transaction.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction, joining an active outer transaction if one exists.
    /// </summary>
    void ExecuteInTransaction(Action work);

    /// <summary>
    /// Executes <paramref name="work"/> inside a database transaction and returns its result,
    /// joining an active outer transaction if one exists.
    /// </summary>
    T ExecuteInTransaction<T>(Func<T> work);
}
