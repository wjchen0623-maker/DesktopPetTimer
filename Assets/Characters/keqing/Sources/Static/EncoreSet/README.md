# 刻晴 · 凝神思索与即刻出发

## 独立候选 · [远眺](KeqingLookout.png)

Qoder CN 以同一张 B 稿为底图，用内置 ImageGen 独立生成一次。抬手遮阳，另一只手在腰侧托表。Qoder 对近白底做透明处理并复查了头花、眼睛高光、腰花和鞋珠。手指略高于表盘下沿，双脚并排向前，肩胯转动幅度较小。留作[三图对照](../../../../../../Art/立绘验收/画风对照.html)，未写入角色清单。

## 本次收录

[唯一编辑底图 B](../KeqingClassicAirStudyB.png) · [凝神思索](KeqingPonder.png) · [即刻出发](KeqingLead.png) · [桌面预览](../../../Previews/EncoreSet.png)

两张立绘分别用内置 imagegen 从 B 原图做局部编辑，保留发束透光、金饰与布料的明暗层次、双侧袜纹和珍珠折领鞋。原图均为 1024 × 1536 RGBA。运行图用无损 PNG 压缩，逐像素比对解码后的 RGBA 与原图一致。

## 动作与定位

- [凝神思索](../../../Portraits/Standard/KeqingPonder.png) · 右手食指托住下巴，眼睑微垂，左掌平托表框。双脚轻微错位，两侧膝盖分开。画面右侧小腿向外顺势展开，鞋面接近正视。
- [即刻出发](../../../Portraits/Standard/KeqingLead.png) · 右掌支撑表框，左手食指指向斜前方，视线随手势移动。前脚承重，后脚提跟点地，发梢靠近画面右边缘。

[角色清单](../../../pet.json)末尾追加两个立绘姿势。屏幕按左、上、宽、高记录像素，头部锚点取眉眼上方。构图以原有双手捧表姿势的有效高度为准，按透明度大于 127 的首末行等比缩放并对齐。

| ID | 画面有效纵向 | 屏幕 | 头部 | 运行图字节 |
| --- | --- | --- | --- | --- |
| keqing-ponder | 11–1514 | 702, 488, 192, 50 | 515, 176 | 1,659,989 |
| keqing-lead | 9–1503 | 140, 505, 192, 50 | 535, 157 | 1,748,748 |

## 离屏核对

在临时目录中以项目源码编译 WPF 检查程序，只加载刻晴角色包。核对六项姿势的默认顺序、ID、图片和缩略图。用实际布局方法 PetAppearance.Arrange 排版，按 300 × 440 和 150 × 220 检查 00:00:00、03:25:00、08:08:08、23:59:59 和 99:59:59。五组读数均能容纳，示例图显示 03:25:00。

100% 时两张立绘的读数字号分别为 10.96 和 11.03 DIP，50% 时约为 5.48 和 5.51 DIP。双手均托住表框下沿，内屏无字、无手指遮挡。出发稿在 100% 预览中右侧发梢距窗口边缘约 6 DIP，指尖与鞋底完整。半尺寸读数较小，实际桌宠交互由集成阶段复核。

## 即刻出发 · 上轮双膝局部精修

[修前与修后对照](../../../Previews/KeqingLeadKnees.png) · 旧稿见提交 `5f6377b`

