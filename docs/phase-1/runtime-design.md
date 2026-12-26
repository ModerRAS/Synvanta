# Phase 1 · Runtime 工程骨架：架构与接口

> 状态：实现与评审稿（2026-12-26）。本阶段只建立可启动、可运行、可优雅停止的 `.NET 10` 工程骨架；Observation、State Core、Action、Verification、Persistence 实现、Recovery、Replay、Scheduler 均尚未实现。

## 1. 范围与结果

| 属于 Phase 1 | 不属于 Phase 1（后续阶段） |
| --- | --- |
| Solution、集中包管理、目录与程序集依赖骨架 | Observation Pipeline、Normalizer、State Core、SQLite 仓储 |
| Runtime 生命周期、健康快照、后台心跳、取消传播、优雅停止 | Action 状态机、执行器、Verifier、Decision Pipeline |
| DI 组合、强类型选项绑定与启动校验 | Recovery Manager、Replay、Scheduler、Fake Adapter 行为 |
| 结构化控制台日志、稳定生命周期事件 | 任何真实游戏接入、账号、协议、游戏规则 |
| CLI 入口与退出码、可重复的启动-就绪-停止测试 | 崩溃恢复、行动重试或 exactly-once 语义 |

Phase 1 的 `Ready` 只表示 **Host 骨架生命周期已就绪**，不代表最终业务系统就绪。Phase 4 必须把数据库、恢复与一致投影纳入就绪检查后，才能用于生产判断。

## 2. 工程结构与依赖方向

```mermaid
flowchart TD
    Host[Synvanta.Automation.Host<br/>Exe · 组合根] --> Runtime[Synvanta.Automation.Runtime]
    Host --> Persistence[Synvanta.Automation.Persistence.Sqlite<br/>Phase 1 仅骨架]
    Host --> Fake[Synvanta.Automation.FakeAdapter<br/>Phase 1 仅骨架]
    Host --> Simulation[Synvanta.Automation.Simulation<br/>Phase 1 仅骨架]
    Host --> Contracts[Synvanta.Automation.Contracts]
    Runtime --> Core[Synvanta.Automation.Core<br/>Phase 1 仅骨架]
    Runtime --> Contracts
    Core --> Contracts
    Persistence --> Contracts
    Fake --> Contracts
    Simulation --> Contracts
```

| 项目 | Phase 1 内容 | 允许的直接项目依赖 | 直接 NuGet 依赖 |
| --- | --- | --- | --- |
| `Contracts` | `UtcInstant`、`IClock`、运行时生命周期/健康枚举与不可变健康报告接口 | 无 | 无 |
| `Core` | 空骨架，等待 Phase 2/3 的领域逻辑 | Contracts | 无 |
| `Runtime` | `RuntimeOptions` 及校验、`RuntimeHealthMonitor`、`RuntimeSupervisor`、`RunDurationService`、时钟实现、DI 扩展 | Contracts、Core | Hosting.Abstractions、DependencyInjection.Abstractions、Logging.Abstractions、Options |
| `Persistence.Sqlite` | 空骨架，Phase 2 才加入 `Microsoft.Data.Sqlite` 与迁移 | Contracts | 无 |
| `FakeAdapter` | 空骨架，Phase 2/3 才实现虚构外部系统 | Contracts | 无 |
| `Simulation` | 空骨架，Phase 2/3 才实现虚构 schema、Normalizer、Verifier、Strategy | Contracts | 无 |
| `Host` | 组合根、配置、日志、CLI、退出码 | 以上全部六个生产项目 | Hosting、Configuration.*、Logging.Console/Configuration、Options.ConfigurationExtensions |
| `tests/Architecture.Tests` | 项目图、程序集引用、静态可变状态、Replay/Strategy 规则预留扫描 | 所有生产项目 | xunit.v3 4.0.4 |
| `tests/Integration.Tests` | Runtime、Host、CLI 进程级冒烟与属性测试 | Contracts、Runtime、Host | xunit.v3 4.0.4、FsCheck 3.6.0、FsCheck.Xunit.v3 3.6.0 |

