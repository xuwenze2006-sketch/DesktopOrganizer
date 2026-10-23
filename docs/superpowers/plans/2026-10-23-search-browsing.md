# 搜索完整浏览与有界排序 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans inline; reviewers are read-only. Steps use checkbox syntax.

**Goal:** 让当前桌面搜索的所有匹配项目可达，准确显示总数，按需展开时保留浏览位置，并降低大量匹配时的临时分配。

**Architecture:** 沿用 .NET 10 / WPF、内存索引和现有匹配权重。新增 `DesktopSearchPage(Items, TotalMatches)` 与 `SearchPage(request)`；保留 `Search(request)` 兼容入口。第一页50项，按需扩大已显示范围，每次重新查询当前快照。按相关度及构建时稳定序号选出前 K 项，只为实际返回项目生成结果对象。

**Spec / decisions:** 用户委托自主选择优化方向并暂缓实机测试。本次选择可完整浏览的搜索流程；图标延迟菜单已实现，不重复重做。对比一次展示全部结果、真正偏移分页、递增前缀：选择递增前缀，避免数据更新后页间重复或遗漏，并使已显示项目继续可见。不改匹配语法、文件操作、布局格式或后台监听。

## Global Constraints

- 唯一已有 main 工作树，不建 worktree，不远程操作、不启动程序、不操作真实桌面文件。
- 与其他任务不同文件写入；构建、测试和暂存提交串行，不提交其他任务内容。
- 无新依赖、持久化字段、计时器或扫描路径。

## Review Focus

- 排名后段包含更高相关度项目时，前K选择不能只截取先扫描的项目。
- 同分采用既有大小写无关/Ordinal名称和路径顺序；多关键词仍是全部命中。
- 加载时项目删除、改名、标签或视图状态更新，重新生成整个显示范围，不拼接旧快照。
- 选择在后续批次后改变查询，仍遵循现有明确选择与默认选择策略；加载不跳回列表开头。
- 计算器模式隐藏加载控件；零结果、窄窗、键盘焦点、过大的Limit不产生额外操作或巨额预分配。

## Task 1: 完整搜索浏览

**Files:**
- Modify: `src/Desktop/DesktopSearchIndex.cs`, `src/App/MainWindow.Search.cs`
- Modify: `src/Desktop/DesktopSearchWindow.xaml`, `src/Desktop/DesktopSearchWindow.xaml.cs`
- Create: `tests/DesktopOrganizer.Tests/DesktopSearchBrowsingTests.cs`
- Create: `tests/DesktopOrganizer.Tests/DesktopSearchPageTests.cs`
- Modify: `tests/DesktopOrganizer.Tests/DesktopSearchClipboardTests.cs` (footer locator only; preserve geometry assertions)
- Modify: `README.md`

**Interfaces:**
- `DesktopSearchIndex.SearchPage(DesktopSearchRequest)` returns `DesktopSearchPage` with Items, TotalMatches and HasMore.
- `MainWindow.SearchLoadedDesktopPage(string? text, DesktopSmartView view, int limit)` obtains the latest cached index and returns its page.
- Existing Search and SearchLoadedDesktopItems return the page's Items to retain callers.

- [x] Write and run RED: 73项初始只展示50但说明总数、剩余项目可达；1000/10000匹配的前50结果临时分配应受K约束。
- [x] Implement complete match count and bounded heap; priority is score then negative stable build index. Blank query counts matches while materializing only the requested prefix. Clamp heap capacity to index size; nonpositive limits preserve existing empty-result behavior.
- [x] Add reference-ranking tests covering weights, same-score ordering, repeated tokens, views, no matches, int.MaxValue limit and defensive result snapshots.
- [x] Add UI count/load control in the existing footer (see ruling). Keep a virtualized list and a stable observable item collection; rebuild the current prefix on load, preserve selected name and vertical offset, reset prefix on query/view changes. Hide paging in calculator mode.
- [x] Run browsing tests: 73 and123 results all reachable, selected row/scroll retained, updated snapshot has no duplicates, query/view reset, calculator round trip, no-results state, narrow offscreen layout. No Show or file opening.
- [x] Record before/after 1000 and10000-item allocation samples; performance assertions use allocation growth, not wall-clock thresholds.
- [x] Independent read-only review, then Release `-warnaserror` build and complete `--no-build` suite. Preserve failed evidence; source/binary hashes match throughout validation.
- [x] Update README and prepare round65 verification and reflection on61–65. Record the local commit after checking exact staged paths. No new release ZIP.

## Execution notes

The tasks above form one user-visible goal; commit after the full flow is validated. Keep evidence and the five-round reflection under ignored `artifacts/`; retain prior evidence. Browser automation cannot represent this WPF acceptance, so use unshown controls and offline tests only.

- Ruling: initial dedicated paging row reduced the result area below the existing 80-DIP minimum in a 620×420 paused-feedback layout. Place count/loading beside Close in the existing footer instead; keep the original minimum-size acceptance check unchanged.
- Ruling: calculator mode continues detaching the file-list source; restore the observable collection when returning to search, retaining the existing defense against stale file rows in calculator mode.
- Ruling: baseline allocation evidence is available, but comparable baseline timing samples were not collected. Report allocation reduction only; do not claim an end-to-end responsiveness or timing improvement from suite duration.
- Review: no blocking defect found. Added tagged-row replacement and final-batch scroll/layout coverage. The offscreen source cannot acquire keyboard focus, so actual button-to-list focus transfer remains an explicitly unverified native interaction; do not launch the program for it.
- Final verification: Release build completed with zero warnings/errors; all 1926 tests passed, including 30 new cases. Record: `artifacts/verification/20261023-search-browsing/verification.json`.
