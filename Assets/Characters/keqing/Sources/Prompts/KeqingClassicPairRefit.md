# 刻晴 · 原装双手捧表比例重绘

[透明立绘](../Static/KeqingPairRefit/KeqingClassicPairRefit.png) · [姿态坐标](../Static/KeqingPairRefit/KeqingClassicPairRefit.pose.json) · [前后对照](../../Previews/KeqingClassicPairRefitReview.png)

以[原装双手捧表](../Static/KeqingPairs/KeqingClassicPair.png)为底稿，参考[正面站姿左图](../Static/KeqingStanceStudy.png)和[游戏实机截图](https://www.famitsu.com/news/202010/03207077.html)校正腿长及站距。原装服饰参考[全身图](../References/KeqingOfficialFullBody.jpg)。参考[小腿结构示范](https://www.proko.com/course-lesson/how-to-draw-the-lower-leg-anatomy-for-artists/)处理膝下向外的弧线和脚踝收束。

第一轮重画裙褶和腿部，下摆白色褶边从约 y 820 提到 y 760，露出更多大腿。第二轮修复右侧多出的斜袜口，恢复一体连裤袜。第三轮补回小腿与踝部的体积，保留两侧金纹、深靛紫折领鞋和珍珠鞋饰。两只鞋底都在 y 1488，轮廓上缘为 y 12。

## 比例检查

采用 1024 × 1536 的 imagegen 透明 PNG。以下均为原图像素，按画面左侧、右侧顺序记录。用透明度大于 127 的连续像素测量，沿两侧腿部中心分别取横截面。膝部取 y 985–1070 的最窄处，小腿取 y 1100–1200 的最宽处，踝部取 y 1280–1340 的最窄处。横截面最窄处可与膝盖的明暗中心有几像素差别。

| 版本 | 膝部最窄 | 小腿最宽 | 踝部最窄 |
| --- | --- | --- | --- |
| 旧稿 | 80 / 80 | 98 / 97 | 47 / 46 |
| 重绘 | 62 / 62 | 79 / 77 | 36 / 36 |

## 试装

表盘内屏取 (414, 572, 192, 50)，头部锚点为 (510, 176)。将有效轮廓的顶端和鞋底对齐到 V12 的站姿高度，按高度等比缩放。姿态文件使用角色包的现有标识，图片名指向同目录内的立绘。原图保持空屏。

对照图由独立的 WPF 离屏绘制生成，按桌宠的 280 × 420 绘图区和 10 DIP 留边计算，叠加 Consolas 粗体示例读数 01:25:45。另给出 50% 缩小样本与原图腿部局部。检查了透明背景、屏幕中央的深色区域、两腿之间的空隙及鞋底高度。实际程序的接入、交互和不同 DPI 由集成阶段验收。

原图 SHA-256 为 `d69b4936d35682cc85261ee130b8c159f5e7c6db5e677ce10f71d5d77fa33fe6`。
