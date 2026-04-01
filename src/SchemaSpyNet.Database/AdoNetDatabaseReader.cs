namespace SchemaSpyNet.Database;

using System.Data;
using System.Data.Common;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

using ForeignKeyConstraint = SchemaSpyNet.Core.Models.ForeignKeyConstraint;

public class AdoNetDatabaseReader : IDatabaseReader, IDisposable
{
    private readonly DbConnection _connection;
    private readonly SchemaSpyOptions _options;

    public AdoNetDatabaseReader(DbConnection connection, SchemaSpyOptions options)
    {
        _connection = connection;
        _options = options;
    }

    private bool IsSqlite => _connection is Microsoft.Data.Sqlite.SqliteConnection;

    public async Task<DatabaseSchema> ReadSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (_connection.State != ConnectionState.Open)
            await _connection.OpenAsync(cancellationToken);

        var schema = new DatabaseSchema
        {
            Name = _options.Database,
            Schema = _options.Schema,
            Catalog = _options.Catalog
        };

        ReadMetadata(schema);
        await ReadTablesAsync(schema, cancellationToken);
        await ReadViewsAsync(schema, cancellationToken);
        await ReadColumnsAsync(schema, cancellationToken);
        await ReadPrimaryKeysAsync(schema, cancellationToken);
        await ReadIndexesAsync(schema, cancellationToken);
        await ReadForeignKeysAsync(schema, cancellationToken);

        if (_options.IncludeRoutines)
            await ReadRoutinesAsync(schema, cancellationToken);

        await ReadRowCountsAsync(schema, cancellationToken);

