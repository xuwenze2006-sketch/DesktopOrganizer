# 黑发学习伙伴

人物基于 pixiv Inc. 的 `VRM1_Constraint_Twist_Sample` v1.0.1 制作。原模型版权为 © 2022 pixiv Inc.，授权为 VRM Public License 1.0。派生人物沿用原模型的同一套许可设置，允许修改和再分发。具体用途限制见模型内保存的 `VRMC_vrm.meta`。 [固定版本的原文件](https://raw.githubusercontent.com/pixiv/three-vrm/f0a0e13ebcb7a70230bb1768dcafc8dbe84ad672/packages/three-vrm/examples/models/VRM1_Constraint_Twist_Sample.vrm) · [许可全文](https://vrm.dev/en/licenses/1.0/)

上游 VRM 文件的 SHA-256 为 `12c2b97e95e700783a6a550dc0eee2d7880aeedccef9ae67bc4c5a2f0f2631a2`。

小样保留底模的脸部拓扑、表情和人形骨骼。发束和对应的头发骨骼缩短到肩线，发色改为带冷色高光的自然黑。上衣贴图增加橄榄绿布面、暗红领口、双口袋和门襟。深色长裤沿原服装网格延展到鞋帮，腿部权重随坐姿弯曲。面部贴图沿用原分辨率，身体法线图和缩略图已针对桌面尺寸缩小。

仓库只保存一份人物数据。`partner.js` 封装了 gzip 和 Base64 编码的完整 VRM，可在本目录运行以下命令无损导出，再用支持 VRM 1.0 的工具继续编辑。

```powershell
node -e "global.window=globalThis; require('./partner.js'); require('node:fs').writeFileSync('partner.vrm',require('node:zlib').gunzipSync(Buffer.from(StudyPet3D.avatarGzip,'base64')),{flag:'wx'})"
```
