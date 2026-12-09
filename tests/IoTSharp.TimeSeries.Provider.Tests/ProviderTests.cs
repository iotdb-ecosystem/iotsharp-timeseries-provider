using System.Data;
using System.Net;
using System.Text;
using System.Text.Json;
using IoTSharp.TimeSeries.Provider;
using Xunit;

namespace IoTSharp.TimeSeries.Provider.Tests;

public sealed class ProviderTests
{
    [Fact]
    public async Task TreeCommandUsesSelectedRestVersionAndBindsValuesSafely()
    {
        HttpRequestMessage? sentRequest = null;
        string? sentSql = null;
        var handler = new DelegateHandler(request =>
        {
            sentRequest = request;
            using var payload = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            sentSql = payload.RootElement.GetProperty("sql").GetString();
            return JsonResponse("""
                {"code":200,"columnNames":["Time","status"],"columnTypes":["TIMESTAMP","TEXT"],"values":[[1700000000000,"ready"]]}
                """);
        });
        using var client = new HttpClient(handler);
        using var connection = new IoTdbConnection("Endpoint=http://127.0.0.1:18080;Username=reader;Password=p@ss;Model=Tree;ApiVersion=v2", client);
        await connection.OpenAsync(CancellationToken.None);

        using var command = (IoTdbCommand)connection.CreateCommand();
        command.CommandText = "SELECT status FROM root.factory.device WHERE status = @value AND note = '@ignored' -- @comment\n";
        command.Parameters.Add(new IoTdbParameter("@value", "ready' OR 1=1 --"));
        await using var reader = (IoTdbDataReader)await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync(CancellationToken.None));
        Assert.Equal(1700000000000L, reader.GetInt64(0));
        Assert.Equal("ready", reader.GetString(1));
        Assert.Equal("/rest/v2/query", sentRequest!.RequestUri!.AbsolutePath);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("reader:p@ss")), sentRequest.Headers.Authorization!.ToString());
        Assert.Contains("status = 'ready'' OR 1=1 --'", sentSql, StringComparison.Ordinal);
        Assert.Contains("note = '@ignored' -- @comment", sentSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TableCommandUsesConfiguredVersionAndMapsResponseColumns()
    {
        var handler = new DelegateHandler(_ => JsonResponse("""
            {"code":200,"data":{"columnNames":["time","device","reading"],"columnTypes":["TIMESTAMP","STRING","DOUBLE"],"values":[[1700000001000,"pump-1",21.5]]}}
            """));
        using var client = new HttpClient(handler);
        using var connection = new IoTdbConnection("Endpoint=http://127.0.0.1:18080;Model=Table;ApiVersion=v1", client);
        connection.Open();

        using var command = (IoTdbCommand)connection.CreateCommand();
        command.CommandText = "SELECT time, device, reading FROM measurements LIMIT 10";
        using var reader = (IoTdbDataReader)command.ExecuteReader();

        Assert.Equal(typeof(long), reader.GetFieldType(0));
        Assert.Equal(typeof(string), reader.GetFieldType(1));
        Assert.Equal(typeof(double), reader.GetFieldType(2));
        Assert.True(reader.Read());
        Assert.Equal(1700000001000L, reader.GetInt64(0));
        Assert.Equal("pump-1", reader["DEVICE"]);
        Assert.Equal(21.5, reader.GetDouble(2));
    }

    [Fact]
    public async Task NonQueryUsesTheConfiguredRestVersion()
    {
        HttpRequestMessage? sentRequest = null;
        var handler = new DelegateHandler(request =>
        {
            sentRequest = request;
            return JsonResponse("""{"code":200,"message":"SUCCESS"}""");
        });
        using var client = new HttpClient(handler);
        using var connection = new IoTdbConnection("Endpoint=http://127.0.0.1:18080;Model=Tree;ApiVersion=v1", client);
        connection.Open();

        using var command = (IoTdbCommand)connection.CreateCommand();
        command.CommandText = "CREATE DATABASE root.factory";
        Assert.Equal(0, await command.ExecuteNonQueryAsync(CancellationToken.None));
        Assert.Equal("/rest/v1/nonQuery", sentRequest!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public void InsertBuilderProducesModelSpecificSqlAndParameters()
    {
        var fields = new Dictionary<string, object?>
        {
            ["temperature"] = 18.75,
            ["status"] = "ready"
        };

        var tree = IoTdbSqlBuilder.CreateInsert(IoTdbModel.Tree, "root.factory.device", 1700000000000L, fields);
        var table = IoTdbSqlBuilder.CreateInsert(IoTdbModel.Table, "measurements", 1700000000000L, fields);

        Assert.Equal("INSERT INTO root.factory.device (timestamp, temperature, status) VALUES (@time, @p0, @p1)", tree.CommandText);
        Assert.Equal("INSERT INTO measurements (time, temperature, status) VALUES (@time, @p0, @p1)", table.CommandText);
        Assert.Equal(18.75, tree.Parameters["@p0"]);
        Assert.Equal("ready", table.Parameters["@p1"]);
    }

    [Fact]
    public void SchemaBuildersValidateIdentifiersAndModelRoles()
    {
        Assert.Equal("CREATE DATABASE root.factory", IoTdbSqlBuilder.CreateTreeDatabase("root.factory"));
        Assert.Equal(
            "CREATE TIMESERIES root.factory.device.temperature WITH DATATYPE=DOUBLE, ENCODING=PLAIN, COMPRESSOR=LZ4",
            IoTdbSqlBuilder.CreateTreeTimeseries("root.factory.device", "temperature", IoTdbDataType.Double));
        Assert.Equal(
            "CREATE TABLE measurements (device STRING TAG, site STRING ATTRIBUTE, reading DOUBLE FIELD)",
            IoTdbSqlBuilder.CreateTable("measurements", new[]
            {
                new IoTdbColumn("device", IoTdbDataType.String, IoTdbColumnRole.Tag),
                new IoTdbColumn("site", IoTdbDataType.String, IoTdbColumnRole.Attribute),
                new IoTdbColumn("reading", IoTdbDataType.Double, IoTdbColumnRole.Field)
            }));

        Assert.Throws<ArgumentException>(() => IoTdbSqlBuilder.CreateInsert(IoTdbModel.Tree, "root.factory.device; DROP", 1, new Dictionary<string, object?> { ["value"] = 1 }));
        Assert.Throws<ArgumentException>(() => IoTdbSqlBuilder.CreateTable("measurements;DROP", new[] { new IoTdbColumn("reading", IoTdbDataType.Double, IoTdbColumnRole.Field) }));
    }

    [Fact]
    public void ProviderFactorySupportsAdoNetRegistration()
    {
        IoTdbProvider.Register();
        var factory = System.Data.Common.DbProviderFactories.GetFactory(IoTdbProvider.InvariantName);

        Assert.Same(IoTdbProviderFactory.Instance, factory);
        Assert.IsType<IoTdbConnection>(factory.CreateConnection());
        Assert.IsType<IoTdbCommand>(factory.CreateCommand());
        Assert.IsType<IoTdbParameter>(factory.CreateParameter());
    }

    [Fact]
    public void ParameterBinderSkipsQuotedTextAndComments()
    {
        var sql = IoTdbSqlParameterBinder.Bind(
            "SELECT '@missing', \"@column\" FROM measurements WHERE value = @actual /* @comment */ -- @line\n",
            new[] { new IoTdbParameter("@actual", 15.75m) });

        Assert.Contains("value = 15.75", sql, StringComparison.Ordinal);
        Assert.Contains("'@missing'", sql, StringComparison.Ordinal);
        Assert.Contains("/* @comment */ -- @line", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QueryRejectsNonSuccessEnvelopeAndOversizedResponse()
    {
        var errorHandler = new DelegateHandler(_ => JsonResponse("""{"code":600,"message":"invalid statement"}"""));
        using var errorClient = new HttpClient(errorHandler);
        using var errorConnection = new IoTdbConnection("Endpoint=http://127.0.0.1:18080;Model=Tree", errorClient);
        errorConnection.Open();
        using var errorCommand = (IoTdbCommand)errorConnection.CreateCommand();
        errorCommand.CommandText = "SELECT * FROM root.factory.device LIMIT 1";
        await Assert.ThrowsAsync<InvalidOperationException>(() => errorCommand.ExecuteReaderAsync());

        var oversizedHandler = new DelegateHandler(_ => JsonResponse("{" + new string(' ', 1500) + "}"));
        using var oversizedClient = new HttpClient(oversizedHandler);
        using var oversizedConnection = new IoTdbConnection("Endpoint=http://127.0.0.1:18080;Model=Tree;MaxResponseBytes=1024", oversizedClient);
        oversizedConnection.Open();
        using var oversizedCommand = (IoTdbCommand)oversizedConnection.CreateCommand();
        oversizedCommand.CommandText = "SELECT * FROM root.factory.device LIMIT 1";
        await Assert.ThrowsAsync<InvalidOperationException>(() => oversizedCommand.ExecuteReaderAsync());
    }

    [Theory]
    [InlineData("Endpoint=https://user:pass@example.test;Model=Tree")]
    [InlineData("Endpoint=http://example.test;Model=Tree;TimeuotSeconds=10")]
    [InlineData("Endpoint=http://example.test;Model=Tree;Username=user:part;Password=secret")]
    public void ConnectionRejectsUnsafeOrMisspelledOptions(string connectionString) =>
        Assert.Throws<ArgumentException>(() => new IoTdbConnection(connectionString));

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(callback(request));
        }
    }
}
