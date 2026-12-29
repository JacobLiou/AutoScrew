namespace AutoScrew.Application.Services;

public enum ScrewCycleProgressStep
{
    Started,
    Picking,
    /// <summary>解锁清错时从控制器读到的拧松结果（审计记录，不影响主流程）。</summary>
    Loosened,
    PickCompleteWaitTrigger,
    Tightening,
    CompletedOk,
    CompletedNg,
    FeedFailed
}

public sealed class ScrewCycleProgressEventArgs : EventArgs
{
    public ScrewCycleProgressStep Step { get; init; }

    public string SurfaceName { get; init; } = "";

    public int LocalScrewIndex { get; init; }

    public string? ErrorMessage { get; init; }

    public string? ErrorCode { get; init; }
}
