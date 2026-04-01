using SchemaSpyNet.Analysis;
using SchemaSpyNet.Core.Models;

namespace SchemaSpyNet.Analysis.Tests;

public class AnomalyDetectorTests
{
    [Fact]
    public void DetectAnomalies_TableWithoutPrimaryKey_ReturnsWarning()
    {
        var schema = new DatabaseSchema();
        var table = new Table { Name = "no_pk" };
        table.Columns.Add(new TableColumn { Name = "col1", Table = table });
        table.Columns.Add(new TableColumn { Name = "col2", Table = table });
        schema.Tables["no_pk"] = table;

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        Assert.Contains(anomalies, a => a.Description.Contains("no_pk") && a.Severity == AnomalySeverity.Warning);
    }

    [Fact]
    public void DetectAnomalies_TableWithPrimaryKey_NoWarning()
    {
        var schema = new DatabaseSchema();
        var table = new Table { Name = "has_pk" };
        var pkCol = new TableColumn { Name = "id", Table = table, IsPrimaryKey = true };
        table.Columns.Add(pkCol);
        table.PrimaryKeyColumns.Add(pkCol);
        schema.Tables["has_pk"] = table;

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        Assert.DoesNotContain(anomalies, a => a.Description.Contains("no primary key"));
    }

    [Fact]
    public void DetectAnomalies_SingleColumnTable_ReturnsInfo()
    {
        var schema = new DatabaseSchema();
        var table = new Table { Name = "single_col" };
        table.Columns.Add(new TableColumn { Name = "id", Table = table, IsPrimaryKey = true });
        table.PrimaryKeyColumns.Add(table.Columns[0]);
        schema.Tables["single_col"] = table;

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        Assert.Contains(anomalies, a => a.Description.Contains("single_col") && a.Description.Contains("one column"));
    }

    [Fact]
    public void DetectAnomalies_TableWithoutIndexes_WithRows_ReturnsInfo()
    {
        var schema = new DatabaseSchema();
        var table = new Table { Name = "no_idx", RowCount = 100 };
        table.Columns.Add(new TableColumn { Name = "col1", Table = table });
        table.Columns.Add(new TableColumn { Name = "col2", Table = table });
        schema.Tables["no_idx"] = table;

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        Assert.Contains(anomalies, a => a.Description.Contains("no_idx") && a.Description.Contains("no indexes"));
    }

    [Fact]
    public void DetectAnomalies_NullableColumnInUniqueIndex_ReturnsWarning()
    {
        var schema = new DatabaseSchema();
        var table = new Table { Name = "test" };
        var col = new TableColumn { Name = "email", Table = table, IsNullable = true };
        table.Columns.Add(col);

        var index = new TableIndex { Name = "uq_email", Table = table, IsUnique = true };
        index.Columns.Add(new IndexColumn { Column = col });
        table.Indexes.Add(index);

        schema.Tables["test"] = table;

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        Assert.Contains(anomalies, a => a.Description.Contains("email") && a.Description.Contains("nullable"));
    }
}

public class ImpliedRelationshipFinderTests
{
    [Fact]
    public void Analyze_ColumnNamedTableId_FindsImpliedRelationship()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "category" };
        var pkCol = new TableColumn { Name = "id", Table = parent, TypeName = "INTEGER", IsPrimaryKey = true };
        parent.Columns.Add(pkCol);
        parent.PrimaryKeyColumns.Add(pkCol);
        schema.Tables["category"] = parent;

        var child = new Table { Name = "product" };
        var fkCol = new TableColumn { Name = "category_id", Table = child, TypeName = "INTEGER" };
        child.Columns.Add(fkCol);
        schema.Tables["product"] = child;

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        Assert.Single(schema.ImpliedConstraints);
        var implied = schema.ImpliedConstraints[0];
        Assert.Equal("category", implied.ParentTable.Name);
        Assert.Equal("product", implied.ChildTable.Name);
        Assert.True(implied.IsImplied);
    }

    [Fact]
    public void Analyze_CamelCaseColumnNamedTableId_FindsImpliedRelationship()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "category" };
        var pkCol = new TableColumn { Name = "id", Table = parent, TypeName = "INT", IsPrimaryKey = true };
        parent.Columns.Add(pkCol);
        parent.PrimaryKeyColumns.Add(pkCol);
        schema.Tables["category"] = parent;

        var child = new Table { Name = "product" };
        var fkCol = new TableColumn { Name = "categoryId", Table = child, TypeName = "INT" };
        child.Columns.Add(fkCol);
        schema.Tables["product"] = child;

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        Assert.Single(schema.ImpliedConstraints);
    }

    [Fact]
    public void Analyze_IncompatibleTypes_DoesNotFindImplied()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "category" };
        var pkCol = new TableColumn { Name = "id", Table = parent, TypeName = "UUID", IsPrimaryKey = true };
        parent.Columns.Add(pkCol);
        parent.PrimaryKeyColumns.Add(pkCol);
        schema.Tables["category"] = parent;

        var child = new Table { Name = "product" };
        var fkCol = new TableColumn { Name = "category_id", Table = child, TypeName = "TEXT" };
        child.Columns.Add(fkCol);
        schema.Tables["product"] = child;

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        Assert.Empty(schema.ImpliedConstraints);
    }

    [Fact]
    public void Analyze_ExistingForeignKey_DoesNotDuplicate()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "category" };
        var pkCol = new TableColumn { Name = "id", Table = parent, TypeName = "INTEGER", IsPrimaryKey = true };
        parent.Columns.Add(pkCol);
        parent.PrimaryKeyColumns.Add(pkCol);
        schema.Tables["category"] = parent;

        var child = new Table { Name = "product" };
        var fkCol = new TableColumn { Name = "category_id", Table = child, TypeName = "INTEGER" };
        child.Columns.Add(fkCol);

        // Add existing FK
        var existingFk = new ForeignKeyConstraint
        {
            Name = "fk_product_category",
            ParentTable = parent,
            ChildTable = child
        };
        existingFk.ColumnPairs.Add(new ColumnPair { ParentColumn = pkCol, ChildColumn = fkCol });
        child.ForeignKeys.Add(existingFk);
        fkCol.ParentConstraints.Add(existingFk);

        schema.Tables["product"] = child;

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        Assert.Empty(schema.ImpliedConstraints);
    }

    [Fact]
    public void Analyze_NoMatchingTable_NoImplied()
    {
        var schema = new DatabaseSchema();

        var table = new Table { Name = "product" };
        var col = new TableColumn { Name = "nonexistent_id", Table = table, TypeName = "INTEGER" };
        table.Columns.Add(col);
        schema.Tables["product"] = table;

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        Assert.Empty(schema.ImpliedConstraints);
    }
}
