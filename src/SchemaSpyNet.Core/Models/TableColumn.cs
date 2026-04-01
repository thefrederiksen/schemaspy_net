namespace SchemaSpyNet.Core.Models;

public class TableColumn
{
    public string Name { get; set; } = string.Empty;
    public Table Table { get; set; } = null!;
    public string TypeName { get; set; } = string.Empty;
    public int? Length { get; set; }
    public int? Precision { get; set; }
    public int? Scale { get; set; }
    public bool IsNullable { get; set; }
    public bool IsAutoIncrement { get; set; }
    public bool IsPrimaryKey { get; set; }
    public string? DefaultValue { get; set; }
    public string? Comment { get; set; }
    public int OrdinalPosition { get; set; }

    public List<ForeignKeyConstraint> ParentConstraints { get; } = new();
    public List<ForeignKeyConstraint> ChildConstraints { get; } = new();

    public bool IsForeignKey => ParentConstraints.Count > 0;

    public string ShortTypeName
    {
        get
        {
            if (Length.HasValue && Length > 0)
                return $"{TypeName}({Length})";
            if (Precision.HasValue && Scale.HasValue)
                return $"{TypeName}({Precision},{Scale})";
            return TypeName;
        }
    }
}
