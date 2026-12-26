# 时雨绮罗 V8B · 短表与读数

**优先推荐 V8B 作为后续候选。** 在 300 × 440 的窗口中，V8B 能看清手势和表，字号较 V7 增加约 25.3%，较 V8 增加约 22.1%。如果优先考虑表框小巧，V8 更合适。V7 仍是正式立绘。

[窗口对照](../../Previews/ShigureKiraV8BRuntime.png) · [托表和空屏细节](../../Previews/ShigureKiraV8BHands.png) · [V8B 透明图](../Static/ShigureKiraV8/ShigureKiraHelloV8BCandidate.png) · [V8 输入图](../Static/ShigureKiraV8/ShigureKiraHelloV8Candidate.png) · [V8 验稿方法和画师资料](第八版 · 挥手和短表接触试稿.md)

## 三稿同条件对照

基于 a79b4c5 的隔离源码副本、测试用偏好和 WPF PetWindow。V7 使用原有立绘及配置，V8 和 V8B 在内存中传给 PetAppearance.ArrangeImage，均使用 280 × 420 的布局区域、10 的边距和同一套实时文字设置。上排深底每窗 300 × 440，浅底半尺寸每窗按 150 × 220 导出，环境实际窗口宽取整至 150.4 DIP。读数以 00:25:00 为例。手部图上排为原图 1:1 细节，青框标记可用像素，下排为 100% 窗口实际大小的截取。PNG 原图为空屏。

| 稿件 | 安全区 x、y、宽、高（原像素） | 100% 内屏（DIP） | 100% 字号 | 50% 字号 |
| --- | --- | --- | ---: | ---: |
| V7 | 507, 520, 158, 47 | 44.27 × 13.17 | 8.94 | 4.47 |
| V8 | 505, 520, 162, 47 | 45.45 × 13.19 | 9.18 | 4.59 |
| V8B | 474, 517, 198, 54 | 55.47 × 15.13 | 11.21 | 5.60 |

V8B 空屏为 1024 × 1536 画布的 x = 474…671、y = 517…570，首尾均计入。区域内 RGB 通道最大值 65，Alpha 最低 252。向外各扩 1 像素，通道最大值仍为 66。沿用 V8 中心会把文字区推向右侧蓝晶。建议保留以下在内存中测试的参数。

```json
{
  "screen": [
    0.462890625,
    0.3365885416666667,
    0.193359375,
    0.03515625
  ],
  "framing": [
    1.0245785855541953,
    -0.004382082430862916
  ],
  "head": [
    0.515625,
    0.12044270833333333
  ]
}
```

## 取舍和局限

- 表框中心随玻璃向画面左侧偏移。与 V8 相比，实际安全区向左延伸 31 像素、向右延伸 5 像素，中心由 x = 586 移至 573，约合窗口中的 3.6 DIP。总宽达标，两端扩展不对称。左端贴近腰侧，右端仍在手臂轮廓内。指腹挡住下沿，拇指靠近右下角，读数区没有手指或亮边。窄暗部尚可继续细化。
- V8B 保留 V8 的笑容、发型、挥手和站姿。用原图 y = 340、x = 359…396 核对，手和发束间的 Alpha 最大值为 3。两靴最低行分别为 1520 与 1486，和 V8 各相差 1 与 0 像素。两脚的透视关系仍待人工复核。图像编辑会带来发丝、明暗和衣纹的微小变化，未做到表框以外像素完全不变。
- 100% 和 50% 各以 00:00:00、23:59:59、99:59:59、08:08:08、00:25:00 检查，三稿的文字测量都未超出可用区。半尺寸的字仍小。尚未在真实用户桌面、其他 DPI、提醒特效或角色包导入场景测试。无正式配置和程序改动。
- 内置 imagegen 只用 V8 作为参考进行了这一次编辑。V8B 文件 SHA-256 为 `e8019b6a44ed705cefa4e23c8868ce5388243d1434bac699a53539bd54c2da5d`。

## 本次提示词

```text
Precise LOCAL PROP EDIT. Preserve this exact finished transparent character illustration unchanged outside the little silver timer and the fingers directly underneath it. The ONE correction is to make the navy glass display on the timer about 22% WIDER and slightly taller for legible digits later. Do NOT draw text, digits, markings, glare or reflections. Keep screen perfectly horizontal, axis aligned and solid unmarked dark navy.
Same 1024x1536 canvas. The old outer ends x484 and x687 at chest level y542 extend about 18 to 20 pixels each to x465 and x706, no more. The entire compact device should still fit within the combined silhouette of torso and upper arms. Leave its center x586 fixed. Expand the uninterrupted DARK NAVY GLASS so it runs from about x483 to x689 and y512 to y574. Preserve a full clear rectangular area at least 198px wide x54px high in the middle. Achieve this with a very THIN crisp polished silver metallic outer frame (4px border, gently rounded corners, almost square), and much smaller matching sapphire diamond end rivets centered on the left and right outer edges, staying OUT of the display. The dark inner screen is a little wider than her face across both cheeks. A compact handheld timer, not a wide banner. Keep the bottom edge touching the existing supporting palm at y580. Show a little case thickness. Fingers curl naturally around the bottom silver edge, overlap only the rim with a fine occlusion shadow, steady support beneath its center. Maintain existing wrist position and graceful finger action. Absolutely NO fingers on the dark glass.
All else stays IDENTICAL pixel-for-pixel to the provided picture. Preserve her exact eyes, expression, silver hair, hair outline, costume details and colors, waving right hand in the air with an open space next to the hair, torso, leg stance and length, both shoe positions and foot directions. Keep the exact source framing including the hair curl and both complete boots. Return one full length figure on a fully transparent background. No floor, halo, shadow, backdrop, text, letters or numbers.
```
