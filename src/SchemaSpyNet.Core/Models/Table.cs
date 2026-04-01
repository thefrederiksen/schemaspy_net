namespace SchemaSpyNet.Core.Models;

public class Table
{
    public string Name { get; set; } = string.Empty;
    public string? Schema { get; set; }
    public string? Catalog { get; set; }
    public string? Comment { get; set; }
    public long? RowCount { get; set; }

    public List<TableColumn> Columns { get; } = new();
    public List<TableColumn> PrimaryKeyColumns { get; } = new();
    public List<ForeignKeyConstraint> ForeignKeys { get; } = new();
    public List<ForeignKeyConstraint> ReferencedByKeys { get; } = new();
    public List<TableIndex> Indexes { get; } = new();
    public List<CheckConstraint> CheckConstraints { get; } = new();

    public string FullName => Schema != null ? $"{Schema}.{Name}" : Name;

    public TableColumn? GetColumn(string name) =>
        Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public int MaxParentDepth => ForeignKeys.Count == 0 ? 0 :
        ForeignKeys.Max(fk => 1 + (fk.ParentTable?.MaxParentDepth ?? 0));

    public int MaxChildDepth => ReferencedByKeys.Count == 0 ? 0 :
        ReferencedByKeys.Max(fk => 1 + (fk.ChildTable?.MaxChildDepth ?? 0));
}
