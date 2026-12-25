# 源码目录结构

本文件记录仓库的源码目录约定，以及 2026-09 源码整理前后的路径映射。

## 目录约定

- 源码按职责分组存放在 `src/` 子目录中；**所有文件保持同一个 `DesktopOrganizer` 命名空间**，因此目录只表达职责，不改变类型名。
- 应用与测试项目继续使用 SDK 默认通配符递归包含源码，无需在 `.csproj` 中逐个登记文件。
- `DesktopOrganizer.csproj`、`DesktopOrganizer.slnx`、`App.xaml`、`App.xaml.cs` 必须留在仓库根目录：WPF 默认 `ApplicationDefinition` 只在项目根目录生效，把 `App.xaml` 移入子目录会导致不生成入口点 `Main`。
- `Assets/`、`ThirdParty/` 保留随包素材及许可。测试项目位于 `tests/DesktopOrganizer.Tests/`。

| 目录 | 内容 |
|---|---|
| `src/App/` | 主窗口公共逻辑、按键路由 `MainWindow.DesktopKeyboard.cs`、桌面监听与刷新排队 `MainWindow.DesktopWatchers.cs`、`MainWindow.DesktopRefreshQueue.cs`、入口读取协调 `FolderPortalRefreshCoordinator.cs`、文件任务队列 `MainWindow.FileOperationQueue.cs`、共享样式与主题、`app.manifest` 与发布配置 |
| `src/Desktop/` | 桌面宿主、监听管理 `DesktopWatcherSet.cs`、扫描快照 `DesktopScanSnapshot.cs`、身份读取 `DesktopItemIdentityReader.cs`、图标布局与几何、回收站与剪贴板 |
| `src/Focus/` | 专注计时、任务、工作台、提示音和专注记录 |
| `src/Study/` | 学习计划、桌面日程、提醒、助手及其设置和存储 |
| `src/Search/` | 搜索窗口、索引、筛选、定位与计算器。结果复核见 `MainWindow.SearchReview.cs`，刷新和操作见 `DesktopSearchWindow.Actions.cs` |
| `src/Layout/` | 工作区布局、布局序列化与恢复、网格与分组放置策略 |
| `src/Pet/` | 桌宠目录、素材库、场景与动画 |
| `src/Inbox/` | 待整理收件箱队列、窗口与标签策略 |
| `src/Rules/` | 整理规则引擎、用户规则与自动分类 |
| `src/Files/` | 真实文件操作、真实移动 `PhysicalFolderMoveRequest.cs`、复制与粘贴源核验 `FileClipboardSources.cs`、重命名 `DesktopItemRename.cs`、粘贴身份复查 `FilePasteRequest.cs`、回收站核验与结果汇总 `RecycleBinOperations.cs`、操作账本、撤销历史、文件句柄核验与布局恢复、文件夹入口 |
| `src/Persistence/` | `MainWindow.Persistence.cs`、`AppDiagnostics.cs`、桌面路径、启动项、托盘 |
| `src/ShellInterop/` | `NativeMethods` 系列 P/Invoke 与 Shell 图标/命名空间互操作 |
| `docs/` | 架构、变更日志、实机清单、开源参考与历史报告 |
| `scripts/` | 构建、发布、测试与工作区维护脚本，另含桌宠制作工具和三维显示资源 |

