namespace SchemaSpyNet.Output.Dot;

using System.Diagnostics;
using System.Text;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;

public class DotProducer : IOutputProducer
{
    private readonly SchemaSpyOptions _options;

    public DotProducer(SchemaSpyOptions options)
    {
        _options = options;
    }

    public async Task ProduceAsync(DatabaseSchema schema, string outputDirectory, CancellationToken cancellationToken = default)
    {
        var diagramsDir = Path.Combine(outputDirectory, "diagrams");
        Directory.CreateDirectory(diagramsDir);

        // Summary diagram with all tables
        var summaryDot = GenerateSummaryDiagram(schema);
        var summaryPath = Path.Combine(diagramsDir, "summary.dot");
        await File.WriteAllTextAsync(summaryPath, summaryDot, cancellationToken);
        await RenderDotFileAsync(summaryPath, cancellationToken);

        // Per-table diagrams
        foreach (var table in schema.Tables.Values)
        {
            var tableDot = GenerateTableDiagram(table, schema, _options.MaxDiagramDepth);
            var tablePath = Path.Combine(diagramsDir, $"tables/{table.Name}.dot");
            Directory.CreateDirectory(Path.GetDirectoryName(tablePath)!);
            await File.WriteAllTextAsync(tablePath, tableDot, cancellationToken);
            await RenderDotFileAsync(tablePath, cancellationToken);
        }

        // Implied relationships diagram (if any)
        if (schema.ImpliedConstraints.Count > 0)
        {
            var impliedDot = GenerateImpliedDiagram(schema);
            var impliedPath = Path.Combine(diagramsDir, "implied.dot");
            await File.WriteAllTextAsync(impliedPath, impliedDot, cancellationToken);
            await RenderDotFileAsync(impliedPath, cancellationToken);
        }
    }

