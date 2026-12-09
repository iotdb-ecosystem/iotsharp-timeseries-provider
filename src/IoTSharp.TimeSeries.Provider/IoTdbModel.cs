namespace IoTSharp.TimeSeries.Provider;

public enum IoTdbModel
{
    Tree,
    Table
}

public enum IoTdbRestVersion
{
    V1,
    V2
}

public enum IoTdbColumnRole
{
    Tag,
    Attribute,
    Field
}

public enum IoTdbDataType
{
    Boolean,
    Int32,
    Int64,
    Float,
    Double,
    String,
    Text,
    Timestamp
}

public sealed record IoTdbColumn(string Name, IoTdbDataType Type, IoTdbColumnRole Role);

public sealed record IoTdbSqlStatement(string CommandText, IReadOnlyDictionary<string, object?> Parameters);
