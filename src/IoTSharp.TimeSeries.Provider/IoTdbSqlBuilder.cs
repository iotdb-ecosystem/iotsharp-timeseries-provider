using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IoTSharp.TimeSeries.Provider;

public static partial class IoTdbSqlBuilder
{
    private static readonly Regex IdentifierPattern = IdentifierRegex();

    public static IoTdbSqlStatement CreateInsert(
        IoTdbModel model,
        string target,
        long timestamp,
        IReadOnlyDictionary<string, object?> measurements)
    {
        ArgumentNullException.ThrowIfNull(measurements);
        ValidateTarget(model, target);
        if (measurements.Count == 0)
        {
            throw new ArgumentException("At least one measurement is required.", nameof(measurements));
        }

        var columns = new List<string> { model == IoTdbModel.Tree ? "timestamp" : "time" };
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["@time"] = timestamp };
        var values = new List<string> { "@time" };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parameterIndex = 0;
        foreach (var measurement in measurements)
        {
            ValidateIdentifier(measurement.Key, nameof(measurements));
            if (string.Equals(measurement.Key, "time", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(measurement.Key, "timestamp", StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(measurement.Key))
            {
                throw new ArgumentException("Measurement names must be unique and cannot replace the time column.", nameof(measurements));
            }

            var parameterName = $"@p{parameterIndex++}";
            columns.Add(measurement.Key);
            values.Add(parameterName);
            parameters.Add(parameterName, measurement.Value);
        }

        var sql = $"INSERT INTO {target} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", values)})";
        return new IoTdbSqlStatement(sql, new ReadOnlyDictionary<string, object?>(parameters));
    }

    public static string CreateTreeDatabase(string databasePath)
    {
        ValidateTreePath(databasePath, minimumSegments: 2, nameof(databasePath));
        return $"CREATE DATABASE {databasePath}";
    }

    public static string CreateTreeTimeseries(string devicePath, string measurement, IoTdbDataType type)
    {
        ValidateTreePath(devicePath, minimumSegments: 3, nameof(devicePath));
        ValidateIdentifier(measurement, nameof(measurement));
        var typeName = TypeName(type, IoTdbModel.Tree);
        return $"CREATE TIMESERIES {devicePath}.{measurement} WITH DATATYPE={typeName}, ENCODING=PLAIN, COMPRESSOR=LZ4";
    }

    public static string CreateTable(string tableName, IReadOnlyCollection<IoTdbColumn> columns)
    {
        ValidateTableName(tableName, nameof(tableName));
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0)
        {
            throw new ArgumentException("At least one column is required.", nameof(columns));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definitions = new List<string>(columns.Count);
        foreach (var column in columns)
        {
            ValidateIdentifier(column.Name, nameof(columns));
            if (string.Equals(column.Name, "time", StringComparison.OrdinalIgnoreCase) || !seen.Add(column.Name))
            {
                throw new ArgumentException("Column names must be unique and cannot replace the implicit time column.", nameof(columns));
            }

            var role = column.Role switch
            {
                IoTdbColumnRole.Tag => "TAG",
                IoTdbColumnRole.Attribute => "ATTRIBUTE",
                IoTdbColumnRole.Field => "FIELD",
                _ => throw new ArgumentOutOfRangeException(nameof(columns), "Unsupported column role.")
            };
            definitions.Add($"{column.Name} {TypeName(column.Type, IoTdbModel.Table)} {role}");
        }

        return $"CREATE TABLE {tableName} ({string.Join(", ", definitions)})";
    }

    public static string TypeName(IoTdbDataType type, IoTdbModel model) => type switch
    {
        IoTdbDataType.Boolean => "BOOLEAN",
        IoTdbDataType.Int32 => "INT32",
        IoTdbDataType.Int64 => "INT64",
        IoTdbDataType.Float => "FLOAT",
        IoTdbDataType.Double => "DOUBLE",
        IoTdbDataType.String when model == IoTdbModel.Table => "STRING",
        IoTdbDataType.String or IoTdbDataType.Text => "TEXT",
        IoTdbDataType.Timestamp => "TIMESTAMP",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported data type.")
    };

    private static void ValidateTarget(IoTdbModel model, string target)
    {
        if (model == IoTdbModel.Tree)
        {
            ValidateTreePath(target, minimumSegments: 3, nameof(target));
            return;
        }

        ValidateTableName(target, nameof(target));
    }

    private static void ValidateTreePath(string path, int minimumSegments, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);
        var parts = path.Split('.');
        if (parts.Length < minimumSegments || !string.Equals(parts[0], "root", StringComparison.Ordinal) || parts.Any(part => !IdentifierPattern.IsMatch(part)))
        {
            throw new ArgumentException("Tree paths must be absolute, valid identifiers below root.", parameterName);
        }
    }

    private static void ValidateTableName(string name, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, parameterName);
        var parts = name.Split('.');
        if (parts.Length > 2 || parts.Any(part => !IdentifierPattern.IsMatch(part)))
        {
            throw new ArgumentException("Table names may contain one optional database qualifier and valid identifiers only.", parameterName);
        }
    }

    private static void ValidateIdentifier(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (!IdentifierPattern.IsMatch(value))
        {
            throw new ArgumentException("Identifiers must use letters, digits, and underscores and cannot start with a digit.", parameterName);
        }
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();
}

public static class IoTdbProvider
{
    public const string InvariantName = "IoTSharp.TimeSeries.Provider";

    public static void Register() => DbProviderFactories.RegisterFactory(InvariantName, IoTdbProviderFactory.Instance);
}

public sealed class IoTdbProviderFactory : DbProviderFactory
{
    public static IoTdbProviderFactory Instance { get; } = new();

    private IoTdbProviderFactory()
    {
    }

    public override DbConnection CreateConnection() => new IoTdbConnection();

    public override DbCommand CreateCommand() => new IoTdbCommand();

    public override DbParameter CreateParameter() => new IoTdbParameter();

    public override DbConnectionStringBuilder CreateConnectionStringBuilder() => new DbConnectionStringBuilder();
}
