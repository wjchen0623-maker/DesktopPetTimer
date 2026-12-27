# 刻晴 · 凝神思索与即刻出发

## 独立候选 · [远眺](KeqingLookout.png)

Qoder CN 以同一张 B 稿为底图，用内置 ImageGen 独立生成一次。抬手遮阳，另一只手在腰侧托表。Qoder 对近白底做透明处理并复查了头花、眼睛高光、腰花和鞋珠。手指略高于表盘下沿，双脚并排向前，肩胯转动幅度较小。留作[三图对照](../../../../../../Art/立绘验收/画风对照.html)，未写入角色清单。

## 本次收录

[唯一编辑底图 B](../KeqingClassicAirStudyB.png) · [凝神思索](KeqingPonder.png) · [即刻出发](KeqingLead.png) · [桌面预览](../../../Previews/EncoreSet.png)

两张立绘分别用内置 imagegen 从 B 原图做局部编辑，保留发束透光、金饰与布料的明暗层次、双侧袜纹和珍珠折领鞋。原图均为 1024 × 1536 RGBA。运行图用无损 PNG 压缩，逐像素比对解码后的 RGBA 与原图一致。

## 动作与定位

- [凝神思索](../../../Portraits/Standard/KeqingPonder.png) · 右手食指托住下巴，眼睑微垂，左掌平托表框。双脚轻微错位，两侧膝盖分开。画面右侧小腿向外顺势展开，鞋面接近正视。
- [即刻出发](../../../Portraits/Standard/KeqingLead.png) · 右掌支撑表框，左手食指指向斜前方，视线随手势移动。前脚斜向迈出，后脚支撑身体。步幅比思索稿大，发梢靠近画面右边缘。

[角色清单](../../../pet.json)末尾追加两个立绘姿势。屏幕按左、上、宽、高记录像素，头部锚点取眉眼上方。构图以原有双手捧表姿势的有效高度为准，按透明度大于 127 的首末行等比缩放并对齐。

| ID | 画面有效纵向 | 屏幕 | 头部 | 运行图字节 |
| --- | --- | --- | --- | --- |
| keqing-ponder | 11–1514 | 702, 488, 192, 50 | 515, 176 | 1,659,989 |
| keqing-lead | 9–1526 | 140, 505, 192, 50 | 535, 157 | 1,730,293 |

## 离屏核对

在临时目录中以项目源码编译 WPF 检查程序，只加载刻晴角色包。核对六项姿势的默认顺序、ID、图片和缩略图。用实际布局方法 PetAppearance.Arrange 排版，按 300 × 440 和 150 × 220 检查 00:00:00、03:25:00、08:08:08、23:59:59 和 99:59:59。五组读数均能容纳，示例图显示 03:25:00。

100% 时两张立绘的读数字号分别为 10.96 和 10.86 DIP，50% 时约为 5.48 和 5.43 DIP。双手均托住表框下沿，内屏无字、无手指遮挡。出发稿在 100% 预览中右侧发梢距窗口边缘约 9 DIP，指尖与鞋底完整。半尺寸读数较小，实际桌宠交互由集成阶段复核。

## 实际提示词

### 凝神思索

