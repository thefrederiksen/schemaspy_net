namespace SchemaSpyNet.Core.Models;

public class ForeignKeyConstraint
{
    public string Name { get; set; } = string.Empty;
    public Table ParentTable { get; set; } = null!;
    public Table ChildTable { get; set; } = null!;
    public List<ColumnPair> ColumnPairs { get; } = new();
    public string? DeleteRule { get; set; }
    public string? UpdateRule { get; set; }
    public bool IsImplied { get; set; }
}

public class ColumnPair
{
    public TableColumn ParentColumn { get; set; } = null!;
    public TableColumn ChildColumn { get; set; } = null!;
}
