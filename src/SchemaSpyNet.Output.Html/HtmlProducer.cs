namespace SchemaSpyNet.Output.Html;

using System.Reflection;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;
using Scriban;
using Scriban.Runtime;

public class HtmlProducer : IOutputProducer
{
    public async Task ProduceAsync(DatabaseSchema schema, string outputDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var tablesDir = Path.Combine(outputDirectory, "tables");
        Directory.CreateDirectory(tablesDir);

        var indexHtml = RenderIndex(schema);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "index.html"), indexHtml, cancellationToken);

        var relationshipsHtml = RenderRelationships(schema);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "relationships.html"), relationshipsHtml, cancellationToken);

        var orphansHtml = RenderOrphans(schema);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "orphans.html"), orphansHtml, cancellationToken);

        foreach (var table in schema.Tables.Values)
        {
            var tableHtml = RenderTable(table, schema);
            await File.WriteAllTextAsync(Path.Combine(tablesDir, $"{table.Name}.html"), tableHtml, cancellationToken);
        }

        foreach (var view in schema.Views.Values)
        {
            var viewHtml = RenderView(view, schema);
            await File.WriteAllTextAsync(Path.Combine(tablesDir, $"{view.Name}.html"), viewHtml, cancellationToken);
        }

        if (schema.Routines.Count > 0)
        {
            var routinesHtml = RenderRoutines(schema);
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, "routines.html"), routinesHtml, cancellationToken);
        }
    }

    private static string RenderIndex(DatabaseSchema schema)
    {
        var templateText = LoadTemplate("index.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static string RenderRelationships(DatabaseSchema schema)
    {
        var templateText = LoadTemplate("relationships.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static string RenderOrphans(DatabaseSchema schema)
    {
        var templateText = LoadTemplate("orphans.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static string RenderTable(Table table, DatabaseSchema schema)
    {
        var templateText = LoadTemplate("table.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        scriptObject.Import("table", new Func<Table>(() => table));
        scriptObject.SetValue("current_table", table, readOnly: true);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static string RenderView(View view, DatabaseSchema schema)
    {
        var templateText = LoadTemplate("view.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        scriptObject.SetValue("current_view", view, readOnly: true);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static string RenderRoutines(DatabaseSchema schema)
    {
        var templateText = LoadTemplate("routines.html");
        var template = Template.Parse(templateText);
        var scriptObject = CreateScriptObject(schema);
        var context = new TemplateContext();
        context.PushGlobal(scriptObject);
        return template.Render(context);
    }

    private static ScriptObject CreateScriptObject(DatabaseSchema schema)
    {
        var scriptObject = new ScriptObject();
        scriptObject.SetValue("schema", schema, readOnly: true);
        scriptObject.SetValue("tables", schema.Tables.Values.OrderBy(t => t.Name).ToList(), readOnly: true);
        scriptObject.SetValue("views", schema.Views.Values.OrderBy(v => v.Name).ToList(), readOnly: true);
        scriptObject.SetValue("routines", schema.Routines.OrderBy(r => r.Name).ToList(), readOnly: true);
        scriptObject.SetValue("implied_constraints", schema.ImpliedConstraints, readOnly: true);
        scriptObject.SetValue("orphan_tables", schema.GetOrphanTables().OrderBy(t => t.Name).ToList(), readOnly: true);
        scriptObject.SetValue("related_tables", schema.GetTablesWithRelationships().OrderBy(t => t.Name).ToList(), readOnly: true);
        scriptObject.SetValue("generation_date", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss UTC"), readOnly: true);
        return scriptObject;
    }

    private static string LoadTemplate(string name)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = $"SchemaSpyNet.Output.Html.Templates.{name}";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
            throw new InvalidOperationException($"Embedded template not found: {resourceName}");

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
