# 程序维护指南

本项目是用户个人使用的 Windows 桌面工具。用户负责提出想要的体验并反馈结果；Codex 负责把需求转为可实现的改动，判断影响、验证和完成本地提交。日常优先可靠、简单、容易恢复，具体协作边界以 [AGENTS.md](../AGENTS.md) 为准。

接手改动时，先按下表找到入口和相关测试，再核对当前源码。指南和 understand 图谱都用于导航，实际桌面交互需要单独验证。

## 程序结构

程序是一个 .NET 10 WPF 应用，测试项目独立。入口 `App.xaml.cs` 负责单实例与异常退出恢复；主窗口是保持顶级窗口身份、不抢焦点的桌面覆盖层，通过 Win32 调整与 Explorer 和其他应用的层级关系。

大部分界面协调代码属于同一个 `MainWindow` 分部类，分散到多个文件；`NativeMethods` 也采用分部类。目录表达职责，不能据此认为状态已经彼此隔离。`_desktopItems` 是已接受的文件快照，`_appLayout` 是持久化状态，图标与分组控件字典属于界面缓存。

## 按功能查找代码和测试

下表列出常用入口和代表性测试类。文件名可在 `src/` 搜索，未注明路径的 `MainWindow.*` 文件位于 `src/App/`。运行数据路径相对于 `%AppData%\DesktopOrganizer\`，不在项目清理范围内。

### 桌面与文件

| 需要改什么 | 从哪里开始 | 核心逻辑和数据 | 代表测试类 | 修改时注意 |
|---|---|---|---|---|
| 启动、桌面层级、原生图标 | `App.xaml.cs`、`MainWindow.DesktopHost.cs` | `DesktopIconVisibility`、`NativeMethods.DesktopLayer.cs` | `DesktopIconVisibilityTests`、`DesktopCompanionWindowPolicyTests` | 宿主和首份快照都可靠后才能隐藏原生图标。 |
| 桌面刷新、路径和同名替换 | `MainWindow.DesktopPaths.cs`、`MainWindow.DesktopWatchers.cs`、`MainWindow.DesktopRefreshQueue.cs`、`MainWindow.DesktopRefresh.cs`、`MainWindow.DesktopSnapshot.cs`、`MainWindow.DesktopIdentity.cs` | `src/Desktop/DesktopScanSnapshot.cs`、`src/Desktop/DesktopItemIdentityReader.cs`、`src/Desktop/DesktopDirectoryScanner.cs`、`src/Desktop/DesktopRefreshDebouncer.cs`、`src/Desktop/DesktopWatcherSet.cs`、`DesktopPathResolver`、`_desktopItems`、布局内的文件身份 | `DesktopSnapshotComparisonTests`、`DesktopIdentityComparisonTests`、`DesktopIdentityMetadataTests`、`DesktopDirectoryScannerTests`、`DesktopRefreshDebouncerTests`、`DesktopWatcherSetTests`、`DesktopPathRefreshTests`、`DesktopIdentityContinuityTests` | 扫描不完整或已知身份暂时不可读时保留上次可靠快照。 |
| 图标和分组 | `MainWindow.AsyncIcons.cs`、`MainWindow.GroupVisuals.cs` | `ShellIconLoadService`、`VirtualizingGroupPanel` | `ShellIconLoadGenerationTests`、`ShellIconCallbackTests`、`GroupRefreshTests` | 丢弃过期图标回调。未显示的分组项仍属于布局。 |
| 分组菜单与跨组移动 | `MainWindow.GroupMenu.cs`、`MainWindow.GroupCommands.cs`、`MainWindow.GroupRelease.cs` | `GroupMembershipPolicy`、`GroupItemDropPolicy`、`MainWindow.IconDropTargets.cs` | `GroupCommandTests`、`GroupItemDropPolicyTests`、`PhysicalFolderDropTests` | 菜单显示的选区和目标必须仍有效。虚拟化回收行控件不改变归属。 |
| 拖动、多屏与智能布局 | `MainWindow.FreeIconDrag.cs`、`MainWindow.IconDropTargets.cs`、`MainWindow.SmartLayout.cs` | `DesktopGeometry`、`src/Layout/` 中的放置策略 | `DesktopGeometryTests`、`SmartLayoutUndoTests`、`PhysicalFolderDropTests` | 按各屏工作区约束位置。松手时再次判断目标。 |
| 真实移动、回收站与撤销 | `MainWindow.FileOperationQueue.cs`、`MainWindow.FileOperations.cs`、`MainWindow.OperationJournal.cs`、`OperationCenterWindow.xaml.cs`、`MainWindow.RecycleBinWidget.cs` | `src/Files/PhysicalFolderMoveRequest.cs`、`src/Files/FileMoveUndoHistory.cs`、`src/Files/FileMoveUndoExecutor.cs`、`src/Files/FileMoveUndoReplay.cs`、`src/Files/FileMoveUndoLayout.cs`、`src/Files/RecycleBinOperations.cs`、`FileOperationService`、`FileOperationJournalStore`、`operation-journal.json` | `FileOperationJournalTests`、`PhysicalFolderDropTests`、`RecycleBinOperationsTests`、`RecycleBinWidgetMenuTests`、`OperationCenterWindowTests`、`DesktopIdentityContinuityTests` | 先分清磁盘结果、账本保存和布局回填。见[排队与回收站排查](#排队与回收站排查)和[撤销恢复排查](#撤销恢复排查)。 |
| 重命名与文件剪贴板 | `MainWindow.DesktopRename.cs`、`MainWindow.FileCopy.cs`、`MainWindow.Clipboard.cs`、`MainWindow.DesktopKeyboard.cs`、`MainWindow.FileOperationQueue.cs` | `DesktopItemRename`、`src/Files/FileClipboardSources.cs`、`FilePasteRequest`、`DesktopFileClipboard`、`NativeMethods.FileClipboard.cs` | `FileOperationCommandTests`、`DesktopRenameMenuTests`、`DesktopFileClipboardTests`、`DesktopFileCopyTests`、`FilePasteBatchTests`、`GroupContextMenuTests` | 先核对用户发出命令时的目标，再看进入系统调用前的复查。见[文件复制与批量粘贴排查](#文件复制与批量粘贴排查)和[重命名与粘贴排查](#重命名与粘贴排查)。 |
| 布局恢复与工作区 | `src/Persistence/MainWindow.Persistence.cs`、`MainWindow.Workspaces.cs` | `PendingExitLayoutRecovery`、`WorkspaceLayoutManager`、`layout.json` | `LayoutBackgroundWriterTests`、`PendingExitLayoutRecoveryTests`、`WorkspaceLayoutManagerTests` | 读失败时保护原文件。工作区切换只替换约定的视觉字段。 |
| 只读文件夹入口 | `MainWindow.FolderPortals.cs`、`MainWindow.FolderPortalCommands.cs`、`MainWindow.FolderPortalNavigation.cs`、`src/App/FolderPortalListView.cs`、`src/App/FolderPortalMenu.cs` | `src/App/FolderPortalRefreshCoordinator.cs`、`src/App/FolderPortalRuntimeState.cs`、`FolderPortalReadSession.cs`、`FolderPortalService.cs`、`FolderPortalWatcherCoordinator.cs`、`FolderPortalNavigationHistory.cs` | `FolderPortalRefreshCoordinatorTests`、`FolderPortalRuntimeStateTests`、`FolderPortalNavigationTests`、`FolderPortalReadRecoveryTests`、`FolderPortalServiceTests`、`FolderPortalWatcherCoordinatorTests` | 仅当前请求成功时更新历史。排查取消、旧列表或重复刷新见[读取流程](#文件夹入口的读取与刷新)。 |
| 入口选址和拖放 | `MainWindow.FolderPortalDrag.cs` | `FolderPortalPlacementPolicy.cs`、`DesktopGeometry` | `FolderPortalPlacementTests`、`FolderPortalDragTests` | 创建和松手时分别取当前障碍。放置入口保留间距，图标拖放与指针命中只看可见边界。 |

### 整理、查找与规则

| 需要改什么 | 从哪里开始 | 核心逻辑和数据 | 代表测试类 | 修改时注意 |
|---|---|---|---|---|
| 收件箱与标签 | `MainWindow.Inbox.cs`、`InboxWindow.xaml.cs` | `InboxQueueManager`、`ItemTagPolicy`、根布局 | `InboxActionIdentityTests`、`InboxBatchSelectionTests` | 保留未保存的标签。批量归组逐项核对身份，区分选中项和全部可靠建议。 |
| 搜索、筛选与定位 | `src/Search/MainWindow.Search.cs`、`DesktopSearchWindow.Filters.cs` | `DesktopSearchIndex`、`DesktopSearchIndexCache` | `DesktopSearchFilterFlowTests`、`DesktopSearchLocateTests` | 筛选项消失时保留原条件，避免悄悄扩大搜索范围。 |
| 自动分类与规则 | `MainWindow.AutoClassification.cs`、`MainWindow.Rules.cs` | `DesktopCategoryClassifier`、`OrganizationRuleEngine`、根布局 | `RulePreviewIdentityTests`、`OrganizationRuleEngineTests` | 执行前重新核对已确认的计划与身份，尊重手工归组。 |

### 专注、学习与桌宠

| 需要改什么 | 从哪里开始 | 核心逻辑和数据 | 代表测试类 | 修改时注意 |
|---|---|---|---|---|
| 专注计时、任务和记录 | `src/Focus/MainWindow.FocusTimer.cs`、`src/Focus/MainWindow.FocusWorkspace.cs`、`FocusWorkbenchWindow.xaml.cs` | `FocusCountdown`、`FocusWorkspaceController`、`FocusWorkspaceStore` | `FocusWorkspaceControllerTests`、`FocusWorkspaceStoreTests` | 专注资料与视觉布局分开保存。按轮次 ID 去重，重启不补算离线时长。 |
| 今日计划与桌面日程 | `DailyStudyPlanView.xaml.cs`、`src/Study/MainWindow.DesktopAgenda.cs` | `StudyDayCoordinator`、`DesktopAgendaSnapshot`、`Focus/Plans/yyyy-MM-dd.json` | `StudyDayCoordinatorTests`、`StudyPlanReservationTests`、`DesktopAgendaHostTests` | 工作台和聊天共享草稿。采用后才写入计划，启动学习段时先预留，再用专注检查点确认。 |
| 到点提醒 | `src/Study/MainWindow.StudyReminders.cs`、`StudyReminderWindow.xaml.cs` | `StudyReminderSchedule`、`Focus/study-reminder-choices.json` | `StudyReminderCoordinatorTests`、`StudyReminderHostTests` | 开始、延后或关闭前核对当前时段。计时或暂停期间不弹出其他时段。 |
| 学习助手和桌宠聊天 | `src/Study/MainWindow.StudyAssistant.cs`、`StudyPetChatWindow.xaml.cs` | `StudyAssistantClient`、`Focus/Assistant/assistant-settings.json` | `StudyAssistantSettingsTests`、`StudyPetChatTests` | 密钥由 Windows 凭据管理器保存。测试使用隔离凭据和模拟响应。 |
| 桌宠素材、动作与陪读 | `MainWindow.DesktopPet.cs`、`DesktopPetPicker.xaml.cs` | `DesktopPetLibrary`、`DesktopPetWidget.Companion.cs`、`PetLibrary/library.json` | `DesktopPetLibraryTests`、`PetCompanionMotionTests` | 素材导入保留源文件，测试使用隔离素材库。 |
| 三维黑发伙伴 | `DesktopPetWidget.Realtime.cs`、`DesktopPetRealtimeRenderer.cs` | `scripts/pet-animation/realtime/desktop.html` 和 `RealtimePet.targets` | `RealtimePetTests`、`RealtimePetGroundTests`、`RealtimePetPackageTests` | [资源清单与校验](../scripts/pet-animation/README.md)区分随包依赖和制作工具。另查 WebView2 不可用时的二维回退。 |

专注工作台的任务和方案保存在 `Focus/state.json`，活动轮和待写记录保存在 `Focus/checkpoint.json`，历史按开始日期归入 `Focus/history/yyyy-MM.json`。如需修改计划启动恢复，联读 `StudyDayCoordinator.Recovery.cs` 和 `FocusWorkspaceStore.cs`。

三维黑发伙伴的[独立工作室](../scripts/pet-animation/realtime/index.html)和[银发模型预览](../scripts/pet-animation/realtime/silver/README.md)可用于查看素材。银发预览尚未接入桌面。真实桌面三维显示还涉及 WebView2、窗口层级和鼠标命中，网页预览无法覆盖这些环节。

目录约定见 [源码目录结构](SOURCE_LAYOUT.md)，数据边界见 [架构说明](ARCHITECTURE.md)，清理与保留规则见 [开发工作区维护](WORKSPACE.md)。表中测试类用于定位相关用例，实际执行范围以本轮结果为准。

## 需要一直掌握的流程

### 启动与桌面刷新

排查重复扫描时，以后台枚举开始的时刻为界。启动、F5、文件任务和自动监听都进入 `MainWindow.DesktopRefreshQueue.cs`。最后一次通知到达 850 毫秒后，`DesktopRefreshDebouncer` 在界面线程复查版本、关闭状态和安全模式。提前开始的扫描会吸收此前的通知，扫描期间的新变化仍需补读。文件夹入口有自己的读取流程。

`DesktopPathRefreshTests.Scheduling.cs` 核对枚举次数、图标缓存代次和最终提示。拖动、Windows 桌面菜单或应用内右键菜单打开时，保留清缓存请求和最新的明确提示。实时模式延迟复查，安全模式等下一次巡检。后台枚举完成后还要复查一次。目录或身份读取失败时保留现有布局，重试计时独立于监听，提前恢复或取消后不得再次触发。

切换工作区或开启安全模式时，`CancelScheduledDesktopRefresh` 取消等待中的计时器，`CancelActiveDesktopRefresh` 再使已发出的扫描失效。排查旧回调时用 `DesktopRefreshDebouncerTests` 的手动时钟，先替换或取消请求，再放行排队的旧回调，检查新请求仍能且只能提交一次。

启动先恢复异常退出时的系统图标状态，再读取布局、核验账本、初始化组件、完成首次扫描并绑定监听。只有桌面快照与宿主都可靠后才隐藏 Explorer 图标。关闭时停止监听和后台任务，保存退出布局并恢复系统图标。

监听异常先看 `DesktopWatcherSet`。事件发送者必须属于当前绑定，即使路径相同也不能接受旧监听的改名和错误通知。两秒后的重启也要核对请求实例。用 `DesktopPathRefreshTests.Watchers.cs` 模拟旧回调，用 `DesktopWatcherSetTests` 检查重绑后的重启归属。

遇到启动后少文件或桌面位置迁移后必须手动刷新，先看 `MainWindow.DesktopPaths.cs`。扫描完成到绑定监听之间可能有新文件。完整绑定后用防抖补读一次，路径巡检或监听错误恢复已有主动刷新时沿用原流程。目录在绑定前消失则保留可用路径的监听，由后续巡检重试。监听健康、位置未变时，普通巡检不重新枚举。

用 `DesktopPathRefreshTests` 中的 `Scan_BindingWatchers` 重现时机。等后台记录了扫描阶段，暂不执行界面回调，在临时目录写入样本后再让界面完成绑定。核对新增项出现且总共扫描两次。另用 `Scan_UnchangedHealthyWatchers` 检查稳定路径，用 `ApplyDesktopPaths_DirectoryGone` 检查绑定失败后的恢复。

`DesktopDirectoryScanner.Scan` 只读桌面直属项，跳过 `desktop.ini`。先枚举公共桌面，再枚举用户桌面。路径相同只读一次。两侧仅大小写不同的重名项，显示名和路径都采用用户桌面的版本。任一侧读取中断就丢弃部分结果，取消优先于空目录和读取失败。可从 `DesktopDirectoryScannerTests` 与 `DesktopPathRefreshTests` 的 `Scan_UserDesktopWinsBothDisplayedNameAndPath` 查起。

`DesktopScanSnapshot.Read` 每次重新查询 Windows 的用户桌面和公共桌面位置。刷新和自动分类使用 `MatchesContent` 比较名称拼写、路径、分类可靠性和文件身份。回到界面线程后，普通刷新、分类预览和确认后的第二次扫描都经过 `ValidateDesktopSnapshot`。先排除关闭和过期路径，再检查两个目录是否完整读取、已知项目的身份是否仍可核验。旧位置的失败不能让新桌面进入故障状态。当前路径读取不完整时保留旧布局。

普通刷新由 `PrepareDesktopRefresh` 处理恢复和拖动期间的推迟。分类确认还要比较两次路径版本、项目、身份和分类计划。路径迁走又迁回也要重新预览。排查时先看 `DesktopPathRefreshTests` 的 `Scan_SupersededPaths`、`Scan_ClosingOrCancellation` 和 `AutoClassification_PathChangedAndReturned`。

图标提取在后台 STA 线程完成，冻结位图后回填 UI。先核对全局代次和单键缓存版本，再检查 `ShellIconCallbackTests` 中的提取和回填间隔。优先级提升只能影响尚未开始的请求。空结果不能覆盖同版本的有效缓存。

分组按可见行虚拟化。排查更新后滚动位置跳变或选区改变时，用 `GroupRefreshTests` 的 `RetiredGroup_` 用例检查旧面板能否继续写回、旧菜单能否抢占新菜单。只有卡片替换或移除时才永久停用面板。

分组菜单的 `Click` 可能晚于 `Closed`。核对打开时的分组实例、成员、工作区与选区，后打开的菜单会使旧命令失效。整组选取和 Ctrl+A 排除等待撤销回填的项目。复制资料清单是只读操作，仍取最新显示顺序。

跨组移动、移出及单项对齐的磁盘核验在后台执行。用 `GroupCommandTests.Move_WhileWaitingForDisk` 检查返回时的选择、拖动与占用状态。排查位置冲突时查 `PlanReleasedItems`，确认找到所有空位后才修改分组、移动时间和撤销状态。

多屏坐标采用同一个 WPF 客户区，放置范围使用各显示器工作区，不能把屏幕之间的空隙当成可用桌面。

### 工作区切换与撤销

如果布局突然无法保存，先看状态栏悬停提示，再检查 `layout.json` 和 `layout.pending-exit.json` 是否来自更新版本。主布局或工作区快照过新、退出快照无法读取时会暂停本次保存。保留两个文件，用支持该格式的版本打开。回归见 `LayoutReadProtectionTests` 和 `LegacyLayoutMigrationTests`。

| 现象 | 先查哪里 | 离线用例 |
|---|---|---|
| 切换、覆盖或删除时预览与结果不一致 | `WorkspaceManagerWindow.ConfirmChange` 复核选中项与目标内容。核对 `CanChangeWorkspaceLayout` 和 `WorkspaceLayoutManager.IsCurrentConfirmation`，包括数量相同但位置或成员改变的情况。 | `WorkspaceTransitionTests`、`WorkspaceSwitchConfirmationTests` |
| 重复智能布局后丢失撤销，或撤销覆盖其他工作区 | 查 `ApplySmartLayout` 是否实际改变分组几何，再看 `CanRestoreGroupLayout` 的工作区、当前分组和新增占位。文件队列预留及释放会刷新三个布局按钮。 | `SmartLayoutContinuityTests` |
| 文件任务完成后旧图标闪回 | `RequestRefreshAfterFileChange` 丢弃尚未应用的旧扫描，后续读取仍保留清缓存请求。 | `WorkspaceContinuity_DiscardsPreOperationScan` |
| 文件撤销后立即切换，原分组或位置消失 | 核对根布局的 `UndoItemsAwaitingScan`、`ItemIdentities` 与撤销回执。重建要保留位置，首次可靠扫描在身份迁移后执行 `CheckRestoredPlacements`。 | `WorkspaceContinuity_UndoBeforeScan`、`WorkspaceContinuity_FirstReliableScan` |

### 虚拟整理与真实文件操作

虚拟归组、规则应用、标签、搜索和工作区切换主要修改应用布局，不移动用户文件。拖放在最终鼠标位置重新命中目标，再分流到虚拟布局、真实文件夹或回收站；Portal 会阻止写入型拖放。

| 现象 | 先查哪里 | 离线用例 |
|---|---|---|
| 提示和松手结果不符，或穿透前景控件 | `UpdateIconDropPreview` 同时服务移动和松手。先查来源、最终指针、可用区域与遮挡，再查组内排序和文件夹中心区。 | `PhysicalFolderDropTests.Interaction.cs`、`RecycleBinDropTests` |
| 按 Esc 或刷新后仍有浮动卡片，或尺寸和滚动位置变了 | 查 `LayoutGestureOwner`、`ResetAllInteractionState` 和当前卡片注册。缩放只预览，结束时才提交。 | `GroupCardGestureTests`、`FolderPortalDragTests` |
| 文件任务完成后图标跳回旧位置 | 查 `TryCommitPushPreview` 的占位复核和取消时使用的当前布局。 | `PushPreviewRecoveryTests` |
| 打开右键菜单后换了选区，或同名项被替换 | `CaptureFileSelection` 在打开菜单时冻结选区，`RecycleFromMenu` 只接收当前菜单的请求，重新打开时重新取值。 | `RecycleMenu_`、`CopyMenu_` |
| 确认移动或删除时桌面发生变化 | `IsCurrentFileConfirmation` 核对桌面版本、所属目录、显示路径及扫描身份。批量回收整批复核后才允许写账本，磁盘身份仍需另行检查。 | `Gesture_Confirmation`、`RecycleConfirmation_` |

重命名、移动、移到回收站、清空和撤销通过 `TryQueueFileOperation` 共用预留、写前登记、后台任务和释放流程。移动在确认前核对源和目标的扫描身份，确认后确定最终路径，预留源、目标文件夹及最终路径。`Queued` 保存后才进入 STA 队列。`Running` 保存并确认账本仍可用后才调用真实文件操作。完成后先释放预留，再按结果更新布局和提示。

磁盘成功与账本成功是两个结果：文件已移动而终态保存失败时，要如实更新界面并进入账本保护态，不能虚构完整撤销能力。启动只核验遗留操作，不自动重做用户文件操作；核验结果会保存到应用账本，已证实完成的撤销可恢复布局。新撤销及本次核验成功的遗留撤销带有布局恢复契约，回填与根布局内的处理记录一起保存；即使成功终态已经落盘而布局保存前再次崩溃，下次仍会补回。处理记录不能随工作区切换或按数量截断；旧账本中缺少契约的既有成功历史不自动回放，避免覆盖后来的布局编辑。

文件粘贴也通过 `TryStartFileTask` 预留路径、进入 STA 队列和释放占用。只有 Windows Shell 粘贴传入 `entries: null`，不受操作账本保护态限制，也没有应用内撤销记录。Windows 可能在取消或报错前已处理部分文件，结束后要重新扫描。

### 文件复制与批量粘贴排查

用下方 `FileOperations` 筛选组。选区和连续命令的测试在 `DesktopFileCopyTests`，批量预检和图标复用的测试在 `FilePasteBatchTests`。均使用临时目录和模拟文件剪贴板。

| 现象 | 检查位置 | 离线回归 |
|---|---|---|
| 按下 Ctrl+C 后复制了后来选中的项目，或右键多选时混入同名替换文件 | 核对 `CaptureFileSelection` 和 `CheckCopySelection`。菜单每次打开都要先完成右键选中，再记下整组选区。延迟回调和窗口按键应走相同的身份核验。 | `CopyShortcut_`、`CopyMenu_`、`CopyDirect_` |
| 连按 Ctrl+C、Ctrl+V 误用旧剪切内容，或复制后粘贴出同名新文件 | 检查 `_pendingFileCopy.PasteRequested` 和 `_lastFileCopy` 的序号。只有当前复制成功才执行一次跟随粘贴。外部程序改写剪贴板后不沿用旧身份。 | `CopyChain_` |
| 大选区复制卡住或覆盖了较新的剪贴板 | 超过四项时 `CopyDesktopFilesAsync` 先让出界面，`FileClipboardSources.CaptureAsync` 在后台逐项核验。检查写入前的请求、选区和序号。500 项用例会在首个身份读取期间暂停线程。 | `CopyBatch_`、`CopyDirect_ChecksClipboard` |
| 复制失败后仍能粘贴旧的剪切内容 | 同一剪贴板序号下首次独立粘贴应提示，提示前已排队的 Ctrl+V 不视为确认。检查 `_failedCopySequence` 和 `_menuFileSelection` 的归属。 | `CopyFailure_` |
| 粘贴很多项目时界面卡住或预检失败后图标仍忙 | 先预留路径，再用 `PrepareAsync` 采集身份。测试用 501 个不同的临时文件检查后台线程与重复路径，预检后仍须在 STA 核对一次。 | `PasteBatch_` |
| 文件没变化却整桌面重建，或目标文件夹迟迟不能再接收拖放 | 核对 `UpdatePasteVisuals` 和 `ApplyFileOperationState`，确认释放时更新的是当前可见图标，且目标目录仍存在。 | `PasteVisuals_` |

### 重命名与粘贴排查

运行下方 `FileOperations` 筛选组。以下是 `FileOperationCommandTests` 的测试名前缀。用例使用临时目录、模拟剪贴板和模拟粘贴调用。

| 现象 | 检查位置 | 离线回归 |
|---|---|---|
| 改名失败后图标仍忙，或名称已变却提示未执行 | 检查源路径、目标路径和父目录的预留。分别核对排队、执行前和完成后的账本写入。 | `RenameQueue_` |
| 在输入框、快捷键派发或排队期间切换了桌面 | 核对显示路径、文件 ID 和桌面位置版本。位置变更后又迁回也要重新发起。 | `RenameTarget_`、`FileTarget_`、`PasteShortcut_` |
| 右键文件夹时粘贴位置不对，或同名替换后仍在粘贴 | 菜单按已接纳类型选择目的地，每次打开记录目标身份。检查 `FilePasteRequest` 的源、目标和剪贴板序号。 | `PasteTarget_` |
| Windows 取消后只出现部分文件，或图标仍无法操作 | 检查 `InvokeShellPaste` 和 `FinishFileCommand`。释放本次预留后再刷新，不写账本。 | `PasteQueue_` |
| 连续操作时旧提示盖住最新失败原因 | 检查 `DesktopRefreshStatus`，分别覆盖快照未变化和图标重建。 | `CommandFeedback_` |

### 排队与回收站排查

用下方 `FileOperations` 筛选组运行隔离测试。回收站测试使用临时目录和模拟系统调用，无需操作真实回收站。

| 现象 | 检查位置 | 离线回归 |
|---|---|---|
| 文件或目标被同名替换，仍出现确认框 | `TryCaptureDisplayedItem` 需要显示路径、扫描身份与当前文件一致。缺少身份时先刷新。 | `Queue_RejectsReplacement`、`Queue_MissingScannedIdentity` |
| 确认后突然重名，或排队后目标被占用 | `PhysicalFolderMoveRequest` 在确认前检查同名情况，`TryPlan` 只在用户已确认自动改名时选新名称。`CheckBeforeMove` 重查两端身份和预定路径，禁止改用另一目标。 | `Planning_` |
| 目标重名、取消任务后图标一直忙 | 核对最终路径及释放。正常运行期间队列异常只取消本次未开始的条目，已运行的记录留待核验。 | `Queue_MovingItemReserves`、`Queue_CanceledWorker`、`Coordinator_DroppedBatch` |
| 账本异常后仍执行文件操作 | 核对 `DispatchQueued` 写入和发布后的保护状态。写入异常与返回失败都应触发保护。 | `Coordinator_ThrowingStore`、`Coordinator_ProtectionDuringRunning` |
| 新文件资料被旧操作清掉 | 回调核对当前路径与扫描身份。批量回收汇总时复查已还原原件，后台任务期间暂缓应用自动分类预览。 | `LateCompletion_PreservesSelection`、`Batch_ReturnedOriginal`、`AutoClassification_DoesNotApplyWhileFileTasks` |
| 批量回收结果和账本不一致 | `RecycleBatchCompletion` 分开统计未执行、取消、失败、待核对和成功，另外标明终态保存失败。 | `Batch_OnlySuccessfulItems`、`Recycle_ShellErrorAfterSourceDisappears` |
| 清空按钮和菜单状态不同，或清空后读数回退 | 核对独占预留、账本保护和旧查询失效。确认后及系统调用前都比对数量、字节数和可用性。 | `ClearCommand_Exclusive`、`Empty_ChangedOrUnavailable`、`Refresh_ChangeDuringPoll` |

### 撤销恢复排查

先按追加顺序查原移动和撤销两条记录，再查布局中的处理回执。操作中心按时间展示，用户排序不影响撤销顺序。启动核验不会重新移动文件。下列用例在 `PhysicalFolderDropTests` 的隔离目录或 `OperationCenterWindowTests` 的离屏控件中运行，最后一列可按用例名前缀搜索。

| 现象 | 检查位置 | 离线回归 |
|---|---|---|
| 同名新文件改名后，撤销原文件去了错误位置 | `ApplyDesktopRenameBatch` 迁移当前布局，撤销目标始终取移动时的原路径。 | `Undo_RenamingAnotherItem` |
| 文件已经回来，仍显示可以再次撤销 | `FileMoveUndoHistory` 在账本加载和保存后统一计算。只有匹配原引用、顺序、路径、名称和身份的成功撤销才能标为已撤销。无快照时仍可移回文件。 | `Undo_LegacyMoveWithoutLayout`、`RefreshView_ContradictoryUndo` |
| 重启或时钟回拨后下一项变了 | 先取最后 20 次证据有效的成功移动，再排除失效记录。已撤销的项目仍占用名额。同一目标，或同一原路径及身份的后续移动会淘汰旧记录。 | `Undo_History`、`Undo_WindowDoesNotRefill`、`Undo_LaterMoveToDifferentFolder` |
| 操作中心提示与按钮或 Ctrl+Z 不一致 | `CurrentUndoAvailability` 合并历史、忙碌和保护状态。保护优先。按键异步派发前后要比较下一项的账本 ID。 | `Undo_ProtectionDisables`、`Undo_QueuedShortcut`、`RefreshView_BusyAndProtected`、`Undo_QueuedAndCompleted` |
| 账本保存后视图没有更新 | `PublishFileOperationJournalSnapshot` 更新失败时保留上次视图并保护账本，禁止按旧候选操作。 | `Undo_FailedSnapshotPublication`、`Undo_ConflictingPathEvidence` |
| 移回前身份读不到或原目录消失 | `FileMoveUndoExecutor` 用同一句柄核验并移回。原位置冲突、原目录不可用和临时读取失败可手动重试。记录路径缺失或身份确定变化时移出候选，移回后身份不确定时转人工核对。 | `Undo_TemporaryFailure`、`Undo_HandleMoves`、`Undo_FailedAfterRefresh` |
| 重启后标签或分组回到更早的状态 | `FileMoveUndoReplay.Pending` 按账本追加顺序比较同一路径、同一身份的有效撤销。较新记录即使已有回执也能阻止旧回填。 | `Undo_LaterMoveOfSameFile`、`Undo_SavedReplayReceipt` |
| 原文件暂时不可读，或同一路径换了文件 | `Matches` 核对账本，`RestoreLayoutAfterUndoCore` 核对磁盘。身份暂不可读时保留待处理记录，确认替换后只写跳过回执。 | `Undo_StartupRejectsMismatched`、`Undo_StartupRetriesTemporarilyMissing`、`Undo_StartupRecordsReplacementSkip` |
| 切换或删除工作区后，原分组在别处出现或消失 | `FileMoveUndoLayout.PlacementFor` 区分逐工作区位置和旧来源快照。标签、收件箱全局恢复，分组、坐标和本次运行内的取消分类标记按工作区处理。 | `Undo_LegacyPlacement`、`Undo_ClearAutomaticGroups`、`Undo_UnnamedSource` |
| 刚撤销就被替换，新文件继承旧分组或坐标 | `CheckRestoredPlacements` 在首次接受刷新时查验同名新项。确认改名先迁移原布局，身份读取失败的快照不消耗本次核验。 | `Undo_FirstScanChecks`、`Undo_ReplacementCannotInherit` |

### 持久化与工作区

用户数据在 `%AppData%\DesktopOrganizer`，与仓库构建输出分开。当前 `layout.json` 根模型版本为 **19**，命名工作区视觉快照版本为 **3**；版本号是不同契约，不可混用。独立文件操作账本保存在 `operation-journal.json`。

`CaptureLayoutSnapshot` 在界面线程序列化成功后，同时发布内容和保存代次。后台写入拿到写锁后跳过过期快照，临时文件完成后原子替换。旧失败回调不得覆盖较新保存、写保护或退出状态。用 `LayoutBackgroundWriterTests` 复现等锁、序列化失败和迟到通知。退出最多等待写锁两秒，超时保存 `layout.pending-exit.json`。恢复比较保存代次和内容，同代冲突或主文件不可安全读取时保留证据；读取失败不能以空数据覆盖原文件。

工作区只捕获指定视觉字段；标签、规则和收件箱属于根布局共享状态，桌宠配置也是全局状态。工作区切换不能描述为文件集合备份，也不会切换整套桌宠配置。

### 分类、规则与收件箱

规则需要依次经过草稿、确认预览、成功执行一次、启用自动应用。手工执行一次前重新计算并比较已确认的计划；自动应用每次根据当前桌面构建计划。执行异常会恢复当前规则造成的布局变化；自动应用失败时停用该规则，不自动重试。首次完整扫描只给收件箱建立基线，可靠建议也必须尊重手工归组。

| 现象 | 先查哪里 | 离线用例 |
|---|---|---|
| 文件刚改名就自动分类，手工组丢失项目 | `MainWindow.ClassificationReview.cs` 对比已接纳快照。内容不一致时先走普通刷新，随后复核分组、位置和收件箱决定。 | `AutoClassificationContinuityTests` |
| 旧待办也被归类或文件任务结束后规则没有执行 | `MainWindow.DesktopAutomation.cs` 仅给新增项目自动接受资格。核对 `_retryDesktopAutomation`、最后一次释放和未变化快照的处理。 | `DesktopAutomationTests` |
| 手工移入规则组后又被移走 | `ManualGroupMembership.Index` 汇总手工分组成员和各组中的明确指派，供规则和收件箱共同使用。 | `InboxQueueManagerTests`、`DesktopAutomationTests` |
| 确认规则时项目已替换、改组或变更工作区 | `RuleManagerWindow.ReviewRuleAsync` 后台核验计划文件，再由 `MainWindow.RulePreview.cs` 核对计划、来源与目标。 | `RuleExecutionContinuityTests`、`RuleExecutionContinuityWindowTests` |
| 收件箱旧行、目标变更或标签草稿冲突 | `MainWindow.InboxReview.cs` 对比展示副本与当前扫描缓存。批量处理跳过过期行，标签冲突时保留草稿。 | `InboxActionContinuityTests`、`InboxBatchSelectionTests` |

### 搜索、快速操作与桌面标签

| 现象 | 排查入口 | 离线用例 |
|---|---|---|
| 翻页或 F5 后选择了同名替换件，或撤销占位项出现在筛选里 | `DesktopSearchWindow.xaml.cs` 比较已显示的行和目标身份。索引独立缓存，`DesktopSearchIndexCache` 排除等待确认的撤销项。 | `DesktopSearchContinuityTests` |
| 选中行已不符合标签或分组条件，仍能打开或复制 | `DesktopSearchIndex.StillMatches` 用原有匹配逻辑复核一行。`DesktopSearchWindow.Actions.cs` 在后台核验前后各检查一次，切换结果或退出时撤回请求。 | `DesktopSearchActionTests` |
| 定位后图标双击或右键目标不对 | `MainWindow.IconActions.cs` 比较首次按下、打开菜单和执行时的目标，菜单选区交给 `MainWindow.FileSelection.cs`。 | `LocatedIcon_UsesTheSameFileForQuickActions` |
| 多选标签写到了新选区，或覆盖同步标签 | `MainWindow.ItemTags.cs` 区分单项替换和批量增删。`SimpleInputDialog.TryAcceptInputAsync` 核验期间可取消，失败后保留文本。 | `DesktopTagContinuityTests`、`DesktopTagMenuContinuityTests`、`DesktopTagDiskVerificationTests` |
| 文件刚被换掉、用户桌面出现同名文件 | `MainWindow.DesktopIdentity.cs` 后台复核文件和桌面位置。确认失败时先看扫描是否完整、路径版本是否变化，以及操作占用和撤销等待集合。 | `DesktopSearchActionTests`、`RuleExecutionContinuityWindowTests`、`DesktopTagDiskVerificationTests` |

### 桌宠

个人桌宠素材库位于 `%AppData%\DesktopOrganizer\PetLibrary`。导入通过 STA 队列进行复制与解码验证，暂存完整后提交目录和索引，索引成功落盘后发布不可变快照。失败只回收本次自有副本，保留导入源文件。测试必须使用隔离素材库。

二维桌宠用单计时器绘制背景、角色和前景，并按透明像素命中。三维黑发伙伴由 WebView2 加载随包的 `desktop.html`。排查三维显示时，同时检查发布目录中的资源、渲染器初始化和失败后的二维回退。

作坊交互从 `DesktopPetPicker.Rehearsal.cs` 和 `DesktopPetPicker.Placement.cs` 排查。桌面气泡和完整聊天共用 `StudyPetChatWindow`，动作指令先于在线对话处理。核对朗读时分别检查开关、`PetReplyVoice` 的播放归属、`PetSpeechReader` 的 STA 和渲染器的 `speaking` 状态。离线测试使用模拟语音，不播放系统声音。

### 文件夹入口的读取与刷新

入口只读，复核根身份后只枚举当前目录的直属项，最多显示 500 项。禁止越界、进入重解析点和写入。`FolderPortalRuntimeState.BeginRead` 取消旧命令并记录选择。主窗口核对请求归属后才调用 `ApplyRead`。只有成功切换目录才需要保存新路径，失败时保留最近一次成功的列表并标为过期。

| 现象 | 先查哪里 | 离线回归 |
|---|---|---|
| 换工作区后旧列表闪回，或新入口停止刷新 | `FolderPortalRefreshCoordinator.PrepareRead` 与 `IsCurrentFolderPortal`。ID 相同也要核对入口实例、根路径和根身份。旧命令直接返回。 | `ReadingReplacementBeforeVisualRebuild`、`OldMenu_AfterWorkspaceSwitch` |
| 旧目录的监听通知触发新入口读取 | `ConsumeNotification` 核对通知版本和当前配置归属。`ApplyRead` 只接受当前会话，合并监听重绑和正在读取时暂存的通知。 | `PendingNotification_DoesNotReadReplacement`、`ReplacedSession_CancelsCommands` |
| 快速切换后回到旧目录，或新选择被覆盖 | `FolderPortalReadSession.ReadAsync` 与 `CompleteFolderPortalRead`。核对当前请求与运行状态后才能提交结果。成功后才应用回访目标的选中项。 | `LateRead_AfterNewSuccess`、`OldCompletion_CannotFinish`、`CompletedRead_Invalidated` |
| 后退失败后历史丢失，或展开时选中了替换文件 | `FolderPortalRuntimeState.ApplyRead` 只在成功后提交访问记录。折叠期间没有列表，恢复选择仍要核验条目身份。 | `ReadFailure_KeepsLastVisit`、`CollapsedHistory_FailedBack` |
| 收起或换目录后旧按钮仍有反应，已打开的路径菜单抢走导航 | 检查 `IsCurrentCard` 与 `CanNavigate`。菜单可在独立窗口中继续接收点击。折叠重建后 `HasCurrentRow` 要核对行控件和条目两个实例。 | `RetiredPortalControls`、`BreadcrumbCommand_PendingNavigation` |
| 取消后还在查下一个文件 | `FolderPortalService.Read`。Windows 正在执行的同步调用要先返回，再检查取消。空枚举结束也要检查。 | `Read_CancellationBetweenFileSystemCalls` |
| 目录连续变化时漏刷或重复读取 | `FolderPortalWatcherRefreshRequested` 先验证通知版本。读取中收到的变更合并成一次补读，失败不自动补读。 | `PendingChanges_Coalesce`、`ReadCompletion_Rebinding` |
| 同目录刷新时跳回顶部或列表全部重建 | `FolderPortalListView.Update` 按完整记录复用行。按路径定位首个可见项，恢复选择还要核对文件身份。 | `SameDirectoryRefresh_PreservesTopItem`、`SameDirectoryRefresh_ReplacesChangedRows`、`SameDirectoryRefresh_FiveHundred` |
| 同名替换后选中了新文件，或旧菜单仍能发出命令 | `FolderPortalMenu` 构造菜单。检查当前卡片、`HasCurrentRow`、`FolderPortalService.IsCurrentEntry` 和回访记录的 `RestoreSelection`。 | `EntryCommand_SameNameAndTimestamp`、`EntryCommand_OldDirectoryMenu`、`VisitSelection_ChecksOriginalIdentity`、`CardCommand_ReplacedVisual` |
| 打开或复制卡住，旧命令覆盖了新的操作 | `RunFolderPortalCommand` 先检查行，再在后台核验根目录和条目。回到界面线程后检查取消、当前入口与列表。复制还要检查跨入口请求顺序和系统剪贴板序号。 | `EntryCommand_SlowCheck`、`EntryCommand_ChangedRoot`、`EntryCommand_VerifiedFolder` |
| 大目录重复查询磁盘或漏掉隐藏项 | `EnumerateWithMetadata` 复用枚举返回的属性和修改时间。逐项核验身份，无法确认时按路径复查消失和权限错误。 | `Read_EnumeratedMetadata`、`Read_FiveHundredLocalEntries` |

表中用例名为可搜索的前缀。Release 构建后可用 `dotnet test tests/DesktopOrganizer.Tests/DesktopOrganizer.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~FolderPortal"` 跑入口专项。复现回调乱序时，用导航测试的 `HoldCompletion` 暂存界面回调，在同一 STA 线程按指定顺序放行。