Make a very precise local pose edit to this single user-created transparent character artwork. Preserve the exact original character, head size, face, eyes, hair buns, flowers, hairpin, layered long flowing lavender twin tails, costume, shoes, and the delicate brushwork. Retain the original drawing's crisp fine colored lines, see-through light on the hair strands, warm skin and cool matte silk planes, gold details and softly shaded stockings. Keep her body proportions, elegant slender waist and the same full height on the canvas. Keep the original design, no new accessories, no different lighting, no heavy highlights or softness.
Change the hand gesture to a private calm moment of thought. She is looking quietly downward, slightly to the viewer right with a soft composed closed mouth, chin very slightly dipped. Her gaze is pondering the time, the original pink jewel eyes are open and gently lowered. On the viewer LEFT, her right gloved hand comes up to softly support her chin from below: the near side of her index finger rests along the lower edge of her chin, fingertips together, other fingers curl naturally in and the thumb rests lightly under the chin. Keep her lips and cheeks fully visible. The wrist and relaxed elbow are gracefully bent, with her forearm in front of her body, not an arm folded across the torso. On the viewer RIGHT, her left hand holds up the original clock on an open level palm, supporting the underside with natural fingers. Shift the timer away from the waist towards the viewer RIGHT beside the waist, with center near x=745 y=550. Its horizontal silver and violet gemstone rim, dark plum blank glass and placement strictly face the viewer, level, about 254 pixels wide with an inner screen 202 by 55 pixels. No text, no numbers, no symbols or reflections in the display. Leave the entire dark center clear; fingers touch only the underside. The relaxed upright stance is nearly frontal with a subtly shifted hip over her supporting leg. A natural slight offset of the other relaxed foot, both heels fully on the ground and the knees separated, clean smoothly tapering lower legs down to the original elegant pointed violet pumps with V-folded cuffs and gold pearl diamonds. No extra action. Preserve the graceful figure and quiet refined mood. Keep the exact characteristic asymmetrical gold stocking motifs.
Single full-body transparent PNG, original 1024x1536 canvas, all hair, hairpin, shoes and both hands fully visible. Clean empty alpha between arm, waist, hair and legs. No ground shadow, halo, mist, graphic, lettering, scenery, background or additional element.

### 即刻出发

A precise local pose edit of this single approved character artwork. Keep the exact elegant, petite, long-legged build, adult face, distinctive pink amethyst eyes and violet brows, pale warm complexion, triangular hair buns, gold pin, flower and twin tails flowing in separate, softly translucent tapered locks. Keep the original style and palette, fine tapering colored linework, gentle matte shading, delicate luminous highlights on the cool lavender hair, precise layered ruffles and gold-lined deep plum skirt, fitted waist, creamy panel, dark gloves and gold stocking patterns. Preserve the original brushwork, fabric differences and clean broad color shapes, no added effects or overblown highlights.
Change the pose into a poised, decisive first half-step forward. She confidently invites us to set out, a subtle proud closed smile, alert eyes looking in the direction of movement, chin raised just a little. Her body turns gently toward viewer RIGHT. On the viewer RIGHT, her left arm reaches forward and diagonally out to the right toward the upper-right corner, with a relaxed elbow and the index finger pointing clearly forward in that direction. Keep her hand completely within the image. Use a clear natural gloved pointing gesture with exactly one index finger extended, the three other fingers curled into the palm, and thumb resting naturally over the bent fingers. No raised second finger. The gesture is decisive and graceful. The arm on the viewer LEFT, her right arm, supports the single horizontal clock below chest level, palm up with curved fingers under the frame. Move the original clock to this hand at the viewer LEFT, near x=254 y=550, with a safe left margin. Same size as the original, silver rim with two amethyst gemstones, dark plum completely blank inner screen around 202 by 55 px, flat, horizontal, straight toward the viewer, with no text, numerals, symbols, reflections or marks. No fingers in front of the inner display.
A small brisk, natural step with her right leg (viewer LEFT, gold diamond motif on shin) clearly supporting her center of gravity under her hip and the other leg stepping a little forward on the viewer RIGHT, just a little bent with the knee, ankle and pointed toe facing the direction of the gesture. Slight difference in depth, hips turn a bit as shoulders move, both heeled shoes grounded, the front foot just touching down. Narrow, animated, elegant stride with clearly separated knees and lithe curves from hip through knee to ankle, no crossed legs, wide stride, stiff straight lines, twisted knees or disconnected feet. Keep original purple high heels with their V-fold cuffs, single pearl in gold mounting and tapered toe. Lift the hair and skirt tips very slightly with the movement while preserving their shapes. Exactly one full-length figure isolated on original true transparency, 1024x1536, full figure including fingers and shoes within frame. Empty clear alpha around and between hair locks, arms and legs. No floor, halo, text, mist, shadow, light streaks, backdrop or extra object.
