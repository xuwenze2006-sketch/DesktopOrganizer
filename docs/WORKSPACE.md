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
| `artifacts/build/` | 独立构建复用此目录。默认只清理直属的 `bin/`、`obj/`，旧任务需单独点名 |
| `artifacts/backup-index.csv` | 本地备份和交付归档的查询表，可重新生成 |
| `artifacts/test-runs/<运行 ID>/` | 本次测试的诊断、隔离素材库和编码样本。成功后自动清理，异常时保留 |
| `artifacts/test-results/`、其他 `*-test-results/` | 测试结果和覆盖率证据，日常缓存清理保留。完整 CI 每次使用新目录 |
| `artifacts/publish/`、`artifacts/` 根目录的 ZIP、SHA-256 与 `.ci-files` 清单 | 指定平台的 CI 发布产物及本地校验记录，日常缓存清理保留 |
| `artifacts/ci-staging-*`、`artifacts/ci-previous-*` | 未完成的发布、备份或含手工改动的旧包。按[恢复说明](#本地-ci-发布与恢复)核对 |
| `release/` | 本地发布及历史预览程序，可能正被使用，保留路径与内容 |
| `artifacts/` 中的其余内容 | 素材源文件、截图、实验记录、备份与交付文件，不能整体删除 |
| `.git/` | 原始基线及提交历史，不手动整理 |

表中的构建产物和 `artifacts/` 本地资料由 `.gitignore` 排除。被 Git 忽略只表示不提交，**不表示可以删除**。用户运行数据位于 `%AppData%\DesktopOrganizer`，不属于仓库清理范围。

## 只读检查项目

在仓库根目录运行以下命令。脚本只输出报告，不修改项目文件。默认显示按目录汇总的逻辑字节数、至少 800 行的程序源码、失效的本地链接，以及内容相同的产物。

```powershell
.\scripts\get-project-health.ps1

# 快速检查源码与文档，跳过文件内容比对
$report = .\scripts\get-project-health.ps1 -Json -MinimumLines 1000 -MaxHashBytes 0 | ConvertFrom-Json
$report.ArtifactAreas
$report.VerificationTasks | Select-Object -First 10
$report.VerificationTasks | Where-Object BuildBytes -gt 0 | Select-Object Path, BuildBytes, BuildFolders
$report.LargeSources
$report.BrokenLinks
$report.GuideIssues
$report.Skipped
```

- 目录大小按文件长度累加，硬链接可被重复计算。`ArtifactAreas` 是 `Areas` 中 `artifacts` 的分项明细，`artifacts/.` 只统计直属文件。跳过目录联接、符号链接和名为 `userdata` 的路径。对照 `Skipped` 查看跳过和读取失败的项目。
- 源码行数统计 `src/` 中的 C# 和 XAML 以及根目录的 `App.xaml`、`App.xaml.cs`。链接检查仅覆盖 README 和 `docs/` 直属 Markdown 中常规的行内相对路径，忽略锚点、远程地址和历史子目录。
- `GuideIssues` 会额外检查 README、`docs/SOURCE_LAYOUT.md`、`docs/MAINTENANCE.md` 里的简单表格列数和反引号标注的 `src/`、`scripts/`、`tests/` 下具体的 C#、XAML、PowerShell 文件路径。表格中含有竖线字符时需要手动核对。
- 默认只比对 `artifacts/` 下 `build/`、`publish/`、`verification/`、`handoff/` 及其根目录 ZIP 中至少 1 MiB 的文件。可用 `-MinimumDuplicateBytes` 调整下限。先按大小分组，按组从大到小在 512 MiB 预算内计算 SHA-256。余量不足的整组计入 `DeferredHashFiles`。
- `DuplicateArtifacts` 只说明本次读到的内容相同。磁盘占用、文件用途和历史交付关系需另行核实，报告不授权删除任何文件。

### 核对历史验证任务

`VerificationTasks` 将 `artifacts/verification/` 中已统计的文件按第一层目录汇总，直属文件记入 `artifacts/verification/.`。控制台显示最大的十项，JSON 包含全部有文件的任务。每项的 `BuildBytes` 与 `OtherBytes` 之和等于该项的 `Bytes`。

`BuildFolders` 列出有构建线索的目录。脚本在同一项目内查找 C# 项目文件、同名 NuGet 还原记录、`project.assets.json` 和对应配置的编译清单。识别 `bin` 时还要求同配置的 `bin` 与 `obj` 均有同名 DLL，且 `bin` 内有匹配的 `.deps.json`。只按文件名和非零长度核对这些标记，不打开历史清单中记录的路径。

`BuildBytes` 只统计上述常规 .NET 输出目录及其直属 `R2R`、`ref`、`refint` 子目录内的 DLL、EXE、PDB 和 `.resources`。日志、截图、发布子目录、标记不全的项目及其他文件归入 `OtherBytes`。即使存在构建线索，也可能混有历史证据或依赖已失效，无法据此确认可以重建或删除。工作区清理脚本不处理这些目录。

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

## 查找备份与恢复历史验证包

已有索引时，先在仓库根目录做只读核对。脚本只遍历下文列出的归档范围，旧索引中的路径仅用于比对。查看新增、缺失、字段变化和重复记录后，再决定是否更新索引。

```powershell
$check = ./scripts/get-backup-index.ps1 -Check
$check | Select-Object Matches, IndexedCount, CurrentCount
$check.Added
$check.Missing
$check.Changed | Format-Table HashFile, Fields
$check.Duplicates
```

首次生成或确认更新时使用以下命令。最后一条会替换本地查询表。

```powershell
$entries = @(./scripts/get-backup-index.ps1 | Sort-Object FolderCreatedUtc -Descending)
$entries | Format-Table Kind, Label, ProductVersion, ArchiveRevisionHint, HasUserData
$entries | Export-Csv -LiteralPath artifacts/backup-index.csv -NoTypeInformation -Encoding UTF8
```

- `backups` 记录每份 `program/` 中的主 DLL，单文件版取 EXE。只判断同级 `userdata/` 是否存在，不进入其中。恢复时请保留整套备份。
- `handoff` 和 `verification` 记录按提交号命名的 Windows x64 ZIP。验证目录还须有 `package-manifest.json`。脚本不跟随链接。
- `Label` 为本地目录名，`ArchiveRevisionHint` 来自 ZIP 文件名。确认版本请优先看 `ProductVersion`，它来自程序版本资源或验证目录的 `version.json`，没有记录时留空。
- `FolderCreatedUtc` 是本地目录创建时间。`FileModifiedUtc`、`Bytes` 和 `SHA256` 只对应 `HashFile` 指定的单个文件，不能据此判断两套用户数据相同。

历史验证目录可以只保留原 ZIP、清单、版本和验证记录。若需要重新查看解包内容，先对照同目录的 `SHA256SUMS.txt` 核验 ZIP，再用 `Expand-Archive -LiteralPath <ZIP路径> -DestinationPath <全新目录>` 解压。按 `package-manifest.json` 核对相对路径、长度和 SHA-256，避免覆盖正在使用的 `release/` 或任何用户数据。

## 临时验证输出

日常运行 `scripts/run-tests.cmd` 或 `./scripts/ci.ps1 -LocalTests` 只输出控制台结果，仍执行还原、严格编译和全量测试。无需发布但要留存 TRX 和覆盖率时使用 `./scripts/ci.ps1 -SkipPublish`。完整 CI 和 `-SkipPublish` 会在 `artifacts/test-results/<报告编号>/` 写入本次结果，已有目录拒绝复用，历史和失败证据保留。报告会持续占用空间。

本地报告编号默认为 32 位 GUID。GitHub Actions 用运行 ID 和尝试次数组合编号，只上传本次目录。测试失败时，先查看这一次的控制台输出和已生成的报告。

每个测试进程使用独立的 `artifacts/test-runs/<运行 ID>/`。所有已记录用例都成功时，测试收尾只清理本次目录内的日期日志、`library.json`、`alpha.gif` 和 `alpha.png`。遇到失败、没有结果、链接或陌生文件时保留目录。进程意外中止、文件被占用也可能留下现场。排查失败时可按修改时间查找对应目录。历史 `test-diagnostics/`、`test-pet-library/`、手工导出和测试报告不参与清理。

桌宠作坊的布局测试默认在内存中渲染。需要导出五张预览图时，把当前进程的环境变量 `DESKTOPORGANIZER_MATERIAL_QA_DIR` 指向新的验证目录，再运行 `DesktopPetLibraryTests` 和 `DesktopPetPresetTests`。导出会写入固定文件名，完成后恢复变量原值。

本地维护需要保存完整回归证据时，可在默认测试命令追加 `--logger "console;verbosity=normal"`，将全部终端输出保存到本次独立验证目录的日志，保留逐项结果和最终统计。需要按用例自动解析的定向回归再保存 TRX，避免每轮全量回归重复生成较大的 XML 元数据。验收仍核对实际测试总数、通过/失败/跳过统计，以及本次源码和被测程序集；日志格式不减少测试范围。已有 TRX、日志和交付记录保留原路径，不转存覆盖或删除。

普通开发按协作规则执行默认 Release 构建和测试。确需独立输出时，统一使用同一个位置，构建和测试参数保持一致：

```powershell
dotnet build DesktopOrganizer.slnx -c Release -warnaserror --artifacts-path artifacts/build
dotnet test tests\DesktopOrganizer.Tests\DesktopOrganizer.Tests.csproj -c Release --no-build --artifacts-path artifacts/build
```

新的素材工作文件放在 `artifacts/artwork/<主题>/`，截图和手工验证证据放在 `artifacts/verification/<日期-主题>/`，个人备份放在 `artifacts/backups/`。需要可重复发布的素材仍通过项目现有流程进入 `Assets/` 并保留许可。

既有 `desktop-pet/`、`scene-*`、`pink-*`、`sunset-*`、`runtime-acceptance-*` 等目录保留原路径，便于继续使用已有素材脚本及历史引用。历史构建目录在确认只含可重建的 `bin/`、`obj/` 后单独清理，不把通配符删除写入日常维护脚本。

## 本地 CI 发布与恢复

完整 CI 先在 `artifacts/ci-staging-<平台>-<编号>/` 生成程序目录、ZIP、SHA-256 和 `.ci-files` 清单。完成后独占打开 `ci-<平台>.lock`，依次把旧输出移到同编号的 `ci-previous-*`，再换入新文件。锁文件会保留，是否占用取决于打开的文件句柄。GitHub 只上传 ZIP、SHA-256 和当次测试结果。独立的 `release/` 发布流程见 [README](../README.md)。

- 准备阶段失败不替换现有包。若提示 `previous outputs restored`，脚本已逆序撤回本次替换，可在暂存目录检查本次生成的文件。
- 若提示 `Recovery required`，或进程在换包时被中断，先暂停再次发布，保留固定路径和同编号的两个目录。核对时以 `artifacts/` 为基准。按各版本 `.sha256` 的两行记录分别核对 EXE、ZIP，可在 PowerShell 7 中用 `Get-FileHash -Algorithm SHA256 -LiteralPath <文件路径>`。备份和暂存目录内的 EXE 位于 `<平台>/DesktopOrganizer.exe`，固定目录内位于 `publish/<平台>/DesktopOrganizer.exe`。有 `.ci-files` 时，还要核对其中的相对路径、文件哈希和目录记录。确认属于同一版本后再成套恢复，避免混用。
- 发布成功后仅清理与旧清单完全匹配的旧包。无清单、文件有改动、增加了空目录或校验失败时保留备份。发现 `Previous CI output retained` 时先检查是否有手工加入的文件。日常缓存清理不处理这些目录。
