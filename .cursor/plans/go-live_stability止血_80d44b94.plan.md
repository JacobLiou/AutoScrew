---
name: Go-live stability止血
overview: 已上线可用前提下的最小 diff 稳定性加固：只修会卡死/错态的门闩竞态与 Stop 后设备假闲；冻结假绿热修路径；不做行为面大改与正式 MES。
todos:
  - id: gate-generation
    content: OperatorSession 周期门闩世代号（finally 只清自己的世代）；扩 Robustness 竞态单测；不改 OK/NG 判定
    status: completed
  - id: stop-reconnect
    content: 仅在 Stop 真正 force-clear 时 EnsureClient/Invalidate；成功取消路径零改动
    status: completed
  - id: null-outcome-fail
    content: LastOutcome 缺失按失败（仅缺 outcome 分支）；正常有 outcome 的 OK/NG 路径一字不改；补单测
    status: completed
  - id: template-defaults-docs
    content: 仅改 appsettings.template 默认 AutoChain=true + PUBLISH 产线短表 + 精简 FAT；不改 AutoRun 成功路径逻辑
    status: completed
  - id: block-apply-busy
    content: IsBusy/周期中拒绝 ApplyDevice（返回明确错误）；不改周期通信本身
    status: completed
  - id: regression-verify
    content: 必跑假绿回归单测 + OperatorSession Robustness + 手动：未扣扳机不变绿、真拧仍推进
    status: completed
isProject: false
---

# 上线稳定性加固（最小 diff / 已上线）

## 发布约束（最高优先级）

系统**已经上线且基本可用**。近期假绿（脏 `0x26` 双读 OR）已热修完成。本轮目标是**稳定性加固**，不是功能迭代。

- **最小 diff**：只动下列明确列出的文件与分支；禁止顺手重构、格式化、重命名。
- **成功路径不变**：设备正常给出主址 Finish `1|2|5` 时，ScrewOk / ScrewNg / AutoChain / `#750/#751` / 推进逻辑保持现状。
- **假绿热修冻结区（禁止再改语义）**：
  - [`TighteningCycleRunner.WaitFinishAsync`](src/UDL.Delta.IemdSd/Internal/TighteningCycleRunner.cs)：**仅主址**判成功；副址只诊断。
  - Wait 前 / Init **双清** Finish 保留。
  - 不得恢复「副址单独即可 OK」。
  - 回归必须保留：`TighteningCycleTimeoutTests` 中 stale legacy 不得假 OK。
- **只扩展失败与边界**：force-clear 竞态、Stop 后设备假闲、缺 outcome 假绿、周期中误 Apply。
- ProductKey + LAN 模板形态不变；不做正式 MES、不做离线 ProductKey。

## 边界（已锁定）

| 做 | 不做 |
|----|------|
| 门闩世代号修竞态 | 会话全量 mutex / 状态机重写 |
| force-clear 后轻量重连 | TCP/NModbus 全局 ReadTimeout 大改 |
| `LastOutcome==null` 当失败 | 改 DeviceOk / 曲线权威 / Finish 判定 |
| 模板默认与发布/FAT 文档 | 改 `TryAutoRun` 成功路径控制流（避免引入双跑） |
| 忙时拒 Apply | LegacyHttp outbox、T-09、二期能力 |

**运维已知**：ProductKey 不可达 → 拒扫（保持失败关闭，本轮不旁路）。

## 风险与对策（收紧后）

```mermaid
flowchart TD
  cycle[ScrewCycle] -->|OK_NG_unchanged| next[Advance]
  cycle -->|exception_timeout| pending[RestorePending]
  stop[Reset_Park] -->|wait_le_8s| clear[GateClear]
  stop -->|forceClear| gen[BumpGeneration]
  gen --> reconnect[EnsureClient_only_on_force]
  oldFinally[OldCycle_finally] -.->|must_not_clear| newGate[NewCycle_gate]
```

假绿相关：本轮**不碰** WaitFinish；仅堵住宿主层 `LastOutcome == null` 时 `?? true` 的假绿缺口（与 Finish 假绿不同根因，改动仅一行语义 + 单测）。

## 代码改动（按序，每步可独立验证）

### 1. 周期门闩世代号（P0，纯加固）

