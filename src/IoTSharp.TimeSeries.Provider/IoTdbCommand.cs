using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace IoTSharp.TimeSeries.Provider;

public sealed class IoTdbCommand : DbCommand
{
    private readonly IoTdbParameterCollection _parameters = new();
    private string _commandText = string.Empty;
    private IoTdbConnection? _connection;
    private DbTransaction? _transaction;

    public IoTdbCommand()
    {
    }

    public IoTdbCommand(string commandText, IoTdbConnection connection)
    {
        CommandText = commandText;
        Connection = connection;
    }

    public new IoTdbConnection? Connection
    {
        get => _connection;
        set => _connection = value;
    }

    public new IoTdbParameterCollection Parameters => _parameters;

    [AllowNull]
    public override string CommandText
    {
        get => _commandText;
        set => _commandText = value ?? string.Empty;
    }

    public override int CommandTimeout { get; set; } = 30;

    public override CommandType CommandType { get; set; } = CommandType.Text;

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; } = UpdateRowSource.None;

    protected override DbConnection? DbConnection
    {
        get => _connection;
        set
        {
            if (value is not null and not IoTdbConnection)
            {
                throw new ArgumentException("The connection must be an IoTdbConnection.", nameof(value));
            }

            _connection = (IoTdbConnection?)value;
        }
    }

    protected override DbParameterCollection DbParameterCollection => _parameters;

    protected override DbTransaction? DbTransaction
    {
        get => _transaction;
        set
        {
            if (value is not null)
            {
                throw new NotSupportedException("The REST provider does not support transactions.");
            }

            _transaction = null;
        }
    }

    public override void Cancel()
    {
    }

    public override int ExecuteNonQuery() => ExecuteNonQueryAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        var sql = GetBoundCommandText();
        await GetConnection().ExecuteNonQueryAsync(sql, EffectiveTimeout(), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public override object? ExecuteScalar() => ExecuteScalarAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        await using var reader = (IoTdbDataReader)await ExecuteDbDataReaderAsync(CommandBehavior.SingleRow, cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.FieldCount > 0 ? reader.GetValue(0) : null;
    }

    public override void Prepare()
    {
        if (CommandType != CommandType.Text)
        {
            throw new NotSupportedException("Only text commands are supported.");
        }
    }

    protected override DbParameter CreateDbParameter() => new IoTdbParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        ExecuteDbDataReaderAsync(behavior, CancellationToken.None).GetAwaiter().GetResult();

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
    {
        var sql = GetBoundCommandText();
        return await GetConnection().ExecuteQueryAsync(sql, EffectiveTimeout(), cancellationToken).ConfigureAwait(false);
    }

    private IoTdbConnection GetConnection()
    {
        if (_connection is null)
        {
            throw new InvalidOperationException("A connection is required before executing a command.");
        }

        return _connection;
    }

    private string GetBoundCommandText()
    {
        if (CommandType != CommandType.Text)
        {
            throw new NotSupportedException("Only text commands are supported.");
        }

        if (string.IsNullOrWhiteSpace(CommandText))
        {
            throw new InvalidOperationException("CommandText must be set before execution.");
        }

        return IoTdbSqlParameterBinder.Bind(CommandText, _parameters.Cast<DbParameter>());
    }

    private TimeSpan EffectiveTimeout()
    {
        if (CommandTimeout < 0)
        {
            throw new InvalidOperationException("CommandTimeout cannot be negative.");
        }

        return TimeSpan.FromSeconds(CommandTimeout == 0 ? GetConnection().ConnectionTimeout : CommandTimeout);
    }
}
