using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace IoTSharp.TimeSeries.Provider;

public sealed class IoTdbParameter : DbParameter
{
    private DbType _dbType = DbType.Object;
    private ParameterDirection _direction = ParameterDirection.Input;
    private string _parameterName = string.Empty;
    private string _sourceColumn = string.Empty;
    private object? _value;

    public IoTdbParameter()
    {
    }

    public IoTdbParameter(string parameterName, object? value)
    {
        ParameterName = parameterName;
        Value = value;
    }

    public override DbType DbType
    {
        get => _dbType;
        set => _dbType = value;
    }

    public override ParameterDirection Direction
    {
        get => _direction;
        set => _direction = value;
    }

    public override bool IsNullable { get; set; }

    [AllowNull]
    public override string ParameterName
    {
        get => _parameterName;
        set => _parameterName = value ?? string.Empty;
    }

    [AllowNull]
    public override string SourceColumn
    {
        get => _sourceColumn;
        set => _sourceColumn = value ?? string.Empty;
    }

    public override object? Value
    {
        get => _value;
        set => _value = value;
    }

    public override bool SourceColumnNullMapping { get; set; }

    public override int Size { get; set; }

    public override DataRowVersion SourceVersion { get; set; } = DataRowVersion.Current;

    public override void ResetDbType() => _dbType = DbType.Object;
}
