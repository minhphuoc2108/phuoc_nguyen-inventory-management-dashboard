using Microsoft.Data.Sqlite;

namespace InventoryDashboard.Infrastructure.Persistence;

public static class SqliteFailureDetector
{
    public static bool IsBusy(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqliteException { SqliteErrorCode: 5 or 6 })
            {
                return true;
            }
        }

        return false;
    }
}
