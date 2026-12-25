# DesktopOrganizer 架构说明

## 重构原则

1. v1.12.0 是完整功能基线；v1.12.1 做保守清理；v1.12.2 增加稳定身份；v1.12.3 将安全模式改为运行时覆盖层；v1.12.4 修复不激活窗口快捷键；v1.12.5 引入虚拟桌面、多显示器工作区和 DPI 坐标迁移；v1.12.6 接入 Windows Shell 桌面命名空间；v1.12.7 将桌面视觉刷新改为按键值差异复用；v1.12.8 将 Shell 图标提取迁移到后台优先队列；v1.12.9 对分类框子项实施可视区域虚拟化；v1.12.10 将真实文件移动、回收站删除与撤销迁移到后台 STA 串行队列；v1.12.11 修复该版本首次真实编译发现的 C# 作用域错误和可空性警告；v1.12.12 建立 Windows 持续集成和可自动执行的核心逻辑测试；v1.12.13 将 Shell 桌面项目收敛为只显示回收站的 CLSID 白名单；v1.12.14 收紧显示消息、Z 序巡检和扫描快照提交条件，消除全屏 layered window 与全部图标反复重绘；v1.12.15 将回收站从普通图标体系剥离为独立状态小组件；当前主线继续加入命名工作区、待整理收件箱/搜索、可解释规则/标签、只读 Portal 和跨会话操作账本。
2. 保留既有 XAML 事件入口，新能力使用独立事件入口；布局文件当前为 Version 19，并保持旧版格式向后兼容。
3. 不通过复制旧逻辑建立第二套实现；每项行为只有一个实现入口。
4. UI 事件仍由 `MainWindow` partial class 接收，避免 WPF 事件绑定和状态迁移风险。
5. 纯 Win32 互操作继续集中在 `NativeMethods` partial class，业务代码不直接新增 P/Invoke。

## MainWindow 模块

