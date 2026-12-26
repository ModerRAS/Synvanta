using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Host;

public static class HostCli
{
    public const int ExitSuccess = 0;
    public const int ExitRuntimeFailure = 1;
    public const int ExitInvalidConfiguration = 2;
    public const int ExitUsage = 64;

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        output ??= Console.Out;
        error ??= Console.Error;

        if (args.Length == 1 && IsHelp(args[0]))
        {
            output.WriteLine(UsageText);
            return ExitSuccess;
        }

        if (args.Length > 0 && args[0] == "replay")
        {
            return await ReplayCli.RunAsync(args[1..], output, error, cancellationToken).ConfigureAwait(false);
        }

        var hostArgs = args;
        if (args.Length > 0 && args[0] == "run")
        {
            hostArgs = args[1..];
        }
        else if (args.Length > 0 && !args[0].StartsWith('-'))
        {
            error.WriteLine($"Unknown command: {args[0]}");
            error.WriteLine();
            error.WriteLine(UsageText);
            return ExitUsage;
        }

        if (hostArgs.Any(IsHelp))
        {
            output.WriteLine(UsageText);
            return ExitSuccess;
        }

        if (hostArgs.Length == 1 && hostArgs[0] == "--version")
        {
            output.WriteLine($"Synvanta.Automation.Host {VersionText}");
            return ExitSuccess;
        }

        try
        {
            using var host = HostApplication.Build(hostArgs);
            await host.RunAsync(cancellationToken).ConfigureAwait(false);
            return ExitSuccess;
        }
        catch (OptionsValidationException exception)
        {
            error.WriteLine("Host configuration is invalid:");
            foreach (var failure in exception.Failures)
            {
                error.WriteLine($"- {failure}");
            }

            return ExitInvalidConfiguration;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ExitSuccess;
        }
        catch (Exception exception)
        {
            error.WriteLine($"Host failed: {exception.Message}");
            return ExitRuntimeFailure;
        }
    }

    private static bool IsHelp(string argument) => argument is "--help" or "-h";

    private static string VersionText
    {
        get
        {
            var informationalVersion = typeof(HostCli).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;
            return string.IsNullOrWhiteSpace(informationalVersion)
                ? "unknown"
                : informationalVersion.Split('+')[0];
        }
    }

    private const string UsageText = """
        Synvanta Automation Host

        用法:
          Synvanta.Automation.Host [run] [选项]
          dotnet run --project src/Synvanta.Automation.Host -c Release -- [run] [选项]
          dotnet run --project src/Synvanta.Automation.Host -c Release -- replay --database <path> [--from <iso-8601>] [--to <iso-8601>] [--output <json-path>]

        选项:
          --run-for <hh:mm:ss>          运行指定时间后优雅停止（100ms 至 24h）
          --instance-name <name>        运行实例名（1–64 字符，无首尾空白）
          --health-interval <hh:mm:ss>  健康心跳周期（100ms 至 5min，默认 5s）
          --shutdown-timeout <hh:mm:ss> 停止等待超时（1s 至 5min，默认 15s）
          --database <path>             SQLite 数据库文件路径（默认 data/synvanta.db）
          --poll-interval <hh:mm:ss>    观察轮询周期（100ms 至 5min，默认 1s）
          --action-interval <hh:mm:ss>  行动维护周期（50ms 至 1min，默认 1s）
          --strategy-interval <hh:mm:ss> 纯策略建议周期（50ms 至 1min，默认 1s）
          --help, -h                    显示本帮助
          --recovery-interval <hh:mm:ss> 恢复失败重试间隔（100ms 至 1min，默认 1s）
          --scheduler-interval <hh:mm:ss> 调度器候选评估周期（50ms 至 1min，默认 1s）
          --version                     显示版本

        配置也可通过 appsettings.json 的 Runtime/Recovery/Scheduler 节、环境变量或 --<节>:<属性> 提供。
        只读重放请使用 run 以外的 replay 子命令；replay 不占用宿主锁且不写运营库。
        退出码: 0 成功；1 运行失败；2 配置无效；64 命令用法错误。
        """;
}
