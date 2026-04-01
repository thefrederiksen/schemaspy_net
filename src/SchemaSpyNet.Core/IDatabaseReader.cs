namespace SchemaSpyNet.Core;

using SchemaSpyNet.Core.Models;

public interface IDatabaseReader
{
    Task<DatabaseSchema> ReadSchemaAsync(CancellationToken cancellationToken = default);
}
