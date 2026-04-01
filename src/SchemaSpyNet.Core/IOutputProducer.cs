namespace SchemaSpyNet.Core;

using SchemaSpyNet.Core.Models;

public interface IOutputProducer
{
    Task ProduceAsync(DatabaseSchema schema, string outputDirectory, CancellationToken cancellationToken = default);
}
