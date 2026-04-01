using System.CommandLine;
using SchemaSpyNet.Analysis;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;
using SchemaSpyNet.Database;
using SchemaSpyNet.Output.Dot;
using SchemaSpyNet.Output.Html;
using SchemaSpyNet.Output.Xml;

var rootCommand = new RootCommand("SchemaSpyNet - Database schema documentation tool for .NET");

var dbTypeOption = new Option<string>("--db-type", () => "pgsql", "Database type: pgsql, mysql, mssql, sqlite");
dbTypeOption.AddAlias("-t");

var hostOption = new Option<string>("--host", () => "localhost", "Database host");

var portOption = new Option<int?>("--port", "Database port (default varies by db type)");
portOption.AddAlias("-p");

var databaseOption = new Option<string>("--database", "Database name or file path (for SQLite)");
databaseOption.AddAlias("-d");
databaseOption.IsRequired = true;

var schemaOption = new Option<string?>("--schema", "Schema to analyze");
schemaOption.AddAlias("-s");

var catalogOption = new Option<string?>("--catalog", "Catalog to analyze");

var userOption = new Option<string>("--user", () => string.Empty, "Database user");
userOption.AddAlias("-u");

var passwordOption = new Option<string?>("--password", "Database password");

var connectionStringOption = new Option<string?>("--connection-string", "Full connection string (overrides host/port/user/password)");
connectionStringOption.AddAlias("-cs");

var outputOption = new Option<string>("--output", () => "./output", "Output directory");
outputOption.AddAlias("-o");

var noHtmlOption = new Option<bool>("--no-html", () => false, "Skip HTML output");
var noDiagramsOption = new Option<bool>("--no-diagrams", () => false, "Skip diagram generation");
var xmlOption = new Option<bool>("--xml", () => false, "Generate XML output");
var noImpliedOption = new Option<bool>("--no-implied", () => false, "Skip implied relationship detection");
var noRoutinesOption = new Option<bool>("--no-routines", () => false, "Skip stored procedures and functions");

var graphvizPathOption = new Option<string?>("--graphviz-path", "Path to Graphviz dot executable");
var maxDepthOption = new Option<int>("--max-depth", () => 2, "Maximum depth for per-table diagrams");

rootCommand.AddOption(dbTypeOption);
rootCommand.AddOption(hostOption);
rootCommand.AddOption(portOption);
rootCommand.AddOption(databaseOption);
rootCommand.AddOption(schemaOption);
rootCommand.AddOption(catalogOption);
rootCommand.AddOption(userOption);
rootCommand.AddOption(passwordOption);
rootCommand.AddOption(connectionStringOption);
rootCommand.AddOption(outputOption);
rootCommand.AddOption(noHtmlOption);
rootCommand.AddOption(noDiagramsOption);
rootCommand.AddOption(xmlOption);
rootCommand.AddOption(noImpliedOption);
rootCommand.AddOption(noRoutinesOption);
rootCommand.AddOption(graphvizPathOption);
rootCommand.AddOption(maxDepthOption);

rootCommand.SetHandler(async (context) =>
{
    var token = context.GetCancellationToken();

    var options = new SchemaSpyOptions
    {
        DatabaseType = context.ParseResult.GetValueForOption(dbTypeOption)!,
        Host = context.ParseResult.GetValueForOption(hostOption)!,
        Port = context.ParseResult.GetValueForOption(portOption),
        Database = context.ParseResult.GetValueForOption(databaseOption)!,
        Schema = context.ParseResult.GetValueForOption(schemaOption),
        Catalog = context.ParseResult.GetValueForOption(catalogOption),
        User = context.ParseResult.GetValueForOption(userOption)!,
        Password = context.ParseResult.GetValueForOption(passwordOption),
        ConnectionString = context.ParseResult.GetValueForOption(connectionStringOption),
        OutputDirectory = context.ParseResult.GetValueForOption(outputOption)!,
        GenerateHtml = !context.ParseResult.GetValueForOption(noHtmlOption),
        GenerateDiagrams = !context.ParseResult.GetValueForOption(noDiagramsOption),
        GenerateXml = context.ParseResult.GetValueForOption(xmlOption),
        DetectImpliedRelationships = !context.ParseResult.GetValueForOption(noImpliedOption),
        IncludeRoutines = !context.ParseResult.GetValueForOption(noRoutinesOption),
        GraphvizPath = context.ParseResult.GetValueForOption(graphvizPathOption),
        MaxDiagramDepth = context.ParseResult.GetValueForOption(maxDepthOption),
    };

    Console.WriteLine($"SchemaSpyNet - Analyzing {options.DatabaseType}://{options.Host}/{options.Database}");
    Console.WriteLine();

    // 1. Read schema
    Console.WriteLine("[1/4] Reading database schema...");
    IDatabaseReader reader = DatabaseReaderFactory.Create(options);
    DatabaseSchema schema;
    try
    {
        schema = await reader.ReadSchemaAsync(token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"ERROR: Failed to read schema: {ex.Message}");
        context.ExitCode = 1;
        return;
    }

    Console.WriteLine($"       Found {schema.Tables.Count} tables, {schema.Views.Count} views, {schema.Routines.Count} routines");

    // 2. Analyze
    Console.WriteLine("[2/4] Analyzing schema...");

    if (options.DetectImpliedRelationships)
    {
        var impliedFinder = new ImpliedRelationshipFinder();
        impliedFinder.Analyze(schema);
        Console.WriteLine($"       Found {schema.ImpliedConstraints.Count} implied relationships");
    }

    var anomalyDetector = new AnomalyDetector();
    var anomalies = anomalyDetector.DetectAnomalies(schema);
    Console.WriteLine($"       Found {anomalies.Count} anomalies");

    // 3. Generate output
    Console.WriteLine("[3/4] Generating output...");
    Directory.CreateDirectory(options.OutputDirectory);

    var producers = new List<IOutputProducer>();

    if (options.GenerateHtml)
    {
        producers.Add(new HtmlProducer());
        Console.WriteLine("       -> HTML reports");
    }

    if (options.GenerateDiagrams)
    {
        producers.Add(new DotProducer(options));
        Console.WriteLine("       -> ER diagrams (DOT/SVG/PNG)");
    }

    if (options.GenerateXml)
    {
        producers.Add(new XmlProducer());
        Console.WriteLine("       -> XML schema export");
    }

    foreach (var producer in producers)
    {
        await producer.ProduceAsync(schema, options.OutputDirectory, token);
    }

    // 4. Summary
    Console.WriteLine("[4/4] Done!");
    Console.WriteLine();
    Console.WriteLine($"Output written to: {Path.GetFullPath(options.OutputDirectory)}");

    var totalFks = schema.Tables.Values.Sum(t => t.ForeignKeys.Count);
    Console.WriteLine($"  Tables:        {schema.Tables.Count}");
    Console.WriteLine($"  Views:         {schema.Views.Count}");
    Console.WriteLine($"  Foreign Keys:  {totalFks}");
    Console.WriteLine($"  Implied FKs:   {schema.ImpliedConstraints.Count}");
    Console.WriteLine($"  Routines:      {schema.Routines.Count}");
    Console.WriteLine($"  Anomalies:     {anomalies.Count}");
});

return await rootCommand.InvokeAsync(args);
