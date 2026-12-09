using System.Collections;
using System.Data.Common;

namespace IoTSharp.TimeSeries.Provider;

public sealed class IoTdbParameterCollection : DbParameterCollection
{
    private readonly List<DbParameter> _parameters = new();

    public override int Count => _parameters.Count;

    public override object SyncRoot => ((ICollection)_parameters).SyncRoot;

    public override int Add(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is not DbParameter parameter)
        {
            throw new ArgumentException("Only DbParameter instances can be added.", nameof(value));
        }

        if (string.IsNullOrWhiteSpace(parameter.ParameterName))
        {
            throw new ArgumentException("Each parameter must have a name.", nameof(value));
        }

        if (IndexOf(parameter.ParameterName) >= 0)
        {
            throw new ArgumentException("Parameter names must be unique within a command.", nameof(value));
        }

        _parameters.Add(parameter);
        return _parameters.Count - 1;
    }

    public override void AddRange(Array values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (var value in values)
        {
            Add(value ?? throw new ArgumentException("Parameter collections cannot contain null items.", nameof(values)));
        }
    }

    public override void Clear() => _parameters.Clear();

    public override bool Contains(object value) => value is DbParameter parameter && _parameters.Contains(parameter);

    public override bool Contains(string value) => IndexOf(value) >= 0;

    public override void CopyTo(Array array, int index) => ((ICollection)_parameters).CopyTo(array, index);

    public override IEnumerator GetEnumerator() => _parameters.GetEnumerator();

    public override int IndexOf(object value) => value is DbParameter parameter ? _parameters.IndexOf(parameter) : -1;

    public override int IndexOf(string parameterName)
    {
        var normalized = NormalizeName(parameterName);
        return _parameters.FindIndex(parameter => string.Equals(NormalizeName(parameter.ParameterName), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public override void Insert(int index, object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is not DbParameter parameter || string.IsNullOrWhiteSpace(parameter.ParameterName))
        {
            throw new ArgumentException("A named DbParameter is required.", nameof(value));
        }

        if (IndexOf(parameter.ParameterName) >= 0)
        {
            throw new ArgumentException("Parameter names must be unique within a command.", nameof(value));
        }

        _parameters.Insert(index, parameter);
    }

    public override void Remove(object value)
    {
        if (value is DbParameter parameter)
        {
            _parameters.Remove(parameter);
        }
    }

    public override void RemoveAt(int index) => _parameters.RemoveAt(index);

    public override void RemoveAt(string parameterName)
    {
        var index = IndexOf(parameterName);
        if (index < 0)
        {
            throw new IndexOutOfRangeException($"Parameter '{parameterName}' was not found.");
        }

        RemoveAt(index);
    }

    protected override DbParameter GetParameter(int index) => _parameters[index];

    protected override DbParameter GetParameter(string parameterName)
    {
        var index = IndexOf(parameterName);
        if (index < 0)
        {
            throw new IndexOutOfRangeException($"Parameter '{parameterName}' was not found.");
        }

        return _parameters[index];
    }

    protected override void SetParameter(int index, DbParameter value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var duplicate = IndexOf(value.ParameterName);
        if (duplicate >= 0 && duplicate != index)
        {
            throw new ArgumentException("Parameter names must be unique within a command.", nameof(value));
        }

        _parameters[index] = value;
    }

    protected override void SetParameter(string parameterName, DbParameter value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var index = IndexOf(parameterName);
        value.ParameterName = parameterName;
        if (index < 0)
        {
            Add(value);
        }
        else
        {
            SetParameter(index, value);
        }
    }

    private static string NormalizeName(string? name)
    {
        var normalized = (name ?? string.Empty).Trim();
        return normalized.Length > 0 && normalized[0] is '@' or ':' or '$' ? normalized[1..] : normalized;
    }
}
