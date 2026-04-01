namespace SchemaSpyNet.Core.Models;

public class DatabaseMetadata
{
    public string ProductName { get; set; } = string.Empty;
    public string ProductVersion { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string DriverVersion { get; set; } = string.Empty;
    public string ConnectionUrl { get; set; } = string.Empty;
}
