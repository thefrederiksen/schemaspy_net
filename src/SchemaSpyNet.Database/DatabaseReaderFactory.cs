namespace SchemaSpyNet.Database;

using System.Data.Common;
using SchemaSpyNet.Core;

public static class DatabaseReaderFactory
{
    public static IDatabaseReader Create(SchemaSpyOptions options)
    {
        var connection = CreateConnection(options);
        return new AdoNetDatabaseReader(connection, options);
    }

    private static DbConnection CreateConnection(SchemaSpyOptions options)
    {
        if (!string.IsNullOrEmpty(options.ConnectionString))
        {
            return CreateConnectionFromType(options.DatabaseType, options.ConnectionString);
        }

        var connectionString = BuildConnectionString(options);
        return CreateConnectionFromType(options.DatabaseType, connectionString);
    }

    private static DbConnection CreateConnectionFromType(string databaseType, string connectionString)
    {
        return databaseType.ToLowerInvariant() switch
        {
            "pgsql" or "postgresql" or "postgres" => new Npgsql.NpgsqlConnection(connectionString),
            "mysql" or "mariadb" => new MySqlConnector.MySqlConnection(connectionString),
            "mssql" or "sqlserver" => new Microsoft.Data.SqlClient.SqlConnection(connectionString),
            "sqlite" => new Microsoft.Data.Sqlite.SqliteConnection(connectionString),
            _ => throw new ArgumentException($"Unsupported database type: {databaseType}. Supported: pgsql, mysql, mssql, sqlite")
        };
    }

    private static string BuildConnectionString(SchemaSpyOptions options)
    {
        return options.DatabaseType.ToLowerInvariant() switch
        {
            "pgsql" or "postgresql" or "postgres" =>
                $"Host={options.Host};Port={options.Port ?? 5432};Database={options.Database};Username={options.User};Password={options.Password}",
            "mysql" or "mariadb" =>
                $"Server={options.Host};Port={options.Port ?? 3306};Database={options.Database};User={options.User};Password={options.Password}",
            "mssql" or "sqlserver" =>
                $"Server={options.Host}{(options.Port.HasValue ? $",{options.Port}" : "")};Database={options.Database};User Id={options.User};Password={options.Password};TrustServerCertificate=True",
            "sqlite" =>
                $"Data Source={options.Database}",
            _ => throw new ArgumentException($"Unsupported database type: {options.DatabaseType}")
        };
    }
}
