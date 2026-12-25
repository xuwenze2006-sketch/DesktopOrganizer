# 三维桌宠资源

桌面程序、独立工作室和银发角色预览共用部分文件。按用途维护，原始素材只保留一份。桌面 WebView2 从程序旁的 `Assets/Pets/Realtime/` 加载 [desktop.html](realtime/desktop.html)。

| 用途 | 源文件（相对 `realtime/`） | 桌面发布 |
|---|---|---|
| 桌面入口 | `desktop.html`、`desktop.js` | 随包 |
| 共用人物及动作 | `assets/partner.js`、`avatar-loader.js`、`notebook.js`、`character.js` | 随包 |
| 渲染依赖 | `vendor/three.min.js`、`vendor/vrm-runtime.min.js` | 随包 |
| 来源和授权 | [人物来源](realtime/assets/README.md)、[three.js](realtime/vendor/LICENSE)、[VRM 运行库](realtime/vendor/vrm-LICENSE.txt) | 随包 |
| [独立工作室](realtime/index.html) | `index.html`、`preview.css`、`preview.js`、`stage.js` | 仅预览 |
| [银发模型预览与制作](realtime/silver/README.md) | `silver/` 下的页面、模型、动作和 `source/` 中的制作与验证工具 | 仅开发 |

## 增删依赖

1. 修改桌面入口或其依赖时，同步更新 [RealtimePet.targets](RealtimePet.targets) 的文件清单，保留许可和人物来源。不要用目录通配符。只修改预览时无需调整发布清单。
2. 模型及其贴图已封装在 `partner.js` 中。新增动态加载文件时，需同时登记到清单和 [RealtimePetPackageTests](../../tests/DesktopOrganizer.Tests/Build/RealtimePetPackageTests.cs) 的预期依赖中。测试从桌面页面读取直接引用的脚本。
3. 在项目根目录运行严格构建和专项回归。测试对比实际构建产物，并在临时目录中模拟单文件发布，检查多余开发文件、遗漏许可和模型内容变化。

```powershell
dotnet build DesktopOrganizer.slnx -c Release -warnaserror
dotnet test tests/DesktopOrganizer.Tests/DesktopOrganizer.Tests.csproj -c Release --no-build --filter FullyQualifiedName~RealtimePetPackageTests
```

本地和 CI 发布均会在激活新包之前核对清单及 SHA-256。发布失败时查看暂存目录中的报错路径，保留旧包。可以单独检查一份已有输出，下面的命令只校验桌宠目录，不启动程序。

```powershell
dotnet msbuild DesktopOrganizer.csproj -t:ValidateRealtimePetPackage -p:PublishDir=bin/Release/net10.0-windows
```
