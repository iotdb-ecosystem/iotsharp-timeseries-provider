# IoTSharp 时序数据 Provider

一个基于 REST 的 ADO.NET Provider，支持 Apache IoTDB 树模型与表模型。提供 `DbConnection`、`DbCommand`、`DbParameter`、`DbDataReader` 和 `DbProviderFactory`，不依赖原生客户端库。

## 环境要求

- .NET 9.0 或更高版本
- 已启用所选 REST API 版本的 Apache IoTDB 2.x REST 服务

## 安装

添加项目或包引用：

```xml
<PackageReference Include="IoTSharp.TimeSeries.Provider" Version="1.0.0" />
```

## 连接

从应用配置或密钥管理服务中读取服务地址和凭据，不要把真实凭据提交到版本库。

```csharp
using System.Data.Common;
using IoTSharp.TimeSeries.Provider;

var settings = new DbConnectionStringBuilder
{
    ["Endpoint"] = Environment.GetEnvironmentVariable("IOTDB_REST_URL") ?? throw new InvalidOperationException("缺少 REST 地址。"),
    ["Username"] = Environment.GetEnvironmentVariable("IOTDB_USERNAME") ?? throw new InvalidOperationException("缺少用户名。"),
    ["Password"] = Environment.GetEnvironmentVariable("IOTDB_PASSWORD") ?? throw new InvalidOperationException("缺少密码。"),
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

`Model` 用于选择树模型或表模型语义。`ApiVersion` 用于选择 REST 路径（`v1` 或 `v2`），两种模型均可使用。服务端必须启用所选路径。生产环境应使用 HTTPS；Provider 保留默认 `HttpClient` 证书验证。
`TimeoutSeconds` 默认 30 秒，最大 300 秒。`MaxResponseBytes` 默认 16 MiB，可设置为 1 KiB 至 128 MiB。可能时仍应为查询添加模型匹配的过滤条件和 `LIMIT` 限制行数。

## 写入与建模

`IoTdbSqlBuilder` 可生成经过校验的模型化 DDL 和参数化 INSERT：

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

树模型建模方法包括 `CreateTreeDatabase` 和 `CreateTreeTimeseries`。表模型通过 `CreateTable` 显式设置 `TAG`、`ATTRIBUTE` 和 `FIELD` 列角色。标识符仅接受字母、数字和下划线，以避免将不可信名称拼接进 SQL。

## ADO.NET 注册

```csharp
IoTdbProvider.Register();
var factory = System.Data.Common.DbProviderFactories.GetFactory(IoTdbProvider.InvariantName);
using var dbConnection = factory.CreateConnection();
dbConnection!.ConnectionString = connectionString;
dbConnection.Open();
```

## 参数处理

REST SQL 接口接收 SQL 文本，而不是协议层绑定值。本 Provider 会解析命名的 `@parameter` 占位符，并以不变区域格式序列化受支持的标量，同时转义 SQL 字符串。引号文本和注释中的占位符不会被替换。这属于客户端绑定，不是服务端预编译语句。仅支持输入参数；集合值和非有限数值会被拒绝。

## 验证

运行定向离线测试：

```sh
dotnet test tests/IoTSharp.TimeSeries.Provider.Tests/IoTSharp.TimeSeries.Provider.Tests.csproj
```

测试使用模拟 HTTP Handler 验证请求路由、响应映射、参数处理、建模 SQL 和 Provider 注册。它不能代替对生产环境所用服务端版本及 REST 路径进行真实连接验证。

## 范围

此包提供 ADO.NET 连接和命令接口，不包含 EF Core 模型约定、事务语义、连接池、重试策略或 ORM 适配器。

## 上游来源

本项目是 [`IoTSharp/TaosConnector`](https://github.com/IoTSharp/TaosConnector) 的 Apache IoTDB 对应实现，该上游是面向 TDengine 的 ORM 集成。上游采用 MIT 协议，本项目改编自上游的部分沿用该协议，署名见 [NOTICE](NOTICE)。
