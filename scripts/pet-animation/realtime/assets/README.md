# 黑发学习伙伴

人物基于 pixiv Inc. 的 `VRM1_Constraint_Twist_Sample` v1.0.1 制作。原模型版权为 © 2022 pixiv Inc.，授权为 VRM Public License 1.0。派生人物沿用原模型的同一套许可设置，允许修改和再分发。具体用途限制见模型内保存的 `VRMC_vrm.meta`。 [固定版本的原文件](https://raw.githubusercontent.com/pixiv/three-vrm/f0a0e13ebcb7a70230bb1768dcafc8dbe84ad672/packages/three-vrm/examples/models/VRM1_Constraint_Twist_Sample.vrm) · [许可全文](https://vrm.dev/en/licenses/1.0/)

上游 VRM 文件的 SHA-256 为 `12c2b97e95e700783a6a550dc0eee2d7880aeedccef9ae67bc4c5a2f0f2631a2`。

当前造型参照原黑发伙伴的正面画稿，沿用自然头身比例。黑褐色短发收在下颌两侧，前额发束沿眉线错开，后颈露出。脸颊和下颌轮廓、眼白、眼线与红棕色虹膜一起调整，眨眼和微笑使用同一套修形。 [原角色动作图](../../../../Assets/Pets/BlackHaired/study-play.png)

橄榄绿外套的翻领绕过后颈，两片红领章贴在领面上。前襟缀有弧面黄铜扣，胸袋有翻盖和同色缝边，袖口用搭扣收住。背部和衣摆有独立的接缝。长裤的侧缝沿裤管延伸，前膝与膝窝的褶皱分别落在正反两面，裤脚垂到深褐色鞋的鞋帮。可以在工作室里切换站立、握书和击掌，查看衣服随姿势弯曲的效果。

仓库只保存一份人物数据。`partner.js` 封装了 gzip 和 Base64 编码的完整 VRM，可在本目录运行以下命令无损导出，再用支持 VRM 1.0 的工具继续编辑。

```powershell
node -e "global.window=globalThis; require('./partner.js'); require('node:fs').writeFileSync('partner.vrm',require('node:zlib').gunzipSync(Buffer.from(StudyPet3D.avatarGzip,'base64')),{flag:'wx'})"
```
