# 刻晴 · 五姿势选稿

[桌面横排预览](../../../Previews/SelectedSet.png) · [角色清单](../../../pet.json) · [选图编号](../../../../../../Art/立绘验收/阶段选图/catalog.js)

## 默认站姿

以 [K63 站姿草稿](../KeqingStanceStudy-rough.png) 右侧人物为主参考，[K25 轻透试稿 B](../KeqingClassicAirStudyB.png) 提供短表、双手动作和衣料质感。内置 imagegen 一次生成[双手捧表立绘](KeqingStancePair.png)，保留原始透明通道。画面左腿支撑，右膝微屈，右脚向外轻转。两鞋在内踝处靠近，肩线与裙摆反向倾斜。左鞋最低点低于右鞋 19 像素，草稿的约 16 像素按有效高度等比换算后也约为 19 像素。新稿保留了草稿的落脚关系，发束和服饰按 K25 的完成度细化。

## 角色包

按清单顺序列出原图及运行图。五张均为 1024 × 1536 RGBA，运行图与对应原图解码后的像素逐一相同。K12 与 K15 沿用已有运行图，K22 与 K21 直接无损压缩原图。聊天贴图用 K21 的抬手动作表示问候，K63 的微笑表示开心。

| 编号 | 原图 | 运行图 | 姿势 ID |
| --- | --- | --- | --- |
| K63 | [自然站姿 · 双手捧表](KeqingStancePair.png) | [KeqingStancePair.png](../../../Portraits/Standard/KeqingStancePair.png) | keqing-paired |
| K12 | [霓裾翩跹](../SoftSet/Opulent.png) | [KeqingOpulentSoft.png](../../../Portraits/Standard/KeqingOpulentSoft.png) | keqing-opulent-pair |
| K22 | [叉腰看表](../MaterialStudy/Codex.png) | [KeqingAkimboWatch.png](../../../Portraits/Standard/KeqingAkimboWatch.png) | keqing-standing |
| K15 | [凝神思索](../EncoreSet/KeqingPonder.png) | [KeqingPonder.png](../../../Portraits/Standard/KeqingPonder.png) | keqing-ponder |
| K21 | [远眺](../EncoreSet/KeqingLookout.png) | [KeqingLookout.png](../../../Portraits/Standard/KeqingLookout.png) | keqing-lookout |

## 显示核验

坐标以左上角为原点，按 Alpha 大于 127 的像素测量有效高度与左右鞋最低点。表盘记录左、上、宽、高，头部锚点取眉眼上方。五张图的四角、双腿间隙透明，画布外缘 Alpha 最大为 1，表盘内屏 Alpha 最低为 252。手指和表框均避开数字区域。

| 编号 | 有效纵向 | 鞋底 y 左、右 | 内屏 | 头部 | 100% 字号 | 50% 字号 |
| --- | --- | --- | --- | --- | --- | --- |
| K63 | 15–1520 | 1520, 1501 | 415, 562, 190, 49 | 519, 166 | 10.78 | 5.39 |
| K12 | 34–1515 | 1513, 1515 | 417, 575, 188, 51 | 514, 164 | 10.89 | 5.45 |
| K22 | 9–1515 | 1515, 1515 | 671, 321, 165, 48 | 530, 162 | 9.40 | 4.70 |
| K15 | 11–1514 | 1514, 1509 | 702, 488, 192, 50 | 515, 176 | 10.96 | 5.48 |
| K21 | 5–1510 | 1509, 1510 | 576, 540, 184, 43 | 511, 151 | 9.46 | 4.73 |

在隔离目录编译项目源码，用 PetAppearance.Arrange 以 300 × 440 和 150 × 220 两档离屏渲染。五张图在两档下均通过轮廓、锚点和五组读数检查（00:00:00、03:25:00、08:08:08、23:59:59、99:59:59）。字号单位为 DIP。K22 与 K21 的屏幕较窄或较矮，半尺寸下读数较小。用 ChatStickerLibrary 加载两枚贴图，确认 hello 与 happy 各自指向入选立绘。预览图采用 100% 布局和 03:25:00 示例。

