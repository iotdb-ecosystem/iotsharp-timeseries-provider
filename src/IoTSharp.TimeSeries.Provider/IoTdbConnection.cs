using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace IoTSharp.TimeSeries.Provider;

public sealed class IoTdbConnection : DbConnection
{
    private static readonly HashSet<string> AllowedConnectionOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Endpoint", "Model", "ApiVersion", "Username", "Password", "TimeoutSeconds", "MaxResponseBytes"
    };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private string _connectionString = string.Empty;
    private ConnectionState _state = ConnectionState.Closed;
    private Uri _endpoint = new("http://localhost");
    private string? _username;
    private string? _password;
    private int _timeoutSeconds = 30;
    private int _maxResponseBytes = 16 * 1024 * 1024;

    public IoTdbConnection() : this(string.Empty)
    {
    }

    public IoTdbConnection(string connectionString) : this(connectionString, null)
    {
    }

    public IoTdbConnection(string connectionString, HttpClient? httpClient)
    {
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            ConnectionString = connectionString;
        }
    }

    [AllowNull]
    public override string ConnectionString
    {
        get => _connectionString;
        set
        {
            if (_state == ConnectionState.Open)
            {
                throw new InvalidOperationException("Close the connection before changing its connection string.");
            }

            var builder = new DbConnectionStringBuilder { ConnectionString = value ?? string.Empty };
            var unknownOptions = builder.Keys.Cast<string>().Where(key => !AllowedConnectionOptions.Contains(key)).ToArray();
            if (unknownOptions.Length > 0)
            {
                throw new ArgumentException($"Unsupported connection-string option '{unknownOptions[0]}'.", nameof(value));
            }

            var endpoint = ReadString(builder, "Endpoint");
            var model = ReadString(builder, "Model");
            var restVersion = ReadString(builder, "ApiVersion", "v1");
            var username = ReadString(builder, "Username");
            var password = ReadString(builder, "Password");
            var timeout = ReadString(builder, "TimeoutSeconds", "30");
            var maxResponseBytes = ReadString(builder, "MaxResponseBytes", (16 * 1024 * 1024).ToString(CultureInfo.InvariantCulture));

            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var parsedEndpoint) ||
                (parsedEndpoint.Scheme != Uri.UriSchemeHttp && parsedEndpoint.Scheme != Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(parsedEndpoint.UserInfo) || !string.IsNullOrEmpty(parsedEndpoint.Query) || !string.IsNullOrEmpty(parsedEndpoint.Fragment))
            {
                throw new ArgumentException("Endpoint must be an absolute HTTP or HTTPS base URL without a query or fragment.", nameof(value));
            }

            if (!Enum.TryParse<IoTdbModel>(model, true, out var parsedModel))
            {
                throw new ArgumentException("Model must be Tree or Table.", nameof(value));
            }

            restVersion = restVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? restVersion[1..] : restVersion;
            if (!Enum.TryParse<IoTdbRestVersion>("V" + restVersion, true, out var parsedVersion))
            {
                throw new ArgumentException("ApiVersion must be v1 or v2.", nameof(value));
            }

            if (!int.TryParse(timeout, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedTimeout) || parsedTimeout is < 1 or > 300)
            {
                throw new ArgumentException("TimeoutSeconds must be between 1 and 300.", nameof(value));
            }

            if (!int.TryParse(maxResponseBytes, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedMaxResponseBytes) || parsedMaxResponseBytes is < 1024 or > 134217728)
            {
                throw new ArgumentException("MaxResponseBytes must be between 1024 and 134217728.", nameof(value));
            }

            if (string.IsNullOrEmpty(username) != string.IsNullOrEmpty(password))
            {
                throw new ArgumentException("Username and Password must either both be set or both be empty.", nameof(value));
            }

            if (username.Contains(':'))
            {
                throw new ArgumentException("Username cannot contain a colon when using Basic authentication.", nameof(value));
            }

            _endpoint = parsedEndpoint;
            _username = username;
            _password = password;
            _timeoutSeconds = parsedTimeout;
            _maxResponseBytes = parsedMaxResponseBytes;
            Model = parsedModel;
            ApiVersion = parsedVersion;
            _connectionString = builder.ConnectionString;
        }
    }

    public IoTdbModel Model { get; private set; } = IoTdbModel.Tree;

    public IoTdbRestVersion ApiVersion { get; private set; } = IoTdbRestVersion.V1;

    public override string Database => string.Empty;

    public override string DataSource => _endpoint.ToString().TrimEnd('/');

    public override string ServerVersion => "REST";

    public override ConnectionState State => _state;

    public override int ConnectionTimeout => _timeoutSeconds;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException("REST requests select their database in SQL.");

    public override void Close() => _state = ConnectionState.Closed;

    public override void Open()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("ConnectionString must be set before opening the connection.");
        }

        _state = ConnectionState.Open;
    }

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Open();
        return Task.CompletedTask;
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        throw new NotSupportedException("The REST provider does not support transactions.");

    protected override DbCommand CreateDbCommand() => new IoTdbCommand { Connection = this };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Close();
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        Close();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }

        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    internal async Task<IoTdbDataReader> ExecuteQueryAsync(string sql, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var response = await SendSqlAsync("query", sql, timeout, cancellationToken).ConfigureAwait(false);
        return IoTdbDataReader.FromJson(response);
    }

    internal async Task ExecuteNonQueryAsync(string sql, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var _ = await SendSqlAsync("nonQuery", sql, timeout, cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonDocument> SendSqlAsync(string operation, string sql, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_state != ConnectionState.Open)
        {
            throw new InvalidOperationException("Open the connection before executing a command.");
        }

        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new InvalidOperationException("CommandText must be set before execution.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildUri(operation));
        request.Content = new StringContent(JsonSerializer.Serialize(new { sql }), Encoding.UTF8, "application/json");
        if (!string.IsNullOrEmpty(_username))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_username}:{_password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"REST request failed with HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        }

        var body = await ReadBoundedBodyAsync(response, timeoutSource.Token).ConfigureAwait(false);
        var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (TryGetProperty(root, "code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var codeValue) && codeValue != 200)
        {
            document.Dispose();
            throw new InvalidOperationException($"The server rejected the request with code {codeValue.ToString(CultureInfo.InvariantCulture)}.");
        }

        return document;
    }

    private async Task<string> ReadBoundedBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is long contentLength && contentLength > _maxResponseBytes)
        {
            throw new InvalidOperationException($"REST response exceeds the configured {_maxResponseBytes.ToString(CultureInfo.InvariantCulture)} byte limit.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream(Math.Min(_maxResponseBytes, 64 * 1024));
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (output.Length + read > _maxResponseBytes)
            {
                throw new InvalidOperationException($"REST response exceeds the configured {_maxResponseBytes.ToString(CultureInfo.InvariantCulture)} byte limit.");
            }

            output.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, checked((int)output.Length));
    }

    private Uri BuildUri(string operation)
    {
        var endpoint = DataSource;
        var api = ApiVersion == IoTdbRestVersion.V1 ? "v1" : "v2";
        return new Uri($"{endpoint}/rest/{api}/{operation}", UriKind.Absolute);
    }

    private static string ReadString(DbConnectionStringBuilder builder, string key, string defaultValue = "") =>
        builder.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? defaultValue : defaultValue;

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
