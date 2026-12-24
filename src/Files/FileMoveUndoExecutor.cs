namespace DesktopOrganizer;

internal enum UndoMoveCompletionKind
{
    Success,
    DestinationMissing,
    DestinationChanged,
    DestinationUnverified,
    SourceParentUnavailable,
    SourceOccupied,
    Canceled,
    Failed
}

internal sealed record UndoMoveCompletion(UndoMoveCompletionKind Kind, string? ErrorMessage = null)
{
    internal string FailureMessage => ErrorMessage ?? Kind switch
    {
        UndoMoveCompletionKind.DestinationMissing => "移动后的项目在记录位置已不存在。",
        UndoMoveCompletionKind.DestinationChanged => "移动后的项目已被替换。",
        UndoMoveCompletionKind.DestinationUnverified => "暂时无法核验或移动该项目，请检查占用和权限后重试。",
        UndoMoveCompletionKind.SourceParentUnavailable => "原文件夹不可用，请确认原位置恢复后重试。",
        UndoMoveCompletionKind.SourceOccupied => "原位置存在同名项目。",
        _ => "文件移动撤销失败。"
    };
}

internal static class FileMoveUndoExecutor
{
    // 只在后台写前账本进入 Running 之后调用。核验与移回使用同一句柄，拒绝覆盖已有目标。
    public static UndoMoveCompletion Execute(
        string movedPath, string originalPath, string expectedIdentity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var handle = NativeMethods.OpenDesktopRenameItem(movedPath, forRename: true);
        if (handle.IsInvalid)
        {
            // 只有明确找不到文件或路径才使历史失效。共享冲突、拒绝访问等允许用户稍后重试。
            return new(Marshal.GetLastPInvokeError() is 2 or 3
                ? UndoMoveCompletionKind.DestinationMissing
                : UndoMoveCompletionKind.DestinationUnverified);
        }
        if (!NativeMethods.TryGetFileIdentity(handle, out string? identity) || string.IsNullOrWhiteSpace(identity))
            return new(UndoMoveCompletionKind.DestinationUnverified);
        if (!string.Equals(identity, expectedIdentity, StringComparison.Ordinal))
            return new(UndoMoveCompletionKind.DestinationChanged);
        if (!Directory.Exists(Path.GetDirectoryName(originalPath)))
            return new(UndoMoveCompletionKind.SourceParentUnavailable);
        if (Directory.Exists(originalPath) || File.Exists(originalPath))
            return new(UndoMoveCompletionKind.SourceOccupied);

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            NativeMethods.RenameDesktopItemHandle(handle, originalPath);
            return new(UndoMoveCompletionKind.Success);
        }
        catch (IOException error) when (error.InnerException is System.ComponentModel.Win32Exception
            { NativeErrorCode: 80 or 183 })
        {
            return new(UndoMoveCompletionKind.SourceOccupied);
        }
    }
}
