namespace SchemaSpyNet.Core.Models;

public class Anomaly
{
    public string Description { get; set; } = string.Empty;
    public AnomalySeverity Severity { get; set; }
    public List<TableColumn> AffectedColumns { get; } = new();
}

public enum AnomalySeverity
{
    Info,
    Warning,
    Error
}