| 文件 | 职责 |
|---|---|
| `MainWindow.xaml.cs` | 常量、状态、会话模型、构造函数 |
| `MainWindow.DesktopHost.cs` | 桌面宿主、Z 序、窗口生命周期、WindowProc |
| `MainWindow.DesktopGeometry.cs` | 虚拟桌面转换、显示拓扑迁移和工作区约束 |
| `MainWindow.Settings.cs` | 常用命令、设置、安全模式、面板显示 |
| `MainWindow.DesktopKeyboard.cs` | 窗口按键与低级钩子路由、延迟派发前后的目标核对、全选与清除选择 |
| `MainWindow.RecycleBinWidget.cs` | 独立回收站组件的状态、拖动、打开、清空和布局持久化 |
| `MainWindow.ControlPanelInteraction.cs` | 面板拖动、命中与异常输入恢复 |
| `MainWindow.AutoClassification.cs` | 应用或解散本地分类、恢复图标位置及调整分组 |
| `MainWindow.ClassificationReview.cs` | 同步预览、确认后复核桌面和收件箱决定、取消分类确认 |
| `MainWindow.DesktopAutomation.cs` | 规则与新项目归类的执行顺序、文件任务结束后的补算 |
| `MainWindow.DesktopWatchers.cs`、`src/Desktop/DesktopWatcherSet.cs` | 监听绑定、来源校验和错误恢复。重绑使上一批监听的回调及延迟重启失效 |
| `MainWindow.DesktopRefreshQueue.cs` | 在界面线程合并刷新请求，处理拖动、菜单、手动重载和取消。后台同时只执行一次普通桌面扫描 |
| `MainWindow.DesktopRefresh.cs` | 后台枚举、快照应用、视觉差异协调与缓存回收 |
| `src/Desktop/DesktopScanSnapshot.cs` | 普通刷新和自动分类共用的后台快照构建、内容比较和已知身份可读性判断 |
| `src/Desktop/DesktopItemIdentityReader.cs` | 文件元数据、Shell 身份和持久化路径规范，供扫描与撤销回填共用 |
| `src/Desktop/DesktopDirectoryScanner.cs` | 合并用户和公共桌面直属项，重名时保留用户文件名与路径，读取中断不交付部分结果 |
| `MainWindow.DesktopSnapshot.cs` | 刷新和自动分类共用的快照校验、故障恢复及重试。普通刷新可沿用已知 Shell 项，分类须有完整快照 |
| `MainWindow.DesktopPaths.cs` | 位置版本校验、监听重绑、扫描后补读与低频路径巡检 |
| `src/Desktop/DesktopRefreshDebouncer.cs` | 监听通知和失败重试各用一个计时器。回到界面线程再检查版本，拦截已取消或替换的回调 |
| `MainWindow.DesktopIdentity.cs` | 真实文件 ID 与 Shell parsing name 身份迁移，规则、搜索、图标和标签共用的后台文件复核 |
| `MainWindow.IconVisuals.cs` | 图标视觉、菜单、多选 |
| `MainWindow.IconActions.cs` | 桌面图标双击与菜单打开、显示的目标及异步回调核对 |
| `MainWindow.ItemTags.cs` | 图标标签编辑、批量增删、单项改名跟随及冲突反馈 |
| `MainWindow.AsyncIcons.cs` | 占位图、异步等待者、缓存代次与 Dispatcher 回填 |
| `MainWindow.GroupVisuals.cs` | 分类框视觉、尺寸、排序与虚拟化面板装配 |
| `MainWindow.GroupMenu.cs`、`MainWindow.GroupCommands.cs` | 菜单展示与命令复核。打开时记下选区、分组实例、成员和工作区，点击时消费，后台核验后复查 |
| `src/Layout/GroupMembershipPolicy.cs`、`GroupItemDropPolicy.cs` | 按选区建立原分组索引，核对来源，按组批量更新成员、手工指派与自动分类原位置 |
| `MainWindow.GroupRelease.cs` | 单项移出、整批移出和删除分组共用空位规划。按移出后的边界避让，删除时允许使用原组区域 |
| `MainWindow.GroupPeek.cs` | 收起分类框的延迟悬停预览、运行时状态和虚拟化释放 |
| `VirtualizingGroupPanel.cs` | 固定网格分类子项的可视行实现、回收、滚动范围和拖动取出 |
| `MainWindow.FreeIconDrag.cs` | 图标拖动的来源复核、取消恢复、虚拟分类与自由位置提交 |
| `MainWindow.IconDropTargets.cs` | 自由和组内图标共用的落点判断、遮挡检查与预览提示 |
| `MainWindow.PhysicalFolderDrop.cs` | 真实文件夹投放前恢复布局、确认移动、复核当前项目和捕获撤销信息 |
| `src/Files/PhysicalFolderMoveRequest.cs` | 真实移动的路径边界、重名授权、排队选名和执行前复核 |
| `MainWindow.FileOperationQueue.cs` | 已显示项目身份、路径预留、按操作类型写前登记、异步派发、异常收尾和按钮联动 |
| `MainWindow.DesktopRename.cs` | 显示身份核验、名称输入、按句柄改名与结果回填 |
| `MainWindow.FileSelection.cs` | 复制、回收、菜单打开和编辑标签的选区快照、归属与身份复核 |
| `MainWindow.FileCopy.cs` | 待处理复制请求、跟随复制的粘贴和旧剪贴板保护 |
| `src/Files/FileClipboardSources.cs` | 复制和粘贴共用的源身份核验，按路径去重，批量读取切到后台 |
| `MainWindow.Clipboard.cs` | 剪贴板粘贴目标、批量预检调度、复制请求版本、系统剪贴板序号与 Shell 返回后的结果核对 |
| `MainWindow.FileOperations.cs` | 移动、逐项回收和撤销的任务准备、结果回填及布局同步 |
| `MainWindow.Workspaces.cs` | 命名工作区的创建、复制、预览、切换、覆盖、重命名和删除 |
| `MainWindow.Inbox.cs` | 待整理收件箱入口、建议审阅和布局应用 |
| `MainWindow.InboxReview.cs` | 收件箱展示行、工作区、项目身份、归属与建议复核 |
| `src/Inbox/ManualGroupMembership.cs` | 为规则和收件箱建立手工归属索引 |
| `MainWindow.Search.cs` | 当前桌面搜索、智能视图、定位和分组展开 |
| `MainWindow.SearchReview.cs` | 结果行身份、工作区及当前搜索条件校验 |
| `DesktopSearchWindow.Actions.cs` | 搜索内刷新、操作撤回与核验后的定位、打开、显示和复制 |
| `MainWindow.FocusTimer.cs` | 控制面板专注计时、当前会话轮数与无打扰完成提示 |
| `MainWindow.FocusWorkspace.cs` | 任务目标、今日摘要、偏好防抖保存、专注工作台与退出接线 |
| `MainWindow.Rules.cs` | 用户规则、标签、预览、执行门禁和 JSON 导入导出 |
| `MainWindow.RulePreview.cs` | 规则确认时的来源和目标快照、执行一次前的后台文件核验 |
| `MainWindow.FolderPortals.cs` | 构造卡片、调度读取、核对请求与视图归属、保存路径变化 |
| `MainWindow.FolderPortalDrag.cs` | 只读入口拖动、卡片归属检查、最终位置复核与取消恢复 |
| `src/App/FolderPortalRefreshCoordinator.cs` | 管理每个入口的读取状态、监听重绑、通知归属、补读与解绑 |
| `src/App/FolderPortalRuntimeState.cs` | 管理单个入口的读取结果、回访历史、折叠选择和命令取消 |
| `MainWindow.FolderPortalCommands.cs` | 打开、定位和复制路径的后台核验，界面操作前检查归属、取消状态与剪贴板变化 |
| `src/App/FolderPortalListView.cs` | 更新入口列表、提示和计数，同目录刷新时保留未变的行、选择与浏览位置 |
| `src/App/FolderPortalMenu.cs` | 构造卡片及条目菜单，卡片命令先核对当前视图，条目命令交由宿主统一校验 |
| `MainWindow.FolderPortalNavigation.cs` | 构造路径菜单和前进后退按钮，拒绝过期卡片和读取期间的菜单导航 |
| `MainWindow.OperationJournal.cs` | 写前账本接线、启动恢复、跨会话撤销历史和操作中心入口 |
| `MainWindow.PushReflow.cs` | 挤压排列预览、按当前布局回滚、核对占位后只提交涉及的图标 |
| `MainWindow.GroupItemActions.cs` | 分类内拖动、回收站与打开操作 |
| `MainWindow.SmartLayout.cs` | 智能布局和适应全部的公共执行流程、临时区与分组排列 |
| `MainWindow.SmartLayoutUndo.cs` | 撤销前后的分组几何快照、工作区归属、障碍物和文件任务状态复核 |
| `MainWindow.GroupInteraction.cs` | 分类框拖动、删除与重命名 |
| `MainWindow.GroupResize.cs` | 分类框尺寸预览、滚动恢复、完成时校验与保存 |
| `MainWindow.GridLayout.cs` | 网格对齐、边界限制、布局迁移 |
| `MainWindow.Persistence.cs` | 防抖保存、序列化成功后发布快照和代次、过期写入及失败提示拦截、原子写入和退出恢复 |