## K63 实际提示词

Create ONE standalone transparent full-length character portrait by carefully finishing only the RIGHT-HAND figure of the first reference image, the two-pose sheet. The second image is only a rendering and prop reference, supplying the jewelry finish, fine crisp linework, translucent lavender hair highlights and the exact clock held between two gloved hands. Keep the FIRST image's RIGHT figure as the strict pose and silhouette master. The face, hair shape, gentle self-assured smile, eye direction, head-to-body ratio, shoulder tilt, torso, waist, hip tilt, drape of skirt, knees, feet and their precise placements are from the sketch on the RIGHT. Draw the final single figure at the same eye level, upright, calm with a light weight shift, no wind. No other character, no sketch sheet. The only change of action is to bring her forearms forward to hold the clock.

**The pose is essential.** Reproduce the full original right-hand silhouette from the sketch as exactly as possible. Study the right figure's subtle S curve: her head nearly upright, eyes directly toward us; the viewer-left shoulder is slightly higher than the viewer-right one, the centered waist is slightly to viewer-right of the support foot. The left side of the skirt as seen by us is visibly higher than the right side. The supporting leg on our LEFT with gold diamonds on her shin runs almost vertically from the raised hip through the knee down to its ankle, its shoe faces forward, planted. The other leg on our RIGHT with its gold thigh design has a slightly relaxed knee farther out to the right, its calf comes gently back inward. That foot rests lightly just beside the supporting foot, heel down. Like the first reference RIGHT figure, the two shoes are close, almost touching at the inner ankles, without crossing. The viewer-right shoe is seen at a slight angle pointing diagonally right, its toe is just a bit higher in the picture than the left shoe's toe. Respect the small horizontal and vertical offsets of the two shoes EXACTLY, including the same heel and ankle locations. Preserve that delicate, asymmetrical relaxed standing pose, never replace it with the wide, parallel, centered stance of the second reference. The legs, feet, hem and pelvis of the right sketch must remain unchanged. Do not widen the stance, straighten the relaxed knee, raise a heel or shift either foot.

**Hand and prop edit.** Raise only the forearms of this right-hand sketch figure. Keep shoulders relaxed, elbows close, gloved palms gently cradling a single compact horizontal clock at her waist, a little below the white flower brooch, as in reference two. Show the two separate dark purple gloved hands naturally supporting both sides from beneath, fingers curved under the lower rim, no finger obscuring or entering the screen. The wrist angles should be natural with the subtle shoulder tilt. Copy the short violet jeweled timer from the second image: silver rim, a small amethyst diamond on each end, a horizontal deep plum empty rectangular inset, straight on to the viewer. Keep the inset screen about 200 pixels wide by 54 pixels high on a 1024-wide canvas. Completely blank, no digits or symbols. Keep the same fine original delicate face, slim silhouette, long clean twin tails flowing down either side of her head in soft vertical curves that end near her elbows, light translucent strands, folded purple and gold trim, white ruffled underskirt, dark tights, small pearl and gold buckles on purple pumps. Render with fully finished soft layered anime color and precisely refined delicate lines, the material rendering and vivid purple palette of the second reference, but keep the first reference's hair, relaxed stance, shoulder tilt, narrow silhouette and proportions.

Output ONE full-body figure, exactly 1024 by 1536, head and both shoes completely visible with breathing space. Center the right-hand sketch figure in the new vertical canvas using a single uniform scale, no stretching. Keep the entire visible figure about 1500 pixels tall. True transparent PNG, alpha fully open around the silhouette, between arms and waist, between legs, in gaps between loose hair strands. No paper texture, no background, no glow, no floor or ground line, no text, no shadow, no second figure, no border or decoration.
