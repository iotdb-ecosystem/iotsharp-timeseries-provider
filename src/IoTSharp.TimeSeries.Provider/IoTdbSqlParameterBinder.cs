using System.Collections;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace IoTSharp.TimeSeries.Provider;

public static class IoTdbSqlParameterBinder
{
    public static string Bind(string sql, IEnumerable<DbParameter> parameters)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);

        var parameterMap = new Dictionary<string, DbParameter>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in parameters)
        {
            if (parameter.Direction != ParameterDirection.Input)
            {
                throw new NotSupportedException("Only input parameters are supported.");
            }

            var name = NormalizeName(parameter.ParameterName);
            if (name.Length == 0 || !parameterMap.TryAdd(name, parameter))
            {
                throw new InvalidOperationException("SQL parameter names must be non-empty and unique.");
            }
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new StringBuilder(sql.Length + parameterMap.Count * 12);
        var quote = '\0';
        var lineComment = false;
        var blockComment = false;
        for (var index = 0; index < sql.Length; index++)
        {
            var current = sql[index];
            var next = index + 1 < sql.Length ? sql[index + 1] : '\0';

            if (lineComment)
            {
                output.Append(current);
                if (current == '\n')
                {
                    lineComment = false;
                }

                continue;
            }

            if (blockComment)
            {
                output.Append(current);
                if (current == '*' && next == '/')
                {
                    output.Append(next);
                    index++;
                    blockComment = false;
                }

                continue;
            }

            if (quote != '\0')
            {
                output.Append(current);
                if (current == quote)
                {
                    if (next == quote)
                    {
                        output.Append(next);
                        index++;
                    }
                    else
                    {
                        quote = '\0';
                    }
                }
                else if (current == '\\' && next != '\0')
                {
                    output.Append(next);
                    index++;
                }

                continue;
            }

            if (current == '-' && next == '-')
            {
                output.Append(current).Append(next);
                index++;
                lineComment = true;
                continue;
            }

            if (current == '/' && next == '*')
            {
                output.Append(current).Append(next);
                index++;
                blockComment = true;
                continue;
            }

            if (current is '\'' or '"' or '`')
            {
                quote = current;
                output.Append(current);
                continue;
            }

            if (current is '@' or ':' or '$' && IsIdentifierStart(next))
            {
                var end = index + 2;
                while (end < sql.Length && IsIdentifierPart(sql[end]))
                {
                    end++;
                }

                var name = sql[(index + 1)..end];
                if (!parameterMap.TryGetValue(name, out var parameter))
                {
                    throw new InvalidOperationException($"No value was supplied for SQL parameter '{name}'.");
                }

                output.Append(ToLiteral(parameter.Value));
                used.Add(name);
                index = end - 1;
                continue;
            }

            output.Append(current);
        }

        var unused = parameterMap.Keys.Where(name => !used.Contains(name)).ToArray();
        if (unused.Length > 0)
        {
            throw new InvalidOperationException($"Unbound SQL parameters: {string.Join(", ", unused)}.");
        }

        return output.ToString();
    }

    public static string ToLiteral(object? value)
    {
        if (value is null || value == DBNull.Value)
        {
            return "NULL";
        }

        if (value is string text)
        {
            return Quote(text);
        }

        if (value is char character)
        {
            return Quote(character.ToString());
        }

        if (value is bool boolean)
        {
            return boolean ? "true" : "false";
        }

        if (value is DateTime dateTime)
        {
            var utc = dateTime.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dateTime, DateTimeKind.Utc) : dateTime.ToUniversalTime();
            return new DateTimeOffset(utc).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        }

        if (value is DateOnly dateOnly)
        {
            return Quote(dateOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (value is Guid guid)
        {
            return Quote(guid.ToString("D"));
        }

        if (value is byte[] bytes)
        {
            return "X'" + Convert.ToHexString(bytes) + "'";
        }

        if (value is Enum enumValue)
        {
            return Convert.ToInt64(enumValue, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }

        if (value is float single)
        {
            return float.IsFinite(single) ? single.ToString("R", CultureInfo.InvariantCulture) : throw new NotSupportedException("Non-finite numbers cannot be used as SQL literals.");
        }

        if (value is double doubleValue)
        {
            return double.IsFinite(doubleValue) ? doubleValue.ToString("R", CultureInfo.InvariantCulture) : throw new NotSupportedException("Non-finite numbers cannot be used as SQL literals.");
        }

        if (value is decimal decimalValue)
        {
            return decimalValue.ToString(CultureInfo.InvariantCulture);
        }

        if (value is byte or sbyte or short or ushort or int or uint or long or ulong)
        {
            if (value is ulong unsigned && unsigned > long.MaxValue)
            {
                throw new NotSupportedException("Unsigned values above Int64.MaxValue cannot be represented as a SQL integer literal.");
            }

            return Convert.ToString(value, CultureInfo.InvariantCulture)!;
        }

        if (value is IEnumerable)
        {
            throw new NotSupportedException("Collection values cannot be bound to a scalar SQL parameter.");
        }

        throw new NotSupportedException($"SQL parameter type '{value.GetType().FullName}' is not supported.");
    }

    private static string NormalizeName(string? name)
    {
        var normalized = (name ?? string.Empty).Trim();
        return normalized.Length > 0 && normalized[0] is '@' or ':' or '$' ? normalized[1..] : normalized;
    }

    private static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static bool IsIdentifierStart(char value) => value == '_' || char.IsLetter(value);

    private static bool IsIdentifierPart(char value) => value == '_' || char.IsLetterOrDigit(value);
}