## 独立运行服务

| 文件 | 职责 |
|---|---|
| `ShellIconLoadService.cs` | 后台 STA 优先队列、请求去重、缓存代次取消与局部失效时精确丢弃排队请求、HICON 转换与释放；已开始的提取继续完成 |
| `FileOperationService.cs` | 后台 STA FIFO 文件任务队列、取消尚未开始任务与进程退出收尾 |
| `src/Files/RecycleBinOperations.cs` | 回收前后核验、逐项结果汇总、清空确认复查与 Shell 调用边界 |
| `src/Files/FileMoveUndoHistory.cs` | 按账本追加顺序建立历史，合并忙碌和保护状态，供按钮、快捷键、排队入口及操作中心共用 |
| `src/Files/FileMoveUndoExecutor.cs` | 在 STA 线程以同一文件句柄完成身份核验与移回，禁止覆盖原位置 |
| `src/Files/FileMoveUndoReplay.cs` | 核对账本中原移动与撤销的路径、名称和身份，按追加顺序筛选待补回的记录 |
| `src/Files/FileMoveUndoLayout.cs` | 按原快照恢复标签、时间、收件箱和各工作区的分组与坐标，只修改布局模型 |
| `WorkspaceLayoutManager.cs` | 版本化视觉快照、深复制、激活和只读聚合差异预览 |
| `InboxQueueManager.cs` / `DesktopSearchIndex.cs` | 新项目收件箱协调与内存桌面索引 |
| `OrganizationRuleEngine.cs` / `UserOrganizationRules.cs` | 无副作用预览、规则生命周期、冲突与动作计划 |
| `FolderPortalService.cs` | 根身份和路径边界核验、TopDirectoryOnly 只读枚举 |
| `FolderPortalReadSession.cs` | 每个入口独立管理请求替换、协作取消、结果校验和待补读标记 |
| `FolderPortalWatcherCoordinator.cs` | 当前目录的非递归监听、通知防抖、版本校验与解绑 |
| `FolderPortalPlacementPolicy.cs` | 文件夹入口的可见边界、放置间距和多屏选址。每次新建或松手时由主窗口重新提供障碍，选址期间复用同一份快照 |
| `FileOperationJournal.cs` / `FileOperationJournalStore.cs` | 逐项状态机、写前协调、原子独立存储和只读恢复核验 |
| `TrayIconService.cs`、`TrayContextMenu.cs` | 通知区域图标、独立窗口承载的 Fluent 菜单与 Explorer 重启恢复 |
| `AppDiagnostics.cs` | 慢操作和健康状态日志 |
| `FocusWorkspaceController.cs` | 专注任务、方案、会话结算、检查点恢复与串行后台存储协调 |
| `FocusWorkspaceStore.cs` | 专注独立文件存储、格式校验、原子替换和按月历史；另有隔离测试用内存实现 |

## NativeMethods 模块

| 文件 | 职责 |
|---|---|
| `NativeMethods.cs` | P/Invoke 声明、结构、常量与基础指针封装 |
| `NativeMethods.WindowEvents.cs` | WinEvent、Shell 菜单与临时窗口识别 |
| `NativeMethods.DesktopLayer.cs` | Progman 桌面层、外部窗口和 Z 序 |
| `NativeMethods.ShellIcons.cs` | 真实文件的 Shell 图标句柄提取（仅由后台服务调用） |
| `NativeMethods.ShellNamespace.cs` | 桌面命名空间枚举、PIDL 图标及 Shell 动作 |
| `ShellDesktopItemPolicy.cs` | Shell 桌面项目白名单；当前仅允许回收站 CLSID |
| `NativeMethods.Tray.cs` | 注册原生通知区域图标、取得菜单锚点与归还托盘焦点 |
| `NativeMethods.DesktopInput.cs` | 不激活桌面的键盘命令、鼠标语境与前台切换监听 |
| `NativeMethods.Display.cs` | 显示器枚举、工作区、DPI 和物理窗口范围 |
| `NativeMethods.RecycleBin.cs` | 回收站状态查询与清空 Shell API 封装 |



## 本地工作台能力边界

