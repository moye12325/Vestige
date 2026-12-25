namespace Vestige.Library;

internal sealed record TaskProgress(
    string Operation,
    string Phase,
    string? CurrentFile,
    int Completed,
    int Total,
    int Succeeded,
    int Skipped,
    int Failed,
    int Pending,
    bool IsCancelling = false,
    string? OutputDirectory = null)
{
    // A completion event already includes the current file in Completed.
    internal int CurrentNumber => CurrentFile == null || Phase == "项目已完成" ? Completed : Completed + 1;
}

internal sealed record TaskSummary(
    string Operation,
    int Total,
    int Succeeded,
    int Skipped,
    int Failed,
    int Pending,
    bool Cancelled,
    string? OutputDirectory = null)
{
    internal string Describe() =>
        $"{(Cancelled ? "已取消 · " : "")}{Operation}：成功 {Succeeded} · 跳过 {Skipped} · 失败 {Failed} · 未处理 {Pending}" +
        (OutputDirectory == null ? "" : $" · 输出目录 {OutputDirectory}");
}
