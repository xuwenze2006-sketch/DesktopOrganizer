# 黑发学习伙伴

人物基于 pixiv Inc. 的 `VRM1_Constraint_Twist_Sample` v1.0.1 制作。原模型版权为 © 2022 pixiv Inc.，授权为 VRM Public License 1.0。派生人物沿用原模型的同一套许可设置，允许修改和再分发。具体用途限制见模型内保存的 `VRMC_vrm.meta`。 [固定版本的原文件](https://raw.githubusercontent.com/pixiv/three-vrm/f0a0e13ebcb7a70230bb1768dcafc8dbe84ad672/packages/three-vrm/examples/models/VRM1_Constraint_Twist_Sample.vrm) · [许可全文](https://vrm.dev/en/licenses/1.0/)

上游 VRM 文件的 SHA-256 为 `12c2b97e95e700783a6a550dc0eee2d7880aeedccef9ae67bc4c5a2f0f2631a2`。

当前造型参照原黑发伙伴的正面画稿，沿用自然头身比例。黑褐色短发收在下颌两侧，前额发束沿眉线错开，后颈露出。脸颊和下颌轮廓、眼白、眼线与红棕色虹膜一起调整，眨眼和微笑使用同一套修形。 [原角色动作图](../../../../Assets/Pets/BlackHaired/study-play.png)

模型的大腿与小腿接近等长，鞋头从裤脚下露出。前臂、手掌和手指的长度已同步调整到骨骼和外形上。工作室按模型的肩宽与臂长确定站距、垂手的位置和击掌时的抬手幅度。

上衣和军帽参照邓小平在 1981 年 9 月检阅华北军事演习时穿戴的实物。上衣按照片做成直身剪裁，正面有四颗可见的深色明扣、上下两排袋盖和平袖口。军帽采用软帽冠和短帽檐，前方缀五角星。实物照片为黑白，浅绿色衣帽、红领章和红五星取自报道的文字说明。军裤和鞋按桌宠身形与动作搭配。工作室中的「佩戴军帽」可切换戴帽和露出原发型两种造型。[人民网·邓小平纪念网的上衣与军帽实物照片](https://cpc.people.com.cn/n1/2016/0405/c69113-28251084.html)

仓库只保存一份人物数据。`partner.js` 封装了 gzip 和 Base64 编码的完整 VRM，可在本目录运行以下命令无损导出，再用支持 VRM 1.0 的工具继续编辑。

```powershell
node -e "global.window=globalThis; require('./partner.js'); require('node:fs').writeFileSync('partner.vrm',require('node:zlib').gunzipSync(Buffer.from(StudyPet3D.avatarGzip,'base64')),{flag:'wx'})"
```