- 专注计时由 `FocusCountdown` 使用单调时钟计算实际经过时间，暂停和休息不计入投入时长。`FocusWorkspaceController` 统一接收开始、暂停、结束、自然到期和关闭事件，按稳定会话 ID 结算；自然到期优先于同刻手动结束，任务完成仍需用户明确操作。活动专注锁定任务 ID 和标题快照，休息可选择下一目标。主窗口每秒只刷新内存状态，每 30 秒及状态切换时排队检查点；不激活窗口或自动开始下一阶段。
- 专注资料独立存于 `%APPDATA%/DesktopOrganizer/Focus/`，不进入布局、命名工作区或操作账本。`state.json` 保存任务、方案及分钟/音色偏好，`checkpoint.json` 保存活动轮和待写记录，`history/yyyy-MM.json` 按开始时当地日期分月。恢复按上次检查点结算为中断，不计算离线时间或续跑。先保存带待写记录的检查点，再追加历史，最后清理待写队列；历史按 ID 去重。存储先校验版本/字段，使用同目录临时文件、落盘与原子替换，保留单个备份；协作实例由互斥锁与修订/身份检查防止旧写。非协作外部程序并不受该互斥锁控制。坏文件或未知版本进入写保护并保留证据，仍允许自由计时；写失败保留内存记录与草稿供重试。
- 专注偏好防抖保存，但声音总开关每次启动仍关闭。`FocusSoundWave` 本地生成四种短 PCM/WAV，加上系统提示音，共五种音色；专注和休息独立选择，切换和应用方案不发声。`FocusSoundPlayer` 按需缓存并异步播放，重复试听替换上一段。实际应用入口显式注入文件存储和拥有的播放器；离线构造默认内存存储及空播放动作，不接触用户资料。退出先结算内存会话，再恢复桌面，最后最多等待两秒后台写入。
- `FocusWorkbenchWindow` 为单实例、非模态任务/记录/方案窗口，关闭不结束当前轮。`WarmDialogResources.xaml` 由工作台、搜索、收件箱与工作区窗口显式合并，避免改变全局样式；主面板设置默认折叠，展开、输入或音色选择期间暂停自动收起。使用说明见 [专注工作台](FOCUS_WORKBENCH.md)。
- 工作区只保存视觉布局、显示器拓扑和 Portal 配置。差异预览不更新活动快照或时间戳。复制深拷贝所选快照，保持当前工作区不变。切换前先捕获当前快照。新建、复制、切换、覆盖和删除均检查文件任务、自动分类和交互状态。确认后复核目标的实际布局，覆盖和切换还会复核当前布局。
- 智能布局和适应全部共用一次撤销。只有实际改变布局才替换撤销记录。记录包含来源工作区、排列前后几何状态和已有障碍。还原仅写分组几何字段，保留后续名称、成员和选区变化。后台文件任务临时禁用命令，最后一个任务释放后重新判断可用性。
- 文件撤销回执和待核验名称 `UndoItemsAwaitingScan` 随根布局一起保存，身份取自 `ItemIdentities`。旧桌面列表重建时保留待核验的分组和位置，不提前显示未经核验的项目。首次可靠扫描先迁移确认的改名，再从所有工作区清理缺失或已替换的原件位置，最后保存核验结果。此后沿用普通保存替换的布局规则。
- 收件箱首次完整扫描只建立基线；后续新项目按稳定身份维护建议。显式批量接受只处理待处理、可靠且未受手工分组保护的项目，并只提交一次布局保存；低可靠度和稍后处理结果保持原位。收件箱标签编辑只替换 `ItemTags` 中该项目的本地集合，不消费队列项；加载、导入、规则追加和人工编辑共用同一规范化策略。搜索只投影 `_desktopItems` 及本地布局元数据，不做全盘/正文索引。
- 用户规则依次经过草稿、预览、执行一次、启用自动应用。执行一次前核对编辑版本、已确认计划及目标文件。删除规则时保留已有分组并解除所有工作区的对应规则关联。执行失败回滚本条规则，不自动重试。
- 普通刷新先核对身份与收件箱，再运行启用的规则。分组及送入收件箱动作优先于默认新项目归类，加标签不占用归类资格。自动送入收件箱仅作用于仍在队列的项目，明确执行一次时使用完整预览。手工指定的归属受保护。图标重建不再单独处理新项目。
- 后台文件任务期间仍接纳可靠扫描。最后一次释放后，即使内容未变也会补算延后的自动化。待归类项仅在内存中记录，改名时迁移，再核对入队时间、身份及最新审阅状态。进入安全模式时清空，切换工作区前等待补算完成。
- 文件夹入口先核验根目录稳定身份，只枚举当前目录直属项，最多显示 500 项。普通目录可在根范围内导航，重解析点仅交给 Shell 外部打开。入口不提供拖放写入、删除、移动或重命名真实项目的操作。
- 列表使用 Windows 枚举返回的属性和修改时间，另取条目自身身份，链接不沿目标取身份。条目和回访选择仅存于内存。已过期、仍在读取或不再属于当前列表的条目不得执行打开、定位或复制。列表重建后，条目对象相同也要重新确认发出命令的行仍在当前列表。
- 入口命令在后台核验根身份、当前目录、条目类型和身份。新命令、重新读取或卡片移除会取消同一入口的待执行命令。复制路径还会在界面线程核对窗口内最近的复制请求和系统剪贴板序号。最终调用 Shell 或写剪贴板与核验之间仍有时间间隔。
- 主窗口在 UI 线程发起请求、取消和接收结果。后台只读取配置副本。新请求取消原请求，由原请求结束时释放取消源。仅当前请求且入口实例、根配置和运行状态仍匹配时才接收结果。同一入口读取失败时保留上次成功内容并标为过期，切换工作区或更换入口时丢弃旧缓存和历史。
- 导航成功后监听新目录。监听重绑和读取期间收到的变化合并为一次补读，失败不自动重试。移除入口、切换工作区、开启安全模式或关闭窗口时解绑监听。安全模式仍允许手动读取。详见[读取流程](MAINTENANCE.md#文件夹入口的读取与刷新)。
- 操作账本与 `layout.json` 独立。`Queued` 在进入后台队列前落盘，`Running` 在调用真实操作前落盘；终态保存失败只展示最后持久化状态并进入保护态。启动时只读核验真实用户文件，不自动重试操作；恢复判定会写回账本，已证实完成的撤销可恢复布局。真实移动快照覆盖全部命名工作区，成功撤销后恢复分组、顺序、坐标、标签和收件箱元数据。新撤销从 `Queued` 起携带 `UndoLayoutReplayVersion=1`；回填结果与根级 `ProcessedUndoLayoutEntryIds` 一起原子保存，终态先保存而布局尚未保存时仍可在重启后补回，已有处理记录则不覆盖后来的编辑。旧非终态撤销在核验成功的同次账本保存中升级恢复契约；旧的既有成功历史缺省为 0，不自动重放。身份已替换时只记录安全跳过，暂不可读取时保留待核验回填。
- 移动后出现的同名文件改名不会改变撤销目标。同一文件在同一路径有多次成功撤销时，较早的待回填记录只补处理回执。撤销后首次可靠刷新会复核刚恢复的位置，核对完成后沿用普通刷新规则。这项临时核对仅存于内存。详见[撤销恢复排查](MAINTENANCE.md#撤销恢复排查)。
- 重命名和粘贴与真实移动共用 `TryStartFileTask`。先预留路径，经 STA 队列执行，回到界面线程后在 `finally` 释放占用，再处理结果。重命名通过 `TryQueueFileOperation` 登记账本，粘贴只交给 Windows Shell，不产生应用内撤销记录。
- Ctrl+C 在按键时记下当前选区。图标菜单在每次打开并处理右键选中后记录同样的快照。超过四项时先让界面处理输入，再在后台读取文件 ID。写入剪贴板前复查当前请求、选区、路径、占用、已接纳身份、桌面位置版本与剪贴板序号。低级钩子不访问磁盘。
- 待处理的复制最多附带一次桌面粘贴。新的文件复制与入口路径复制会使较早的请求失效。暂停、进入安全模式或关闭窗口会取消正在核验的文件复制。已经完成的系统剪贴板写入不会回滚。
- 快速连按 Ctrl+C、Ctrl+V 时，延迟派发的粘贴只接受对应复制的成功结果。窗口仅在内存中保存上次成功复制的路径、文件 ID 和剪贴板序号。同一序号再次粘贴时复查这些身份，对于外部复制的文件，应用从粘贴时开始核对身份。复制失败后，若剪贴板序号未变化，首次独立粘贴提示核对旧内容，再次执行才继续。
- F2 和 Ctrl+V 派发时核对桌面位置版本。粘贴在 UI 线程读取一次文件清单、目标身份和剪贴板序号，预留源和目标后开始预检。超过四项时在后台采集源身份，预检不占用 STA 文件队列。预检成功后在 STA 再次核对源、目标、桌面位置和剪贴板，进入系统粘贴前继续检查序号。核验不会锁定外部文件。
- 仅忙碌状态变化时原位更新相关图标。Windows 部分完成后仍可能取消或报错，结束后重新扫描，快照变化时沿用普通刷新流程。见[文件复制与批量粘贴排查](MAINTENANCE.md#文件复制与批量粘贴排查)。
- 带提示的桌面刷新记录请求时的状态栏文字。扫描返回时若文字已变，保留较新的提示。见[重命名与粘贴排查](MAINTENANCE.md#重命名与粘贴排查)。

## 桌宠作坊的数据边界

- `DesktopPetLibrary` 在自身 `library.json` 中按稳定素材 ID 保存显示名覆盖、收藏与隐藏集合。原始名称和素材文件保持不变；旧索引缺少新字段时使用空集合。全部修改复制索引、原子保存成功后才发布不可变快照；读取损坏或写入失败时不覆盖原记录。
- `DesktopPetCatalog` 与 `DesktopPetScene` 按同一个快照投影显示名并缓存查询结果，元数据更改不重新解码图片或动画。来源与授权说明仍使用原作信息。
- `DesktopPetPicker` 独立保存搭配草稿 ID，列表搜索、收藏及隐藏筛选只影响可见卡片。素材管理即时保存并同步主窗口名称；搭配只有应用时写入布局。`DesktopPetPicker.Library.cs` 承接导入及卡片菜单操作；取消搭配或恢复当前搭配不会撤回素材管理。
- `DesktopPetLibrary.Presets.cs` 在同一索引的 `Presets` 集合中保存命名搭配，以不可变记录保存稳定素材 ID、背景开关、人物比例和偏移。旧索引默认空集合；新增、更新、改名、删除均复用复制索引和原子提交，名称和几何参数在写入及读取时校验。隐藏素材可继续引用；合法但缺失的素材引用保留原记录，载入时明确报错，不通过目录的默认角色回退掩盖问题。
- `DesktopPetPicker.Presets.cs` 管理搭配记录与载入。选择记录本身不改变试选，载入仅替换试选的组合参数，保留全局显示开关。保存记录和应用桌面是独立动作；桌面坐标、显示开关以及工作区布局不存入命名搭配。

- `DesktopPetPicker.Placement.cs` 按角色可见像素捕获鼠标，按窗口坐标判定拖动，按场景坐标更新草稿。丢失捕获或 Esc 仅撤回本次拖动，已切换的草稿优先。
- `DesktopPetPicker.Rehearsal.cs` 只操作预览实例。试演和聊天分别持有 `PetGestureSession` 与 `PetOfflineConversation`。前者识别明确的动作请求，记录角色和动作一分钟。后者只在本地短句应答时保留上一句的情境类型、性格和时间戳，最多五分钟。试演不进入聊天历史、日程和网络请求。
- 性格写入现有学习助手设置，应用前复核原性格并保留最新角色描述。朗读开关随 `DesktopPetLayoutInfo.ReadRepliesAloud` 保存，旧布局默认关闭。这两项都不写入命名搭配。
- 试演和聊天各自通过 `PetReplyVoice` 管理当前播放。后台 STA 上的 `PetSpeechReader` 只使用 Windows 本机中文语音，将回复开头作为纯文本送入 SAPI。新请求或停止会使旧回调失效。三维渲染器只接收朗读状态，口型按时间变化，休眠及减少动态效果时抑制口型。

## v1.12.15 回收站组件边界

- 回收站不进入 `_desktopItems`、自由图标、分类框、自动分类、挤压排列或批量选择，避免系统功能入口与用户内容混杂。
- `MainWindow.RecycleBinWidget.cs` 独立管理卡片视觉状态、四秒后台状态刷新、拖动位置、显示开关、打开和清空操作。
- 状态查询通过 `SHQueryRecycleBin` 在后台线程执行；清空通过既有 `FileOperationService` 的 STA 串行队列执行，WPF Dispatcher 不直接运行 Shell 文件操作。
- 清空与所有路径预留互斥，账本保护时禁用按钮与菜单。清空前复查 `SHQueryRecycleBin` 汇总，数量、总大小变化或状态不可用时取消。该接口不返回逐项身份，无法排除等数量等大小的替换或复查后的外部变化。回收和清空完成时丢弃进行中的旧查询结果，再合并刷新一次。
- 组件位置保存在 `RecycleBinWidgetLayoutInfo`；Version 14 及更早布局升级时按固定回收站 CLSID 清理旧自由坐标、分组成员和身份记录。
- 网格、智能布局和自动分组定位只在组件实际可见时把其边界视为障碍物；初始化前的隐藏占位不会错误挤开左上角内容。
- 手动清空图标缓存会同步重建组件图标请求，旧缓存代次不能让组件永久停留在占位图。

## v1.12.14 防闪烁边界

- `DesktopWindowMessagePolicy` 只接受 `WM_DISPLAYCHANGE`、`WM_DPICHANGED` 与 `WM_SETTINGCHANGE/SPI_SETWORKAREA`；壁纸、主题、颜色和辅助功能广播不重算全屏窗口。
- 一次显示配置变化的多条消息在 180 ms 内合并；只有窗口边界或显示器拓扑确实变化时才更新现有视觉坐标，不重新扫描桌面或清空图标缓存。
- 普通 `EVENT_OBJECT_SHOW` 不再触发桌面层校正；前台窗口事件只提升外部应用，运行期桌面层健康检查允许 Progman 与整理层之间存在临时 Shell 窗口。
- 用户桌面目录采用“完整枚举后一次性提交”。目录读取失败时保留上一份快照并退避重试，绝不提交半份目录内容。
- Shell 命名空间枚举失败时保留上一轮回收站项目；后台图标空结果不会覆盖已显示的有效图标。
- 原生桌面图标只有在桌面层连续三次确认失效后才安全恢复，避免一次瞬态查询失败造成原生图标与整理图标交替显示。
- 每 15 秒的原生图标巡检在独立 STA 线程上访问 Explorer。同一时间只运行一次查询；暂停、退出或桌面层失效会撤销待执行的隐藏操作。若隐藏已发出，则在同一线程上按序恢复。退出遇到 Explorer 长时间无响应时保留恢复标记，供下次启动重试。

## v1.12.12 构建与测试边界

- `DesktopOrganizer.slnx` 只包含 WPF 应用和 `DesktopOrganizer.Tests`；CI 不启动桌面宿主，不隐藏 Explorer 图标，也不执行真实文件移动或回收站操作。
- 测试通过 `InternalsVisibleTo` 访问内部纯逻辑类型，避免为了测试把实现细节改成公共 API。
- 自动测试覆盖分类扩展映射、开发项目识别、工作区快照、收件箱、桌面搜索、规则/标签门禁、Portal 路径边界、操作账本状态机/存储/恢复、虚拟桌面几何、布局 JSON 契约和后台 STA FIFO 队列。
- 需要真实 Explorer、Shell 扩展、全局输入钩子、多显示器热插拔、Portal 拖放屏障、崩溃中的原生文件操作或回收站 UI 的场景仍保留在 `TEST_CHECKLIST.md` 进行 Windows 实机回归。
- `Directory.Build.props` 仅在 `CI=true` 时将编译警告提升为错误；本地开发仍能查看警告，但 `scripts/ci.ps1` 会显式使用 `-warnaserror` 复现 CI 门禁。
- 完整 CI 在同卷暂存区生成程序目录、ZIP、SHA-256 和本地文件清单。换入固定路径时按平台加锁，失败后按相反顺序尝试恢复。断电和强制终止可能中断这组操作。详见[本地 CI 发布与恢复](WORKSPACE.md#本地-ci-发布与恢复)。

## 保持不变的兼容边界

- `MainWindow.xaml` 的 `x:Class` 和所有事件处理器名称保持不变；仅移除未使用资源和无引用名称。
- 布局版本由 `AppLayoutData.CurrentVersion`（19）和 `WorkspaceLayoutState.CurrentVersion`（3）定义。旧版继续经规范化和坐标迁移读取。`LayoutJsonSerializer` 在绑定字段前检查根布局及各工作区版本。主文件或待恢复文件含更高版本时，跳过恢复替换，本次运行保护布局写入。退出快照暂不可读时也不推进主布局代次。
- `%AppData%\DesktopOrganizer\layout.json` 可直接继续使用；旧 `SafeMode` 字段会被忽略并在后续保存时移除。
- `%AppData%\DesktopOrganizer\operation-journal.json` 使用独立 Version 1；损坏或不可写时不会用空数据覆盖，并阻止新的账本关联文件操作；Windows 剪贴板粘贴共用队列，跳过账本登记。
- 发布脚本、程序名称、开机启动注册项和单实例名称保持不变。
- 桌面右键无闪烁、Windows Terminal 启动层级修复及崩溃恢复逻辑保持不变。


## v1.12.3 安全模式状态边界

- `_isSafeModeActive` 是当前进程的运行时状态，Watcher 后台回调通过 `volatile` 读取。
- `PushReflowEnabled` 与 `AutoClassifyNewItems` 始终表示用户偏好；安全模式只通过有效状态属性暂时屏蔽执行。
- 手动或健康监测进入安全模式都不会调用 `SaveLayout()`。
- 退出安全模式会先恢复 Watcher，再请求一次桌面快照刷新；手动刷新在安全模式下仍然可用。
## v1.12.4 键盘命令边界

- 主窗口继续使用 `WS_EX_NOACTIVATE`，不会为了接收 Ctrl+A/Ctrl+Z/Esc 改成可激活窗口。
- 键盘钩子识别全选、撤销、清除选择、搜索、刷新、文件重命名、文件复制和文件粘贴；命令可执行时消费对应按键，避免未激活整理层与原前台应用同时处理。文本输入控件保留文本剪贴板操作，其他输入继续传递。
- 鼠标钩子只记录最后一次按钮按下是否命中主整理窗口；任何外部窗口点击都会清除该临时语境。
- 前台切换监听覆盖 Alt+Tab/Win+Tab 等无鼠标路径；普通资源管理器窗口不会因与桌面共用 explorer.exe 而被误判为桌面。
- 钩子回调不执行文件 I/O 或 WPF 更新，只通过 Dispatcher 异步调用统一命令入口。
- 主窗口关闭时先释放输入监听，再移除 HwndSource hook，防止退出后残留回调。



## v1.12.5 显示器与坐标边界

- `NativeMethods.Display.cs` 只负责枚举物理显示器、工作区、设备名和有效 DPI，并按物理像素设置桌面宿主窗口。
- `DesktopGeometry.cs` 保存当前虚拟桌面的统一客户区坐标，提供按点/矩形选择显示器和拓扑等价判断。
- `MainWindow.DesktopGeometry.cs` 负责屏幕像素到 WPF DIP 的转换、Version 12 到 13 迁移、显示器拓扑持久化及运行时重映射。
- 所有持久化坐标均相对虚拟桌面窗口左上角；可用放置区域是每块显示器的 `rcWork` 并集，而不是包围所有显示器的单一矩形。
- 单个 WPF HWND 只能采用一个客户区缩放变换，因此 v1.12.5 保证物理边界、命中和工作区映射正确，并让图标在各屏保持统一视觉大小；未来若要让每块屏幕拥有独立视觉缩放，应改为每显示器一个宿主窗口。

## v1.12.6 Shell 命名空间边界

- v1.12.13 曾以回收站 CLSID 白名单过滤 Shell 桌面枚举；当前普通桌面快照已只扫描用户桌面和公共桌面文件，不再调用 Shell 命名空间枚举。回收站作为独立组件呈现；以下编码和互操作能力仍保留在源码中。
- `ShellNamespaceItem.FileSystemPath` 仅用于与两个真实桌面目录去重；项目一旦进入布局模型，统一以 desktop-absolute parsing name 编码保存，绝不把 `::{CLSID}` 传给普通路径 API。
- `DesktopItemKind` 明确区分 `FileSystem` 与 `ShellNamespace`。只有前者可进入真实文件夹移动、回收站删除和文件时间排序；后者只参与虚拟布局。
- Shell 项目的稳定身份是 `ShellParsingName`。显示名称因系统语言、第三方扩展或同名冲突而变化时，批量身份迁移会保留自由坐标、分组顺序与自动分类状态。
- 命名空间枚举在后台 COM apartment 中执行；每个 PIDL、COM 枚举器、桌面文件夹接口和 Shell 返回字符串均在确定的 `finally` 路径释放。
- 默认打开和属性页使用 `ShellExecuteEx` 的 PIDL 模式，不依赖 `Process.Start` 对 parsing name 的非标准解析。第三方扩展不提供动词时只显示错误并写入诊断，不影响刷新与布局。



## v1.12.7 增量视觉边界

- `_freeIconVisuals` 和 `_groupVisuals` 保存当前 Canvas 顶层视觉，刷新时不再整体清空。
- 自由图标状态只包含会改变控件结构的因素；坐标和选择状态通过属性更新，不触发控件重建。
- 分类框内容指纹使用实际排序后的项目顺序，因此名称、类型、创建时间和修改时间排序变化均会重建对应分类框。
- 分组位置不进入内容指纹，拖动分类框只更新 `Canvas.Left/Top`；宽高、折叠、紧凑模式和编辑模式变化才重建分类框。
- 收起分类框的悬停 Peek 只临时显示既有正文并提升视觉层级，不修改 `IsCollapsed`、尺寸、指纹、碰撞占位或工作区快照；关闭后释放已实现图标但保留滚动位置。
- 手动清理图标缓存会增加 `_iconVisualGeneration`，强制所有包含图标的视觉重新提取图标，不会复用旧图像。
- 删除或替换视觉时递归注销 `_allIconVisuals` 与真实文件夹投放目标，避免保留已脱离视觉树的事件目标。
- 每次刷新会验证分类框的完整排序快照；拖拽抑制使面板进入不稳定状态时放弃复用并重建该分类框。
- 该阶段未引入持久化字段；当前总布局版本在后续功能演进中已达到 Version 19。

## v1.12.8 异步图标边界

- `ShellIconLoadService` 拥有一个低优先级后台 STA 线程，所有 `SHGetFileInfo`、Shell PIDL 图标查询和 HICON 到 `BitmapSource` 的转换均在该线程执行。
- WPF 视觉树只创建固定尺寸占位图，并把 `Image`/占位文字作为弱引用登记；视觉被增量刷新移除后，不会因等待队列而被强引用保留。
- `IconLoadRequestKey` 由大小写不敏感缓存键和图标代次组成。缓存清理会推进代次，旧请求即使无法取消原生调用，其结果也不会写回新视觉。
- 自由图标优先于展开分组，展开分组优先于收起分组。只提升尚未执行的队列项。从提取开始到界面收到结果，同一版本的新控件只登记等待。单个图标提取异常时用空结果结束该项，继续处理后续请求。
- 后台结果必须先冻结，只有冻结的 `BitmapSource` 才会通过 Dispatcher 交给 UI 线程。
- 自动扫描的普通文件增删、改名与替换保留共享扩展名图标及在途请求，避免无关分组因共享版本变化而重建；该类图标通过 `SHGFI_USEFILEATTRIBUTES` 提取。已缓存失败的共享键仍会失效重试，文件夹、独立文件和 Shell 图标保持原失效规则，F5 继续清空并重新加载全部图标。
- 退出时最多等待后台线程 300 ms；第三方 Shell 扩展阻塞时不延长窗口关闭，线程保持后台状态并在原生调用返回后自行结束。

## v1.12.9 分类框虚拟化边界

- `VirtualizingGroupPanel` 针对本项目固定尺寸图标与固定列数设计，不是通用的可变尺寸 ItemsControl 面板。
- 面板保存完整 `GroupVirtualItem` 快照，但 `_allIconVisuals` 和真实文件夹投放目标只登记当前已实现的可见/缓冲图标；不可见项目仍由布局模型与选择集合管理。
- 视口前保留一行、视口后保留两行，减少滚轮滚动时的控件抖动；滚出缓冲区的控件立即注销并允许垃圾回收。
- 卡片被替换或移除时，`UnregisterGroupPeekVisual` 让原面板永久停用，停止滚动并释放容器。仅关闭悬停预览时仍保留面板供下次使用。菜单打开时核对所属控件，关闭时核对当前菜单实例。
- `IScrollInfo` 的 Extent、Viewport 和 VerticalOffset 使用 WPF DIP 像素；ScrollViewer 通过 `CanContentScroll=true` 委托滚动。
- 分类图标开始拖动后，对应虚拟索引进入抑制状态，原分组视觉会在下一次增量刷新中判定为不稳定并重建，避免重复容器。
- 分类框滚动位置仅保存在当前进程内，不写入布局；重启后从顶部开始，以避免新增持久化迁移。


## v1.12.10 真实文件操作线程边界

- WPF Dispatcher 只负责用户确认、路径快照、等待状态、操作完成后的布局更新和消息提示。`File.Move`、`Directory.Move`、按句柄移回与回收站调用只在 `FileOperationService` 的 STA 工作线程中执行。
- 所有真实文件任务串行化，避免两个任务同时修改同一路径或互相覆盖撤销历史；UI 通过规范化路径集合标记正在处理的项目。
- 移动和回收成功后核对当前桌面路径与已接纳身份，避免清掉同名新文件的资料。批量回收只移除已确认成功且汇总时未发现已还原的项目。系统调用后无法确认结果的项目进入人工核对，另行标注账本保存失败。见[排队与回收站排查](MAINTENANCE.md#排队与回收站排查)。
- 任务完成回调返回 Dispatcher 后才修改 `_desktopItems`、`_appLayout`、选择状态和视觉缓存；后台线程不访问 WPF 控件。
- 关闭程序时只取消尚未开始的任务。`File.Move`、`Directory.Move` 或 Windows 回收站内部调用一旦进入系统 API，不能通过线程中止安全取消；工作线程设置为后台线程，退出不会无限等待。
- 加载和每次写入成功后发布一份账本快照。最近 20 次证据有效的成功移动按追加顺序确定，先限定范围再排除已撤销、被后续移动取代、确认失效、正在撤销和需核对的记录。只有第一项可由按钮或 Ctrl+Z 发起。保护态或文件操作进行中禁止发起。操作中心刷新和键盘钩子都不探测磁盘。
- 撤销执行时只打开移动后的项目本身，使用 Windows 句柄核对身份并移回，目标不能覆盖。不会自动重建原目录。移动前无法核验或占用冲突可以手动重试，移回后无法核验则保留不确定状态。详见[撤销恢复排查](MAINTENANCE.md#撤销恢复排查)。

## 源码目录边界

- 源码按职责存放在 `src/` 子目录：`App`、`Desktop`、`Focus`、`Study`、`Search`、`Layout`、`Pet`、`Inbox`、`Rules`、`Files`、`Persistence`、`ShellInterop`；全部文件继续使用同一个 `DesktopOrganizer` 命名空间，目录只表达职责，不改变类型全名。
- `DesktopOrganizer.csproj`、`DesktopOrganizer.slnx`、`App.xaml`、`App.xaml.cs` 必须留在仓库根目录：WPF 默认 `ApplicationDefinition` 只在项目根目录生效，把 `App.xaml` 移入子目录会失去生成的入口点 `Main`。
- 编译项继续依赖 SDK 默认通配符递归收集，`.csproj` 只登记非默认资源；`app.manifest` 的路径随源码位置同步为 `src\App\app.manifest`。
- 契约测试读取源码时统一通过 `TestProjectFiles.SourcePath`/`ReadSource` 解析位置，并由 `TestProjectFilesTests` 校验登记文件真实存在；移动源码必须同步该定位表。
- 完整目录说明与整理前后的路径映射见 `docs/SOURCE_LAYOUT.md`。
