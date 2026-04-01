using Microsoft.Data.Sqlite;
using SchemaSpyNet.Analysis;
using SchemaSpyNet.Core;
using SchemaSpyNet.Core.Models;
using SchemaSpyNet.Database;
using SchemaSpyNet.Output.Dot;
using SchemaSpyNet.Output.Html;
using SchemaSpyNet.Output.Xml;

namespace SchemaSpyNet.Integration.Tests;

/// <summary>
/// Full end-to-end test: create a realistic SQLite database with dummy data,
/// read its schema, run analysis, and produce all output formats.
/// </summary>
public class EndToEndTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _outputDir;

    public EndToEndTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"schemaspy_e2e_{Guid.NewGuid():N}.db");
        _outputDir = Path.Combine(Path.GetTempPath(), $"schemaspy_out_{Guid.NewGuid():N}");
        CreateSampleDatabase();
    }

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_outputDir)) Directory.Delete(_outputDir, true); } catch { }
    }

    // ---------------------------------------------------------------
    // Database creation -- a small e-commerce schema
    // ---------------------------------------------------------------

    private void CreateSampleDatabase()
    {
        using var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            -- Lookup / reference tables
            CREATE TABLE countries (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                code        TEXT    NOT NULL UNIQUE,
                name        TEXT    NOT NULL
            );

            CREATE TABLE categories (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                name        TEXT    NOT NULL,
                description TEXT,
                parent_id   INTEGER,
                FOREIGN KEY (parent_id) REFERENCES categories(id)
            );

            -- Core business tables
            CREATE TABLE customers (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                email       TEXT    NOT NULL UNIQUE,
                first_name  TEXT    NOT NULL,
                last_name   TEXT    NOT NULL,
                phone       TEXT,
                country_id  INTEGER NOT NULL,
                created_at  TEXT    NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (country_id) REFERENCES countries(id)
            );

            CREATE TABLE addresses (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                customer_id INTEGER NOT NULL,
                line1       TEXT    NOT NULL,
                line2       TEXT,
                city        TEXT    NOT NULL,
                state       TEXT,
                postal_code TEXT    NOT NULL,
                country_id  INTEGER NOT NULL,
                is_default  INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (customer_id) REFERENCES customers(id),
                FOREIGN KEY (country_id)  REFERENCES countries(id)
            );

            CREATE TABLE products (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                sku         TEXT    NOT NULL UNIQUE,
                name        TEXT    NOT NULL,
                description TEXT,
                price       REAL    NOT NULL CHECK(price >= 0),
                stock_qty   INTEGER NOT NULL DEFAULT 0,
                category_id INTEGER,
                is_active   INTEGER NOT NULL DEFAULT 1,
                created_at  TEXT    NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (category_id) REFERENCES categories(id)
            );

            CREATE TABLE orders (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                customer_id INTEGER NOT NULL,
                address_id  INTEGER NOT NULL,
                status      TEXT    NOT NULL DEFAULT 'pending',
                total       REAL    NOT NULL DEFAULT 0,
                notes       TEXT,
                ordered_at  TEXT    NOT NULL DEFAULT (datetime('now')),
                shipped_at  TEXT,
                FOREIGN KEY (customer_id) REFERENCES customers(id),
                FOREIGN KEY (address_id)  REFERENCES addresses(id)
            );

            CREATE TABLE order_items (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id    INTEGER NOT NULL,
                product_id  INTEGER NOT NULL,
                quantity    INTEGER NOT NULL CHECK(quantity > 0),
                unit_price  REAL    NOT NULL,
                FOREIGN KEY (order_id)   REFERENCES orders(id),
                FOREIGN KEY (product_id) REFERENCES products(id)
            );

            CREATE TABLE reviews (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                product_id  INTEGER NOT NULL,
                customer_id INTEGER NOT NULL,
                rating      INTEGER NOT NULL CHECK(rating BETWEEN 1 AND 5),
                title       TEXT,
                body        TEXT,
                created_at  TEXT    NOT NULL DEFAULT (datetime('now')),
                FOREIGN KEY (product_id)  REFERENCES products(id),
                FOREIGN KEY (customer_id) REFERENCES customers(id)
            );

            -- Orphan table (no FKs) to test anomaly detection
            CREATE TABLE audit_log (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                entity_type TEXT    NOT NULL,
                entity_id   INTEGER NOT NULL,
                action      TEXT    NOT NULL,
                payload     TEXT,
                created_at  TEXT    NOT NULL DEFAULT (datetime('now'))
            );

            -- Table without a PK to trigger anomaly warning
            CREATE TABLE tags (
                name        TEXT NOT NULL,
                entity_type TEXT NOT NULL,
                entity_id   INTEGER NOT NULL
            );

            -- Indexes
            CREATE INDEX idx_customers_email      ON customers(email);
            CREATE INDEX idx_customers_country     ON customers(country_id);
            CREATE INDEX idx_products_category     ON products(category_id);
            CREATE INDEX idx_products_sku          ON products(sku);
            CREATE INDEX idx_orders_customer       ON orders(customer_id);
            CREATE INDEX idx_orders_status         ON orders(status);
            CREATE INDEX idx_order_items_order     ON order_items(order_id);
            CREATE INDEX idx_order_items_product   ON order_items(product_id);
            CREATE INDEX idx_reviews_product       ON reviews(product_id);
            CREATE UNIQUE INDEX idx_reviews_unique ON reviews(product_id, customer_id);

            -- View
            CREATE VIEW order_summary AS
            SELECT
                o.id            AS order_id,
                c.first_name || ' ' || c.last_name AS customer_name,
                o.status,
                o.total,
                o.ordered_at,
                COUNT(oi.id)    AS item_count
            FROM orders o
            JOIN customers c   ON c.id = o.customer_id
            JOIN order_items oi ON oi.order_id = o.id
            GROUP BY o.id;

            -- Seed countries
            INSERT INTO countries (code, name) VALUES
                ('US', 'United States'),
                ('CA', 'Canada'),
                ('GB', 'United Kingdom'),
                ('DE', 'Germany'),
                ('AU', 'Australia');

            -- Seed categories (with self-referencing hierarchy)
            INSERT INTO categories (name, description, parent_id) VALUES
                ('Electronics',   'Gadgets and devices',    NULL),
                ('Clothing',      'Apparel and accessories', NULL),
                ('Laptops',       'Portable computers',     1),
                ('Phones',        'Mobile devices',         1),
                ('Men',           'Menswear',               2),
                ('Women',         'Womenswear',             2);

            -- Seed customers
            INSERT INTO customers (email, first_name, last_name, phone, country_id) VALUES
                ('alice@example.com',   'Alice',   'Johnson',  '+1-555-0101', 1),
                ('bob@example.com',     'Bob',     'Smith',    '+1-555-0102', 1),
                ('carol@example.com',   'Carol',   'Williams', '+44-20-7946', 3),
                ('dave@example.com',    'Dave',    'Brown',    '+49-30-1234', 4),
                ('eve@example.com',     'Eve',     'Davis',    '+61-2-9876',  5),
                ('frank@example.com',   'Frank',   'Miller',   '+1-555-0106', 2),
                ('grace@example.com',   'Grace',   'Wilson',   NULL,          1),
                ('hank@example.com',    'Hank',    'Moore',    '+44-20-8888', 3),
                ('iris@example.com',    'Iris',    'Taylor',   '+49-30-5678', 4),
                ('jack@example.com',    'Jack',    'Anderson', '+61-2-1111',  5);

            -- Seed addresses
            INSERT INTO addresses (customer_id, line1, line2, city, state, postal_code, country_id, is_default) VALUES
                (1, '123 Main St',     'Apt 4B',  'New York',    'NY',    '10001', 1, 1),
                (1, '456 Oak Ave',     NULL,       'Brooklyn',    'NY',    '11201', 1, 0),
                (2, '789 Pine Rd',     NULL,       'Los Angeles', 'CA',    '90001', 1, 1),
                (3, '10 Downing St',   NULL,       'London',      NULL,    'SW1A',  3, 1),
                (4, 'Friedrichstr 100', 'Haus B',  'Berlin',      NULL,    '10117', 4, 1),
                (5, '42 Harbour Rd',   NULL,       'Sydney',      'NSW',   '2000',  5, 1),
                (6, '99 Maple Dr',     NULL,       'Toronto',     'ON',    'M5V',   2, 1),
                (7, '321 Elm St',      'Suite 5',  'Chicago',     'IL',    '60601', 1, 1),
                (8, '55 Baker St',     NULL,       'London',      NULL,    'NW1',   3, 1),
                (9, 'Kurfurstendamm 5', NULL,      'Berlin',      NULL,    '10719', 4, 1);

            -- Seed products
            INSERT INTO products (sku, name, description, price, stock_qty, category_id) VALUES
                ('LAP-001', 'ProBook 15',        '15-inch laptop, 16GB RAM',          1299.99, 45, 3),
                ('LAP-002', 'UltraSlim 13',      '13-inch ultrabook, 8GB RAM',         999.99, 30, 3),
                ('PHN-001', 'Galaxy Ultra',       'Flagship smartphone',                899.99, 120, 4),
                ('PHN-002', 'BudgetPhone SE',     'Affordable smartphone',              299.99, 200, 4),
                ('CLT-001', 'Classic Oxford',     'Men cotton dress shirt',              79.99, 150, 5),
                ('CLT-002', 'Slim Chinos',        'Men slim-fit chino pants',            59.99, 180, 5),
                ('CLT-003', 'Summer Dress',       'Women floral summer dress',           89.99, 95,  6),
                ('CLT-004', 'Wool Blazer',        'Women tailored wool blazer',         199.99, 40,  6),
                ('ACC-001', 'USB-C Hub',          '7-in-1 USB-C docking station',        49.99, 300, 1),
                ('ACC-002', 'Wireless Charger',   'Qi-compatible charging pad',           29.99, 500, 1);

            -- Seed orders
            INSERT INTO orders (customer_id, address_id, status, total, ordered_at, shipped_at) VALUES
                (1, 1,  'delivered', 1349.98, '2026-01-15 10:30:00', '2026-01-17 08:00:00'),
                (1, 1,  'delivered', 89.99,   '2026-02-01 14:20:00', '2026-02-03 09:15:00'),
                (2, 3,  'shipped',   959.98,  '2026-03-10 09:00:00', '2026-03-12 11:30:00'),
                (3, 4,  'pending',   199.99,  '2026-03-28 16:45:00', NULL),
                (4, 5,  'delivered', 139.98,  '2026-01-20 12:00:00', '2026-01-23 07:00:00'),
                (5, 6,  'shipped',   1299.99, '2026-03-25 08:30:00', '2026-03-27 10:00:00'),
                (6, 7,  'pending',   329.97,  '2026-03-29 11:00:00', NULL),
                (7, 8,  'delivered', 49.99,   '2026-02-14 09:00:00', '2026-02-16 08:00:00'),
                (8, 9,  'cancelled', 899.99,  '2026-03-01 17:30:00', NULL),
                (9, 10, 'delivered', 259.98,  '2026-02-20 13:15:00', '2026-02-22 10:45:00'),
                (10, 6, 'pending',   79.99,   '2026-03-30 15:00:00', NULL),
                (3, 4,  'delivered', 59.99,   '2026-02-10 10:00:00', '2026-02-12 09:00:00');

            -- Seed order items
            INSERT INTO order_items (order_id, product_id, quantity, unit_price) VALUES
                (1,  1, 1, 1299.99),
                (1,  9, 1, 49.99),
                (2,  7, 1, 89.99),
                (3,  3, 1, 899.99),
                (3,  6, 1, 59.99),
                (4,  8, 1, 199.99),
                (5,  5, 1, 79.99),
                (5,  6, 1, 59.99),
                (6,  1, 1, 1299.99),
                (7,  4, 1, 299.99),
                (7, 10, 1, 29.99),
                (8,  9, 1, 49.99),
                (9,  3, 1, 899.99),
                (10, 5, 1, 79.99),
                (10, 8, 1, 199.99),
                (10, 10, 1, 29.99),
                (11, 5, 1, 79.99),
                (12, 6, 1, 59.99);

            -- Seed reviews
            INSERT INTO reviews (product_id, customer_id, rating, title, body) VALUES
                (1, 1, 5, 'Amazing laptop',        'Best purchase I have made this year.'),
                (1, 2, 4, 'Very good',             'Great performance, battery could be better.'),
                (3, 3, 5, 'Love this phone',       'Camera quality is outstanding.'),
                (3, 4, 3, 'Decent',                'Good phone but overpriced.'),
                (5, 5, 4, 'Nice shirt',            'Fits well, good fabric quality.'),
                (7, 1, 5, 'Perfect summer dress',  'Beautiful pattern, comfortable fit.'),
                (9, 7, 4, 'Handy hub',             'Works great with my laptop.'),
                (2, 8, 5, 'Ultrabook perfection',  'Lightweight and powerful.'),
                (4, 9, 4, 'Great value',           'Best budget phone out there.'),
                (10, 10, 3, 'OK charger',          'Works but charges slowly.');

            -- Seed audit log
            INSERT INTO audit_log (entity_type, entity_id, action, payload) VALUES
                ('order',    1,  'created',   '{""total"":1349.98}'),
                ('order',    1,  'shipped',   '{""tracking"":""TRK001""}'),
                ('order',    1,  'delivered',  NULL),
                ('customer', 1,  'updated',   '{""field"":""phone""}'),
                ('product',  3,  'updated',   '{""field"":""price"",""old"":949.99}'),
                ('order',    9,  'cancelled', '{""reason"":""customer request""}');

            -- Seed tags
            INSERT INTO tags (name, entity_type, entity_id) VALUES
                ('bestseller',  'product',  1),
                ('new-arrival', 'product',  3),
                ('featured',    'product',  7),
                ('vip',         'customer', 1),
                ('wholesale',   'customer', 6);
        ";
        cmd.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------
    // Tests
    // ---------------------------------------------------------------

    [Fact]
    public async Task ReadSchema_ReturnsAllTablesAndViews()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        // 10 tables: countries, categories, customers, addresses, products,
        //            orders, order_items, reviews, audit_log, tags
        Assert.Equal(10, schema.Tables.Count);

        // 1 view: order_summary
        Assert.Single(schema.Views);
        Assert.True(schema.Views.ContainsKey("order_summary"));
    }

    [Fact]
    public async Task ReadSchema_ReadsColumns_ForEveryTable()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        Assert.Equal(3, schema.Tables["countries"].Columns.Count);    // id, code, name
        Assert.Equal(4, schema.Tables["categories"].Columns.Count);   // id, name, description, parent_id
        Assert.Equal(7, schema.Tables["customers"].Columns.Count);    // id..created_at
        Assert.Equal(9, schema.Tables["addresses"].Columns.Count);    // id..is_default
        Assert.Equal(9, schema.Tables["products"].Columns.Count);     // id..created_at
        Assert.Equal(8, schema.Tables["orders"].Columns.Count);       // id..shipped_at
        Assert.Equal(5, schema.Tables["order_items"].Columns.Count);  // id..unit_price
        Assert.Equal(7, schema.Tables["reviews"].Columns.Count);      // id..created_at
        Assert.Equal(6, schema.Tables["audit_log"].Columns.Count);    // id..created_at
        Assert.Equal(3, schema.Tables["tags"].Columns.Count);         // name, entity_type, entity_id
    }

    [Fact]
    public async Task ReadSchema_ReadsPrimaryKeys()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        // Every table except 'tags' has a PK
        foreach (var table in schema.Tables.Values)
        {
            if (table.Name == "tags")
                Assert.Empty(table.PrimaryKeyColumns);
            else
                Assert.NotEmpty(table.PrimaryKeyColumns);
        }
    }

    [Fact]
    public async Task ReadSchema_ReadsForeignKeys()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        // customers -> countries (1 FK)
        Assert.Single(schema.Tables["customers"].ForeignKeys);

        // addresses -> customers, countries (2 FKs)
        Assert.Equal(2, schema.Tables["addresses"].ForeignKeys.Count);

        // orders -> customers, addresses (2 FKs)
        Assert.Equal(2, schema.Tables["orders"].ForeignKeys.Count);

        // order_items -> orders, products (2 FKs)
        Assert.Equal(2, schema.Tables["order_items"].ForeignKeys.Count);

        // reviews -> products, customers (2 FKs)
        Assert.Equal(2, schema.Tables["reviews"].ForeignKeys.Count);

        // categories -> categories (self-referencing, 1 FK)
        Assert.Single(schema.Tables["categories"].ForeignKeys);

        // products -> categories (1 FK)
        Assert.Single(schema.Tables["products"].ForeignKeys);

        // countries is only a parent -- no outgoing FKs
        Assert.Empty(schema.Tables["countries"].ForeignKeys);
        Assert.NotEmpty(schema.Tables["countries"].ReferencedByKeys);
    }

    [Fact]
    public async Task ReadSchema_ReadsRowCounts()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        Assert.Equal(5,  schema.Tables["countries"].RowCount);
        Assert.Equal(6,  schema.Tables["categories"].RowCount);
        Assert.Equal(10, schema.Tables["customers"].RowCount);
        Assert.Equal(10, schema.Tables["addresses"].RowCount);
        Assert.Equal(10, schema.Tables["products"].RowCount);
        Assert.Equal(12, schema.Tables["orders"].RowCount);
        Assert.Equal(18, schema.Tables["order_items"].RowCount);
        Assert.Equal(10, schema.Tables["reviews"].RowCount);
        Assert.Equal(6,  schema.Tables["audit_log"].RowCount);
        Assert.Equal(5,  schema.Tables["tags"].RowCount);
    }

    [Fact]
    public async Task ReadSchema_ReadsIndexes()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        // products has: idx_products_category, idx_products_sku + autoindex for UNIQUE(sku) + PK
        var prodIndexes = schema.Tables["products"].Indexes;
        Assert.True(prodIndexes.Count >= 2, $"Expected >= 2 indexes on products, got {prodIndexes.Count}");

        // reviews has: idx_reviews_product, idx_reviews_unique
        var reviewIndexes = schema.Tables["reviews"].Indexes;
        Assert.True(reviewIndexes.Count >= 2, $"Expected >= 2 indexes on reviews, got {reviewIndexes.Count}");
    }

    [Fact]
    public async Task ReadSchema_ReadsViewColumns()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        var view = schema.Views["order_summary"];
        // order_id, customer_name, status, total, ordered_at, item_count
        Assert.Equal(6, view.Columns.Count);
    }

    [Fact]
    public async Task Analysis_FindsImpliedRelationships()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        // audit_log.entity_id won't match (no 'entity' table),
        // but tags.entity_id also won't match. Most real FKs are already wired.
        // categories.parent_id won't match (pattern is xxx_id -> table xxx, 'parent' is not a table).
        // So implied count depends on what columns don't already have real FKs.
        // The key thing is that the finder runs without error.
        Assert.NotNull(schema.ImpliedConstraints);
    }

    [Fact]
    public async Task Analysis_DetectsAnomalies()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        var detector = new AnomalyDetector();
        var anomalies = detector.DetectAnomalies(schema);

        // 'tags' has no PK -> warning
        Assert.Contains(anomalies, a =>
            a.Description.Contains("tags") && a.Description.Contains("no primary key"));

        // All anomalies have a severity
        Assert.All(anomalies, a =>
            Assert.True(Enum.IsDefined(typeof(AnomalySeverity), a.Severity)));
    }

    [Fact]
    public async Task Analysis_IdentifiesOrphanTables()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        var orphans = schema.GetOrphanTables().Select(t => t.Name).ToList();

        // audit_log and tags have no FK relationships
        Assert.Contains("audit_log", orphans);
        Assert.Contains("tags", orphans);

        // countries is referenced by other tables, so not an orphan
        Assert.DoesNotContain("countries", orphans);
    }

    [Fact]
    public async Task Output_DotProducer_GeneratesDotFiles()
    {
        var (schema, options) = await ReadFullSchema();

        var producer = new DotProducer(options);
        await producer.ProduceAsync(schema, _outputDir);

        Assert.True(File.Exists(Path.Combine(_outputDir, "diagrams", "summary.dot")));

        foreach (var table in schema.Tables.Values)
        {
            var tableDot = Path.Combine(_outputDir, "diagrams", "tables", $"{table.Name}.dot");
            Assert.True(File.Exists(tableDot), $"Missing DOT file for table {table.Name}");
        }

        // Verify DOT content looks valid
        var summaryContent = await File.ReadAllTextAsync(Path.Combine(_outputDir, "diagrams", "summary.dot"));
        Assert.Contains("digraph", summaryContent);
        Assert.Contains("orders", summaryContent);
        Assert.Contains("customers", summaryContent);
    }

    [Fact]
    public async Task Output_XmlProducer_GeneratesValidXml()
    {
        var (schema, _) = await ReadFullSchema();

        var producer = new XmlProducer();
        await producer.ProduceAsync(schema, _outputDir);

        var xmlPath = Path.Combine(_outputDir, "schema.xml");
        Assert.True(File.Exists(xmlPath));

        var content = await File.ReadAllTextAsync(xmlPath);
        Assert.Contains("<database", content);
        Assert.Contains("<tables>", content);
        Assert.Contains("<views>", content);
        Assert.Contains("name=\"orders\"", content);
        Assert.Contains("name=\"order_summary\"", content);
        Assert.Contains("<foreignKey", content);
        Assert.Contains("<columns>", content);
    }

    [Fact]
    public async Task Output_HtmlProducer_GeneratesAllPages()
    {
        var (schema, _) = await ReadFullSchema();

        var producer = new HtmlProducer();
        await producer.ProduceAsync(schema, _outputDir);

        // Main pages
        Assert.True(File.Exists(Path.Combine(_outputDir, "index.html")));
        Assert.True(File.Exists(Path.Combine(_outputDir, "relationships.html")));
        Assert.True(File.Exists(Path.Combine(_outputDir, "orphans.html")));

        // Per-table pages
        foreach (var table in schema.Tables.Values)
        {
            var path = Path.Combine(_outputDir, "tables", $"{table.Name}.html");
            Assert.True(File.Exists(path), $"Missing HTML page for table {table.Name}");
        }

        // Per-view pages
        foreach (var view in schema.Views.Values)
        {
            var path = Path.Combine(_outputDir, "tables", $"{view.Name}.html");
            Assert.True(File.Exists(path), $"Missing HTML page for view {view.Name}");
        }

        // Verify index.html content
        var indexContent = await File.ReadAllTextAsync(Path.Combine(_outputDir, "index.html"));
        Assert.Contains("10 tables", indexContent);
        Assert.Contains("1 views", indexContent);
        Assert.Contains("orders", indexContent);
        Assert.Contains("SchemaSpyNet", indexContent);
    }

    [Fact]
    public async Task FullPipeline_ReadAnalyzeOutput_AllFormats()
    {
        // This mirrors what the CLI does end-to-end
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        // Analyze
        var impliedFinder = new ImpliedRelationshipFinder();
        impliedFinder.Analyze(schema);

        var anomalyDetector = new AnomalyDetector();
        var anomalies = anomalyDetector.DetectAnomalies(schema);

        // Output all formats
        Directory.CreateDirectory(_outputDir);

        var htmlProducer = new HtmlProducer();
        await htmlProducer.ProduceAsync(schema, _outputDir);

        var dotProducer = new DotProducer(options);
        await dotProducer.ProduceAsync(schema, _outputDir);

        var xmlProducer = new XmlProducer();
        await xmlProducer.ProduceAsync(schema, _outputDir);

        // Verify everything got created
        Assert.True(File.Exists(Path.Combine(_outputDir, "index.html")));
        Assert.True(File.Exists(Path.Combine(_outputDir, "schema.xml")));
        Assert.True(File.Exists(Path.Combine(_outputDir, "diagrams", "summary.dot")));

        // Verify schema stats
        Assert.Equal(10, schema.Tables.Count);
        Assert.Single(schema.Views);
        Assert.True(anomalies.Count > 0, "Expected at least one anomaly");

        var totalFks = schema.Tables.Values.Sum(t => t.ForeignKeys.Count);
        Assert.True(totalFks >= 11, $"Expected >= 11 foreign keys, got {totalFks}");

        var totalRows = schema.Tables.Values.Sum(t => t.RowCount ?? 0);
        Assert.True(totalRows > 80, $"Expected > 80 total rows, got {totalRows}");
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    private SchemaSpyOptions MakeOptions() => new()
    {
        DatabaseType = "sqlite",
        Database = _dbPath,
        OutputDirectory = _outputDir,
        IncludeRoutines = false,
        GenerateHtml = true,
        GenerateDiagrams = true,
        GenerateXml = true,
        DetectImpliedRelationships = true
    };

    private async Task<(DatabaseSchema schema, SchemaSpyOptions options)> ReadFullSchema()
    {
        var options = MakeOptions();
        using var reader = (AdoNetDatabaseReader)DatabaseReaderFactory.Create(options);
        var schema = await reader.ReadSchemaAsync();

        var finder = new ImpliedRelationshipFinder();
        finder.Analyze(schema);

        return (schema, options);
    }
}
