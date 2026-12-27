# 时雨绮罗 · A 稿挥手局部编辑

[原稿 A](../ShigureKiraCueFaceStudy.png) · [Codex 稿](Codex.png) · [Qoder 稿](Qoder.png) · [三栏对照](../../../../../../Art/立绘验收/原稿质感对照/index.html)

两组都只以 A 稿为参考。Qoder CN 在独立会话中调用内置 ImageGen 一次，要求将 V 字手势换成挥手，保留托表动作、抬腿姿势和原稿质感。Qoder 将近白底结果去背后交付透明 PNG。两稿在手腕倾斜角度、袖口和手臂位置上有差异。

## Codex 稿

[候选 Codex.png](Codex.png) 使用内置 imagegen。两次都只传入 [A 原图](../ShigureKiraCueFaceStudy.png)，开启透明背景。第二次从原图重新开始。全身同尺寸并排、脸和衣饰按原像素对照，未保存对照图。

## 取舍与检查

保留第一稿。画面右上方的 V 字改为五指招手，腕根接原袖口。保留了闭口微笑、另一掌托表、白长袜腿支撑与短袜腿后抬的动作。原稿本就单脚承重，这次没有改成双脚站姿。头发的亮面与蓝灰暗面仍可区分，袖套、裙褶和宝石的质感比第二稿清楚。与原图相比，眼尾略深，衣褶边线稍重，手指略直。手外区域也有细微重绘。第二稿深底下有成片雾边，未采用。

候选为 1024 × 1536 RGBA PNG。四边最大 Alpha 为 4/255，手与头发间 (667,180) 的 Alpha 为 0。原图和候选都能容纳以 (120,423) 为左上角的 196 × 48 px 空屏。候选该区最低 Alpha 为 251，RGB 单通道最高值为 67。未接入运行版。

## 第一稿实际提示词

```text
Localized inpainting on the supplied 1024×1536 transparent PNG. One tiny change ONLY: the raised bare hand in the upper RIGHT of the image, above the white quilted wrist cuff. Replace its V / peace sign with a friendly small greeting wave, palm facing us, thumb on the image-left side of this palm, four relaxed fingers gently opening in an irregular fan, middle finger highest, pinky shorter, soft outward flick of the wrist toward image right. Graceful subtle curvature, no rigid spread. Same hand scale, same skin tones, narrow warm contour, palm anchored at the exact same cuff. Keep clear air between the fingers and hair. Work within x=645–798, y=73–232. Do not change the forearm or the cuff.

Preserve absolutely everything else in the input as-is, including the exact original face, playful restrained CLOSED smile, eyes and eyelid shape, cool translucent silver hair strands with their precise fine edges, warm skin against cool shaded planes, restrained matte cloth, crisp faceted jewels, original brush marks. No repainting or smoothing, no gloss or glow. Keep the original body and lively one-leg balance, distinct stockings and boots, palm holding the silver-rimmed blank horizontal navy screen on image left, and every detail of the outfit unchanged. Exact same scale, position, and full frame from hair curl to boot sole. No text or numbers. Return the edited full figure on true transparent background retaining all original alpha cutouts. Do not crop.
```

## 第二稿实际提示词

```text
Please edit the original PNG in place. Uncurl the two folded fingers of the raised V-sign hand at upper right to make a little hello wave. Keep the fingers mostly upright with a slight tilt outward, the middle and ring fingers closer together, the little finger relaxed and visibly shorter, thumb open at the left side of the palm. Five fingers total. Keep the same palm size, wrist insertion, cuff and hand height. Use the original fine warm line and subtle skin shading. No other changes. Preserve all pixels outside this tiny hand including the original light eye accents, soft burgundy eyelashes, delicate closed smile, subtle translucency in the pale hair, matte blue-white outfit, asymmetric legwear, pose and blank dark clock. Do not increase contrast, smooth, sharpen or relight the drawing. Preserve original 1024 x 1536 full figure canvas and transparent alpha including gaps.
```
