---
name: Completed SN Warning
overview: 本工位再次扫描已完成过的同一 SN 时，在加载作业前弹出确认警告；取消则中止本次扫码。不做跨工位或 MES 管控。
todos:
  - id: repo-lookup
    content: 在 ILockSessionRepository / EfLockSessionRepository 增加 FindPriorCompletedJobAsync，查本机 lock_records 与 SnJobMemories.Completed
    status: completed
  - id: session-hmi-prompt
    content: OperatorSessionController 转发查询；MainViewModel 在无未完成记忆时弹确认警告，取消则 AbortAcceptedSerial
    status: completed
  - id: strings-fakes-tests
    content: 同步中英文资源、补齐测试假仓库，并增加仓库与会话查询单测
    status: completed
  - id: docs-and-verify
    content: 更新 DATA_AND_TRACE 与用户手册，跑定向测试与构建
    status: completed
isProject: false
---

# 本工位已完成 SN 再扫警告

## 目标

同一工位对已经整单完成的 SN，复位或本单结束后再次扫描时，必须先弹出确认警告。操作员确认后才继续换产/加载作业；取消则中止本次扫码。跨工位、MES 出站拦截不在本次范围。

未完成记忆仍走现有「恢复作业记忆」，不与本警告混用。

## 现状

[`MainViewModel.SubmitSnAsync`](src/AutoScrew.Hmi/ViewModels/MainViewModel.cs) 在 SN 校验通过后只查询可恢复记忆。[`TryGetRestorableMemoryAsync`](src/AutoScrew.Application/Services/OperatorSessionController.cs) 对 `SnJobMemoryStatus.Completed` 直接返回 `null`，随后静默 `ContinueAfterSerialAcceptedAsync()`，可再次拧紧。

本机已有识别依据：

- `SnJobMemories`：完成后 `Status=Completed`，复位不删除
- `lock_records`：整单结束追加一行（`SaveLockRecordAsync` 失败时记忆仍可能是 Completed）

## 扫码决策

```mermaid
flowchart TD
  submit[SubmitSn] --> accept[AcceptSerialNumber]
  accept -->|invalid| reject[Reject dialog]
  accept -->|ok| restore[TryGetRestorableMemory]
  restore -->|InProgress or NgPaused| restorePrompt[Existing restore confirm]
  restore -->|none| prior[TryGetPriorCompletedJob]
  prior -->|hit| warn[ConfirmTips warning]
  prior -->|miss| changeover[Changeover and load]
  warn -->|Cancel| abort[AbortAcceptedSerial]
  warn -->|Confirm| changeover
  restorePrompt --> changeover
```

规则：

- 有未完成/NG 记忆：只弹恢复框，不弹已完成警告
- 无未完成记忆，且本机 `SnJobMemories.Completed` 或任意 `lock_records` 命中该 SN：弹警告
- 两者都没有：按新单继续
- SN 比较：Trim + `OrdinalIgnoreCase`
- 警告插在换产确认和写条码之前，取消不改控制器工艺、不加载模板

## 数据与查询

在 [`ILockSessionRepository`](src/AutoScrew.Application/Abstractions/ILockSessionRepository.cs) 增加：

```csharp
public sealed record PriorCompletedJobOffer(
    string SerialNumber,
    string PartNumber,
    string Result,
    DateTimeOffset CompletedAt,
    int PriorJobCount);

Task<PriorCompletedJobOffer?> FindPriorCompletedJobAsync(
    string serialNumber,
    CancellationToken cancellationToken = default);
```

[`EfLockSessionRepository`](src/AutoScrew.Infrastructure/Persistence/EfLockSessionRepository.cs) 实现：

- 读本机 `lock_records` 与 `SnJobMemories`（与历史回顾相同，SQLite `DateTimeOffset` 比较放内存）
- `PriorJobCount` = 该 SN 的 `lock_records` 条数；若无记录但记忆为 Completed，计为 1
- `CompletedAt` 优先最近一条 `lock_records.EndedAt`，否则用记忆的 `CompletedAt`/`UpdatedAt`
- `Result` 优先最近 `lock_records.Result`，否则 `"OK"`
- `PartNumber` 优先最近记录，否则记忆中的 PN

