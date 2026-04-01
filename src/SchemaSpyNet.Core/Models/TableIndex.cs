namespace SchemaSpyNet.Core.Models;

public class TableIndex
{
    public string Name { get; set; } = string.Empty;
    public Table Table { get; set; } = null!;
    public bool IsUnique { get; set; }
    public bool IsPrimaryKey { get; set; }
    public List<IndexColumn> Columns { get; } = new();
}

public class IndexColumn
{
    public TableColumn Column { get; set; } = null!;
    public bool IsDescending { get; set; }
}
