# 黑发学习伙伴

人物基于 pixiv Inc. 的 `VRM1_Constraint_Twist_Sample` v1.0.1 制作。原模型版权为 © 2022 pixiv Inc.，授权为 VRM Public License 1.0。派生人物沿用原模型的同一套许可设置，允许修改和再分发。具体用途限制见模型内保存的 `VRMC_vrm.meta`。 [固定版本的原文件](https://raw.githubusercontent.com/pixiv/three-vrm/f0a0e13ebcb7a70230bb1768dcafc8dbe84ad672/packages/three-vrm/examples/models/VRM1_Constraint_Twist_Sample.vrm) · [许可全文](https://vrm.dev/en/licenses/1.0/)

上游 VRM 文件的 SHA-256 为 `12c2b97e95e700783a6a550dc0eee2d7880aeedccef9ae67bc4c5a2f0f2631a2`。

当前造型参照原黑发伙伴的正面画稿，沿用自然头身比例。黑褐色短发收在下颌两侧，前额发束沿眉线错开，后颈露出。脸颊和下颌轮廓、眼白、眼线与红棕色虹膜一起调整，眨眼和微笑使用同一套修形。 [原角色动作图](../../../../Assets/Pets/BlackHaired/study-play.png)

橄榄绿外套的长袖从袖口接到手腕，袖褶随手肘弯曲。翻领上的两块红领章、口袋和纽扣有独立的立体轮廓。长裤延展到鞋帮，与深褐色鞋搭配。人物仍使用原有的人形骨骼和表情，工作室内可试站立、握书和击掌。

仓库只保存一份人物数据。`partner.js` 封装了 gzip 和 Base64 编码的完整 VRM，可在本目录运行以下命令无损导出，再用支持 VRM 1.0 的工具继续编辑。

```powershell
node -e "global.window=globalThis; require('./partner.js'); require('node:fs').writeFileSync('partner.vrm',require('node:zlib').gunzipSync(Buffer.from(StudyPet3D.avatarGzip,'base64')),{flag:'wx'})"
```