在入口专项命令末尾加 `--logger "console;verbosity=detailed"` 可查看 `Portal500`。用例预热后再刷新一次未改变的 500 项临时目录，`retained` 是复用的行数，`uiBytes` 是本次调用期间测试线程的分配字节数。应复用全部 500 行和原菜单。分配数字只用于同环境比较，无法代表进程总内存或真实桌面延迟。

同一份详细日志中的 `Portal 500 median ms` 单独测量本地目录读取。预热后连续读取五次，比较中位数时请使用相同机器与配置。样本含身份核验和排序，未测量网络目录、窗口绘制或 Shell 启动。

## 从体检结果定位改动

日常验证和覆盖率报告的目录约定见[临时验证输出](WORKSPACE.md#临时验证输出)。用 `CommandWrapperExitCodeTests` 检查两个 PowerShell 分支，用 `CiOutputSafetyTests` 检查旧报告、失败现场与发布文件是否保留。

排查完整 CI 换包失败时，先保留控制台打印的暂存和备份目录，按[本地 CI 发布与恢复](WORKSPACE.md#本地-ci-发布与恢复)核对。`CiOutputSafetyTests` 在临时目录模拟 `dotnet`，实际执行打包、校验和文件替换。`LockedManifest` 在最后一步制造文件占用，验证逆序恢复。`LocalPublishSafetyTests` 对应独立的 `release/` 发布脚本。

查找占用最大的验证任务时，按[历史验证任务说明](WORKSPACE.md#核对历史验证任务)查看 `VerificationTasks`。同一份报告里，各任务的文件数和字节数合计应与 `ArtifactAreas` 中的 `artifacts/verification` 一致。构建线索仅供逐项核查，交付包和历史证据按原位置保留。

先看[只读检查项目](WORKSPACE.md#只读检查项目)的 `GuideIssues` 和 `BrokenLinks`。如果路径失效，用 `git ls-files` 核对现址，更新当前指南和测试定位表，保留历史映射。查看 `LargeSources` 时，优先拆出能独立复现问题、能用离线测试验证的职责。文件行数只用来找入口。

以下示例在完成 Release 构建后运行桌面刷新专项。可以将 `$area` 换成其他组名。筛选用于定位问题，代码提交前仍需在相同构建上运行全量测试。

```powershell
$filters = @{
    Workspace = 'FullyQualifiedName~WorkspaceTransitionTests|FullyQualifiedName~WorkspaceSwitchConfirmationTests|FullyQualifiedName~WorkspaceLayoutManagerTests|FullyQualifiedName~WorkspaceNamingFlow|FullyQualifiedName~SmartLayoutContinuityTests|FullyQualifiedName~SmartLayoutUndoTests|FullyQualifiedName~PhysicalFolderDropTests|FullyQualifiedName~DesktopPathRefreshTests'
    Organization = 'FullyQualifiedName~DesktopAutomationTests|FullyQualifiedName~Rule|FullyQualifiedName~AutoClassif|FullyQualifiedName~AutoCategory|FullyQualifiedName~Inbox|FullyQualifiedName~DesktopIdentityContinuityTests|FullyQualifiedName~DesktopPathRefreshTests'
    Portals = 'FullyQualifiedName~FolderPortal'
    SearchAndTags = 'FullyQualifiedName~DesktopSearch|FullyQualifiedName~DesktopTag|FullyQualifiedName~TagEditor|FullyQualifiedName~ItemTagPolicy|FullyQualifiedName~DesktopFileCopy|FullyQualifiedName~RuleExecutionContinuity|FullyQualifiedName~DesktopPathRefreshTests'
    Drag = 'FullyQualifiedName~PhysicalFolderDropTests|FullyQualifiedName~RecycleBinDrop|FullyQualifiedName~FolderPortalDrag|FullyQualifiedName~GroupCardGesture|FullyQualifiedName~SmartLayoutUndo|FullyQualifiedName~PushPreview|FullyQualifiedName~LightDesktop|FullyQualifiedName~StaleInteraction|FullyQualifiedName~DesktopKeyboard'
    FileOperations = 'FullyQualifiedName~PhysicalFolderDropTests|FullyQualifiedName~FileOperation|FullyQualifiedName~DesktopIdentity|FullyQualifiedName~DesktopItemRename|FullyQualifiedName~RestoreLayoutAfterUndo|FullyQualifiedName~OperationCenterWindowTests|FullyQualifiedName~FileMoveUndo|FullyQualifiedName~DesktopKeyboardCommand|FullyQualifiedName~ControlPanelUiContract|FullyQualifiedName~RecycleBin|FullyQualifiedName~DesktopFileClipboard|FullyQualifiedName~DesktopRename|FullyQualifiedName~IconBatchAction|FullyQualifiedName~WorkspaceNamingFlow|FullyQualifiedName~DesktopPathRefreshTests|FullyQualifiedName~GroupContextMenuTests|FullyQualifiedName~DesktopRefreshDebouncerTests|FullyQualifiedName~SafeModeTests|FullyQualifiedName~DesktopRefreshStagePerformanceTests|FullyQualifiedName~DesktopFileCopy|FullyQualifiedName~FilePaste|FullyQualifiedName~IconMenuKeyboardFocus'
    Undo = 'FullyQualifiedName~PhysicalFolderDropTests|FullyQualifiedName~FileOperation|FullyQualifiedName~RestoreLayoutAfterUndo|FullyQualifiedName~DesktopIdentityContinuityTests|FullyQualifiedName~WorkspaceLayoutManagerTests|FullyQualifiedName~OperationCenterWindowTests|FullyQualifiedName~DesktopKeyboardCommand|FullyQualifiedName~DesktopItemRename'
    Workbench = 'FullyQualifiedName~Focus|FullyQualifiedName~Study|FullyQualifiedName~Search|FullyQualifiedName~Agenda|FullyQualifiedName~TestProjectFiles'
    Refresh = 'FullyQualifiedName~DesktopWatcherSetTests|FullyQualifiedName~ShellIconCallbackTests|FullyQualifiedName~GroupRefreshTests|FullyQualifiedName~DesktopRefreshDebouncerTests|FullyQualifiedName~DesktopPathRefreshTests|FullyQualifiedName~SafeModeTests|FullyQualifiedName~DesktopIdentityContinuityTests|FullyQualifiedName~WatcherError_RecoversChanges|FullyQualifiedName~DesktopDirectoryScannerTests|FullyQualifiedName~DesktopSnapshotComparisonTests|FullyQualifiedName~DesktopIdentityComparisonTests|FullyQualifiedName~DesktopIdentityMetadataTests'
    Groups = 'FullyQualifiedName~GroupCommandTests|FullyQualifiedName~GroupItemDropPolicyTests|FullyQualifiedName~ManualGroupMoveHistoryTests|FullyQualifiedName~GroupReleasePlacementTests|FullyQualifiedName~PhysicalFolderDropTests|FullyQualifiedName~LightDesktopLayoutTests|FullyQualifiedName~GroupRefreshTests'
    LayoutWrites = 'FullyQualifiedName~LayoutBackgroundWriterTests|FullyQualifiedName~LayoutReadProtectionTests|FullyQualifiedName~PendingExitLayoutRecoveryTests|FullyQualifiedName~LegacyLayoutMigrationTests'
    Maintenance = 'FullyQualifiedName~ProjectHealthTests|FullyQualifiedName~WorkspaceCleanupSafetyTests|FullyQualifiedName~TestProjectFilesTests|FullyQualifiedName~TestRunArtifactsTests|FullyQualifiedName~CiOutputSafetyTests|FullyQualifiedName~CommandWrapperExitCodeTests|FullyQualifiedName~LocalPublishSafetyTests|FullyQualifiedName~RealtimePetPackageTests|FullyQualifiedName~BackupIndexTests'
}
$area = 'Refresh'
dotnet test tests/DesktopOrganizer.Tests/DesktopOrganizer.Tests.csproj -c Release --no-build --filter $filters[$area]
```

## 改动与验证

开始任务时先核对主线和 Git 状态，再按需求读取上表入口、相关状态模型和测试。涉及分部类共享状态时检查对应写入和调用点，不仅检查当前文件。根目录 WPF 入口与源码位置约定不能随意移动。

代码验证使用 AGENTS.md 中的 Release 构建及测试命令；文档和图谱维护做路径、结构、引用及源码事实核对。桌面层级、系统快捷键、Shell 操作、多屏热插拔及可见交互仍需用户授权后按 [TEST_CHECKLIST.md](TEST_CHECKLIST.md) 实机验证。不能用静态图谱或测试数量替代这些证据。

`KNOWN_ISSUES.md` 只按现有协作规则维护；本次全局理解不等同于全项目未解决问题审计。

## 分组刷新离线测量

`DesktopRefreshStagePerformanceTests.ActualGroupedRefresh_RecordsStagesAndReusesUnaffectedGroupsAndVisibleIcons` 在常规回归中使用 12 个临时项目、3 个合成分组，检查不变组及实际可见图标复用，不设置机器相关的耗时阈值。

需要测量时，先完成 Release 构建，再将进程环境变量 `DESKTOPORGANIZER_REFRESH_PROFILE_DIR` 设为本次独立的 `artifacts/` 输出目录，运行 `dotnet test tests/DesktopOrganizer.Tests/DesktopOrganizer.Tests.csproj -c Release --no-build --filter FullyQualifiedName~ActualGroupedRefresh_RecordsStagesAndReusesUnaffectedGroupsAndVisibleIcons`。测量使用 83 项、8 组，分别预热 3 次、采样 9 次，输出 `refresh-grouped-83.json`；与构建、全量回归及其他基准串行执行，结束后恢复环境变量。

报告包含刷新阶段耗时和同步分配、分组与视口内已物化图标的引用复用、实际图标提取委托调用次数。文件替换场景显式把新文件安排在同一合成组。设 `DESKTOPORGANIZER_GROUPED_OBSERVE_ONLY=1` 且同时启用导出时，可记录旧实现的复用现象；此时 `ReuseAssertionsEnabled=false`，不能作为优化验收通过的证据。正式回归与优化后测量保持该选项关闭。

夹具只用临时目录、受控图标提取和离线 WPF 控件，不显示主窗口或修改真实桌面；这些结果不能证明实际桌面交互或原生 Shell 提取速度。

## understand 图谱

本地数据位于 `.ua/`，由 Git 忽略。图谱保留源码、测试、工程配置、当前说明和素材清单的文本关系，排除生成物、运行数据、二进制素材及历史报告；后者仍保留在原目录。输出为中文，自动更新关闭。

使用 `understand-dashboard` 可查看本地图谱。后续只在需要时用 `understand` 更新；先检查 `meta.json` 的提交基线和当前差异。C# 同命名空间及分部类不一定产生 import 边，本图另外保留实际调用与明确依赖，不能把缺少 import 边解释为模块无联系。方法级未做语义复核的节点标明仅有结构定位；新增行为仍须读源码和验证。
