namespace SchemaSpyNet.Core;

public class SchemaSpyOptions
{
    public string DatabaseType { get; set; } = "pgsql";
    public string Host { get; set; } = "localhost";
    public int? Port { get; set; }
    public string Database { get; set; } = string.Empty;
    public string? Schema { get; set; }
    public string? Catalog { get; set; }
    public string User { get; set; } = string.Empty;
    public string? Password { get; set; }
    public string? ConnectionString { get; set; }
    public string OutputDirectory { get; set; } = "./output";

    public bool GenerateHtml { get; set; } = true;
    public bool GenerateDiagrams { get; set; } = true;
    public bool GenerateXml { get; set; } = false;
    public bool DetectImpliedRelationships { get; set; } = true;
    public bool IncludeRoutines { get; set; } = true;

    public string? GraphvizPath { get; set; }
    public int MaxDiagramDepth { get; set; } = 2;
}
