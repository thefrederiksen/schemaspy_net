namespace SchemaSpyNet.Core.Models;

public class Routine
{
    public string Name { get; set; } = string.Empty;
    public string? Schema { get; set; }
    public RoutineType Type { get; set; }
    public string? Definition { get; set; }
    public string? Comment { get; set; }
    public string? ReturnType { get; set; }
    public List<RoutineParameter> Parameters { get; } = new();

    public string FullName => Schema != null ? $"{Schema}.{Name}" : Name;
}

public class RoutineParameter
{
    public string Name { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public ParameterDirection Direction { get; set; }
    public int OrdinalPosition { get; set; }
}

public enum RoutineType
{
    Procedure,
    Function
}

public enum ParameterDirection
{
    In,
    Out,
    InOut,
    Return
}