        return schema;
    }

    private void ReadMetadata(DatabaseSchema schema)
    {
        schema.Metadata = new DatabaseMetadata
        {
            ProductName = _connection.DataSource ?? string.Empty,
            ProductVersion = _connection.ServerVersion ?? string.Empty,
            ConnectionUrl = _connection.ConnectionString
        };
    }

    private async Task ReadTablesAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite)
        {
            await ReadTablesFromSqliteAsync(schema, ct);
            return;
        }

        var restrictions = new string?[4];
        if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
        if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

        var dt = _connection.GetSchema("Tables", restrictions);

        foreach (DataRow row in dt.Rows)
        {
            var tableType = row.GetValueOrDefault("TABLE_TYPE", "TABLE");
            if (tableType.Contains("VIEW", StringComparison.OrdinalIgnoreCase))
                continue;

            var table = new Table
            {
                Name = row["TABLE_NAME"].ToString()!,
                Schema = row.GetValueOrDefault("TABLE_SCHEMA", _options.Schema),
                Catalog = row.GetValueOrDefault("TABLE_CATALOG", _options.Catalog)
            };
            schema.Tables[table.Name] = table;
        }
    }

    private async Task ReadTablesFromSqliteAsync(DatabaseSchema schema, CancellationToken ct)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var table = new Table { Name = reader.GetString(0) };
            schema.Tables[table.Name] = table;
        }
    }

    private async Task ReadColumnsAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite)
        {
            await ReadColumnsFromSqliteAsync(schema, ct);
            return;
        }

        var restrictions = new string?[4];
        if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
        if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

        var dt = _connection.GetSchema("Columns", restrictions);

        foreach (DataRow row in dt.Rows)
        {
            var tableName = row["TABLE_NAME"].ToString()!;

            Table? targetTable = null;
            if (schema.Tables.TryGetValue(tableName, out var table))
                targetTable = table;
            else if (schema.Views.TryGetValue(tableName, out var view))
                targetTable = view;

            if (targetTable == null)
                continue;

            var column = new TableColumn
            {
                Name = row["COLUMN_NAME"].ToString()!,
                Table = targetTable,
                TypeName = row.GetValueOrDefault("DATA_TYPE", "unknown"),
                OrdinalPosition = row.GetIntOrDefault("ORDINAL_POSITION", 0),
                IsNullable = row.GetValueOrDefault("IS_NULLABLE", "YES")
                    .Equals("YES", StringComparison.OrdinalIgnoreCase),
                DefaultValue = row.GetValueOrDefault("COLUMN_DEFAULT", null),
                Length = row.GetNullableInt("CHARACTER_MAXIMUM_LENGTH"),
                Precision = row.GetNullableInt("NUMERIC_PRECISION"),
                Scale = row.GetNullableInt("NUMERIC_SCALE")
            };

            targetTable.Columns.Add(column);
        }

        SortColumns(schema);
    }

    private async Task ReadColumnsFromSqliteAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var allTables = schema.Tables.Values.Cast<Table>().Concat(schema.Views.Values).ToList();
        foreach (var table in allTables)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table.Name}\")";
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var column = new TableColumn
                {
                    Name = reader.GetString(1),
                    Table = table,
                    TypeName = reader.IsDBNull(2) ? "TEXT" : reader.GetString(2),
                    OrdinalPosition = reader.GetInt32(0),
                    IsNullable = reader.GetInt32(3) == 0, // notnull column: 0 = nullable
                    DefaultValue = reader.IsDBNull(4) ? null : reader.GetString(4),
                    IsPrimaryKey = reader.GetInt32(5) > 0
                };
                table.Columns.Add(column);

                if (column.IsPrimaryKey)
                    table.PrimaryKeyColumns.Add(column);
            }
        }

        SortColumns(schema);
    }

    private static void SortColumns(DatabaseSchema schema)
    {
        foreach (var t in schema.Tables.Values)
            t.Columns.Sort((a, b) => a.OrdinalPosition.CompareTo(b.OrdinalPosition));
        foreach (var v in schema.Views.Values)
            v.Columns.Sort((a, b) => a.OrdinalPosition.CompareTo(b.OrdinalPosition));
    }

    private async Task ReadPrimaryKeysAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite) return; // Already handled in ReadColumnsFromSqliteAsync

        try
        {
            var restrictions = new string?[4];
            if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
            if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

            var dt = _connection.GetSchema("IndexColumns", restrictions);

            // Try to identify PKs from indexes first
            var pkIndexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var indexDt = _connection.GetSchema("Indexes", restrictions);
                foreach (DataRow row in indexDt.Rows)
                {
                    if (row.GetBoolOrDefault("PRIMARY_KEY", false))
                    {
                        var indexName = row.GetValueOrDefault("INDEX_NAME", "");
                        if (!string.IsNullOrEmpty(indexName))
                            pkIndexes.Add(indexName);
                    }
                }
            }
            catch { /* Some providers don't support Indexes schema */ }

            foreach (DataRow row in dt.Rows)
            {
                var tableName = row["TABLE_NAME"].ToString()!;
                var columnName = row["COLUMN_NAME"].ToString()!;
                var indexName = row.GetValueOrDefault("INDEX_NAME", "");

                if (!schema.Tables.TryGetValue(tableName, out var table))
                    continue;

                // Check if this is a PK index
                bool isPk = pkIndexes.Contains(indexName) ||
                           indexName.Contains("pkey", StringComparison.OrdinalIgnoreCase) ||
                           indexName.Contains("PK_", StringComparison.OrdinalIgnoreCase);

                if (isPk)
                {
                    var col = table.GetColumn(columnName);
                    if (col != null)
                    {
                        col.IsPrimaryKey = true;
                        if (!table.PrimaryKeyColumns.Contains(col))
                            table.PrimaryKeyColumns.Add(col);
                    }
                }
            }
        }
        catch
        {
            // Fallback: try information_schema approach
            await ReadPrimaryKeysFromInfoSchemaAsync(schema, ct);
        }
    }

    private async Task ReadPrimaryKeysFromInfoSchemaAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var sql = @"SELECT tc.TABLE_NAME, kcu.COLUMN_NAME
                     FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
                     JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                       ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                     WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'";

        if (!string.IsNullOrEmpty(_options.Schema))
            sql += $" AND tc.TABLE_SCHEMA = '{_options.Schema}'";

        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var tableName = reader.GetString(0);
                var columnName = reader.GetString(1);

                if (schema.Tables.TryGetValue(tableName, out var table))
                {
                    var col = table.GetColumn(columnName);
                    if (col != null)
                    {
                        col.IsPrimaryKey = true;
                        if (!table.PrimaryKeyColumns.Contains(col))
                            table.PrimaryKeyColumns.Add(col);
                    }
                }
            }
        }
        catch { /* SQLite and some others don't have information_schema */ }
    }

    private async Task ReadIndexesAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite)
        {
            await ReadIndexesFromSqliteAsync(schema, ct);
            return;
        }

        try
        {
            var restrictions = new string?[4];
            if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
            if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

            var indexDt = _connection.GetSchema("Indexes", restrictions);
            var indexColDt = _connection.GetSchema("IndexColumns", restrictions);

            var indexDict = new Dictionary<(string table, string index), TableIndex>();

            foreach (DataRow row in indexDt.Rows)
            {
                var tableName = row["TABLE_NAME"].ToString()!;
                var indexName = row.GetValueOrDefault("INDEX_NAME", "");

                if (!schema.Tables.TryGetValue(tableName, out var table))
                    continue;

                var index = new TableIndex
                {
                    Name = indexName,
                    Table = table,
                    IsUnique = row.GetBoolOrDefault("UNIQUE", false),
                    IsPrimaryKey = row.GetBoolOrDefault("PRIMARY_KEY", false)
                };

                indexDict[(tableName, indexName)] = index;
                table.Indexes.Add(index);
            }

            foreach (DataRow row in indexColDt.Rows)
            {
                var tableName = row["TABLE_NAME"].ToString()!;
                var indexName = row.GetValueOrDefault("INDEX_NAME", "");
                var columnName = row["COLUMN_NAME"].ToString()!;

                if (!indexDict.TryGetValue((tableName, indexName), out var index))
                    continue;

                if (!schema.Tables.TryGetValue(tableName, out var table))
                    continue;

                var col = table.GetColumn(columnName);
                if (col != null)
                {
                    index.Columns.Add(new IndexColumn { Column = col });
                }
            }
        }
        catch { /* Some providers don't support these schemas */ }
    }

    private async Task ReadIndexesFromSqliteAsync(DatabaseSchema schema, CancellationToken ct)
    {
        foreach (var table in schema.Tables.Values)
        {
            using var listCmd = _connection.CreateCommand();
            listCmd.CommandText = $"PRAGMA index_list(\"{table.Name}\")";
            using var listReader = await listCmd.ExecuteReaderAsync(ct);

            while (await listReader.ReadAsync(ct))
            {
                var indexName = listReader.GetString(1);
                var isUnique = listReader.GetInt32(2) == 1;
                var origin = listReader.GetString(3); // "c" = CREATE INDEX, "pk" = PRIMARY KEY

                var index = new TableIndex
                {
                    Name = indexName,
                    Table = table,
                    IsUnique = isUnique,
                    IsPrimaryKey = origin == "pk"
                };

                using var infoCmd = _connection.CreateCommand();
                infoCmd.CommandText = $"PRAGMA index_info(\"{indexName}\")";
                using var infoReader = await infoCmd.ExecuteReaderAsync(ct);

                while (await infoReader.ReadAsync(ct))
                {
                    var colName = infoReader.GetString(2);
                    var col = table.GetColumn(colName);
                    if (col != null)
                    {
                        index.Columns.Add(new IndexColumn { Column = col });
                    }
                }

                table.Indexes.Add(index);
            }
        }
    }

    private async Task ReadForeignKeysAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite)
        {
            await ReadForeignKeysFromSqliteAsync(schema, ct);
            return;
        }

        try
        {
            var restrictions = new string?[4];
            if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
            if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

            var dt = _connection.GetSchema("ForeignKeys", restrictions);
            var fkDict = new Dictionary<string, ForeignKeyConstraint>(StringComparer.OrdinalIgnoreCase);

            foreach (DataRow row in dt.Rows)
            {
                var fkName = row.GetValueOrDefault("CONSTRAINT_NAME", "");
                var childTableName = row["TABLE_NAME"].ToString()!;

                if (!schema.Tables.TryGetValue(childTableName, out var childTable))
                    continue;

                if (!fkDict.ContainsKey(fkName))
                {
                    fkDict[fkName] = new ForeignKeyConstraint
                    {
                        Name = fkName,
                        ChildTable = childTable,
                        DeleteRule = row.GetValueOrDefault("DELETE_RULE", null),
                        UpdateRule = row.GetValueOrDefault("UPDATE_RULE", null)
                    };
                }
            }

            // Read FK columns to get parent table and column mappings
            await ReadForeignKeyColumnsAsync(schema, fkDict, ct);

            // Wire up the relationships
            foreach (var fk in fkDict.Values)
            {
                if (fk.ParentTable != null && fk.ColumnPairs.Count > 0)
                {
                    fk.ChildTable.ForeignKeys.Add(fk);
                    fk.ParentTable.ReferencedByKeys.Add(fk);

                    foreach (var pair in fk.ColumnPairs)
                    {
                        pair.ChildColumn.ParentConstraints.Add(fk);
                        pair.ParentColumn.ChildConstraints.Add(fk);
                    }
                }
            }
        }
        catch
        {
            await ReadForeignKeysFromInfoSchemaAsync(schema, ct);
        }
    }

    private async Task ReadForeignKeyColumnsAsync(
        DatabaseSchema schema,
        Dictionary<string, ForeignKeyConstraint> fkDict,
        CancellationToken ct)
    {
        // Try info_schema for detailed FK column mapping
        var sql = @"SELECT
                        kcu.CONSTRAINT_NAME,
                        kcu.TABLE_NAME AS CHILD_TABLE,
                        kcu.COLUMN_NAME AS CHILD_COLUMN,
                        ccu.TABLE_NAME AS PARENT_TABLE,
                        ccu.COLUMN_NAME AS PARENT_COLUMN
                     FROM INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                     JOIN INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc
                       ON kcu.CONSTRAINT_NAME = rc.CONSTRAINT_NAME
                     JOIN INFORMATION_SCHEMA.CONSTRAINT_COLUMN_USAGE ccu
                       ON rc.UNIQUE_CONSTRAINT_NAME = ccu.CONSTRAINT_NAME
                     WHERE kcu.CONSTRAINT_NAME IN ({0})";

        if (!fkDict.Any()) return;

        try
        {
            var fkNames = string.Join(",", fkDict.Keys.Select(k => $"'{k}'"));
            var formattedSql = string.Format(sql, fkNames);

            if (!string.IsNullOrEmpty(_options.Schema))
                formattedSql += $" AND kcu.TABLE_SCHEMA = '{_options.Schema}'";

            using var cmd = _connection.CreateCommand();
            cmd.CommandText = formattedSql;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var fkName = reader.GetString(0);
                var parentTableName = reader.GetString(3);
                var parentColumnName = reader.GetString(4);
                var childColumnName = reader.GetString(2);

                if (!fkDict.TryGetValue(fkName, out var fk)) continue;
                if (!schema.Tables.TryGetValue(parentTableName, out var parentTable)) continue;

                fk.ParentTable = parentTable;
                var parentCol = parentTable.GetColumn(parentColumnName);
                var childCol = fk.ChildTable.GetColumn(childColumnName);

                if (parentCol != null && childCol != null)
                {
                    fk.ColumnPairs.Add(new ColumnPair
                    {
                        ParentColumn = parentCol,
                        ChildColumn = childCol
                    });
                }
            }
        }
        catch { /* Provider may not support this query */ }
    }

    private async Task ReadForeignKeysFromInfoSchemaAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var sql = @"SELECT
                        rc.CONSTRAINT_NAME,
                        kcu.TABLE_NAME AS CHILD_TABLE,
                        kcu.COLUMN_NAME AS CHILD_COLUMN,
                        ccu.TABLE_NAME AS PARENT_TABLE,
                        ccu.COLUMN_NAME AS PARENT_COLUMN,
                        rc.DELETE_RULE,
                        rc.UPDATE_RULE
                     FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc
                     JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu
                       ON rc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                     JOIN INFORMATION_SCHEMA.CONSTRAINT_COLUMN_USAGE ccu
                       ON rc.UNIQUE_CONSTRAINT_NAME = ccu.CONSTRAINT_NAME";

        if (!string.IsNullOrEmpty(_options.Schema))
            sql += $" WHERE kcu.TABLE_SCHEMA = '{_options.Schema}'";

        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            using var reader = await cmd.ExecuteReaderAsync(ct);

            var fkDict = new Dictionary<string, ForeignKeyConstraint>(StringComparer.OrdinalIgnoreCase);

            while (await reader.ReadAsync(ct))
            {
                var fkName = reader.GetString(0);
                var childTableName = reader.GetString(1);
                var childColumnName = reader.GetString(2);
                var parentTableName = reader.GetString(3);
                var parentColumnName = reader.GetString(4);

                if (!schema.Tables.TryGetValue(childTableName, out var childTable)) continue;
                if (!schema.Tables.TryGetValue(parentTableName, out var parentTable)) continue;

                if (!fkDict.TryGetValue(fkName, out var fk))
                {
                    fk = new ForeignKeyConstraint
                    {
                        Name = fkName,
                        ChildTable = childTable,
                        ParentTable = parentTable,
                        DeleteRule = reader.IsDBNull(5) ? null : reader.GetString(5),
                        UpdateRule = reader.IsDBNull(6) ? null : reader.GetString(6)
                    };
                    fkDict[fkName] = fk;
                }

                var parentCol = parentTable.GetColumn(parentColumnName);
                var childCol = childTable.GetColumn(childColumnName);

                if (parentCol != null && childCol != null)
                {
                    fk.ColumnPairs.Add(new ColumnPair
                    {
                        ParentColumn = parentCol,
                        ChildColumn = childCol
                    });
                }
            }

            foreach (var fk in fkDict.Values)
            {
                fk.ChildTable.ForeignKeys.Add(fk);
                fk.ParentTable.ReferencedByKeys.Add(fk);

                foreach (var pair in fk.ColumnPairs)
                {
                    pair.ChildColumn.ParentConstraints.Add(fk);
                    pair.ParentColumn.ChildConstraints.Add(fk);
                }
            }
        }
        catch { /* SQLite doesn't have information_schema */ }
    }

    private async Task ReadForeignKeysFromSqliteAsync(DatabaseSchema schema, CancellationToken ct)
    {
        foreach (var table in schema.Tables.Values)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_key_list(\"{table.Name}\")";
            using var reader = await cmd.ExecuteReaderAsync(ct);

            var fkDict = new Dictionary<int, ForeignKeyConstraint>();

            while (await reader.ReadAsync(ct))
            {
                var fkId = reader.GetInt32(0);
                var parentTableName = reader.GetString(2);
                var childColumnName = reader.GetString(3);
                var parentColumnName = reader.GetString(4);

                if (!schema.Tables.TryGetValue(parentTableName, out var parentTable))
                    continue;

                if (!fkDict.TryGetValue(fkId, out var fk))
                {
                    fk = new ForeignKeyConstraint
                    {
                        Name = $"fk_{table.Name}_{fkId}",
                        ChildTable = table,
                        ParentTable = parentTable,
                        UpdateRule = reader.IsDBNull(5) ? null : reader.GetString(5),
                        DeleteRule = reader.IsDBNull(6) ? null : reader.GetString(6)
                    };
                    fkDict[fkId] = fk;
                }

                var parentCol = parentTable.GetColumn(parentColumnName);
                var childCol = table.GetColumn(childColumnName);

                if (parentCol != null && childCol != null)
                {
                    fk.ColumnPairs.Add(new ColumnPair
                    {
                        ParentColumn = parentCol,
                        ChildColumn = childCol
                    });
                }
            }

            foreach (var fk in fkDict.Values)
            {
                if (fk.ColumnPairs.Count > 0)
                {
                    table.ForeignKeys.Add(fk);
                    fk.ParentTable.ReferencedByKeys.Add(fk);

                    foreach (var pair in fk.ColumnPairs)
                    {
                        pair.ChildColumn.ParentConstraints.Add(fk);
                        pair.ParentColumn.ChildConstraints.Add(fk);
                    }
                }
            }
        }
    }

    private async Task ReadViewsAsync(DatabaseSchema schema, CancellationToken ct)
    {
        if (IsSqlite)
        {
            await ReadViewsFromSqliteAsync(schema, ct);
            return;
        }

        try
        {
            var restrictions = new string?[4];
            if (!string.IsNullOrEmpty(_options.Catalog)) restrictions[0] = _options.Catalog;
            if (!string.IsNullOrEmpty(_options.Schema)) restrictions[1] = _options.Schema;

            var dt = _connection.GetSchema("Tables", restrictions);

            foreach (DataRow row in dt.Rows)
            {
                var tableType = row.GetValueOrDefault("TABLE_TYPE", "TABLE");
                if (!tableType.Contains("VIEW", StringComparison.OrdinalIgnoreCase))
                    continue;

                var view = new View
                {
                    Name = row["TABLE_NAME"].ToString()!,
                    Schema = row.GetValueOrDefault("TABLE_SCHEMA", _options.Schema),
                    Catalog = row.GetValueOrDefault("TABLE_CATALOG", _options.Catalog)
                };
                schema.Views[view.Name] = view;
            }

            // Try to read view definitions
            await ReadViewDefinitionsAsync(schema, ct);
        }
        catch { /* Views may not be available */ }
    }

    private async Task ReadViewsFromSqliteAsync(DatabaseSchema schema, CancellationToken ct)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type='view' ORDER BY name";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var view = new View
            {
                Name = reader.GetString(0),
                ViewDefinition = reader.IsDBNull(1) ? null : reader.GetString(1)
            };
            schema.Views[view.Name] = view;
        }
    }

    private async Task ReadViewDefinitionsAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var sql = "SELECT TABLE_NAME, VIEW_DEFINITION FROM INFORMATION_SCHEMA.VIEWS";
        if (!string.IsNullOrEmpty(_options.Schema))
            sql += $" WHERE TABLE_SCHEMA = '{_options.Schema}'";

        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var viewName = reader.GetString(0);
                if (schema.Views.TryGetValue(viewName, out var view))
                {
                    view.ViewDefinition = reader.IsDBNull(1) ? null : reader.GetString(1);
                }
            }
        }
        catch { }
    }

    private async Task ReadRoutinesAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var sql = @"SELECT ROUTINE_NAME, ROUTINE_SCHEMA, ROUTINE_TYPE, ROUTINE_DEFINITION,
                           DATA_TYPE AS RETURN_TYPE
                    FROM INFORMATION_SCHEMA.ROUTINES";
        if (!string.IsNullOrEmpty(_options.Schema))
            sql += $" WHERE ROUTINE_SCHEMA = '{_options.Schema}'";

        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var routine = new Routine
                {
                    Name = reader.GetString(0),
                    Schema = reader.IsDBNull(1) ? null : reader.GetString(1),
                    Type = reader.GetString(2).Equals("FUNCTION", StringComparison.OrdinalIgnoreCase)
                        ? RoutineType.Function : RoutineType.Procedure,
                    Definition = reader.IsDBNull(3) ? null : reader.GetString(3),
                    ReturnType = reader.IsDBNull(4) ? null : reader.GetString(4)
                };
                schema.Routines.Add(routine);
            }

            await ReadRoutineParametersAsync(schema, ct);
        }
        catch { /* Not all databases support INFORMATION_SCHEMA.ROUTINES */ }
    }

    private async Task ReadRoutineParametersAsync(DatabaseSchema schema, CancellationToken ct)
    {
        var sql = @"SELECT SPECIFIC_NAME, PARAMETER_NAME, DATA_TYPE, PARAMETER_MODE, ORDINAL_POSITION
                    FROM INFORMATION_SCHEMA.PARAMETERS";
        if (!string.IsNullOrEmpty(_options.Schema))
            sql += $" WHERE SPECIFIC_SCHEMA = '{_options.Schema}'";

        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var routineName = reader.GetString(0);
                var routine = schema.Routines.FirstOrDefault(r => r.Name == routineName);
                if (routine == null) continue;

                var paramName = reader.IsDBNull(1) ? "" : reader.GetString(1);
                var param = new RoutineParameter
                {
                    Name = paramName,
                    TypeName = reader.IsDBNull(2) ? "unknown" : reader.GetString(2),
                    Direction = ParseDirection(reader.IsDBNull(3) ? "IN" : reader.GetString(3)),
                    OrdinalPosition = reader.IsDBNull(4) ? 0 : reader.GetInt32(4)
                };
                routine.Parameters.Add(param);
            }
        }
        catch { }
    }

    private static Core.Models.ParameterDirection ParseDirection(string mode) => mode.ToUpperInvariant() switch
    {
        "OUT" => Core.Models.ParameterDirection.Out,
        "INOUT" => Core.Models.ParameterDirection.InOut,
        "RETURN" => Core.Models.ParameterDirection.Return,
        _ => Core.Models.ParameterDirection.In
    };

    private async Task ReadRowCountsAsync(DatabaseSchema schema, CancellationToken ct)
    {
        foreach (var table in schema.Tables.Values)
        {
            try
            {
                using var cmd = _connection.CreateCommand();
                var fullName = !string.IsNullOrEmpty(table.Schema)
                    ? $"\"{table.Schema}\".\"{table.Name}\""
                    : $"\"{table.Name}\"";
                cmd.CommandText = $"SELECT COUNT(*) FROM {fullName}";
                var result = await cmd.ExecuteScalarAsync(ct);
                table.RowCount = Convert.ToInt64(result);
            }
            catch
            {
                table.RowCount = null;
            }
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
