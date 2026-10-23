# 文件夹入口目录回访 Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans to implement this one complete feature inline; read-only child review may run independently.

**Goal:** 深层目录之间可以后退、前进和直接返回任一祖先，回访时恢复仍存在的选中项。

**Architecture:** 每个入口运行态持有最多 50 次成功访问的历史。读取请求携带回访目标，仅在现有实例、代次、入口引用校验通过并成功读取后提交历史；普通同目录刷新不改变游标或前进分支。复用现有完整路径选择恢复和只读目录服务。

**Tech Stack:** C# / .NET 10 / WPF / MSTest。

**Spec:** 本文的用户行为与边界即本轮设计；用户授权自主选题，明确禁止实机验证。

## 用户行为与边界

- 路径行增加后退、前进；列表支持 Alt+Left / Alt+Right，禁止按住重复触发。
- 点击路径可展开祖先目录菜单；当前目录禁用，跳回祖先时选中刚离开的分支。路径长时省略显示，完整路径保留在提示中。
- 只有成功访问才推进历史。失败保留原目录、选择和前进机会；读取期间禁用回访按钮。新目录访问成功后清除前进分支。
- 回访恢复完整路径，目标消失则不选其他条目；收起、展开和后续刷新继续沿用现有选择恢复规则。
- 历史限本次运行、每入口独立；入口移除、根配置签名变化和工作区替换清空，不新增持久化字段。
- 保留根身份检查、重解析点边界、当前层 500 项限制；不启动主程序、不操作真实桌面文件。
- 使用现有 main 工作树；其他任务文件不修改、不暂存；共享构建和提交串行。

## Review Focus

- 失败回访不把目标的选择套用到旧目录。
- 旧异步结果、刷新取消回访和连续导航不提交错误历史。
- 同目录监听补读不增加访问或截断前进。
- 收起期间回访、等待期间改选、目标删除仍保持正确选择归属。
- 300px 最小入口、长路径、无历史时仍能访问已有操作。

## Task 1: 完整目录回访流程

**Files:** 新增 `src/Files/FolderPortalNavigationHistory.cs`、`src/App/MainWindow.FolderPortalNavigation.cs`、`tests/DesktopOrganizer.Tests/FolderPortalNavigationTests.cs`；修改 `src/App/MainWindow.FolderPortals.cs` 与 `README.md`。

**Interfaces:** `FolderPortalNavigationHistory.GetTarget(int direction)` 只读获取目标；`RecordSuccess(string relativePath, Visit? target)` 提交成功访问；`RememberSelection(string relativePath, string? selectedPath)` 更新当前访问选择。MainWindow 在现有异步成功分支使用它，保留原三参数 QueueFolderPortalRead 入口。

- [x] 写隔离目录和未显示 WPF 控件测试，运行确认现有代码缺少回访入口的失败。
- [x] 实现有界历史、成功提交、按钮/快捷键和祖先菜单。
- [x] 测试完整往返、失败、新分支、刷新、取消、旧结果、选中项消失、折叠及根配置替换；运行相关回归。
- [x] 独立只读评审，修复确认的问题；更新用户说明。
- [x] 最终串行 Release warnaserror 构建、完整 no-build 测试；记录源码与产物版本，精确暂存并本地提交。

本轮计为第 67 轮完整产品目标；上次五轮反思为 65，下次为 70。

## 验证记录

- 初始 3 个流程测试均因缺少回访入口失败，确认功能缺口。
- 评审补出的“收起后回访失败 / 祖先跳转失败 / 回访被刷新取消”3 项均先复现选择丢失；修复复用当前访问选择，同时保留等待读取目标期间的原有行为。
- 最终文件夹入口专项 169/169 通过，其中本轮新增 26 项；含 300px 最小宽度、长路径及收起状态的离屏布局。
- 最终 Release 构建零警告零错误，完整测试 1991/1991 通过；验证期间 278 个源码输入与 3 个程序集哈希一致。并行任务的另外三个提交独立保留。
- 证据保存在忽略目录 `artifacts/verification/20261023-portal-navigation/`。未显示窗口、启动程序或操作真实桌面；原生鼠标、菜单焦点与快捷键体验仍待实机验收。
