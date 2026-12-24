# 开发工作区维护

本程序仅供个人使用，维护以方便日常使用、查找文件和恢复备份为准。

主线目录为 `D:\用户文件\桌面\桌面整理`，分支为 `main`。源码分层和测试路径映射见 [SOURCE_LAYOUT.md](SOURCE_LAYOUT.md)。

## 目录用途

| 路径 | 用途与维护方式 |
|---|---|
| `src/`、`Assets/`、`ThirdParty/` | 程序源码、内置素材和第三方许可，纳入 Git |
| `tests/` | 测试源码，内部 `bin/`、`obj/` 是可再生成的缓存 |
| `scripts/` | 构建、验证、发布和工作区维护入口 |
| `docs/`、`docs/history/` | 当前说明与历史交付记录，保留历史 |
| 根目录的项目文件、`App.xaml`、`App.xaml.cs` | WPF 项目入口，保留原位置 |
| 根目录及测试项目中的 `bin/`、`obj/` | 常规编译输出与中间文件，可清理 |
| `artifacts/build/` | 新增临时验证统一使用的独立构建目录；只清理其中的 `bin/`、`obj/` |
| `artifacts/test-results/`、其他 `*-test-results/` | 测试结果和覆盖率证据，日常缓存清理保留；CI 会更新自己的 `test-results/` |
| `artifacts/publish/`、`artifacts/` 根目录中的发布 ZIP 与 SHA-256 文件 | CI 发布产物；CI 会更新指定平台产物，日常缓存清理保留 |
| `release/` | 本地发布及历史预览程序，可能正被使用，保留路径与内容 |
| `artifacts/` 中的其余内容 | 素材源文件、截图、实验记录、备份与交付文件，不能整体删除 |
| `.git/` | 原始基线及提交历史，不手动整理 |

表中的构建产物和 `artifacts/` 本地资料由 `.gitignore` 排除。被 Git 忽略只表示不提交，**不表示可以删除**。用户运行数据位于 `%AppData%\DesktopOrganizer`，不属于仓库清理范围。

## 日常清理

先停止本项目的编译和测试；若程序从待清理的 `bin/` 运行，先正常退出。运行于 `release/` 的程序不受影响。

```powershell
# 只预览路径、文件数与大小
.\scripts\clean-workspace.ps1

# 将明确列出的构建缓存移入回收站
.\scripts\clean-workspace.ps1 -Apply

# 真正释放磁盘空间：永久删除同一白名单内可重建的构建缓存
.\scripts\clean-workspace.ps1 -Apply -PermanentlyDelete
```

默认范围只有根目录、测试项目和 `artifacts/build/` 直属的 `bin`、`obj`。脚本在清理前检查主线分支、目录边界、Git 跟踪与忽略状态、链接或目录联接，以及从目标目录运行的进程。也可使用 `-Apply -WhatIf` 或 `-Apply -PermanentlyDelete -WhatIf` 查看操作。单独传入 `-PermanentlyDelete` 仍只预览，实际执行必须同时传入 `-Apply`。

如曾用独立的 `--artifacts-path artifacts/build/<任务名>`，在 PowerShell 中指定需要回收的任务名。用实际任务名替换示例，检查预览中的路径、文件数、大小和目录内是否有手工存放的文件。

```powershell
.\scripts\clean-workspace.ps1 -BuildTask demo-one,demo-two
.\scripts\clean-workspace.ps1 -BuildTask demo-one,demo-two -Apply
```

`-BuildTask` 仅处理点名的任务，不连带清理常规缓存。任务名使用英文字母、数字、连字符或下划线，以字母或数字开头。每个目录只能包含 `bin` 和 `obj`，其中的项目目录须匹配本应用、测试项目或 WPF 临时项目，应用的还原记录须指向当前源码和任务输出。任一目标不符合条件就停止。此模式只支持移入回收站，禁止永久删除。若目录曾混放个人文件，应保留该目录。

下一次构建会重新生成缓存。`-Apply` 默认移入回收站，文件仍占磁盘空间且可恢复；`-Apply -PermanentlyDelete` 直接删除缓存，无法从回收站恢复，报告大小为文件逻辑大小，实际释放量取决于磁盘分配。两种方式都不处理回收站已有内容。不要为了日常清理执行发布流程，也不要清空整个 `artifacts/` 或 `release/`。

## 临时验证输出

本地维护需要保存完整回归证据时，可在默认测试命令追加 `--logger "console;verbosity=normal"`，将全部终端输出保存到本次独立验证目录的日志，保留逐项结果和最终统计。需要按用例自动解析的定向回归再保存 TRX，避免每轮全量回归重复生成较大的 XML 元数据。验收仍核对实际测试总数、通过/失败/跳过统计，以及本次源码和被测程序集；日志格式不减少测试范围。已有 TRX、日志和交付记录保留原路径，不转存覆盖或删除。

普通开发按协作规则执行默认 Release 构建和测试。确需独立输出时，统一使用同一个位置，构建和测试参数保持一致：

```powershell
dotnet build DesktopOrganizer.slnx -c Release -warnaserror --artifacts-path artifacts/build
dotnet test tests\DesktopOrganizer.Tests\DesktopOrganizer.Tests.csproj -c Release --no-build --artifacts-path artifacts/build
```

新的素材工作文件放在 `artifacts/artwork/<主题>/`，截图和手工验证证据放在 `artifacts/verification/<日期-主题>/`，个人备份放在 `artifacts/backups/`。需要可重复发布的素材仍通过项目现有流程进入 `Assets/` 并保留许可。

既有 `desktop-pet/`、`scene-*`、`pink-*`、`sunset-*`、`runtime-acceptance-*` 等目录保留原路径，便于继续使用已有素材脚本及历史引用。历史构建目录在确认只含可重建的 `bin/`、`obj/` 后单独清理，不把通配符删除写入日常维护脚本。