- `.NET SDK` 固定于 `global.json`：`10.0.301`，`rollForward=latestPatch`。`TargetFramework=net10.0`、`LangVersion=14.0`、`Nullable=enable`、`TreatWarningsAsErrors=true`、`AnalysisLevel=latest-recommended`。
- `Directory.Packages.props` 集中管理版本：Microsoft.Extensions.* 为 `10.0.16`；测试使用 xUnit v3 `4.0.4`、FsCheck `3.6.0`。xUnit v3 4.x 自带 Microsoft Testing Platform 执行入口，实测不需要 Phase 0 计划中的 VSTest runner / `Microsoft.NET.Test.Sdk` 包，因此未引用它们。
- 四个空骨架项目只包含 `.csproj`，没有占位类型或假实现。保留它们是为了从第一天锁住程序集边界；Phase 2 起按职责填充源码。
- `Core.Tests` 与 `Persistence.Tests` 将在出现对应纯逻辑与 SQLite 实现时加入（Phase 2）；本阶段不建立“零测试”的测试项目，避免无职责占位。

## 3. 对外契约与类型

### 3.1 时间：`UtcInstant` 与 `IClock`

```csharp
public readonly record struct UtcInstant
{
    public UtcInstant(DateTimeOffset value); // 规范为 UTC，并按 1 微秒向下截断
    public DateTimeOffset Value { get; }
    public static UtcInstant FromUtc(DateTime value);
}

public interface IClock
{
    UtcInstant UtcNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default);
}
```

`IClock` 是 Runtime 中唯一时间来源；所有等待（心跳、运行时长）都通过它，集成测试用 `ManualClock` 替换以验证没有偷偷依赖墙钟。`UtcInstant` 只证明“本地记录的 UTC 时间”，不表示远端顺序。

### 3.2 生命周期与健康

```csharp
public enum RuntimeLifecycleState { Created, Starting, Recovering, Ready, Stopping, Stopped }
public enum RuntimeHealthStatus { Unknown, Healthy, Degraded, Unhealthy }

public sealed record RuntimeReadinessCheck(string Name, bool IsReady, string? Detail = null);

public interface IRuntimeHealth
{
    RuntimeHealthReport Current { get; }
    event EventHandler<RuntimeHealthReport>? Updated;
}
```

`RuntimeHealthReport` 是不可变快照：`InstanceName / State / Status / IsLive / IsReady / ObservedAt / Checks / Reason`。只能通过 `RuntimeHealthReport.Create(...)` 构造，`IsLive` 与 `IsReady` 由生命周期、状态和全部就绪检查**推导**，调用方不能直接伪造 `IsReady=true`。事件发布在多线程下保持顺序，单个订阅者抛异常会被捕获并记录（EventId 1006），不会杀死心跳或停止流程。

| 生命周期状态 | 健康状态 | IsLive | IsReady | Phase 1 触发 |
| --- | --- | --- | --- | --- |
| `Created` | `Unknown` | false | false | 构建完成、尚未启动 |
| `Starting` | `Degraded` | true | false | `RuntimeSupervisor.StartAsync` 开始 |
| `Recovering` | `Degraded` | true | false | 枚举已保留；Phase 1 不进入，Phase 4 接入恢复流程 |
| `Ready` | `Healthy` | true | true（仅当全部检查通过） | 宿主启动完成；当前唯一检查为 `host.lifecycle` |
| `Stopping` | `Degraded` | true | false | 首次 `StopAsync` 或宿主停止请求 |
| `Stopped` | `Unhealthy` | false | false | 停止完成或启动失败 |

当前 `Checks` 只有 `host.lifecycle`。该设计为 Phase 2/4 留出扩展点：增加数据库、状态一致性、恢复完成等检查时，`IsReady` 自动变为全部通过。

## 4. Runtime 行为与内部机制

### 4.1 启动、运行、优雅停止

