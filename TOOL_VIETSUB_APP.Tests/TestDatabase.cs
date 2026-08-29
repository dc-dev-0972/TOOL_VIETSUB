using System.Data.Common;

namespace TOOL_VIETSUB_APP.Tests;

internal static class TestDatabase
{
    private const string ConnectionVariable = "TOOL_VIETSUB_TEST_CONNECTION_STRING";
    private const string OptInVariable = "TOOL_VIETSUB_ALLOW_SQL_TESTS";

    public static bool IsConfigured => TryResolveConnectionString(out _, out _);

    public static string ConnectionString
    {
        get
        {
            if (TryResolveConnectionString(out var connectionString, out var error))
            {
                return connectionString;
            }

            throw new InvalidOperationException(error);
        }
    }

    public static string SkipReason => TryResolveConnectionString(out _, out var error)
        ? string.Empty
        : error;

    private static bool TryResolveConnectionString(
        out string connectionString,
        out string error)
    {
        connectionString = Environment.GetEnvironmentVariable(ConnectionVariable)?.Trim()
            ?? string.Empty;
        if (!string.Equals(
                Environment.GetEnvironmentVariable(OptInVariable),
                "1",
                StringComparison.Ordinal))
        {
            error = $"SQL tests are disabled. Set {OptInVariable}=1 only for an isolated test database.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            error = $"Set {ConnectionVariable} to an isolated SQL Server test database.";
            return false;
        }

        try
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
            var databaseName = ReadDatabaseName(builder);
            if (string.IsNullOrWhiteSpace(databaseName)
                || !databaseName.Contains("TEST", StringComparison.OrdinalIgnoreCase))
            {
                error = "SQL tests refuse databases whose name does not contain TEST.";
                return false;
            }
        }
        catch (ArgumentException exception)
        {
            error = $"The SQL test connection string is invalid: {exception.Message}";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string? ReadDatabaseName(DbConnectionStringBuilder builder)
    {
        foreach (var key in new[] { "Initial Catalog", "Database" })
        {
            if (builder.TryGetValue(key, out var value))
            {
                return Convert.ToString(value);
            }
        }

        return null;
    }
}
