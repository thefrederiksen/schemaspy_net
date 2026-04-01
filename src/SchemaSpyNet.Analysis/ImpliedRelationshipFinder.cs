namespace SchemaSpyNet.Analysis;

using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

public class ImpliedRelationshipFinder : ISchemaAnalyzer
{
    public void Analyze(DatabaseSchema schema)
    {
        foreach (var table in schema.Tables.Values)
        {
            foreach (var column in table.Columns)
            {
                if (column.IsForeignKey || column.IsPrimaryKey)
                    continue;

                // Pattern: column named "xxx_id" or "xxxId" might reference table "xxx"
                var candidateTableName = ExtractTableName(column.Name);
                if (candidateTableName == null) continue;

                if (schema.Tables.TryGetValue(candidateTableName, out var parentTable) &&
                    parentTable != table)
                {
                    var parentPk = parentTable.PrimaryKeyColumns.FirstOrDefault();
                    if (parentPk == null) continue;

                    // Check type compatibility
                    if (!AreTypesCompatible(column, parentPk)) continue;

                    // Check it doesn't already exist as a real FK
                    var alreadyExists = table.ForeignKeys.Any(fk =>
                        fk.ParentTable == parentTable &&
                        fk.ColumnPairs.Any(cp => cp.ChildColumn == column));
                    if (alreadyExists) continue;

                    var implied = new ForeignKeyConstraint
                    {
                        Name = $"implied_{table.Name}_{column.Name}_{parentTable.Name}",
                        ChildTable = table,
                        ParentTable = parentTable,
                        IsImplied = true
                    };
                    implied.ColumnPairs.Add(new ColumnPair
                    {
                        ChildColumn = column,
                        ParentColumn = parentPk
                    });

                    schema.ImpliedConstraints.Add(implied);
                }
            }
        }
    }

    private static string? ExtractTableName(string columnName)
    {
        // Handle "xxx_id" pattern
        if (columnName.EndsWith("_id", StringComparison.OrdinalIgnoreCase))
            return columnName[..^3];

        // Handle "xxxId" pattern (camelCase)
        if (columnName.EndsWith("Id", StringComparison.Ordinal) && columnName.Length > 2)
        {
            var name = columnName[..^2];
            // Convert camelCase to snake_case for table lookup
            return name;
        }

        return null;
    }

    private static bool AreTypesCompatible(TableColumn child, TableColumn parent)
    {
        var childType = child.TypeName.ToUpperInvariant();
        var parentType = parent.TypeName.ToUpperInvariant();

        if (childType == parentType) return true;

        // Integer family compatibility
        var intTypes = new HashSet<string> { "INT", "INTEGER", "INT4", "INT8", "BIGINT", "SMALLINT", "SERIAL", "BIGSERIAL" };
        if (intTypes.Contains(childType) && intTypes.Contains(parentType)) return true;

        // UUID/GUID compatibility
        var uuidTypes = new HashSet<string> { "UUID", "UNIQUEIDENTIFIER", "GUID" };
        if (uuidTypes.Contains(childType) && uuidTypes.Contains(parentType)) return true;

        return false;
    }
}
