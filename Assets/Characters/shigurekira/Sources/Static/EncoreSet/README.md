# 时雨绮罗 · 星光独唱与谢幕飞吻

## 独立候选 · [指尖比心](KiraHeart.png)

Qoder CN 以同一张 A 稿为底图，用内置 ImageGen 独立生成一次。抬手在脸旁比心，另一只手侧托计时器。Qoder 对近白底做透明处理并复查了发饰、胸花和白靴。比心与飞吻的单腿支撑和后抬脚轮廓相近。留作[三图对照](../../../../../../Art/立绘验收/画风对照.html)，未写入角色清单。

### 指尖局部修订 · Codex

原稿为 Qoder CN 的 `c91bdf6` 版。参照用户圈图和[真人单手比心照片](https://optimaintercambio.com.br/blog/curiosidades/curiosidades-coreia-do-sul)检查手指遮挡。仅以原稿输入 imagegen，去掉食指上方叠出的弧形指尖，让食指斜压在拇指前，两指尖之间留出小凹口，另三指保持收拢。

生成结果在脸和衣料处有变化，因此只用 WPF 按原坐标取回指尖区域，未缩放或变形。[200% 和 400% 局部对照及修订全身](../../../Previews/KiraHeartReview.png)可见重影已消除。以 1024 × 1536 画布左上角为零点，改动限于 x = 685–758、y = 178–227（含端点），共 3,155 个像素的 RGBA 有差异，其中 1,774 个在至少一版中可见。框外逐像素一致。仍为独立候选。

### 食指收细 · Codex

以去除重影后的 `83c746f` 为底稿，用 WPF 放大手部局部交给 imagegen。让食指前段向圆润的指尖自然收细，保留指腹弧度，减淡短甲的高光。等比还原后只取食指前段，在交叉处的实色范围内过渡。

[三版对照](../../../Previews/KiraHeartReview.png)从左至右依次为 Qoder CN 原稿、去重影版、本次修订。200% 浅底和 400% 深底下可见两个指尖和交叠处，未见重复轮廓。300 × 440 DIP 为 WPF 离屏模拟，按同一比例查看时差别很小，指甲细节主要在放大图中可见。

与上版逐像素比较，687 个 RGBA 差异均在 x = 692–720、y = 187–214 内的食指局部，外部含透明通道完全一致。在 x = 706、y = 184–213 这列，Alpha ≥ 128 的纵向覆盖从 19 像素降至 17 像素。未加入角色包。

### 指尖微调候选 D · Codex

[四版对照](../../../Previews/KiraHeartFinalReview.png)依次为 Qoder CN 原稿 A（`c91bdf6`）、去重影版 B（`83c746f`）、[食指收细版 C](KiraHeart.png)（`4bf57ed`）和[本次候选 D](KiraHeartFine.png)。C 原文件保留，D 独立存放，均未加入角色包。

仅用 C 的手部局部调用一次 imagegen，要求食指指甲周围略收窄，抬起指腹下缘，保持圆润末端和交叠位置。用 WPF 将生成局部等比缩回，沿食指前端过渡。对照 C，D 的 403 个差异像素全部位于 x = 692–712、y = 187–210，其余 RGBA 一致。沿用 x = 706、y = 184–213 的测量列，Alpha ≥ 128 的纵向覆盖从 17 像素减至 15 像素。

200% 浅底和 400% 深底下，D 的指腹略细，指尖仍圆，未见多余指尖。300 × 440 DIP 的 WPF 离屏全身对照中，C 和 D 的区别较小。

## 本次收录

两次内置 imagegen 编辑均只传入 [A 稿](../ShigureKiraCueFaceStudy.png)，开启透明背景。复用两张初稿，源图保留生成文件原始字节。[角色清单](../../../pet.json)末尾追加两个立绘选项，原六项的全部字段、顺序与默认项不变。

[WPF 桌面尺寸对照](../../../Previews/EncoreSet.png)按每姿势 300 × 440 DIP 离屏排版。以下坐标从原图左上角量起，按画布宽高归一化写入清单。

| 姿势 | 空屏 x, y, 宽, 高 | 头部 x, y | 100% 字号 | 运行图 |
|---|---|---|---|---|
| [星光独唱](KiraSolo.png) | 119, 421, 198, 52 | 520, 186 | 11.35 DIP | [KiraSolo.png](../../../Portraits/Standard/KiraSolo.png) |
| [谢幕飞吻](KiraKiss.png) | 121, 422, 198, 52 | 529, 198 | 11.23 DIP | [KiraKiss.png](../../../Portraits/Standard/KiraKiss.png) |

## 复核

- 独唱双眼合拢，手指绕住蓝银话筒，网头在嘴边下方。短袜腿承重，白袜腿斜向外放，两靴落地。左侧流苏与白袜小腿距离近。
- 飞吻单眼看向观众，指尖在唇前下方，保留白袜腿支撑与另一脚后抬的姿势。手掌朝向观众，透视下部分手指重叠，桌面尺寸下主要靠眨眼、唇形和掌心辨认动作。
- 两图均保留银蓝发束、绗缝腕口、蓝色宝石和明暗分层。原图及运行图均为 1024 × 1536 RGBA。运行图经 WPF Pbgra32 重编码，体积分别减少 26.95% 和 27.68%，Alpha 逐像素相同，预乘色值最大相差 1/255。
- 依 Alpha ≥ 128 的首末行校准 framing，顶部为 8.80 DIP，鞋底下沿为 433.72 DIP。两块读数区最低 Alpha 均为 252/255，指尖在区外。
- 在内存中用项目的 ReadArchive、Read 和 VerifyImages 读取清单和 8 张立绘。用 Arrange 和 CropPortrait 检查两个新姿势的桌面排版与头像。00:00:00、00:25:00、03:45:12、88:58:58、99:59:59 均能完整容纳。未启动桌宠或测试实际屏幕 DPI。

## 星光独唱 · 实际提示词

```text
Make a careful localized edit of this single transparent 1024×1536 PNG of Shigure Kira. Preserve the original fine brushwork, delicate face and proportions, original highlights through cool silver-blue hair, subtle warm skin against cool shadows, matte navy fabric, crisp white layers and faceted blue gemstones. No repainting unrelated details, no softening or extra gloss. Keep the entire pose of the arm and palm on the LEFT of the picture supporting the blank dark navy horizontal timer with a silver rim and two little diamonds. Keep this timer front facing, level, at its original size or SLIGHTLY wider with 205 by 52 pixels of pure blank dark glass, unobstructed by fingertips. New action: she is absorbed in singing a gentle solo. Replace the V-sign on the RIGHT of the picture by bending that arm in, elbow relaxed down, slender fingers naturally curled around the stem of ONE small elegant blue and silver stage microphone. The silver mesh head of the mic sits just below and slightly to the right of her lips, NOT hiding the mouth. Both eyes gracefully CLOSED, inky fine burgundy lashes following the eyelids, chin lifted just a little, small open singing mouth and an expression of happy concentration. Preserve the bangs, face shape, and blue bead braid.

Set the lifted leg down in a relaxed singer's stance. BOTH white boots grounded on the same stage floor, a little apart. Body weight settles into the short-sock leg at picture RIGHT directly under her hip. The white stocking leg at viewer LEFT eases out a little to the left, with soft knee slightly bent and the whole thigh, kneecap and boot turned together diagonally left in a three-quarter view. Small counter-tilt between shoulders and hips. No marching, no rigid parallel legs, no crossed knees. Keep natural flow through kneecaps, gently tapered shins and stable ankles, subtly offset calf contours, elegant original leg length. Keep the outfit's asymmetry exactly, including the long white stocking, double ankle bands, pouch and tassels on the viewer LEFT leg, and the short navy sock with white padded ankle cuff on viewer RIGHT. Do not mirror. Keep framing from top curl to both boot soles intact with clear margin. One full-length character only, true alpha transparency outside and in the negative spaces between hair strands, arms, fabric and legs; no shadow on ground, no scenery or haze, no lettering, numbers or added effects.
```

## 谢幕飞吻 · 实际提示词

```text
Make a careful localized edit of this single transparent 1024×1536 PNG of Shigure Kira. Preserve the original fine brushwork, delicate face and proportions, original highlights through cool silver-blue hair, subtle warm skin against cool shadows, matte navy fabric, crisp white layers and faceted blue gemstones. No repainting unrelated details, no softening or extra gloss. Keep the entire pose of the arm and palm on the LEFT of the picture supporting the blank dark navy horizontal timer with a silver rim and two little diamonds. Keep this timer front facing, level, at its original size or SLIGHTLY wider with 205 by 52 pixels of pure blank dark glass, unobstructed by fingertips. New action: a playful curtain-call air kiss. Replace the V-sign on viewer RIGHT with a clearly legible blowing-a-kiss gesture. Lower that elbow, fold forearm diagonally toward face, palm up, graceful lightly gathered fingers extending away from just below her lips toward the viewer and slightly toward image left, just after releasing the kiss. Show a sliver of air between fingers and mouth. Anatomically correct relaxed foreshortening with the wrist below the chin and fingers leading. Keep the face unobstructed. ONE eye winks with a curved lash line, the other original bright ice-blue eye meets us. Tiny softly pursed lips, affectionate playful expression, hint of pink at cheeks. No drawn hearts. Slight three-quarter turn through shoulders, a tiny forward inclination and lively tilt of the head toward the gesture. Keep the original poised one-legged dancer balance on her white stocking leg, pelvis above the loaded knee and ankle, with the other short-sock leg softly folded back, heel lifted behind and toe pointed comfortably downward as in the original. Do not stiffen or stretch the legs. Keep the outfit's asymmetry exactly, including the long white stocking, double ankle bands, pouch and tassels on the viewer LEFT leg, and the short navy sock with white padded ankle cuff on viewer RIGHT. Do not mirror. Keep framing from top curl to both boot soles intact with clear margin. One full-length character only, true alpha transparency outside and in the negative spaces between hair strands, arms, fabric and legs; no shadow on ground, no scenery or haze, no lettering, numbers or added effects.
```
