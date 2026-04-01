namespace SchemaSpyNet.Core;

using SchemaSpyNet.Core.Models;

public interface ISchemaAnalyzer
{
    void Analyze(DatabaseSchema schema);
}
