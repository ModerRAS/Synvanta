using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Core.Replay;

namespace Synvanta.Automation.Host;

internal static class ReplayCli
{
    private static readonly JsonSerializerOptions ReportJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(), new UtcInstantJsonConverter() },
    };

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (args.Length == 0 || args.Any(static arg => arg is "--help" or "-h"))
        {
            output.WriteLine(Usage);
            return HostCli.ExitSuccess;
        }

        string? database = null;
        string? outputPath = null;
        UtcInstant? from = null;
        UtcInstant? to = null;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            if (index + 1 >= args.Length)
            {
                error.WriteLine($"Missing value for replay option '{option}'.");
                return HostCli.ExitUsage;
            }

            var value = args[++index];
            switch (option)
            {
                case "--database":
                    database = value;
                    break;
                case "--output":
                    outputPath = value;
                    break;
                case "--from":
                    if (!TryParseInstant(value, out var parsedFrom))
                    {
                        error.WriteLine($"Invalid --from instant '{value}'. Use an ISO-8601 instant with offset or Z.");
                        return HostCli.ExitInvalidConfiguration;
                    }
                    from = parsedFrom;
                    break;
                case "--to":
                    if (!TryParseInstant(value, out var parsedTo))
                    {
                        error.WriteLine($"Invalid --to instant '{value}'. Use an ISO-8601 instant with offset or Z.");
                        return HostCli.ExitInvalidConfiguration;
                    }
                    to = parsedTo;
                    break;
                default:
                    error.WriteLine($"Unknown replay option '{option}'.");
                    return HostCli.ExitUsage;
            }
        }

        if (string.IsNullOrWhiteSpace(database))
        {
            error.WriteLine("Replay requires --database <existing-operational-db>.");
            return HostCli.ExitInvalidConfiguration;
        }

        if (from is not null && to is not null && from.Value.Value > to.Value.Value)
        {
            error.WriteLine("--from must not be later than --to.");
            return HostCli.ExitInvalidConfiguration;
        }

        try
        {
            await using var provider = ReplayHost.Build(database);
            var engine = provider.GetRequiredService<ReplayEngine>();
            var report = await engine.RunAsync(new ReplayRequest(from, to), cancellationToken).ConfigureAwait(false);
            var json = JsonSerializer.Serialize(report, ReportJson);
            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                var fullPath = Path.GetFullPath(outputPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                await File.WriteAllTextAsync(fullPath, json + Environment.NewLine, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                output.WriteLine($"Replay report written to {fullPath} (readOnly={report.ReadOnly.ToString().ToLowerInvariant()}, mismatches={report.Mismatches}).");
            }
            else
            {
                output.WriteLine(json);
            }

            return HostCli.ExitSuccess;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return HostCli.ExitSuccess;
        }
        catch (Exception exception)
        {
            error.WriteLine($"Replay failed: {exception.Message}");
            return HostCli.ExitRuntimeFailure;
        }
    }

    private static bool TryParseInstant(string text, out UtcInstant instant)
    {
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            instant = new UtcInstant(parsed);
            return true;
        }

        instant = default;
        return false;
    }

    private sealed class UtcInstantJsonConverter : JsonConverter<UtcInstant>
    {
        public override UtcInstant Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String
                || !DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                throw new JsonException("Expected an ISO-8601 UTC instant string.");
            }

            return new UtcInstant(parsed);
        }

        public override void Write(Utf8JsonWriter writer, UtcInstant value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.Value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture));
        }
    }

    private const string Usage = """
        Synvanta Automation Host · 只读重放

        用法:
          Synvanta.Automation.Host replay --database <path> [--from <iso-8601>] [--to <iso-8601>] [--output <json-path>]

        说明:
          - 以 SQLite Mode=ReadOnly 打开已有运营数据库，不创建、不迁移、不写任何业务表。
          - 独立组合中不注册 IActionExecutor、适配器、可写工作单元、Pipeline、行动运行时或调度器。
          - 输出含只读标记、重放投影、决策一致性、行动/验证审计与发现项的 JSON 报告。
          - 未指定 --output 时将报告打印到标准输出。
        退出码: 0 成功；1 重放失败；2 参数配置无效；64 命令用法错误。
        """;
}
