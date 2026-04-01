namespace SchemaSpyNet.Core.Models;

public class CheckConstraint
{
    public string Name { get; set; } = string.Empty;
    public Table Table { get; set; } = null!;
    public string Definition { get; set; } = string.Empty;
}