1. `HostApplication.Build(args)` 绑定并校验 `RuntimeOptions`；非法配置在构建 Host 前失败，不启动任何 hosted service。首轮校验同时读取 `ShutdownTimeout` 用于配置 `HostOptions.ShutdownTimeout`，Host 构建后再次通过 DI 选项系统校验（启动时 `ValidateOnStart` 兜底）。
2. `host.StartAsync` 调用 `RuntimeSupervisor.StartAsync`：先发布 `Starting` 并写日志 `event=runtime.starting`，再启动 `BackgroundService` 的心跳循环，最后发布 `Ready` 并写 `event=runtime.ready ... readiness=host-skeleton`。
3. 心跳循环每一 `RuntimeOptions.HealthCheckInterval` 调用 `_health.Heartbeat()` 更新 `ObservedAt`，并写 Debug 日志（EventId 1005）。
4. 若配置了 `RunDuration`，`RunDurationService` 用注入的 `IClock` 等待；到期写 `event=runtime.auto-stop`（EventId 1004），调用 `IHostApplicationLifetime.StopApplication()` 走正常停止。未配置时，Host 运行到 Ctrl+C / SIGINT/SIGTERM（Generic Host 控制台生命周期）。
5. `host.StopAsync` → `RuntimeSupervisor.StopAsync`：首次只发布一次 `Stopping`、写 `event=runtime.stopping`；随后取消 `stoppingToken` 并等待心跳循环退出；最后发布 `Stopped`、写 `event=runtime.stopped`。`Interlocked` 标志保证重复停止请求不重复转换。
6. 启动失败时记录 EventId 1007 `event=runtime.start-failed` 并进入 `Stopped`。停止不把“未完成”伪装成成功，也不包含任何游戏数据写入。

### 4.2 后台任务与取消传播

- `RuntimeSupervisor` 与 `RunDurationService` 都继承 `BackgroundService`；停止令牌由 Generic Host 传入并传播给 `IClock.DelayAsync`。
- `RunDurationService` 在停止时捕获并吞掉自身的 `OperationCanceledException`；不会把正常取消记成错误。
- 健康快照更新由 `RuntimeHealthMonitor` 的发布锁串行化，`Current` 与 `Updated` 一致；`WithObservedAt` 只更新时间，不改变状态。
- 目前没有业务写入与持久化，因此不存在停止事务边界；Phase 2+ 的写入接点必须遵守 Phase 0 的事务规则。
- Runtime 与 Contracts 中无可变静态字段；`RuntimeServiceCollectionExtensions.AddRuntimeCore` 通过 `TryAddSingleton` 注册默认 `IClock` 与健康服务，hosted service 按注册顺序启动。

### 4.3 依赖注入

```csharp
services.AddRuntimeCore();
```

- `IClock → SystemClock`（`TryAddSingleton`，可被测试或上游用后注册覆盖）
- `RuntimeHealthMonitor`（单例）并暴露为 `IRuntimeHealth`
- `RuntimeSupervisor`、`RunDurationService` 作为 `IHostedService`
- `RuntimeOptions`、`RuntimeOptionsValidator` 由 Host 组合根注册；Runtime 项目不读取 JSON/环境变量，也不依赖 `Microsoft.Extensions.Configuration`。
- 不创建服务定位器，不使用静态全局状态；`HostApplication.Build` 是唯一装配点。`configure` 回调允许测试注入时钟或在构建前覆盖配置。

## 5. Host、配置与命令行

`HostApplication.Build(string[] args, Action<HostApplicationBuilder>? configure = null)` 创建 `IHost`。内容根固定为 `AppContext.BaseDirectory`，所以从仓库根或任意目录执行编译产物都能找到同目录的 `appsettings.json`。

### 5.1 配置项

| 配置键（`Runtime:` 下） | 默认值 | 校验 | 别名/备注 |
| --- | --- | --- | --- |
| `InstanceName` | `synvanta-local` | 非空；1–64 字符；无首尾空白；无控制字符 | `--instance-name` |
| `ShutdownTimeout` | `00:00:15` | 1 秒–5 分钟 | `--shutdown-timeout`；传给 `HostOptions.ShutdownTimeout` |
| `HealthCheckInterval` | `00:00:05` | 100ms–5 分钟 | `--health-interval` |
| `RunDuration` | 未设置 | 设置时 100ms–24 小时 | `--run-for`；到期主动优雅停止 |

配置来源沿用 .NET Generic Host：`appsettings.json` → `appsettings.{Environment}.json` → 环境变量（如 `Runtime__InstanceName`）→ 命令行（`--Runtime:InstanceName value` 以及上表别名）。同名配置以后出现者为准。所有非法值或无法绑定的值（例如 `--run-for not-a-time`）都在 Host 构建阶段转为 `OptionsValidationException`；CLI 以退出码 2 输出错误列表，不启动 Runtime。

### 5.2 命令行