文件：[`OperatorSessionController.cs`](src/AutoScrew.Application/Services/OperatorSessionController.cs)

- 进入 `RunCurrentScrewCycleAsync` 时分配 `myGen`（或 CompareExchange 到非 0 世代）。
- `finally`：**仅当当前世代仍是 `myGen`** 才清门闩。
- `StopActiveScrewCycleAsync` 在 force-clear 时递增/作废世代 + Restore Pending。
- **不改** `RunCurrentScrewCycleCoreAsync` 内 OK/NG 判定与推进。

测试：[`OperatorSessionCycleRobustnessTests.cs`](tests/AutoScrew.Tests/OperatorSessionCycleRobustnessTests.cs) — hung + Stop 后立刻再开周期，旧 `finally` 不得清新门闩。

### 2. Stop 仅在 force-clear 时 EnsureClient（P0，窄触发）

文件：Controller 触发 + [`StationDeviceManager`](src/AutoScrew.Infrastructure/Hardware/StationDeviceManager.cs) / 硬件适配已有重连入口。

- **仅当** 8s 等待后仍须 force-clear 时调用现有 Invalidate/`EnsureClientAsync`。
- 正常 ≤8s 内 cancel 收口：**零改动**（避免每次 Reset 都重连引入新抖动）。
- 不改拧紧成功路径、不改 WaitFinish。

### 3. 缺 LastOutcome 按失败（P1，单点语义）

文件：`OperatorSessionController` 约 L849–862。

- 仅改：`device?.DeviceOk ?? true` → 缺 outcome 视为失败（走现有 NG 或 Restore+失败提示，选与现网 NG 一致的最小分支）。
- **有** `LastOutcome` 时：`DeviceOk` 真假分支、曲线 advisory、存盘——**一字不改**。
- 单测：null outcome 不得 ScrewOk；有 outcome 的 DeviceAuthority 用例必须仍绿。

### 4. 模板默认 + 文档（P1，不改 AutoRun 代码）

为降低「改 finally 再踢 AutoRun」引入双周期的风险：**本轮不改** [`MainViewModel.ExecuteScrewCycleAsync`](src/AutoScrew.Hmi/ViewModels/MainViewModel.cs) 成功路径。

- [`appsettings.template.json`](src/AutoScrew.Hmi/appsettings.template.json)：`AutoChainNextScrew: true`（与现网 `appsettings.json` 对齐）。
- [`doc/PUBLISH_GUIDE.md`](doc/PUBLISH_GUIDE.md)：产线必改短表（`UseSimulatedHardware=false`、ProductKey、`FeedFailureMode=None`、Mock/MIMS fallback 关、LAN 根路径）。
- 新建精简 [`doc/GO_LIVE_STABILITY_FAT.md`](doc/GO_LIVE_STABILITY_FAT.md)：含**假绿回归**条目（未扣扳机不变绿）。

### 5. 周期中拒绝 Apply（P1，守卫）

[`StationDeviceManager.ApplyDeviceAsync`](src/AutoScrew.Infrastructure/Hardware/StationDeviceManager.cs)：`IsDeviceBusy` 或会话周期进行中 → 直接失败返回，不 Dispose 客户端。不改周期内 Modbus。

## 验证（声称完成前必须有输出）

```bash
dotnet test tests/UDL.Delta.IemdSd.Tests --filter "FullyQualifiedName~TighteningCycleTimeout"
dotnet test tests/AutoScrew.Tests --filter "FullyQualifiedName~OperatorSession"
dotnet build AutoScrew.sln
```

手动 / FAT 最低集：

1. **假绿回归**：扫 SN 未扣扳机 → 第1钉不变绿。
2. 真拧完 → 仍 OK/NG 正常推进。
3. Reset/Park 中周期 → Pending，可再拧；force-clear 场景可再拧。
4. 超时/通信失败 → MessageTips + Pending，可再拧。
5. ProductKey 不可达 → 拒扫；LAN 断 → 完成不卡死、本地有档。

## 明确不做（防引入新问题）

- 任何 WaitFinish / Finish 双址成功语义调整
- MainViewModel AutoRun finally 再入队（易双跑，留观察）
- 缩短默认 120s、改配置 schema、改 DATA_AND_TRACE 字段
- 传输层硬中止框架、会话大锁、MES 契约