以提交 `c55f06c` 的《即刻出发》为唯一输入，两轮均使用内置 imagegen 做局部精修。参考 Stan Prokopenko 的[腿部骨骼课](https://www.proko.com/course-lesson/how-to-draw-legs-bone-anatomy-for-artists/)和[小腿结构课](https://www.proko.com/course-lesson/how-to-draw-the-lower-leg-anatomy-for-artists/)，以及[站姿与平衡示例](https://www.clipstudio.net/how-to-draw/archives/156164)，沿髋部、大腿、膝盖、胫骨和鞋面检查迈步方向。

画面左侧是人物右腿，后脚承重。旧稿膝下的外侧轮廓急转，内侧暗线较深。取第二轮的承重侧，放缓轮廓，减少局部深色折痕。画面右侧是人物左腿，前脚朝斜前方迈出。旧稿前膝内侧的凹痕与小腿上缘连在一起。取第一轮的前膝，保留膝头柔和的亮面，沿迈步方向衔接上段小腿。

按原画坐标取两处生成区域，边缘平滑过渡。画面左侧为 x 320–469、y 898–1111，右侧为 x 510–659、y 922–1167。逐像素比对 RGBA，共 33,370 像素有变化，占总画布约 2.12%，区域外差异为零。双鞋最低点仍为 y 1471、1526，表盘、头部锚点与构图沿用原参数。运行图无损压缩后与源图解码像素一致。

用实际 PetAppearance.Arrange 离屏检查 100% 和 50% 两档，五组数字均在屏内，100% 读数字号为 10.86 DIP。对照图使用同一桌面大小和同一腿部原尺寸裁切。双膝在桌面上仍有明暗差异，细部变化在原尺寸下更清楚。

## 即刻出发 · 迈步与收步

[三版全身和腿部对照](../../../Previews/KeqingLeadSteps.png) · [当前桌面预览](../../../Previews/EncoreSet.png)

以提交 `5f6377b` 中的 [即刻出发](KeqingLead.png) 为编辑底图，参照 Patrick Jones 的[站姿重心示范](https://www.proko.com/lesson/how-to-use-contrapposto-in-figure-drawing/)、[重心与支撑](https://www.proko.com/course-lesson/how-to-draw-balanced-poses)和 Larry 的[迈步分解](https://www.awn.com/tooninstitute/lessonplan/walk.htm)。按胸廓与骨盆的位置判断承重，再检查髋、膝、踝和前掌的落点。上轮画面右侧的前腿大腿接近正面，鞋面斜向右，膝下转向显得突然。

- **A · 迈步**　重绘前腿和裙褶，让膝盖随前脚朝指路方向转动。鞋尖向外转得较明显，大腿仍有接近正面的观感。作为对照候选。
- **B · 收步**　重心移到画面右侧的角色左腿，前脚踩实，另一腿向后收，脚跟提起、脚尖点地。首稿双膝遮挡，第二稿提跟幅度偏小。最终从首稿调整后腿髋膝的位置，保留提跟动作，让两膝之间露出间隙。选择此稿接入角色包。

内置 imagegen 重画下半身，按原图坐标接回原有上身，逐像素复核头脸、发束、指路手势和托表区域。新稿的裙褶更聚拢，金纹略亮。画面左侧脚尖最低点在 y 1466，承重脚最低点在 y 1503。空屏与头部锚点沿用旧参数。按原稿有效高度重新计算 framing，WPF 离屏预览 100% 时读数字号为 11.03 DIP，50% 时为 5.51 DIP。五组示例数字均能容纳。运行图和源图的解码像素相同。

## 实际提示词

### 凝神思索

Make a very precise local pose edit to this single user-created transparent character artwork. Preserve the exact original character, head size, face, eyes, hair buns, flowers, hairpin, layered long flowing lavender twin tails, costume, shoes, and the delicate brushwork. Retain the original drawing's crisp fine colored lines, see-through light on the hair strands, warm skin and cool matte silk planes, gold details and softly shaded stockings. Keep her body proportions, elegant slender waist and the same full height on the canvas. Keep the original design, no new accessories, no different lighting, no heavy highlights or softness.
Change the hand gesture to a private calm moment of thought. She is looking quietly downward, slightly to the viewer right with a soft composed closed mouth, chin very slightly dipped. Her gaze is pondering the time, the original pink jewel eyes are open and gently lowered. On the viewer LEFT, her right gloved hand comes up to softly support her chin from below: the near side of her index finger rests along the lower edge of her chin, fingertips together, other fingers curl naturally in and the thumb rests lightly under the chin. Keep her lips and cheeks fully visible. The wrist and relaxed elbow are gracefully bent, with her forearm in front of her body, not an arm folded across the torso. On the viewer RIGHT, her left hand holds up the original clock on an open level palm, supporting the underside with natural fingers. Shift the timer away from the waist towards the viewer RIGHT beside the waist, with center near x=745 y=550. Its horizontal silver and violet gemstone rim, dark plum blank glass and placement strictly face the viewer, level, about 254 pixels wide with an inner screen 202 by 55 pixels. No text, no numbers, no symbols or reflections in the display. Leave the entire dark center clear; fingers touch only the underside. The relaxed upright stance is nearly frontal with a subtly shifted hip over her supporting leg. A natural slight offset of the other relaxed foot, both heels fully on the ground and the knees separated, clean smoothly tapering lower legs down to the original elegant pointed violet pumps with V-folded cuffs and gold pearl diamonds. No extra action. Preserve the graceful figure and quiet refined mood. Keep the exact characteristic asymmetrical gold stocking motifs.
Single full-body transparent PNG, original 1024x1536 canvas, all hair, hairpin, shoes and both hands fully visible. Clean empty alpha between arm, waist, hair and legs. No ground shadow, halo, mist, graphic, lettering, scenery, background or additional element.

### 即刻出发

A precise local pose edit of this single approved character artwork. Keep the exact elegant, petite, long-legged build, adult face, distinctive pink amethyst eyes and violet brows, pale warm complexion, triangular hair buns, gold pin, flower and twin tails flowing in separate, softly translucent tapered locks. Keep the original style and palette, fine tapering colored linework, gentle matte shading, delicate luminous highlights on the cool lavender hair, precise layered ruffles and gold-lined deep plum skirt, fitted waist, creamy panel, dark gloves and gold stocking patterns. Preserve the original brushwork, fabric differences and clean broad color shapes, no added effects or overblown highlights.
Change the pose into a poised, decisive first half-step forward. She confidently invites us to set out, a subtle proud closed smile, alert eyes looking in the direction of movement, chin raised just a little. Her body turns gently toward viewer RIGHT. On the viewer RIGHT, her left arm reaches forward and diagonally out to the right toward the upper-right corner, with a relaxed elbow and the index finger pointing clearly forward in that direction. Keep her hand completely within the image. Use a clear natural gloved pointing gesture with exactly one index finger extended, the three other fingers curled into the palm, and thumb resting naturally over the bent fingers. No raised second finger. The gesture is decisive and graceful. The arm on the viewer LEFT, her right arm, supports the single horizontal clock below chest level, palm up with curved fingers under the frame. Move the original clock to this hand at the viewer LEFT, near x=254 y=550, with a safe left margin. Same size as the original, silver rim with two amethyst gemstones, dark plum completely blank inner screen around 202 by 55 px, flat, horizontal, straight toward the viewer, with no text, numerals, symbols, reflections or marks. No fingers in front of the inner display.
A small brisk, natural step with her right leg (viewer LEFT, gold diamond motif on shin) clearly supporting her center of gravity under her hip and the other leg stepping a little forward on the viewer RIGHT, just a little bent with the knee, ankle and pointed toe facing the direction of the gesture. Slight difference in depth, hips turn a bit as shoulders move, both heeled shoes grounded, the front foot just touching down. Narrow, animated, elegant stride with clearly separated knees and lithe curves from hip through knee to ankle, no crossed legs, wide stride, stiff straight lines, twisted knees or disconnected feet. Keep original purple high heels with their V-fold cuffs, single pearl in gold mounting and tapered toe. Lift the hair and skirt tips very slightly with the movement while preserving their shapes. Exactly one full-length figure isolated on original true transparency, 1024x1536, full figure including fingers and shoes within frame. Empty clear alpha around and between hair locks, arms and legs. No floor, halo, text, mist, shadow, light streaks, backdrop or extra object.
