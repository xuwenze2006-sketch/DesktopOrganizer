# 银发伙伴 · 头部预览

用 Edge 或 Chrome 打开 [三维展示台](index.html)。页面离线读取同目录的 `avatar.js` 和上级目录的 `avatar-loader.js`、`vendor/`，无需启动桌面整理。移动网页时保留这几个文件的相对位置。桌面整理继续使用原来的黑发伙伴。

默认使用概念图中的轻歪头姿势。点「轻歪头」可切回端正站姿，方便检查五官是否对称。拖动旋转，滚轮缩放。画面获得键盘焦点后，也可用方向键转动、加减键缩放、Home 键回正。「保存画面」导出当前视角的透明 PNG。右侧小图使用固定镜头模拟桌面大小，跟随姿势、表情和光照。

这一阶段只评审头部。全身采用约 4.5 头身的站立样模，头高从下巴量到颅顶，发束和呆毛另算。衣服与四肢用于观察比例，暂时用单关节绑定。没有接入桌宠动作、聊天或日程。

## 模型源文件

- `source/head.py` 定义面部轮廓、眉眼、嘴和表情。`PROFILE` 控制下巴到面颊的宽度，`skin` 在耳侧提起下颌。`wing` 沿眼睑切线延伸，控制眼尾和睫毛的走向。眼白和虹膜沿同一条眼睑曲线着色，明暗按自然睁眼时的形状绘制。眼内高光随虹膜缩放，闭眼时一同收起。`mouth_edges` 同时控制唇部起伏、口形和下唇高光。微笑时面颊随之抬起，眨眼保持口形不变。
- `source/hair.py` 用发束控制点描述发型，含独立的金色发夹。`FRINGE` 中的七束刘海使用薄弧截面，在眉眼前分层收尖。每束头发的 U 坐标环绕截面，V 坐标从发根延伸到发梢。
- `source/sculpt.py` 将头部的毫米坐标转换为米。原点位于下巴高度，正面朝 +Z。构建时计算发束和皮肤间的环境遮蔽，并按刘海与面部的距离调整投影边缘的柔和程度，将结果写入模型顶点色。投影会随头部转动，切换灯光时不会改变方向。
- `source/body.py` 提供站立样模和骨架。`source/vrm.py` 负责编码 VRM 1.0 网格、材质、骨架和表情。

在仓库根目录用安装了 NumPy 的 Python 运行以下命令。第一行校验模型与生成器一致，并检查脸部网格有无翻折、眼尾收尖与转折、眼部明暗、高光跟随、闭眼、唇部高光位置和表情绑定。最后一行会更新 `avatar.js` 并额外写出可导入 Blender 的 VRM。省略输出路径即可只更新展示台。

```powershell
python -B scripts/pet-animation/realtime/silver/source/verify.py
New-Item -ItemType Directory -Force artifacts/silver-review
python -B scripts/pet-animation/realtime/silver/source/build.py artifacts/silver-review/silver.vrm
```

当前建模环境为 Python 3.14 和 NumPy 2.4。离线包使用 gzip 和 Base64 封装同一份 VRM。展示台启用了 MToon 顶点色，并在 `viewer.js` 中沿发束添加深浅笔触、断续高光和随视角变化的轮廓光。正面透过薄刘海隐约可见的眉尾会在转向侧面时淡出。导出的 VRM 保留发束、UV 和顶点色，其他查看器不会自动加载展示台的着色代码，忽略顶点色时头发与皮肤可能偏白。以展示台为配色参照。
