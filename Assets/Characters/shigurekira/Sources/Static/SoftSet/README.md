# 时雨绮罗 · 柔和版静态候选

用内置 imagegen 逐张重绘。以 [A 稿](../ShigureKiraCueFaceStudy.png) 为造型和上色基准，参照[官方图](../../References/official-shanliang-sohu-750.png)微调眼形、脸颊和刘海。

**共用提示词**　透明全身，柔和冷粉肤色，冰蓝眼睛、淡酒红睫线，眼尾放松。银蓝斜刘海内收，画面左侧双发夹、右侧细辫蓝珠。蓝白舞台服、白花、菱形蓝宝石、长短袜保持左右一致。细彩线、轻阴影。短表正对观众，银框水平，深蓝空屏，手指托住下沿，留出完整读数区。

| 原图 | 动作参考与神态 | 空屏抽检范围 x, y, 宽, 高（px） |
|---|---|---|
| [Front](Front.png) | [正面 V9](../ShigureKiraV9/ShigureKiraFrontV9.png) · 并脚捧表，平视浅笑 | 415, 620, 196, 52 |
| [Cue](Cue.png) | A 稿 · 两指倒数，单腿后抬，轻扬嘴角 | 120, 422, 198, 50 |
| [Stage](Stage.png) | [舞台 V9](../ShigureKiraV9/ShigureKiraStageV9.png) · 抚胸欠身，收脚致意 | 564, 584, 198, 52 |
| [Hello](Hello.png) | [挥手 V7](../../../Portraits/Standard/ShigureKiraHelloV7.png) · 亮掌挥手，开口笑 | 447, 531, 226, 52 |
| [Encore](Encore.png) | [侧耳 V7](../../../Portraits/Standard/ShigureKiraEncoreV7.png) · 掌心拢耳，倾身等回应 | 532, 566, 210, 56 |
| [Chibi](Chibi.png) | [Q 版](../../../Portraits/Chibi/ShigureKiraChibiStanding.png) · 眨眼大笑，简化衣饰，沿用彩色轮廓 | 332, 993, 372, 70 |

**自查**　六张均为 1024 × 1536 RGBA PNG，四边最大 Alpha 为 9/255。以上矩形从原图左上角起算，逐像素检查所得最低 Alpha 为 251，RGB 单通道最高为 94。头饰、鞋底完整，手指未进入所列区域。不同姿势的袖扣、珠链和裙纹有细微差异。运行时字号和裁切留待 WPF 接入核对。
