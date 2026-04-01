namespace SchemaSpyNet.Database;

using System.Data;

internal static class DataRowExtensions
{
    public static string GetValueOrDefault(this DataRow row, string columnName, string? defaultValue)
    {
        if (!row.Table.Columns.Contains(columnName) || row.IsNull(columnName))
            return defaultValue ?? string.Empty;
        return row[columnName]?.ToString() ?? defaultValue ?? string.Empty;
    }

    public static int GetIntOrDefault(this DataRow row, string columnName, int defaultValue)
    {
        if (!row.Table.Columns.Contains(columnName) || row.IsNull(columnName))
            return defaultValue;
        return Convert.ToInt32(row[columnName]);
    }

    public static int? GetNullableInt(this DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName) || row.IsNull(columnName))
            return null;
        return Convert.ToInt32(row[columnName]);
    }

    public static bool GetBoolOrDefault(this DataRow row, string columnName, bool defaultValue)
    {
        if (!row.Table.Columns.Contains(columnName) || row.IsNull(columnName))
            return defaultValue;
        var val = row[columnName];
        if (val is bool b) return b;
        return Convert.ToBoolean(val);
    }
}
