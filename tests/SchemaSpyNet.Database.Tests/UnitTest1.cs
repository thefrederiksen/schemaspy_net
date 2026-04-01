using SchemaSpyNet.Core;
using SchemaSpyNet.Database;

namespace SchemaSpyNet.Database.Tests;

public class DatabaseReaderFactoryTests
{
    [Theory]
    [InlineData("pgsql")]
    [InlineData("postgresql")]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    [InlineData("mssql")]
    [InlineData("sqlserver")]
    [InlineData("sqlite")]
    public void Create_SupportedTypes_ReturnsReader(string dbType)
    {
        var options = new SchemaSpyOptions
        {
            DatabaseType = dbType,
            Host = "localhost",
            Database = dbType == "sqlite" ? ":memory:" : "test",
            User = "user",
            Password = "pass"
        };

        var reader = DatabaseReaderFactory.Create(options);
        Assert.NotNull(reader);
        Assert.IsType<AdoNetDatabaseReader>(reader);
    }

    [Fact]
    public void Create_UnsupportedType_Throws()
    {
        var options = new SchemaSpyOptions
        {
            DatabaseType = "oracle",
            Database = "test"
        };

        Assert.Throws<ArgumentException>(() => DatabaseReaderFactory.Create(options));
    }

    [Fact]
    public void Create_WithConnectionString_UsesConnectionString()
    {
        var options = new SchemaSpyOptions
        {
            DatabaseType = "sqlite",
            ConnectionString = "Data Source=:memory:",
            Database = "ignored"
        };

        var reader = DatabaseReaderFactory.Create(options);
        Assert.NotNull(reader);
    }
}

public class SqliteIntegrationTests
{
    [Fact]
    public async Task ReadSchema_EmptyDatabase_ReturnsEmptySchema()
    {
        var options = new SchemaSpyOptions
        {
            DatabaseType = "sqlite",
            Database = ":memory:",
            IncludeRoutines = false
        };

        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        Assert.NotNull(schema);
        Assert.Empty(schema.Tables);
        Assert.Empty(schema.Views);
    }

    [Fact]
    public async Task ReadSchema_WithTables_ReadsTables()
    {
        var dbPath = Path.GetTempFileName();
        try
        {
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE categories (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        name TEXT NOT NULL
                    );
                    CREATE TABLE products (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        name TEXT NOT NULL,
                        price REAL,
                        category_id INTEGER,
                        FOREIGN KEY (category_id) REFERENCES categories(id)
                    );
                    INSERT INTO categories (name) VALUES ('Electronics');
                    INSERT INTO products (name, price, category_id) VALUES ('Phone', 999.99, 1);
                ";
                await cmd.ExecuteNonQueryAsync();
            }

            var options = new SchemaSpyOptions
            {
                DatabaseType = "sqlite",
                Database = dbPath,
                IncludeRoutines = false
            };

            using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
            var schema = await reader.ReadSchemaAsync();

            Assert.Equal(2, schema.Tables.Count);
            Assert.True(schema.Tables.ContainsKey("categories"));
            Assert.True(schema.Tables.ContainsKey("products"));

            var categories = schema.Tables["categories"];
            Assert.Equal(2, categories.Columns.Count);
            Assert.Equal(1, categories.RowCount);

            var products = schema.Tables["products"];
            Assert.Equal(4, products.Columns.Count);
            Assert.Equal(1, products.RowCount);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task ReadSchema_WithViews_ReadsViews()
    {
        var dbPath = Path.GetTempFileName();
        try
        {
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE users (id INTEGER PRIMARY KEY, name TEXT);
                    CREATE VIEW active_users AS SELECT * FROM users;
                ";
                await cmd.ExecuteNonQueryAsync();
            }

            var options = new SchemaSpyOptions
            {
                DatabaseType = "sqlite",
                Database = dbPath,
                IncludeRoutines = false
            };

            using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
            var schema = await reader.ReadSchemaAsync();

            Assert.Single(schema.Tables);
            Assert.Single(schema.Views);
            Assert.True(schema.Views.ContainsKey("active_users"));
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public async Task ReadSchema_WithIndexes_ReadsIndexes()
    {
        var dbPath = Path.GetTempFileName();
        try
        {
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE users (id INTEGER PRIMARY KEY, email TEXT NOT NULL, name TEXT);
                    CREATE UNIQUE INDEX idx_users_email ON users(email);
                    CREATE INDEX idx_users_name ON users(name);
                ";
                await cmd.ExecuteNonQueryAsync();
            }

            var options = new SchemaSpyOptions
            {
                DatabaseType = "sqlite",
                Database = dbPath,
                IncludeRoutines = false
            };

            using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
            var schema = await reader.ReadSchemaAsync();

            var users = schema.Tables["users"];
            Assert.True(users.Indexes.Count >= 2);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }
}