    public string GenerateSummaryDiagram(DatabaseSchema schema)
    {
        var sb = new StringBuilder();
        sb.AppendLine("digraph \"summary\" {");
        sb.AppendLine("  graph [rankdir=\"RL\", concentrate=\"true\", ratio=\"auto\", fontname=\"Helvetica\"];");
        sb.AppendLine("  node [shape=\"record\", fontname=\"Helvetica\", fontsize=\"10\"];");
        sb.AppendLine("  edge [arrowsize=\"0.8\"];");
        sb.AppendLine();

        foreach (var table in schema.Tables.Values.OrderBy(t => t.Name))
        {
            sb.AppendLine($"  \"{table.Name}\" [label=\"{BuildTableLabel(table)}\", URL=\"tables/{table.Name}.html\"];");
        }

        sb.AppendLine();

        foreach (var table in schema.Tables.Values)
        {
            foreach (var fk in table.ForeignKeys.Where(f => !f.IsImplied))
            {
                var label = fk.Name;
                sb.AppendLine($"  \"{table.Name}\" -> \"{fk.ParentTable.Name}\" [label=\"{EscapeDot(label)}\"];");
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    public string GenerateTableDiagram(Table table, DatabaseSchema schema, int maxDepth)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"digraph \"{table.Name}\" {{");
        sb.AppendLine("  graph [rankdir=\"RL\", concentrate=\"true\", ratio=\"auto\", fontname=\"Helvetica\"];");
        sb.AppendLine("  node [shape=\"record\", fontname=\"Helvetica\", fontsize=\"10\"];");
        sb.AppendLine("  edge [arrowsize=\"0.8\"];");
        sb.AppendLine();

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectRelatedTables(table, visited, maxDepth, 0);

        foreach (var tableName in visited.OrderBy(n => n))
        {
            if (schema.Tables.TryGetValue(tableName, out var t))
            {
                var style = t.Name == table.Name ? ", style=\"bold\"" : "";
                sb.AppendLine($"  \"{t.Name}\" [label=\"{BuildTableLabel(t)}\"{style}];");
            }
        }

        sb.AppendLine();

        foreach (var tableName in visited)
        {
            if (!schema.Tables.TryGetValue(tableName, out var t)) continue;
            foreach (var fk in t.ForeignKeys.Where(f => !f.IsImplied))
            {
                if (visited.Contains(fk.ParentTable.Name))
                {
                    sb.AppendLine($"  \"{t.Name}\" -> \"{fk.ParentTable.Name}\" [label=\"{EscapeDot(fk.Name)}\"];");
                }
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    public string GenerateImpliedDiagram(DatabaseSchema schema)
    {
        var sb = new StringBuilder();
        sb.AppendLine("digraph \"implied\" {");
        sb.AppendLine("  graph [rankdir=\"RL\", concentrate=\"true\", ratio=\"auto\", fontname=\"Helvetica\"];");
        sb.AppendLine("  node [shape=\"record\", fontname=\"Helvetica\", fontsize=\"10\"];");
        sb.AppendLine("  edge [arrowsize=\"0.8\", style=\"dashed\", color=\"#aaaaaa\"];");
        sb.AppendLine();

        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fk in schema.ImpliedConstraints)
        {
            tables.Add(fk.ChildTable.Name);
            tables.Add(fk.ParentTable.Name);
        }

        foreach (var tableName in tables.OrderBy(n => n))
        {
            if (schema.Tables.TryGetValue(tableName, out var t))
            {
                sb.AppendLine($"  \"{t.Name}\" [label=\"{BuildTableLabel(t)}\"];");
            }
        }

        sb.AppendLine();

        foreach (var fk in schema.ImpliedConstraints)
        {
            sb.AppendLine($"  \"{fk.ChildTable.Name}\" -> \"{fk.ParentTable.Name}\" [label=\"{EscapeDot(fk.Name)}\"];");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string BuildTableLabel(Table table)
    {
        var sb = new StringBuilder();
        sb.Append($"{{{EscapeDot(table.Name)}|");

        var cols = table.Columns.OrderBy(c => c.OrdinalPosition).ToList();
        for (int i = 0; i < cols.Count; i++)
        {
            var col = cols[i];
            var prefix = col.IsPrimaryKey ? "[PK] " : col.IsForeignKey ? "[FK] " : "";
            sb.Append($"{prefix}{EscapeDot(col.Name)} : {EscapeDot(col.ShortTypeName)}");
            if (i < cols.Count - 1) sb.Append("\\l");
        }

        sb.Append("\\l}");
        return sb.ToString();
    }

    private static void CollectRelatedTables(Table table, HashSet<string> visited, int maxDepth, int currentDepth)
    {
        if (!visited.Add(table.Name) || currentDepth > maxDepth)
            return;

        foreach (var fk in table.ForeignKeys)
        {
            CollectRelatedTables(fk.ParentTable, visited, maxDepth, currentDepth + 1);
        }

        foreach (var fk in table.ReferencedByKeys)
        {
            CollectRelatedTables(fk.ChildTable, visited, maxDepth, currentDepth + 1);
        }
    }

    private async Task RenderDotFileAsync(string dotPath, CancellationToken cancellationToken)
    {
        var graphvizPath = _options.GraphvizPath ?? "dot";
        var pngPath = Path.ChangeExtension(dotPath, ".png");
        var svgPath = Path.ChangeExtension(dotPath, ".svg");

        try
        {
            await RunGraphvizAsync(graphvizPath, dotPath, pngPath, "png", cancellationToken);
            await RunGraphvizAsync(graphvizPath, dotPath, svgPath, "svg", cancellationToken);
        }
        catch (Exception)
        {
            // Graphviz not installed - DOT files are still generated
        }
    }

    private static async Task RunGraphvizAsync(string dotExe, string inputPath, string outputPath, string format, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = dotExe,
            Arguments = $"-T{format} \"{inputPath}\" -o \"{outputPath}\"",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        if (process == null) return;

        await process.WaitForExitAsync(cancellationToken);
    }

    private static string EscapeDot(string value)
    {
        return value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("{", "\\{")
            .Replace("}", "\\}")
            .Replace("|", "\\|")
            .Replace("<", "\\<")
            .Replace(">", "\\>");
    }
}
