# 可视组合搜索筛选 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans inline; delegate read-only review. Steps use checkbox syntax.

**Goal:** 用类型、分组和完整标签组合缩小搜索范围，与关键词及智能视图共同生效，减少误匹配与反复找文件。

**Architecture:** 复用当前不可变桌面索引，按分类 Key、分组 Id、完整标签忽略大小写匹配。每种维度可选一个条件，跨维度 AND。索引按需缓存只读选项，数量来自全部已加载项目；既有排序、50项渐进浏览与文件操作入口保持不变。

**Tech Stack:** .NET 10 / WPF / MSTest，无新依赖。

**Spec / decisions:** 用户授权自主选择有价值的功能并暂缓实机。选择可视筛选而非查询语法，降低学习成本；保存搜索留待条件表达成熟后评估；搜索批量写入涉及身份与写入门禁，暂不纳入。由主任务实施，子任务只读定位/评审。

## Global Constraints

- 现有 main 工作树；不启动程序、不访问真实桌面文件、不远程 Git、不新增持久化字段。
- 一个完整用户目标一次本地提交；先检查目标归属，构建测试及暂存提交串行。
- 验证与失败记录放忽略的 artifacts；本轮66，下次五轮反思70。

## Review Focus

- 选项从全索引生成，超过50项也可选；计数标明全桌面数量，不冒充组合后的数量。
- 标签完整匹配，分组遍历全部归属；同名分组按Id分别保留并给可区分名称。
- 快照更新后保留条件值，改名更新名称；消失的条件保留并显示0项，清除才扩大范围。
- 修改条件回首批，加载更多不丢条件；计算模式暂时停用筛选，返回保留条件。
- 活跃条件常驻摘要及清除入口；长名称、最小窗口、反馈同时出现不挤坏结果区域；真实弹出层焦点不作离线验收结论。

## Task 1: 从选择条件到完整结果浏览

**Files:**
- Modify: `src/Desktop/DesktopSearchIndex.cs` (filters, immutable counted choices, matching)
- Modify: `src/App/MainWindow.Search.cs` (share the accepted index with search window)
- Modify: `src/Desktop/DesktopSearchWindow.xaml`, `src/Desktop/DesktopSearchWindow.xaml.cs`
- Create: `src/Desktop/DesktopSearchWindow.Filters.cs` (selection synchronization, summary and popup events)
- Create: `tests/DesktopOrganizer.Tests/DesktopSearchFilterFlowTests.cs`
- Create: `tests/DesktopOrganizer.Tests/DesktopSearchFilterTests.cs`
- Modify: `README.md`

**Interfaces:**
- `DesktopSearchFilters(string? TypeKey = null, string? GroupId = null, string? Tag = null)`; null means no restriction, empty values remain real values.
- Append optional `Filters` to `DesktopSearchRequest`; `GetFilterOptions()` returns cached read-only Types/Groups/Tags of `(Value, Name, Count)`.
- `MainWindow.GetLoadedDesktopSearchIndex()` obtains the cache once; window uses that same immutable index for choices and search.
- Popup: three labeled ComboBoxes with all-option, existing search header switches to active condition summary and clear button. No new permanent row. Clear keeps query/view; selections are window-local.

- [x] RED: four offline window scenarios failed because selectors were unavailable, then passed after implementation; all198 existing and new search-filtered cases passed.
- [x] Implement filter predicates and immutable full-index choices; case-insensitive keys, same-name group labels, no per-item filter allocations.
- [x] Implement popup and persistent summary, guard programmatic selector changes, keep removed selected values as zero-count choices; Escape closes popup only.
- [x] Verify index truth-table, non-primary group, ranking/count/large results, option immutability; exercise actual selector events and snapshot refresh in unshown WPF. 218 search-related cases passed, including 24 new cases.
- [x] Offline layout/render of active long conditions, narrow window plus feedback and standalone popup contents; retain old search allocation/layout tests. Render bounds include root margins to avoid cropping the artifact.
- [x] Fresh independent read-only review; final Release build with warnings as errors passed, all1955 no-build tests passed, all279 input hashes and three assembly hashes unchanged through validation.
- [x] Update README and prepare round66 verification/progress; record the local commit after explicit staged diff review. No new ZIP.

## Execution notes

The selector popup avoids permanently shrinking the existing search results. Its controls can be measured and exercised without opening a native popup. Counts describe each option's entire loaded-desktop membership; selecting multiple dimensions still uses the result count for their intersection.

- Verification incident: the first expanded-test build overlapped another task's full suite and failed with MSB3027/MSB3021 because testhost held the test assembly. No test result was produced; preserve `expanded.log`, wait for shared outputs to become idle, then rerun. No termination of the other task's process.
- Independent review: fix globally colliding group labels (three groups formerly produced only two display names) and prioritize popup Escape handling at both window and popup roots; focus the first selector when opened. Four review assertions failed before the fixes; all passed afterward. Added actual filtered-list scroll/selection retention and multiple relevance weights. Native focus, popup mouse/keyboard routing and repeated-button clicks remain unverified; the Escape test verifies the shared decision policy only.
