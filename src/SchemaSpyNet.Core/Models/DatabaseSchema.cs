namespace SchemaSpyNet.Core.Models;

public class DatabaseSchema
{
    public string Name { get; set; } = string.Empty;
    public string? Catalog { get; set; }
    public string? Schema { get; set; }
    public string? Description { get; set; }
    public DatabaseMetadata Metadata { get; set; } = new();
    public Dictionary<string, Table> Tables { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, View> Views { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Routine> Routines { get; } = new();
    public List<ForeignKeyConstraint> ImpliedConstraints { get; } = new();

    public IEnumerable<Table> GetTablesWithRelationships() =>
        Tables.Values.Where(t => t.ForeignKeys.Count > 0 || t.ReferencedByKeys.Count > 0);

    public IEnumerable<Table> GetOrphanTables() =>
        Tables.Values.Where(t => t.ForeignKeys.Count == 0 && t.ReferencedByKeys.Count == 0);
}