跨目录修改可先查[按功能查找代码和测试](MAINTENANCE.md#按功能查找代码和测试)。例如，从今日计划启动专注时，先查 `src/Study/StudyDayCoordinator.cs` 的时段预留，再查 `src/Focus/FocusWorkspaceController.cs` 的会话处理和 `src/Focus/FocusWorkspaceStore.cs` 的检查点存储。共享样式保留在 `src/App/`，跨目录的 XAML 使用程序集资源路径引用。

`scripts/pet-animation/realtime/` 中的桌面入口、依赖和授权文件由 [RealtimePet.targets](../scripts/pet-animation/RealtimePet.targets) 统一列出，发布到 `Assets/Pets/Realtime/`。独立工作室、银发模型预览和制作工具的边界见[桌宠资源说明](../scripts/pet-animation/README.md)。缓存清理和备份查询见 [WORKSPACE.md](WORKSPACE.md)。

## 整理前后的路径映射

下表保留 2026 年 9 月整理时的路径映射，便于对照历史记录。文件后续可能再次移动，例如 `AppDiagnostics.cs` 目前在 `src/Persistence/`。查找当前文件请优先看上表。

| 整理前 | 整理后 |
|---|---|
| `AppDiagnostics.cs`、`MainWindow*.cs`、`*.xaml` 窗口、`WarmPaperTheme.cs`、`Properties/`、`app.manifest` | `src/App/` |
| `MainWindow.Persistence.cs`、`DesktopPathResolver.cs` | `src/Persistence/` |
| `Desktop*.cs`、`IconLayout.cs`、`IconCacheInvalidation.cs`、`GridCellPlacement.cs`、`FreeIconPlacementPlanner.cs`、`VirtualizingGroupPanel.cs`、`WheelScrollPolicy.cs`、`NativeMethods.DesktopView.cs` | `src/Desktop/` |
| `NativeMethods*.cs` | `src/ShellInterop/` |
| `WorkspaceLayoutManager.cs`、`LayoutJsonSerializer.cs`、`LightDesktopLayoutPolicy.cs`、`PushReflowPolicy.cs`、`RefreshCancellationEpoch.cs`、`SmartLayout*.cs`、`CompactGroupGridPlanner.cs`、`Group*Policy.cs`、`GroupLayoutCollisionDetector.cs`、`ControlPanelPlacementPolicy.cs`、`QuietStartupVisibilityPolicy.cs` | `src/Layout/` |
| `DesktopPet*.cs`、`VPetAnimation.cs` | `src/Pet/` |
| `InboxQueueManager.cs`、`ManualGroupMembership.cs`、`ItemTagPolicy.cs`、`AutoCategoryMembershipPlanner.cs`、`AutoClassificationCategoryPolicy.cs`、`InboxWindow.xaml(.cs)` | `src/Inbox/` |
| `OrganizationRuleEngine.cs`、`UserOrganizationRules.cs`、`DesktopCategoryClassifier.cs` | `src/Rules/` |
| `FileOperation*.cs`、`FolderPortal*.cs`、`ShellDesktopItemPolicy.cs` | `src/Files/` |
| `ARCHITECTURE.md`、`CHANGELOG.md`、`TEST_CHECKLIST.md`、`OPEN_SOURCE_REFERENCES.md` | `docs/` |
| `build-and-start.cmd`、`ci-local.cmd`、`publish-win-x64.cmd`、`run-source.cmd`、`run-tests.cmd` | `scripts/` |

## 按功能查找测试

测试在 `tests/DesktopOrganizer.Tests/` 下按主要验证的行为归类。程序集设置 `TestAssemblyInfo.cs` 和项目文件留在根目录。新增测试沿用 `DesktopOrganizer.Tests` 命名空间，命令行仍按类名或方法名筛选。

| 目录 | 主要覆盖范围 |
|---|---|
| `App/` | 启动策略、诊断、命令面板、对话框与主题 |
| `Desktop/` | 桌面宿主、系统图标、Shell、键盘与窗口消息 |
| `Refresh/` | 桌面路径、扫描、文件身份、同名替换与刷新性能。规则与新项目归类的先后顺序及文件队列补算见 `DesktopAutomationTests.cs`。监听与刷新排队见 `DesktopWatcherSetTests.cs`、`DesktopPathRefreshTests.Watchers.cs`、`DesktopPathRefreshTests.Scheduling.cs`。快照和身份比较见 `DesktopSnapshotComparisonTests.cs`、`DesktopIdentityComparisonTests.cs`、`DesktopIdentityMetadataTests.cs` |
| `Icons/` | 图标加载、缓存、失效处理和图标交互。提取异常与迟到的结果见 `ShellIconCallbackTests.cs` |
| `Layout/` | 多屏几何、放置、智能布局与布局撤销。挤压期间布局变化与回弹见 `PushPreviewRecoveryTests.cs`，重复排列、任务占用和撤销时的障碍物见 `SmartLayoutUndoTests.Continuity.cs` |
| `Groups/` | 分组菜单、整组选取、跨组移动、移出和撤销回填见 `GroupCommandTests.cs`。批量归组见 `GroupItemDropPolicyTests.cs`，移动和缩放取消见 `GroupCardGestureTests.cs`，卡片替换见 `GroupRefreshTests.cs` 的 `RetiredGroup_` 用例 |
| `Files/` | 文件操作、账本、重命名、剪贴板与回收站。撤销后立即切换、首次扫描和布局重载见 `PhysicalFolderDropTests.WorkspaceContinuity.cs`。复制选区、连续操作、慢读取期间的输入与批量预检见 `DesktopFileCopyTests.cs`、`FilePasteBatchTests.cs` 和[文件复制与批量粘贴排查](MAINTENANCE.md#文件复制与批量粘贴排查)。命令排队与反馈见 `FileOperationCommandTests.cs`，菜单与剪贴板夹具见 `DesktopRenameMenuTests.cs`、`DesktopFileClipboardTests.cs` 和[重命名与粘贴排查](MAINTENANCE.md#重命名与粘贴排查)。拖放预览与确认在 `PhysicalFolderDropTests.cs`，遮挡、Esc、确认期间的项目变化见 `PhysicalFolderDropTests.Interaction.cs`，移动选名与执行前复核在 `PhysicalFolderDropTests.Planning.cs`，队列与身份检查在 `PhysicalFolderDropTests.Queue.cs`，撤销按历史、执行、回放、工作区与刷新拆在 `PhysicalFolderDropTests.Undo*.cs`，共用夹具在 `PhysicalFolderDropTests.Fixtures.cs`。回收站见 `RecycleBinOperationsTests.cs`、`RecycleBinWidgetMenuTests.cs` 和[排队与回收站排查](MAINTENANCE.md#排队与回收站排查)。操作中心见 `OperationCenterWindowTests.cs` 和[排查表](MAINTENANCE.md#撤销恢复排查) |
| `Portals/` | 只读目录入口、导航、监听与读取恢复。卡片拖动与迟到事件见 `FolderPortalDragTests.cs`，入口替换及监听失效见 `FolderPortalRefreshCoordinatorTests.cs`、`FolderPortalReadRecoveryTests.cs` |
| `Inbox/` | 收件箱、批量归组、标签与未保存编辑。旧行、建议和目标变化见 `InboxActionContinuityTests.cs`，批量手工保护与名称大小写见 `InboxMembershipTests.cs`。桌面标签冲突、菜单与文件复核见 `DesktopTagContinuityTests.cs`、`DesktopTagMenuContinuityTests.cs`、`DesktopTagDiskVerificationTests.cs` |
| `Rules/` | 自动分类、规则预览和整理数据导入。分类与解散确认见 `AutoClassificationContinuityTests.cs`，规则执行与文件核验见 `RuleExecutionContinuityTests.cs`、`RuleExecutionContinuityWindowTests.cs` |
| `Search/` | 查找、筛选、结果定位与计算器。过期显示行、翻页与筛选条件见 `DesktopSearchContinuityTests.cs`，刷新、异步操作及定位后右键和标签流程见 `DesktopSearchActionTests.cs` |
| `Focus/` | 计时、方案、提示音、工作台与专注记录 |
| `Study/` | 学习计划、日程、提醒、助手与排程对话 |
| `Pet/` | 桌宠素材、动作、气泡、陪读和三维渲染。作坊试演与摆放见 `PetWorkshopTests.cs`、`PetWorkshopPlacementTests.cs`，短时接话及朗读见 `PetGestureSessionTests.cs`、`PetSpeechReaderTests.cs` |
| `Persistence/` | 布局读写、旧版迁移、退出恢复与工作区。快照代次与写入错误见 `LayoutBackgroundWriterTests.cs`，工作区切换及确认期间的变化见 `WorkspaceTransitionTests.cs` |
| `Build/` | 构建、发布、清理脚本与源码定位工具。桌宠资源发布边界见 `RealtimePetPackageTests.cs`，备份索引核对见 `BackupIndexTests.cs` |

历史计划和报告保留当时的测试路径。遇到旧路径时，可按原文件名查找当前位置，再从新路径跟踪历史。例如：

```powershell
git ls-files -- 'tests/DesktopOrganizer.Tests/*/FocusCountdownTests.cs'
git log --follow -- tests/DesktopOrganizer.Tests/Focus/FocusCountdownTests.cs
```

## 契约测试的源码定位

源码契约测试会读取仓库内的 `.cs` 与 `.xaml` 文件。[Build/TestProjectFiles.cs](../tests/DesktopOrganizer.Tests/Build/TestProjectFiles.cs) 的 `SourcePath` 和 `ReadSource` 负责解析应用源码路径。[TestProjectFilesTests](../tests/DesktopOrganizer.Tests/Build/TestProjectFilesTests.cs) 校验登记的文件真实存在。

移动已登记的应用源码时，同步更新 `SourceDirectories`。仅移动测试文件时，应用源码路径不变。
