using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

namespace SchemaSpyNet.Core.Tests;

public class DatabaseSchemaTests
{
    [Fact]
    public void GetTablesWithRelationships_ReturnsOnlyTablesWithFks()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "parent" };
        var child = new Table { Name = "child" };
        var orphan = new Table { Name = "orphan" };

        var fk = new ForeignKeyConstraint
        {
            Name = "fk_child_parent",
            ParentTable = parent,
            ChildTable = child
        };
        child.ForeignKeys.Add(fk);
        parent.ReferencedByKeys.Add(fk);

        schema.Tables["parent"] = parent;
        schema.Tables["child"] = child;
        schema.Tables["orphan"] = orphan;

        var result = schema.GetTablesWithRelationships().ToList();

        Assert.Equal(2, result.Count);
        Assert.Contains(result, t => t.Name == "parent");
        Assert.Contains(result, t => t.Name == "child");
        Assert.DoesNotContain(result, t => t.Name == "orphan");
    }

    [Fact]
    public void GetOrphanTables_ReturnsOnlyTablesWithoutFks()
    {
        var schema = new DatabaseSchema();

        var parent = new Table { Name = "parent" };
        var child = new Table { Name = "child" };
        var orphan = new Table { Name = "orphan" };

        var fk = new ForeignKeyConstraint
        {
            Name = "fk_child_parent",
            ParentTable = parent,
            ChildTable = child
        };
        child.ForeignKeys.Add(fk);
        parent.ReferencedByKeys.Add(fk);

        schema.Tables["parent"] = parent;
        schema.Tables["child"] = child;
        schema.Tables["orphan"] = orphan;

        var result = schema.GetOrphanTables().ToList();

        Assert.Single(result);
        Assert.Equal("orphan", result[0].Name);
    }
}

public class TableTests
{
    [Fact]
    public void FullName_WithSchema_IncludesSchema()
    {
        var table = new Table { Name = "users", Schema = "public" };
        Assert.Equal("public.users", table.FullName);
    }

    [Fact]
    public void FullName_WithoutSchema_JustName()
    {
        var table = new Table { Name = "users" };
        Assert.Equal("users", table.FullName);
    }

    [Fact]
    public void GetColumn_FindsByNameCaseInsensitive()
    {
        var table = new Table { Name = "test" };
        var col = new TableColumn { Name = "UserId", Table = table };
        table.Columns.Add(col);

        Assert.Same(col, table.GetColumn("userid"));
        Assert.Same(col, table.GetColumn("USERID"));
        Assert.Same(col, table.GetColumn("UserId"));
    }

    [Fact]
    public void GetColumn_ReturnsNullForMissing()
    {
        var table = new Table { Name = "test" };
        Assert.Null(table.GetColumn("nonexistent"));
    }

    [Fact]
    public void MaxParentDepth_NoForeignKeys_ReturnsZero()
    {
        var table = new Table { Name = "test" };
        Assert.Equal(0, table.MaxParentDepth);
    }

    [Fact]
    public void MaxChildDepth_NoReferencedByKeys_ReturnsZero()
    {
        var table = new Table { Name = "test" };
        Assert.Equal(0, table.MaxChildDepth);
    }
}

public class TableColumnTests
{
    [Fact]
    public void ShortTypeName_WithLength_IncludesLength()
    {
        var col = new TableColumn { Name = "name", TypeName = "varchar", Length = 255, Table = null! };
        Assert.Equal("varchar(255)", col.ShortTypeName);
    }

    [Fact]
    public void ShortTypeName_WithPrecisionAndScale_IncludesBoth()
    {
        var col = new TableColumn { Name = "price", TypeName = "decimal", Precision = 10, Scale = 2, Table = null! };
        Assert.Equal("decimal(10,2)", col.ShortTypeName);
    }

    [Fact]
    public void ShortTypeName_NoLengthOrPrecision_JustTypeName()
    {
        var col = new TableColumn { Name = "id", TypeName = "integer", Table = null! };
        Assert.Equal("integer", col.ShortTypeName);
    }

    [Fact]
    public void IsForeignKey_WithParentConstraints_ReturnsTrue()
    {
        var parent = new Table { Name = "parent" };
        var child = new Table { Name = "child" };
        var col = new TableColumn { Name = "parent_id", Table = child };

        var fk = new ForeignKeyConstraint { Name = "fk", ParentTable = parent, ChildTable = child };
        col.ParentConstraints.Add(fk);

        Assert.True(col.IsForeignKey);
    }

    [Fact]
    public void IsForeignKey_NoParentConstraints_ReturnsFalse()
    {
        var col = new TableColumn { Name = "name", Table = null! };
        Assert.False(col.IsForeignKey);
    }
}

public class ViewTests
{
    [Fact]
    public void View_InheritsFromTable()
    {
        var view = new View { Name = "user_view", Schema = "public" };
        Assert.IsAssignableFrom<Table>(view);
        Assert.Equal("public.user_view", view.FullName);
    }

    [Fact]
    public void ViewDefinition_CanBeSet()
    {
        var view = new View { Name = "v", ViewDefinition = "SELECT 1" };
        Assert.Equal("SELECT 1", view.ViewDefinition);
    }
}

public class RoutineTests
{
    [Fact]
    public void FullName_WithSchema()
    {
        var r = new Routine { Name = "get_users", Schema = "public" };
        Assert.Equal("public.get_users", r.FullName);
    }

    [Fact]
    public void FullName_WithoutSchema()
    {
        var r = new Routine { Name = "get_users" };
        Assert.Equal("get_users", r.FullName);
    }
}

public class SchemaSpyOptionsTests
{
    [Fact]
    public void Defaults_AreCorrect()
    {
        var opts = new SchemaSpyOptions();

        Assert.Equal("pgsql", opts.DatabaseType);
        Assert.Equal("localhost", opts.Host);
        Assert.Null(opts.Port);
        Assert.Equal("./output", opts.OutputDirectory);
        Assert.True(opts.GenerateHtml);
        Assert.True(opts.GenerateDiagrams);
        Assert.False(opts.GenerateXml);
        Assert.True(opts.DetectImpliedRelationships);
        Assert.True(opts.IncludeRoutines);
        Assert.Equal(2, opts.MaxDiagramDepth);
    }
}
