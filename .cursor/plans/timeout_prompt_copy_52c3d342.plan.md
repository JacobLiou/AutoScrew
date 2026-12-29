---
name: Timeout Prompt Copy
overview: 仅改作业台对「拧紧完成等待超时」的提示：识别 120 秒 WaitFinish 超时后，弹中文说明并更换标题；超时时长、自动连打和钉位恢复逻辑保持不变。
todos:
  - id: typed-timeout-exception
    content: 新增 IemdSdTighteningFinishTimeoutException，WaitFinishAsync 改抛该类型，保留英文诊断消息
    status: completed
  - id: hmi-localized-prompt
    content: MainViewModel 识别该超时：中文标题/正文/状态栏；其它异常仍用运行异常
    status: completed
  - id: strings-and-tests
    content: 同步 zh-CN/en-US 资源，更新 Timeout 单测并跑定向测试与构建
    status: completed
isProject: false
---

# 拧紧等待超时提示本地化

## 目标

操作员在两钉之间放下电批超过 120 秒后，不再看到标题「运行异常」和英文 `Tightening finish wait timed out after 120000 ms ...`。改为可理解的中文提示，引导继续锁附当前钉。

本次**只改提示**。不改 `TighteningCycleTimeoutMs`（仍为 120 秒）、不改 AutoChain、不改超时后钉位回 Pending。

## 现状

超时从 [`TighteningCycleRunner.WaitFinishAsync`](src/UDL.Delta.IemdSd/Internal/TighteningCycleRunner.cs) 抛出 `IemdSdCommunicationException`，经 [`OperatorSessionController.RunCurrentScrewCycleAsync`](src/AutoScrew.Application/Services/OperatorSessionController.cs) 原样上抛，由 [`MainViewModel.ExecuteScrewCycleAsync`](src/AutoScrew.Hmi/ViewModels/MainViewModel.cs) 弹出：

```927:933:src/AutoScrew.Hmi/ViewModels/MainViewModel.cs
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            MessageTips.ShowDialog(
                ex.Message,
                System.Windows.Application.Current?.MainWindow,
                Loc.Get("S.Dialog.Exception"));
        }
```

`S.Dialog.Exception` 当前是「运行异常」。其它周期异常（通信失败、设备忙等）仍走这条路径。

## 做法

用专用异常类型识别，避免在 HMI 里匹配英文字符串。现有 [`IemdSdDeviceBusyException`](src/UDL.Delta.IemdSd/Exceptions/IemdSdDeviceBusyException.cs) 已是同样模式。

```mermaid
flowchart TD
  waitFinish[WaitFinishAsync timeout] --> typedEx[IemdSdTighteningFinishTimeoutException]
  typedEx --> session[OperatorSession restore Pending]
  session --> hmi[MainViewModel catch]
  hmi -->|finish timeout| friendly[Title wait timeout plus Chinese body]
  hmi -->|other errors| oldPath[Keep Runtime error plus original message]
```

### 1. 驱动层：专用超时异常

- 新增 `src/UDL.Delta.IemdSd/Exceptions/IemdSdTighteningFinishTimeoutException.cs`，继承 `IemdSdCommunicationException`。
- [`WaitFinishAsync`](src/UDL.Delta.IemdSd/Internal/TighteningCycleRunner.cs) 仍抛出原来的英文诊断句（日志可继续搜 `Tightening finish wait timed out`），类型改为专用异常。
- 日志、120 秒阈值、寄存器诊断内容都不改。

### 2. 作业台：只替换这类弹框

在 [`MainViewModel.ExecuteScrewCycleAsync`](src/AutoScrew.Hmi/ViewModels/MainViewModel.cs) 的 `catch (Exception ex)` 中：

- 若异常本身或其 `InnerException` 是 `IemdSdTighteningFinishTimeoutException`：
  - 标题：`S.Dialog.TriggerWaitTimeout` → 「等待超时」
  - 正文：`S.Operation.TriggerWaitTimeout` → 「等待扳机超时，请继续锁附当前钉」
  - 底部 `StatusMessage` 同步用同一句中文，避免关掉弹框后状态栏仍显示英文
- 其它异常保持现状：标题「运行异常」，正文仍为 `ex.Message`

中英文资源同步新增（项目要求 `Strings.zh-CN.xaml` / `Strings.en-US.xaml` 键集合一致）：

- zh：`等待超时` / `等待扳机超时，请继续锁附当前钉`
- en：`Wait timeout` / `Trigger wait timed out. Continue tightening the current screw.`

HMI 已引用 `UDL.Delta.IemdSd`，可直接判断该异常类型。

### 3. 明确不改

- 超时后自动连打仍会再次进入当前钉等待（关掉弹框后行为与现在相同）
- 不改设备连接页、不改 120 秒、不改 MES/追溯
- 不改用户手册（本次范围仅提示）

## 验证

- 更新 [`TighteningCycleTimeoutTests`](tests/UDL.Delta.IemdSd.Tests/TighteningCycleTimeoutTests.cs)：超时用例改为断言 `IemdSdTighteningFinishTimeoutException`，并继续断言原文含 `timed out`、`0x1F5D`、`0x26`
- 跑：
  - `dotnet test tests/UDL.Delta.IemdSd.Tests --filter TighteningCycleTimeoutTests`
  - `dotnet test tests/AutoScrew.Tests --filter OperatorSessionCycleRobustnessTests`
  - `dotnet build AutoScrew.sln`
- 手工（真机或可模拟 WaitFinish 超时的环境）：两钉之间不按扳机等到超时，确认弹框标题/正文为中文；通信失败仍显示「运行异常」

## 关掉弹框后的既有行为

当前钉会回到待打，自动连打会马上再次进入等待。若操作员仍未按扳机，约 120 秒后会再次弹出同一中文提示。这是现有节奏，本次不改。