[`OperatorSessionController`](src/AutoScrew.Application/Services/OperatorSessionController.cs) 增加 `TryGetPriorCompletedJobAsync`，仅转发仓库查询。不改 `TryGetRestorableMemoryAsync` 对 Completed 的排除逻辑。

测试里 6 个 `ILockSessionRepository` 假实现补上该方法；默认可返回 `null`。[`CheckpointRestoreTests`](tests/AutoScrew.Tests/CheckpointRestoreTests.cs) 的内存仓库按 Completed 记忆返回 offer。

## 作业台提示

在 [`SubmitSnAsync`](src/AutoScrew.Hmi/ViewModels/MainViewModel.cs) 中：`restoreMemory is null` 时再查 `TryGetPriorCompletedJobAsync`。

- 标题：`S.Operation.PriorCompletedTitle` → 「该 SN 已完成过」
- 正文：`S.Operation.PriorCompletedPrompt` → `本工位已完成过 SN「{0}」（PN={1}，结果={2}，完成时间={3}，历史 {4} 次）。再次作业可能重复锁附已拧紧螺钉。是否继续？`
- 取消：`AbortAcceptedSerial`，状态 `S.Operation.PriorCompletedCancelled`，审计 `Operation.PriorCompletedDeclined`
- 确认：审计 `Operation.PriorCompletedConfirmed`，继续现有换产/加载
- 完成时间用本地时区 `yyyy-MM-dd HH:mm`

中英文资源键必须同步：[`Strings.zh-CN.xaml`](src/AutoScrew.Hmi/Themes/Strings.zh-CN.xaml)、[`Strings.en-US.xaml`](src/AutoScrew.Hmi/Themes/Strings.en-US.xaml)。

警告只加在 HMI 扫码路径。测试用的 `SubmitSerialNumberAsync` 不弹窗。

## 文档

按项目约定先改追溯说明，再改实现与手册：

- [`doc/DATA_AND_TRACE.md`](doc/DATA_AND_TRACE.md)：`SnJobMemories` 节补充「Completed 再扫本工位须警告确认；取消则不开工。仅本机 SQLite，跨工位依赖 MES。」
- [`doc/manual/用户操作说明书.md`](doc/manual/用户操作说明书.md) 第 8.1 节：未完成仍提示恢复；已完成再扫改为警告确认
- [`doc/Help/UserManul.md`](doc/Help/UserManul.md) 作业台扫码相关段落补一句同样口径

不改 MES 客户端，不查局域网 `{MAC}\{SN}`。

## 明确不做

- 硬拦截、技术员权限解锁
- 跨工位 / LAN / MES 完工校验
- 改 `lock_records` 表结构或验收数字

## 验证

- [`LockRecordRepositoryTests`](tests/AutoScrew.Tests/LockRecordRepositoryTests.cs)：写入完成后 `FindPriorCompletedJobAsync` 命中；未知 SN 返回 null；同 SN 两次完成则 `PriorJobCount=2` 且取最近一次
- [`CheckpointRestoreTests`](tests/AutoScrew.Tests/CheckpointRestoreTests.cs)：`Completed_IsNotRestorable` 保持；新增 Completed 记忆可被 `TryGetPriorCompletedJobAsync` 查到，InProgress 不应当作已完成
- `dotnet test tests/AutoScrew.Tests --filter "FullyQualifiedName~LockRecordRepositoryTests|FullyQualifiedName~CheckpointRestoreTests"`
- `dotnet build AutoScrew.sln`
- 手工：本工位做完一单 → 复位或扫下一单入口再扫同一 SN → 出现警告；取消后仍为空闲可扫码；确认后进入作业。未做完就复位的同一 SN 仍只出恢复框
