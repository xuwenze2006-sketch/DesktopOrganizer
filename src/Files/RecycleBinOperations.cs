using Microsoft.VisualBasic.FileIO;

namespace DesktopOrganizer;

// 真实回收由调用方提供 Shell 委托，离线测试只替换这一步。
internal static class RecycleBinOperations
{
    public static bool MatchesConfirmation(RecycleBinStatus confirmed, RecycleBinStatus current) =>
        confirmed.IsAvailable && confirmed.ItemCount > 0 && current.IsAvailable &&
        current.ItemCount == confirmed.ItemCount && current.SizeBytes == confirmed.SizeBytes;

    public static FileOperationExecutionOutcome Empty(
        RecycleBinStatus confirmed, Func<RecycleBinStatus> query, Func<int> empty, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var current = query();
        token.ThrowIfCancellationRequested();
        if (!MatchesConfirmation(confirmed, current))
            return new(FileOperationJournalState.Canceled, ErrorCode: "recycle_bin_changed",
                ErrorMessage: "回收站内容已变化或暂不可用，未清空，请重新确认。");

        int result = empty();
        return result >= 0 ? FileOperationExecutionOutcome.Success() :
            FileOperationExecutionOutcome.Failure($"HRESULT_0x{result:X8}",
                Marshal.GetExceptionForHR(result)?.Message ?? $"Windows Shell 返回错误 0x{result:X8}。");
    }

    public static void SendToRecycleBin(string path, bool directory)
    {
        if (directory)
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs,
                RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        else
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs,
                RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }

    public static FileOperationExecutionOutcome Recycle(
        string path, string expectedIdentity, Action<string, bool> recycle, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool directory = File.GetAttributes(path).HasFlag(FileAttributes.Directory);
        if (!FileOperationIdentityGuard.Matches(path, expectedIdentity))
            return FileOperationExecutionOutcome.Failure("identity_changed", "无法确认项目身份，未执行删除。");

        token.ThrowIfCancellationRequested();
        try
        {
            recycle(path, directory);
        }
        catch (Exception error)
        {
            // Shell 可能已移动部分项目才报告失败或取消。无法确认原身份时不能声称原件仍在。
            if (FileOperationIdentityGuard.Matches(path, expectedIdentity)) throw;
            return Uncertain(error.Message);
        }

        // Shell 返回后仅在确认原路径已消失时移除布局。Exists 也会为无权限等错误返回 false。
        try
        {
            _ = File.GetAttributes(path);
            if (FileOperationIdentityGuard.Matches(path, expectedIdentity))
                return new(FileOperationJournalState.Canceled, ErrorCode: "canceled",
                    ErrorMessage: "项目仍在原处，操作未完成或已被取消。");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileOperationExecutionOutcome.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Uncertain(error.Message);
        }
        return Uncertain("原路径已被占用或无法确认身份。");

        static FileOperationExecutionOutcome Uncertain(string detail) =>
            new(FileOperationJournalState.Uncertain, ErrorCode: "recycle_unverified",
                ErrorMessage: $"请核对原路径与回收站。{detail}");
    }
}

internal sealed record RecycleBatchCompletion(
    IReadOnlyList<FileOperationJournalEntry> Succeeded, string Status, string? Details)
{
    // 大批量回收期间，用户可能已从资源管理器还原早先完成的项目。
    // 工作线程在汇总时检查一次，不改写当时的成功记录，也不在 UI 线程逐个读盘。
    public IReadOnlyList<FileOperationJournalEntry> ToRemove { get; } = Succeeded
        .Where(item => item.SourcePath is { } path && !FileOperationIdentityGuard.Matches(path, item.ExpectedIdentity))
        .ToArray();

    public string Message => ToRemove.Count == Succeeded.Count ? Status :
        $"{Status}，其中 {Succeeded.Count - ToRemove.Count} 项已回到原处，保留布局";
    public static RecycleBatchCompletion Summarize(IReadOnlyList<FileOperationDispatchResult> results)
    {
        var succeeded = new List<FileOperationJournalEntry>();
        var warnings = new List<string>();
        int failed = 0, canceled = 0, skipped = 0, uncertain = 0, unsaved = 0;
        foreach (var result in results)
        {
            var entry = result.Entry;
            string? problem = null;
            if (!result.Executed)
            {
                skipped++;
                problem = result.ErrorMessage ?? "账本未放行，未执行";
            }
            else
            {
                switch (entry.State)
                {
                    case FileOperationJournalState.Succeeded: succeeded.Add(entry); break;
                    case FileOperationJournalState.Canceled: canceled++; break;
                    case FileOperationJournalState.Failed:
                        failed++;
                        problem = entry.ErrorMessage ?? "未能移到回收站";
                        break;
                    default:
                        uncertain++;
                        problem = entry.ErrorMessage ?? "无法确认结果";
                        break;
                }
                if (!result.JournalPersisted)
                {
                    unsaved++;
                    problem = (problem == null ? "" : problem + " ") + "结果未写入账本，请人工核对";
                }
            }
            if (problem != null)
                warnings.Add($"• {entry.DisplayName}：{problem}");
        }

        if (warnings.Count == 0 && canceled == 0 && succeeded.Count > 0)
            return new(succeeded, succeeded.Count == 1
                ? $"已将“{succeeded[0].DisplayName}”移到回收站"
                : $"已将 {succeeded.Count} 个项目移到回收站", null);

        string status = $"回收站操作完成：成功 {succeeded.Count}，失败 {failed}，取消 {canceled}";
        if (skipped > 0) status += $"，未执行 {skipped}";
        if (uncertain > 0) status += $"，待核对 {uncertain}";
        if (unsaved > 0) status += $"，{unsaved} 项结果未写入账本，请人工核对";
        if (warnings.Count == 0) return new(succeeded, status, null);

        string details = string.Join("\n", warnings.Take(6));
        if (warnings.Count > 6) details += $"\n• 另有 {warnings.Count - 6} 项需要核对";
        return new(succeeded, status, $"{status}\n\n{details}");
    }
}
