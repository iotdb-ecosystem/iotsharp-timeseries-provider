# IoTSharp Time-Series Provider

A small ADO.NET provider for Apache IoTDB Tree and Table models over REST. It exposes `DbConnection`, `DbCommand`, `DbParameter`, `DbDataReader`, and `DbProviderFactory` types without requiring a native client library.

## Requirements

- .NET 9.0 or later
- An Apache IoTDB 2.x REST endpoint with the selected REST API version enabled

## Install

Add the project or package reference:

```xml
<PackageReference Include="IoTSharp.TimeSeries.Provider" Version="1.0.0" />
```

## Connect

Resolve the endpoint and credentials from application configuration or a secret provider. Do not place real credentials in source control.

```csharp
using System.Data.Common;
using IoTSharp.TimeSeries.Provider;

var settings = new DbConnectionStringBuilder
{
    ["Endpoint"] = Environment.GetEnvironmentVariable("IOTDB_REST_URL") ?? throw new InvalidOperationException("Missing REST endpoint."),
    ["Username"] = Environment.GetEnvironmentVariable("IOTDB_USERNAME") ?? throw new InvalidOperationException("Missing username."),
    ["Password"] = Environment.GetEnvironmentVariable("IOTDB_PASSWORD") ?? throw new InvalidOperationException("Missing password."),
    ["Model"] = "Tree",
    ["ApiVersion"] = "v1",
    ["TimeoutSeconds"] = 30,
    ["MaxResponseBytes"] = 16777216
};
var connection = new IoTdbConnection(settings.ConnectionString);
await connection.OpenAsync();

await using var command = (IoTdbCommand)connection.CreateCommand();
command.CommandText = "SELECT temperature FROM root.factory.device WHERE time >= @from LIMIT 100";
command.Parameters.Add(new IoTdbParameter("@from", DateTimeOffset.UtcNow.AddHours(-1)));

await using var reader = await command.ExecuteReaderAsync();
while (await reader.ReadAsync())
{
    var timestamp = reader.GetInt64(0);
    var temperature = reader.GetDouble(1);
}

await connection.DisposeAsync();
```

`Model` selects Tree or Table semantics for the SQL builder. `ApiVersion` selects the REST route (`v1` or `v2`) and can be used with either model. The server deployment must expose the selected route. The endpoint should use HTTPS in production; the default `HttpClient` certificate validation is retained.
`TimeoutSeconds` defaults to 30 and is limited to 300. `MaxResponseBytes` defaults to 16 MiB and can be configured from 1 KiB to 128 MiB. Queries should still use model-appropriate filters and a `LIMIT` when a bounded row count is possible.

## Writes and schema

Use `IoTdbSqlBuilder` for validated model-specific DDL and parameterized inserts:

```csharp
var insert = IoTdbSqlBuilder.CreateInsert(
    IoTdbModel.Tree,
    "root.factory.device",
    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    new Dictionary<string, object?>
    {
        ["temperature"] = 21.5,
        ["status"] = "ready"
    });

await using var write = new IoTdbCommand(insert.CommandText, connection);
foreach (var parameter in insert.Parameters)
{
    write.Parameters.Add(new IoTdbParameter(parameter.Key, parameter.Value));
}

await write.ExecuteNonQueryAsync();
```

Tree schema helpers include `CreateTreeDatabase` and `CreateTreeTimeseries`. Table schema uses `CreateTable` with explicit `TAG`, `ATTRIBUTE`, and `FIELD` column roles. Identifiers are restricted to letters, digits, and underscores to prevent SQL injection through names.

## ADO.NET registration

```csharp
IoTdbProvider.Register();
var factory = System.Data.Common.DbProviderFactories.GetFactory(IoTdbProvider.InvariantName);
using var dbConnection = factory.CreateConnection();
dbConnection!.ConnectionString = connectionString;
dbConnection.Open();
```

## Parameter handling

The REST SQL endpoint accepts SQL text rather than protocol-level bind values. This provider lexes named `@parameter` placeholders and serializes supported scalar values using invariant formatting and SQL string escaping. Placeholders inside quoted text or comments are left unchanged. This is client-side binding, not a server-side prepared statement. Use input parameters only; collection values and non-finite numbers are rejected.

## Validation

Run the focused offline test suite:

```sh
dotnet test tests/IoTSharp.TimeSeries.Provider.Tests/IoTSharp.TimeSeries.Provider.Tests.csproj
```

The suite validates request routing, response mapping, parameter handling, schema generation, and provider registration using a fake HTTP handler. It does not replace a live-server compatibility check for the server version and REST routes configured in production.

## Scope

This package provides the ADO.NET connection and command surface. It does not include EF Core model conventions, transaction semantics, connection pooling, retry policies, or an ORM adapter.

## Provenance

This project is the Apache IoTDB counterpart of [`IoTSharp/TaosConnector`](https://github.com/IoTSharp/TaosConnector), a TDengine ORM provider integration. Upstream is licensed under MIT; any upstream code adapted for IoTDB remains under that license. Attribution is recorded in [NOTICE](NOTICE).
