namespace SchemaSpyNet.Output.Xml;

using System.Xml;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

public class XmlProducer : IOutputProducer
{
    public async Task ProduceAsync(DatabaseSchema schema, string outputDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var xmlPath = Path.Combine(outputDirectory, "schema.xml");

        var settings = new XmlWriterSettings
        {
            Async = true,
            Indent = true,
            IndentChars = "  "
        };

        await using var stream = File.Create(xmlPath);
        await using var writer = XmlWriter.Create(stream, settings);

        await writer.WriteStartDocumentAsync();
        await writer.WriteStartElementAsync(null, "database", null);
        writer.WriteAttributeString("name", schema.Name);
        if (schema.Schema != null) writer.WriteAttributeString("schema", schema.Schema);
        if (schema.Catalog != null) writer.WriteAttributeString("catalog", schema.Catalog);

        WriteMetadata(writer, schema.Metadata);
        WriteTables(writer, schema.Tables.Values.OrderBy(t => t.Name));
        WriteViews(writer, schema.Views.Values.OrderBy(v => v.Name));
        WriteRoutines(writer, schema.Routines.OrderBy(r => r.Name));
        WriteImpliedRelationships(writer, schema.ImpliedConstraints);

        await writer.WriteEndElementAsync(); // database
        await writer.WriteEndDocumentAsync();
        await writer.FlushAsync();
    }

    private static void WriteMetadata(XmlWriter writer, DatabaseMetadata metadata)
    {
        writer.WriteStartElement("metadata");
        writer.WriteElementString("productName", metadata.ProductName);
        writer.WriteElementString("productVersion", metadata.ProductVersion);
        writer.WriteElementString("driverName", metadata.DriverName);
        writer.WriteElementString("driverVersion", metadata.DriverVersion);
        writer.WriteEndElement();
    }

    private static void WriteTables(XmlWriter writer, IEnumerable<Table> tables)
    {
        writer.WriteStartElement("tables");

        foreach (var table in tables)
        {
            writer.WriteStartElement("table");
            writer.WriteAttributeString("name", table.Name);
            if (table.Schema != null) writer.WriteAttributeString("schema", table.Schema);
            if (table.Comment != null) writer.WriteAttributeString("comment", table.Comment);
            if (table.RowCount.HasValue) writer.WriteAttributeString("numRows", table.RowCount.Value.ToString());

            WriteColumns(writer, table.Columns);
            WritePrimaryKey(writer, table.PrimaryKeyColumns);
            WriteIndexes(writer, table.Indexes);
            WriteForeignKeys(writer, "foreignKeys", table.ForeignKeys);
            WriteCheckConstraints(writer, table.CheckConstraints);

            writer.WriteEndElement(); // table
        }

        writer.WriteEndElement(); // tables
    }

    private static void WriteViews(XmlWriter writer, IEnumerable<View> views)
    {
        writer.WriteStartElement("views");

        foreach (var view in views)
        {
            writer.WriteStartElement("view");
            writer.WriteAttributeString("name", view.Name);
            if (view.Schema != null) writer.WriteAttributeString("schema", view.Schema);
            if (view.Comment != null) writer.WriteAttributeString("comment", view.Comment);

            if (view.ViewDefinition != null)
            {
                writer.WriteElementString("definition", view.ViewDefinition);
            }

            WriteColumns(writer, view.Columns);
            writer.WriteEndElement(); // view
        }

        writer.WriteEndElement(); // views
    }

    private static void WriteColumns(XmlWriter writer, List<TableColumn> columns)
    {
        writer.WriteStartElement("columns");

        foreach (var col in columns.OrderBy(c => c.OrdinalPosition))
        {
            writer.WriteStartElement("column");
            writer.WriteAttributeString("name", col.Name);
            writer.WriteAttributeString("type", col.TypeName);
            writer.WriteAttributeString("size", col.ShortTypeName);
            writer.WriteAttributeString("nullable", col.IsNullable.ToString().ToLowerInvariant());

            if (col.IsPrimaryKey) writer.WriteAttributeString("primaryKey", "true");
            if (col.IsAutoIncrement) writer.WriteAttributeString("autoIncrement", "true");
            if (col.IsForeignKey) writer.WriteAttributeString("foreignKey", "true");
            if (col.DefaultValue != null) writer.WriteAttributeString("default", col.DefaultValue);
            if (col.Comment != null) writer.WriteAttributeString("comment", col.Comment);

            writer.WriteEndElement(); // column
        }

        writer.WriteEndElement(); // columns
    }

