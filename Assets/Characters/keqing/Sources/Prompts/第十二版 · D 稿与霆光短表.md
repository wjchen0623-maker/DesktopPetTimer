# 刻晴 · D 稿与霆光紫晶短表

[桌宠窗口预览](../../Previews/KeqingV12Runtime.png)

[第八版 D 原稿](../Static/KeqingV8/KeqingScaleStudyV8.png)与用户选图文件一致。本次按照用户选图确定脸部、姿态和质感，替代[第十一版记录](第十一版 · 叉腰重心和紫晶短表.md)里暂选的 C 稿。[K11B](../Static/KeqingV11/KeqingPoiseV11.png)仅作短表示例。

## 选稿与尺寸

- [正式短表](../Static/KeqingV12/KeqingAkimboV12.png)沿用 D 的右手叉腰、左手托表、两脚落点和偏浅的紫色衣料。原稿表框约 400 像素，定稿约 265 像素。中间读数区与 K11B 同为 196 像素宽，数字正常显示，未将读数画进立绘。
- 第一轮约 210 像素的表框过短。扩大到 288 像素后再将两端内收，恢复透明通道，得到[短表造型参考](../Static/KeqingV12/KeqingClockStudyV12.png)。这份试稿的明暗对比较强，故重新用原始 D 稿作第一张参考图，仅借用第二张的表。重绘后发丝、手指及金饰高光与原稿有轻微差别。
- 最终 1024 × 1536 画布的人物轮廓在纵向 33 至 1503 像素之间。原稿为 34 至 1502。使用同一鞋底基线和等比缩放，窗口内测得两者鞋底相差一个预览像素。原有双手捧表及 Q 版未改。

## 试装记录

使用内置 imagegen 创作透明静态立绘。以 54990d6 的源码副本试装。以下坐标按实际输出重新测量，均相对完整画布归一化。程序实时绘制数字。左侧 dref 仅用于原稿对比，右侧沿用 keqing-standing。各姿势都检查了 00:00:00、23:59:59、99:59:59、08:08:08 和 00:25:00。

```json
[
  {"id":"keqing-dref","style":"立绘","label":"D · 选中原稿","image":"KeqingScaleStudyV8.png","screen":[0.63476563,0.2421875,0.27734375,0.0390625],"head":[0.49804688,0.11523438],"framing":[1.05877773,-0.02581744]},
  {"id":"keqing-standing","style":"立绘","label":"叉腰 · 左手托表","image":"KeqingAkimboV12.png","screen":[0.66894531,0.25325521,0.19140625,0.03320313],"head":[0.49804688,0.11523438],"framing":[1.05733722,-0.02509718]}
]
```

## 绘制提示词

### 最终绘制，第一张为 D 原稿，第二张为短表造型参考

Replace the purple clock ONLY in the first image with the exact purple clock from image two at its existing size x652..915 y374..457. Leave everything else exactly as in the first image. Do not repaint, sharpen or saturate the first portrait, keep its delicately shaded muted lilac fabric and the original soft hair, gentle pale gold embellishments, dark purple gloves, face, stance, shoes and all forms and details from picture one. This is a small local prop replacement to the FIRST drawing only. The second picture is for the proper size and position of the silver and purple clock only. Level, blank dark purple timer screen like second reference. Keep the same full-body figure with complete hair and shoes on completely transparent background, same layout 1024x1536. No glass reflection, lettering, streaks or ground.

### 短表造型参考的试验过程 · 初次收短

EXTREMELY LOCAL PROP EDIT TO IMAGE ONE. The requested portrait is precisely the FIRST transparent illustration with the exact face, stance and proportions of the first. Replace ONLY the long purple timer lying on her palm with the smaller clock from the SECOND image. Image 2 is solely a reference for the little clock on the right. Do not take pose, face, hands, colors, clothing, legs, feet or hair from it. Keep every part of image ONE unchanged except the old long rectangular purple device above the gloved palm at the right and what its ends previously obscured.
On the 1024x1536 full-body image, take the long silver and purple clock that currently stretches from x594 to x990 near y400, and shorten to x673 to x927 wide (approximately 253 pixels TOTAL including both gems = 64 percent of the old width). The new clock is as wide as her head including side hair but excluding twin tails. It is exactly centered on the middle of her same upturned palm, center (800,410), its bottom edge still rests on that palm y450. Compact horizontal elegant silver bevel, amethyst crystal diamond at each end and a thin dark purple rim. Keep at least 200 pixels by 58 pixels of completely BLANK, deep purple glass inside, front facing, horizontal, no text, no glare, no numerals or marks. Restore a glimpse of sleeve, hair and transparency behind shortened ends as appropriate. Do not move or change her hand.
Absolute fidelity to IMAGE ONE: tiny closed smile, bright pink eyes, angle of chin and hair strands, upright pose, hand on waist, flower at waist, fabric details and cool lighting, horizontal skirt, golden patterns on the same legs, exact knee angle, BOTH feet planted near x440 and x650. Do not change her silhouette or weight distribution whatsoever. Return ONE complete uncut head-to-toe static figure, same canvas 1024 by 1536, absolutely transparent surround with no aura, no shadow on the floor and no background. No writing or extras.

### 放宽显示面

Edit only the little dark purple clock resting on the open palm at upper right of IMAGE 1. Make that clock 22 percent WIDER than it is now and just slightly taller, while retaining the polished amethyst style and resting the bottom edge on the very same gloved palm in exactly the same location. The new clock must exactly match the size and proportions of the clock in the second picture, x670 to x930 at 1024px width. Match the width of her head including side hair. Clean horizontal front facing dark violet blank screen located between two small purple diamonds with nothing inside, no text. Copy the entire rest of IMAGE 1 identically, especially the first girl's exact face and smile, expression, head size, hair, clothing, hand on hip, stance, length of legs, knees and feet and the exact placement of her shoes. Keep the first portrait unchanged except for slightly enlarging the clock. Whole single figure on transparent 1024x1536, clear everywhere surrounding her, no lettering anywhere.

### 收回端饰

Precise small cleanup of image one. Shorten the existing purple timer very slightly by 12 percent while keeping its thickness. It is 288px wide. Make it 254px wide by bringing each of the ends in by ONLY 17 pixels. The new timer starts near x665 JUST a little after the sleeve ends and ends at x920 a finger's length after the rightmost fingertips. Keep it centered at x792. Make the same scale of clock as image TWO. Amethyst angular diamond end gems. Perfect solid dark purple horizontal rectangular blank display, approximately 206px wide, no text. Preserve contact with the gloved palm. Do not redraw any part of the character design, face, costume, hair, knees, legs, feet or pose from the FIRST image. Return the same portrait as image one with only a slightly narrower clock, the full figure within the same 1024x1536 transparent canvas. No ground, shadow or other elements.

### 清除背景残留

Extract the EXACT single character in this image with her timer as a clean TRANSPARENT PNG. Remove every last bit of the soft purple and black background completely. No glow, no shadows, no translucent haze. All pixels outside her silhouette including all negative spaces between her hair locks, between her legs and around the clock must have zero alpha, transparent. Preserve the original foreground, including the silver amethyst timer on her palm exactly as it is, both boots and all hair tips. No new details. Do not change the illustration. Exactly the original framing, uncut 1024x1536 full length, blank clock and same pose and face.
