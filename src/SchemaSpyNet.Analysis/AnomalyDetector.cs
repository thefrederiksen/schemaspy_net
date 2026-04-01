namespace SchemaSpyNet.Analysis;

using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

public class AnomalyDetector : ISchemaAnalyzer
{
    public void Analyze(DatabaseSchema schema)
    {
        DetectAnomalies(schema);
    }

    public List<Anomaly> DetectAnomalies(DatabaseSchema schema)
    {
        var anomalies = new List<Anomaly>();

        DetectTablesWithoutPrimaryKeys(schema, anomalies);
        DetectTablesWithoutIndexes(schema, anomalies);
        DetectNullableColumnsInUniqueIndexes(schema, anomalies);
        DetectSingleColumnTables(schema, anomalies);
        DetectColumnsWithDefaultNull(schema, anomalies);

        return anomalies;
    }

    private void DetectTablesWithoutPrimaryKeys(DatabaseSchema schema, List<Anomaly> anomalies)
    {
        foreach (var table in schema.Tables.Values)
        {
            if (table.PrimaryKeyColumns.Count == 0)
            {
                anomalies.Add(new Anomaly
                {
                    Description = $"Table '{table.FullName}' has no primary key",
                    Severity = AnomalySeverity.Warning
                });
            }
        }
    }

    private void DetectTablesWithoutIndexes(DatabaseSchema schema, List<Anomaly> anomalies)
    {
        foreach (var table in schema.Tables.Values)
        {
            if (table.Indexes.Count == 0 && (table.RowCount ?? 0) > 0)
            {
                anomalies.Add(new Anomaly
                {
                    Description = $"Table '{table.FullName}' has no indexes",
                    Severity = AnomalySeverity.Info
                });
            }
        }
    }

    private void DetectNullableColumnsInUniqueIndexes(DatabaseSchema schema, List<Anomaly> anomalies)
    {
        foreach (var table in schema.Tables.Values)
        {
            foreach (var index in table.Indexes.Where(i => i.IsUnique))
            {
                var nullableCols = index.Columns.Where(c => c.Column.IsNullable).ToList();
                foreach (var col in nullableCols)
                {
                    var anomaly = new Anomaly
                    {
                        Description = $"Column '{col.Column.Name}' in unique index '{index.Name}' on table '{table.FullName}' is nullable",
                        Severity = AnomalySeverity.Warning
                    };
                    anomaly.AffectedColumns.Add(col.Column);
                    anomalies.Add(anomaly);
                }
            }
        }
    }

    private void DetectSingleColumnTables(DatabaseSchema schema, List<Anomaly> anomalies)
    {
        foreach (var table in schema.Tables.Values)
        {
            if (table.Columns.Count == 1)
            {
                anomalies.Add(new Anomaly
                {
                    Description = $"Table '{table.FullName}' has only one column",
                    Severity = AnomalySeverity.Info
                });
            }
        }
    }

    private void DetectColumnsWithDefaultNull(DatabaseSchema schema, List<Anomaly> anomalies)
    {
        foreach (var table in schema.Tables.Values)
        {
            foreach (var col in table.Columns)
            {
                if (!col.IsNullable && col.DefaultValue == null && !col.IsPrimaryKey && !col.IsAutoIncrement)
                {
                    // Not-null column with no default and not a PK - potential insert issues
                }
            }
        }
    }
}
