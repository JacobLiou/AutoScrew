using AutoScrew.Domain.Curves;

namespace AutoScrew.Application.Abstractions;

public interface ILockStationHardware
{
    /// <summary>控制器侧最近一次拧紧结果；仿真驱动为 null。</summary>
    LockHardwareOutcome? LastOutcome { get; }

    /// <summary>最近一次 #751 曲线读回诊断；无周期时为 null。</summary>
    TighteningCurveDiagnostic? LastCurveDiagnostic { get; }

    /// <summary>
    /// 解锁清错时从控制器读到的拧松结果（0x27）：true=拧松 OK，false=拧松 NOK，null=无拧松记录或不支持。
    /// 仅用于审计日志；仿真与测试默认无拧松记录。
    /// </summary>
    bool? LastLooseningOk => null;

    IAsyncEnumerable<TorqueAngleSample> RunTighteningAsync(
        TighteningContext context,
        CancellationToken cancellationToken = default);

    Task PickScrewAsync(CancellationToken cancellationToken = default);

    /// <summary>作业开始：#300 手动 + #303 激活工艺库顺序；仿真可为空操作。</summary>
    Task PrepareForJobAsync(CancellationToken cancellationToken = default, int? sequenceId = null);

    /// <summary>清除控制器故障/错误（如 IEMD ClearErrors）；仿真为空操作。无连接时不应抛出让解锁失败。</summary>
    Task ClearErrorsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Host force-cleared a hung cycle gate: best-effort tear-down/reconnect so DeviceSession is not left busy.
    /// Simulation / tests: no-op.
    /// </summary>
    Task RecoverAfterForcedCycleAbortAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