    private static void WritePrimaryKey(XmlWriter writer, List<TableColumn> pkColumns)
    {
        if (pkColumns.Count == 0) return;

        writer.WriteStartElement("primaryKey");
        foreach (var col in pkColumns)
        {
            writer.WriteElementString("column", col.Name);
        }
        writer.WriteEndElement();
    }

    private static void WriteIndexes(XmlWriter writer, List<TableIndex> indexes)
    {
        if (indexes.Count == 0) return;

        writer.WriteStartElement("indexes");
        foreach (var idx in indexes)
        {
            writer.WriteStartElement("index");
            writer.WriteAttributeString("name", idx.Name);
            writer.WriteAttributeString("unique", idx.IsUnique.ToString().ToLowerInvariant());
            writer.WriteAttributeString("primaryKey", idx.IsPrimaryKey.ToString().ToLowerInvariant());

            foreach (var col in idx.Columns)
            {
                writer.WriteStartElement("column");
                writer.WriteAttributeString("name", col.Column.Name);
                writer.WriteAttributeString("descending", col.IsDescending.ToString().ToLowerInvariant());
                writer.WriteEndElement();
            }

            writer.WriteEndElement(); // index
        }
        writer.WriteEndElement(); // indexes
    }

    private static void WriteForeignKeys(XmlWriter writer, string elementName, List<ForeignKeyConstraint> foreignKeys)
    {
        if (foreignKeys.Count == 0) return;

        writer.WriteStartElement(elementName);
        foreach (var fk in foreignKeys)
        {
            writer.WriteStartElement("foreignKey");
            writer.WriteAttributeString("name", fk.Name);
            writer.WriteAttributeString("parentTable", fk.ParentTable.Name);
            writer.WriteAttributeString("childTable", fk.ChildTable.Name);
            if (fk.DeleteRule != null) writer.WriteAttributeString("deleteRule", fk.DeleteRule);
            if (fk.UpdateRule != null) writer.WriteAttributeString("updateRule", fk.UpdateRule);

            foreach (var pair in fk.ColumnPairs)
            {
                writer.WriteStartElement("columnPair");
                writer.WriteAttributeString("parentColumn", pair.ParentColumn.Name);
                writer.WriteAttributeString("childColumn", pair.ChildColumn.Name);
                writer.WriteEndElement();
            }

            writer.WriteEndElement(); // foreignKey
        }
        writer.WriteEndElement();
    }

    private static void WriteCheckConstraints(XmlWriter writer, List<CheckConstraint> constraints)
    {
        if (constraints.Count == 0) return;

        writer.WriteStartElement("checkConstraints");
        foreach (var cc in constraints)
        {
            writer.WriteStartElement("checkConstraint");
            writer.WriteAttributeString("name", cc.Name);
            writer.WriteString(cc.Definition);
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static void WriteRoutines(XmlWriter writer, IEnumerable<Routine> routines)
    {
        writer.WriteStartElement("routines");

        foreach (var routine in routines)
        {
            writer.WriteStartElement("routine");
            writer.WriteAttributeString("name", routine.Name);
            if (routine.Schema != null) writer.WriteAttributeString("schema", routine.Schema);
            writer.WriteAttributeString("type", routine.Type.ToString().ToLowerInvariant());
            if (routine.ReturnType != null) writer.WriteAttributeString("returnType", routine.ReturnType);
            if (routine.Comment != null) writer.WriteAttributeString("comment", routine.Comment);

            if (routine.Definition != null)
            {
                writer.WriteElementString("definition", routine.Definition);
            }

            if (routine.Parameters.Count > 0)
            {
                writer.WriteStartElement("parameters");
                foreach (var param in routine.Parameters.OrderBy(p => p.OrdinalPosition))
                {
                    writer.WriteStartElement("parameter");
                    writer.WriteAttributeString("name", param.Name);
                    writer.WriteAttributeString("type", param.TypeName);
                    writer.WriteAttributeString("direction", param.Direction.ToString().ToLowerInvariant());
                    writer.WriteEndElement();
                }
                writer.WriteEndElement(); // parameters
            }

            writer.WriteEndElement(); // routine
        }

        writer.WriteEndElement(); // routines
    }

    private static void WriteImpliedRelationships(XmlWriter writer, List<ForeignKeyConstraint> implied)
    {
        if (implied.Count == 0) return;
        WriteForeignKeys(writer, "impliedRelationships", implied);
    }
}
