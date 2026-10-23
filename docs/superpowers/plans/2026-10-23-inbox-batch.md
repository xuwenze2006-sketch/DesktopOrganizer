# 收件箱选中批量归组 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans for UI integration; the core service subtask owns separate files and all builds/commits remain serialized by the parent.

**Goal:** 一批相关资料可在收件箱选中后一次加入同一手工分组，减少逐项重复操作。

**Architecture:** 使用 WPF 扩展选择，以当前所选行的身份快照作为唯一处理范围；核心复用单项归组策略，完成后统一调整布局与保存。窗口保留最近一次接受的选择集合以保护未保存标签，批量后优先保留未处理所选项，否则定位邻近下一项。

**Tech Stack:** C# / .NET 10 / WPF / MSTest。

**Spec:** 本文即本轮设计，用户授权自主选题且要求暂不实机验证。

## 行为与约束

- 列表支持 Ctrl 多选、Shift 连选和 Ctrl+A 全选，常驻显示选择数量；“加入手工分组”明确表示当前所选数量。
- 单项标签编辑、接受、留在桌面、以后处理只在单选时可用；多选时既不编辑任意一项，也不把标签整批覆盖。
- 标签未保存时，增加、移除或清空选择均退回原选择集合，保留草稿并提示保存/放弃。
- 批量只针对显式所选行，逐项核验当前身份，失效项跳过并报告；新出现、未选项目保持不变。目标组失效时整批不动。
- 允许低可靠度与以后处理项目由用户明确手工归组，沿用原手工保护和标签保留规则。
- 单项入口与既有消息兼容；批量归组统一 AutoFit、重建及保存，避免按项目重复更新。
- 仍是虚拟归组，不读写真实文件，不改持久化格式，不启动程序；只使用现有 main 工作树，不碰其他任务改动。

## 文件分工与接口

- 子任务：`src/App/MainWindow.Inbox.cs` 与新增 `tests/DesktopOrganizer.Tests/InboxBatchManualGroupTests.cs`。接口 `TryMoveInboxItemsToManualGroup(IReadOnlyList<InboxListItemView> expectedItems, string targetGroupId, out string message)`；保留原单项接口。
- 主任务：`src/Inbox/InboxWindow.xaml`、`src/Inbox/InboxWindow.xaml.cs`、新增 `tests/DesktopOrganizer.Tests/InboxBatchSelectionTests.cs`、README 与本文。

## 实施与验收

- [x] 写失败用例并确认旧版缺少多选/批量入口。
- [x] 核心归组及 UI 完整接入。
- [x] 验证混合身份、目标失效、重复项目、未选项目与标签保留、未保存草稿、多选快捷键边界和操作后位置。
- [x] 独立只读评审，修复本轮问题，更新用户说明。
- [x] 最终串行执行 Release warnaserror 构建与完整 no-build 测试，核对源码/产物，精确暂存本地提交。

本轮为第 68 轮完整目标，上次反思 65，下次 70。离屏控件验证不代表原生鼠标、键盘焦点或实际桌面验收。

## 验证记录

- 初始 17 项测试因缺少批量入口或旧版单选模式失败。
- 扩展流程测试复现 Ctrl 点击顺序影响归组顺序，修复为沿用列表顺序；评审提出的全列表可靠接受丢失未处理多选，分别以部分接受和零接受两个失败用例复现，再复用选择恢复修复。
- 最终收件箱专项 179/179 通过，含本轮新增 27 项；640/760 宽度离屏检查通过。
- 最终 Release 构建零警告零错误，完整测试 2028/2028 通过；验证期间 280 个源码输入和 3 个程序集哈希一致。并行持久化修复 `cba291a` 独立保留。
- 代码评审核对单项与批量共用收尾，批量逐项循环内没有布局调整、重建或保存。没有用防抖后一次落盘来推断内部调用次数。
- 证据目录：`artifacts/verification/20261023-inbox-batch/`。保留初始及中间失败记录，未启动程序或操作真实桌面文件。
