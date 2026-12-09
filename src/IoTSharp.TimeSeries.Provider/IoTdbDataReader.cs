using System.Collections;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;

namespace IoTSharp.TimeSeries.Provider;

public sealed class IoTdbDataReader : DbDataReader
{
    private readonly string[] _names;
    private readonly string[] _types;
    private readonly object?[][] _rows;
    private int _rowIndex = -1;
    private bool _closed;

    private IoTdbDataReader(string[] names, string[] types, object?[][] rows)
    {
        _names = names;
        _types = types;
        _rows = rows;
    }

    public override int Depth => 0;

    public override int FieldCount => _names.Length;

    public override bool HasRows => _rows.Length > 0;

    public override bool IsClosed => _closed;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => GetValue(GetOrdinal(name));

    public override void Close() => _closed = true;

    public override DataTable GetSchemaTable()
    {
        var schema = new DataTable("SchemaTable");
        schema.Columns.Add("ColumnName", typeof(string));
        schema.Columns.Add("ColumnOrdinal", typeof(int));
        schema.Columns.Add("DataType", typeof(Type));
        schema.Columns.Add("DataTypeName", typeof(string));
        for (var index = 0; index < FieldCount; index++)
        {
            schema.Rows.Add(_names[index], index, GetFieldType(index), GetDataTypeName(index));
        }

        return schema;
    }

    public override bool NextResult() => false;

    public override bool Read()
    {
        if (_closed)
        {
            throw new InvalidOperationException("The reader is closed.");
        }

        if (_rowIndex + 1 >= _rows.Length)
        {
            return false;
        }

        _rowIndex++;
        return true;
    }

    public override Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Read());
    }

    public override bool GetBoolean(int ordinal) => Convert.ToBoolean(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override byte GetByte(int ordinal) => Convert.ToByte(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
    {
        var bytes = GetValue(ordinal) as byte[] ?? throw new InvalidCastException("The selected column does not contain binary data.");
        if (buffer is null)
        {
            return bytes.Length;
        }

        var available = Math.Max(0, bytes.Length - checked((int)dataOffset));
        var count = Math.Min(available, length);
        Array.Copy(bytes, dataOffset, buffer, bufferOffset, count);
        return count;
    }

    public override char GetChar(int ordinal) => Convert.ToChar(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
    {
        var chars = GetString(ordinal).ToCharArray();
        if (buffer is null)
        {
            return chars.Length;
        }

        var available = Math.Max(0, chars.Length - checked((int)dataOffset));
        var count = Math.Min(available, length);
        Array.Copy(chars, dataOffset, buffer, bufferOffset, count);
        return count;
    }

    public override string GetDataTypeName(int ordinal) => _types[ordinal];

    public override DateTime GetDateTime(int ordinal)
    {
        var value = GetValue(ordinal);
        return value is long milliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime
            : Convert.ToDateTime(value, CultureInfo.InvariantCulture);
    }

    public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override double GetDouble(int ordinal) => Convert.ToDouble(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override float GetFloat(int ordinal) => Convert.ToSingle(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override Guid GetGuid(int ordinal) => GetValue(ordinal) is Guid guid ? guid : Guid.Parse(GetString(ordinal));

    public override short GetInt16(int ordinal) => Convert.ToInt16(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override int GetInt32(int ordinal) => Convert.ToInt32(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override long GetInt64(int ordinal) => Convert.ToInt64(GetValue(ordinal), CultureInfo.InvariantCulture);

    public override string GetName(int ordinal) => _names[ordinal];

    public override int GetOrdinal(string name)
    {
        for (var index = 0; index < _names.Length; index++)
        {
            if (string.Equals(_names[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        throw new IndexOutOfRangeException($"Column '{name}' was not found.");
    }

    public override string GetString(int ordinal) => Convert.ToString(GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;

    public override object GetValue(int ordinal)
    {
        if (_rowIndex < 0 || _rowIndex >= _rows.Length)
        {
            throw new InvalidOperationException("Read must position the reader on a row before accessing values.");
        }

        var value = _rows[_rowIndex][ordinal];
        return value ?? DBNull.Value;
    }

    public override int GetValues(object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var count = Math.Min(values.Length, FieldCount);
        for (var index = 0; index < count; index++)
        {
            values[index] = GetValue(index);
        }

        return count;
    }

    public override Type GetFieldType(int ordinal) => _types[ordinal].ToUpperInvariant() switch
    {
        "BOOLEAN" => typeof(bool),
        "INT32" => typeof(int),
        "INT64" or "TIMESTAMP" => typeof(long),
        "FLOAT" => typeof(float),
        "DOUBLE" => typeof(double),
        "BLOB" => typeof(byte[]),
        _ => typeof(string)
    };

    public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;

    public override IEnumerator GetEnumerator() => new DbEnumerator(this, false);

    public override Stream GetStream(int ordinal)
    {
        var value = GetValue(ordinal);
        return value is byte[] bytes ? new MemoryStream(bytes, writable: false) : throw new InvalidCastException("The selected column does not contain binary data.");
    }

    public override TextReader GetTextReader(int ordinal) => new StringReader(GetString(ordinal));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Close();
        }

        base.Dispose(disposing);
    }

    internal static IoTdbDataReader FromJson(JsonDocument document)
    {
        var root = document.RootElement;
        if (TryGetProperty(root, "data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            root = data;
        }

        var names = ReadStringArray(root, "columnNames");
        var types = ReadStringArray(root, "columnTypes");
        if (types.Length < names.Length)
        {
            Array.Resize(ref types, names.Length);
            for (var index = 0; index < types.Length; index++)
            {
                types[index] ??= "TEXT";
            }
        }

        var rows = new List<object?[]>();
        if (TryGetProperty(root, "values", out var values) && values.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in values.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var rowValues = row.EnumerateArray().Take(names.Length).ToArray();
                var converted = new object?[names.Length];
                for (var index = 0; index < rowValues.Length; index++)
                {
                    converted[index] = ConvertElement(rowValues[index], types[index]);
                }

                rows.Add(converted);
            }
        }

        return new IoTdbDataReader(names, types, rows.ToArray());
    }

    private static object? ConvertElement(JsonElement value, string type) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => ConvertString(value.GetString()!, type),
        JsonValueKind.Number => ConvertNumber(value, type),
        _ => value.Clone()
    };

    private static object ConvertString(string value, string type)
    {
        if (type.Equals("TIMESTAMP", StringComparison.OrdinalIgnoreCase) && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds))
        {
            return milliseconds;
        }

        return value;
    }

    private static object ConvertNumber(JsonElement value, string type) => type.ToUpperInvariant() switch
    {
        "INT32" => value.GetInt32(),
        "INT64" or "TIMESTAMP" => value.GetInt64(),
        "FLOAT" => value.GetSingle(),
        "DOUBLE" => value.GetDouble(),
        _ when value.TryGetInt64(out var integer) => integer,
        _ => value.GetDouble()
    };

    private static string[] ReadStringArray(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var property) || property.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        return property.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty).ToArray();
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
