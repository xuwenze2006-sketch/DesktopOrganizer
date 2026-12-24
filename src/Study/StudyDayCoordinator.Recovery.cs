namespace DesktopOrganizer;

internal sealed partial class StudyDayCoordinator
{
    private Task _startConfirmation = Task.CompletedTask;

    private async Task ConfirmAfterCheckpointAsync(Task previous, Task checkpoint, DateOnly date, string id)
    {
        try
        {
            await previous;
            await checkpoint;
            if (!CanResolveStart(date)) return;
            var pending = Current.Blocks.FirstOrDefault(b => b.Id == id && b.StartPending);
            if (pending is not null) ResolveStarts(new Dictionary<StudyBlock, bool> { [pending] = true });
        }
        catch (Exception ex) when (IsStartStorageError(ex)) { ReportStartError(date, ex); }
    }

    public async Task RecoverPendingStartsAsync()
    {
        var date = Current.Date;
        try
        {
            await _startConfirmation;
            await _focus.InitializeAsync();
            await _focus.FlushAsync();
            if (!CanResolveStart(date)) return;
            var pending = Current.Blocks.Where(b => b.StartPending).ToArray();
            if (pending.Length == 0) return;
            var records = await ReadDayRecordsAsync(date);
            if (!CanResolveStart(date)) return;
            var recorded = records.Select(row => row.PlanBlockId).ToHashSet(StringComparer.Ordinal);
            if (_focus.Active is { StartedLocalDate: var day, PlanBlockId: { } activeId } && day == date)
                recorded.Add(activeId);
            ResolveStarts(pending.ToDictionary(b => b, b => recorded.Contains(b.Id)));
        }
        catch (Exception ex) when (IsStartStorageError(ex)) { ReportStartError(date, ex); }
    }

    private bool CanResolveStart(DateOnly date) => Current.Date == date && Today == date &&
        !_unreadable && !_focus.IsWriteProtected && _focus.Error is null;

    private void ResolveStarts(IReadOnlyDictionary<StudyBlock, bool> resolutions)
    {
        // A user may edit/adopt another block while the checkpoint or history is being read.
        // Only replace exact reservations still present in the current revision.
        var plan = Current;
        if (!plan.Blocks.Any(resolutions.ContainsKey)) return;
        StudyBlock Resolve(StudyBlock block) => resolutions.TryGetValue(block, out bool started)
            ? block with { HasStarted = started, StartPending = false } : block;
        Current = _store.Save(plan with { Blocks = plan.Blocks.Select(Resolve).ToArray() }, plan.Revision);
        if (Draft is { } draft && draft.Date == plan.Date && draft.Revision == plan.Revision)
            Draft = draft with { Revision = Current.Revision, Blocks = draft.Blocks.Select(Resolve).ToArray() };
        InvalidatePendingProposal();
        Changed?.Invoke();
    }

    private static bool IsStartStorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or InvalidOperationException or NotSupportedException or JsonException;

    private void ReportStartError(DateOnly date, Exception ex)
    {
        if (Current.Date != date || Today != date) return;
        Error = $"学习段启动状态待核对。{ex.Message}";
        Changed?.Invoke();
    }
}