| 命令 | 行为 | 退出码 |
| --- | --- | --- |
| `run` 或省略命令 | 正常启动并运行直到停止；可带任意配置选项 | 0 优雅停止；1 运行失败；2 配置无效 |
| `--help` / `-h` | 输出用法 | 0 |
| `--version` | 输出 `Synvanta.Automation.Host 0.1.0` | 0 |
| 其他首位置非选项命令 | 用法错误，stderr 输出用法 | 64 |

`HostCli.RunAsync` 接受可替换的 `TextWriter`，便于测试而不依赖真实控制台；`Program.cs` 只设置 UTF-8 输出并转发参数与退出码。

## 6. 日志与稳定事件

- 使用 `ILogger` + `AddSimpleConsole`（单行、UTF-8、UTC 时间戳、禁用颜色），级别由 `Logging:LogLevel` 配置；默认 `Microsoft` 为 Warning，`Synvanta` 为 Information。
- 关键生命周期以稳定文本 token 和 EventId 同时输出，子进程冒烟测试直接断言 token，不解析自由文本：

| EventId | EventName | 稳定消息/级别 |
| --- | --- | --- |
| 1000 | `RuntimeStarting` | `event=runtime.starting instance=...` / Information |
| 1001 | `RuntimeReady` | `event=runtime.ready instance=... readiness=host-skeleton` / Information |
| 1002 | `RuntimeStopping` | `event=runtime.stopping instance=...` / Information |
| 1003 | `RuntimeStopped` | `event=runtime.stopped instance=...` / Information |
| 1004 | `RuntimeAutoStopRequested` | `event=runtime.auto-stop instance=... runDurationMs=...` / Information |
| 1005 | `RuntimeHeartbeat` | `event=runtime.heartbeat state=...` / Debug |
| 1006 | `RuntimeHealthHandlerFailed` | `event=runtime.health-handler-failed` / Error |
| 1007 | `RuntimeStartFailed` | `event=runtime.start-failed instance=...` / Error |

日志只作诊断与阶段冒烟证据；Phase 1 不产生业务审计记录，也没有把日志当日志数据库。

## 7. 架构约束与测试守卫

- 项目图测试：只允许表 2 中的 `ProjectReference`；新项目或新依赖必须先更新设计。Host 之外的生产项目必须为类库；Host 为唯一 Exe。
- 程序集引用测试：Contracts 只依赖 BCL；Core 只允许 BCL 与 Contracts；Runtime 只允许 BCL、Contracts、Core 与 Microsoft.Extensions.*，不得引用 Host、持久化、FakeAdapter/Simulation、SQLite/EF 或 HTTP 客户端。
- 类型扫描测试：Contracts/Core 中公开或私有成员不得出现 `object`/dynamic/`JsonElement`/`JsonDocument`/`JObject` 等松散值，也不得出现 `AccountBalance`、`ItemCount`、`PlayerLevel` 等虚构游戏字段名。
- 静态状态测试：Contracts/Core/Runtime 的静态字段必须为常量/只读，且不得是可变集合或数组；编译器生成的 lambda 缓存不误报。
- 后续阶段规则已预留：Replay 不装配执行器、Strategy 不接触写能力、只有 `ActionDispatcher` 调用执行器，Phase 3/4 在这些约束落地时沿用同一扫描基础。

## 8. Phase 2+ 接入点

1. `Core` 填充 Observation/State 领域算法，新增 `Core.Tests`；新增领域类型必须仍通过本阶段架构扫描。
2. `Persistence.Sqlite` 引入 `Microsoft.Data.Sqlite`、迁移与仓储，新增 `Persistence.Tests`；`Contracts` 不增加 SQLite 依赖。
3. Recovery 作为 hosted service 在 `RuntimeSupervisor` 就绪前运行，并通过健康检查集合添加 `recovery.completed`、`state.consistent`、`storage.available`；在恢复完成前禁止派发并保持 `IsReady=false`。当前 `Host` 骨架就绪不等价于最终业务就绪。
4. `FakeAdapter` 与 `Simulation` 填充虚构场景；其实现只能通过 Contracts 端口进入，不得被 Core 反向引用。
5. `RunDuration` 保留为运维/冒烟能力，不替代 Scheduler；调度触发在 Phase 4 使用持久化计划实现。

