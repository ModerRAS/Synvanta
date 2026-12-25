# Phase 0 · 架构设计评审包

> 状态：**待用户评审**。当前目录只有设计文档；评审通过前不进入 Phase 1。

## 建议阅读顺序

1. [01 · 总体架构与依赖规则](01-architecture.md)：先看架构原则如何变成结构、程序集边界和并发/派发边界。
2. [02 · 核心数据契约与外部端口](02-domain-contracts.md)：类型、字段、接口与契约级不变量。
3. [03 · 状态机与判定规则](03-state-machines.md)：State Core 判定表、行动 19 条合法转换、验证四分类与硬守卫。
4. [04 · 持久化、恢复、调度与重放](04-persistence-recovery-replay.md)：事务、SQLite、崩溃窗口、恢复顺序、Replay 隔离。
5. [05 · 自动化测试方案](05-test-strategy.md)：Fake 12 场景、属性/并发/故障/崩溃/架构测试与追踪矩阵。
6. [06 · 架构决策、风险与待确认事项](06-risks-decisions.md)：ADR、残余风险、已知限制、Q1–Q7。
7. [07 · Phase 0 阶段报告](07-phase-report.md)：交付清单、实际验证、未完成事项。

## 评审时请重点看

- [ ] 是否接受 ADR-02 的严格串行：只有一个非终态行动，无待执行队列，`INDETERMINATE` 一直占槽（Q1/Q5）。
- [ ] 是否接受 `DomainValue + Schema` 的强类型、游戏无关状态模型（Q2）。
- [ ] 是否接受“准入 + 基线 + `DISPATCHED` 意图同事务提交，提交后才调用执行器一次”的派发边界（01 §6.3、03 §3、04 §4.1）。
- [ ] 是否接受验证的四分类与硬守卫，尤其是“仅见预期状态但因果未证不得 `CONFIRMED`”（03 §5）。
- [ ] 是否接受无位置协议的取舍：DELTA 必须精确基准；未声明基准的 ABS/FullSnapshot 作为当前事实，残余 R2 风险（ADR-04、Q6）。
- [ ] 是否接受调度不补跑、Replay 独立只读且不做反事实行动执行（Q3/Q4）。
- [ ] 是否接受 SQLite 显式事务、单进程单状态域与测试技术栈（Q7）。

## 核心闭环（一图速览）

```mermaid
flowchart LR
    O[外部观察] --> P[Observation Pipeline] --> S[State Core 原子投影] --> D[Decision Pipeline 门禁]
    D --> A[Action Core 写意图/槽位] --> E[外部系统 单次派发] --> O2[观察/响应再入 Pipeline]
    O2 --> V[Verification 硬守卫] --> A
    S <--> DB[(SQLite 事务: 投影/行动/审计/Outbox)]
    A <--> DB
    V <--> DB
    DB -.只读.-> R[Replay 独立组合]
```

## 评审反馈方式

直接回复“Phase 0 通过，进入 Phase 1”，或按 Q1–Q7 给出修改意见。没有明确批准前保持在本阶段。

