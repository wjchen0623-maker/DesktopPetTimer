# 时雨绮罗 · 招手的全身重心

[上轮与本轮对照](Comparison.png)左为 [LegReview](../LegReview/Hello.png)，右为[本轮常驻候选](Hello.png)。上下两排分别看桌面大小和原图局部。文中左右均按画面。

## 先画动作

[《The Big Book of Drawing》试读](https://www.ullmannmedien.com/wp-content/uploads/2013/02/leseprobe-zeichnen-gb-hfullmann-978-3-8480-0249-8.pdf#page=8)并列比较双足均匀站立和重心偏向一侧的姿态。[Life Drawing Academy](https://lifedrawing.academy/drawing-lessons/how-to-draw-person-step-by-step)从承重腿和方向相反的肩、髋斜线起稿。另看了绮罗的[游戏站姿](../../References/official-default-fullbody-ingame.jpg)和[宣传图](../../References/official-shanliang-sohu-750.png)，观察腿部转面与招手腕部的弧度。

内置 imagegen 先按文字画[着装结构草图](Structure.png)，没有输入旧立绘。头向挥手掌轻倾，左肩抬起，右髋稍高。右腿从髋下收向鞋面，左大腿斜向左下，膝盖顺脚尖方向前送，胫骨向脚踝略回收。前掌和鞋跟有落点，左膝内侧转折偏尖。成稿以草图定构图，按 [A 稿](../ShigureKiraCueFaceStudy.png)绘制五官、发束、蓝白演出服及短表，放柔膝内缘。

## 复看与修订

首张成稿的表盘偏窄，白袜侧多了一圈绗缝靴口。用 imagegen 复修一次，保留屈膝动作，恢复左右不同的靴口，扩大空屏，流苏略向外移。

- 右侧短袜腿的髋、膝与脚面大致上下相接。白袜侧膝盖朝左前方，小腿前缘顺向靴口，膝后转折与腿肚最宽处已经分开。两鞋最低行是 1505 和 1510。正面鞋和侧面鞋的透视不同，这个差值只用于检查悬空感。
- 白袜膝内缘仍有较明显的转折，膝前阴影浅，缩小时弯曲方向主要靠剪影表达。头部偏向手掌的幅度较大，顶端发卷距画布边缘仅约 2 px。旧稿只用于对照，未替换。
- 候选为 1024 × 1536 RGBA。流苏旁 (260,1100) 和腿间 (430,1120) 的 Alpha 均为 0。空屏抽检范围为左上 (648,449)、宽 216、高 52 px，RGB 单通道最高 71，最低 Alpha 为 250。
- [对照](Comparison.png)上排以独立 WPF 离屏模拟 300 × 440 窗口，按可见高度 425 DIP 等比缩放。示例字号由上轮 11.48 变为 11.42 DIP。下排以原像素并列展示第 730–1535 行。未接入桌宠，实际缩放和姿势切换仍待测试。
