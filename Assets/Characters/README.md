# 角色美术目录

每个角色使用一个稳定的 ID 作为目录名。当前角色有[火花](sparxie)、[青栞](archivist)、[流萤](firefly)、[刻晴](keqing)、[时雨绮罗](shigurekira)和[花火](sparkle)。搜集参考、绘制立绘、制作动作和交付运行素材都在对应角色目录内进行。

[刻晴](keqing/Previews/KeqingStandingPreview.png)和[时雨绮罗](shigurekira/Previews/ShigureKiraStandingPreview.png)各有一张常规立绘与一张 Q 版捧表站姿。首批静态稿的屏幕位置、头部锚点和绘制提示词分别见[刻晴制作记录](keqing/Sources/Prompts/双手持表母版.md)和[时雨绮罗制作记录](shigurekira/Sources/Prompts/双手持表母版.md)。

| 角色目录内的位置 | 存放内容 | 现有示例 |
|---|---|---|
| `Portraits/Standard/`、`Portraits/Chibi/` | 正常比例或 Q 版的成品静态立绘与表情 | [火花捧表站姿](sparxie/Portraits/Standard/Pet.png) |
| `Animations/<动作ID>/` | 运行时的动作时间轴、配套局部图层或关键姿势。一起使用的手、前臂、表情、发束与 JSON 放在一起 | [火花挥手](sparxie/Animations/wave)、[青栞点头](archivist/Animations/nod) |
| `Animations/alerts/` | 当前角色的计时及日程提醒效果定义、矢量图案和配套贴图 | [流萤特效](firefly/Animations/alerts)、[配置说明](../../Art/角色提醒特效.md) |
| `Reminders.json` | 可选的分场景日程台词、特效映射和日程专用图案，内置构建与打包器均自动收录 | [青栞台词与特效](archivist/Reminders.json)、[新角色接入说明](../../src/Reminders/模块说明.md#角色包接口) |
| `UI/ThoughtBubble.json` | 思考框的外形、顶饰、徽记和边缘线纹，由本角色 `pet.json` 的 `thoughtBubble` 指定 | [流萤晶翼舷窗](firefly/UI/ThoughtBubble.json)、[创作规格](../../Art/角色界面主题.md) |
| `Sources/References/`、`Sources/Prompts/` | 搜集的原始参考、来源记录及绘制提示词 | [火花创作提示词](sparxie/Sources/Prompts) |
| `Sources/<动作ID>/` | 可编辑工程、补画底图、原始关键姿势、旧图集和制作中间稿 | [挥手 Blender 工程和补画底图](sparxie/Sources/wave) |
| `Previews/` | 供人观看的成品动图、分镜和动作对照图 | [挥手动图](sparxie/Previews/Wave.webp)、[点头动图](archivist/Previews/ArchivistNod.webp) |
| `pet.json`、`character.json` | 前者列出可选姿态、资源名和动作。使用单图制作工具时，后者记录源图相对路径和制作锚点 | [青栞运行清单](archivist/pet.json)、[制作锚点](archivist/character.json) |
| `Persona.md` | 按角色维护的桌宠默认性格，用于聊天和主动搭话 | [性格文件索引、来源和新增说明](角色默认性格.md) |

**建立目录。** 从项目根目录运行以下命令，将示例 ID 换成实际角色和动作。重复执行可补齐目录，已有素材会保留。只搜集参考时可以省略 `-ActionId`。

```powershell
.\Art\New-CharacterFolders.ps1 -CharacterId my-character -ActionId wave,nod
```

**加入内置角色。** 先把定稿放进角色自己的 `Portraits/Standard/` 或 `Portraits/Chibi/`。准备上线时，在角色目录根部添加 `pet.json`，填写与目录名相同的 `id`、角色名和姿态。每个姿态写明风格、立绘文件名、表盘矩形和头部锚点，可选填动作。运行 `.\scripts\Build.ps1` 后，「形象与表情」自动列出该角色及风格。只有图片的草稿目录会跳过。内置角色共用文件名、姿态 ID 和动作 ID 的查找范围，新角色可以用角色 ID 作前缀避免重名。

**运行与打包。** [流萤的静态角色清单](firefly/pet.json)给出了两种风格各自的表盘坐标。构建只收录清单列出的静态立绘。已有导入包转为内置角色时，沿用角色与姿态 ID，旧偏好会指向对应的内置姿态。共用的入场轨迹和应用图标在 [Shared](../Shared)。火花的提醒兔偶和效果配置一起存放在[角色特效目录](sparxie/Animations/alerts)。为新角色制作可导入包时，打包器从该角色的 `Portraits/`、`Animations/` 或旧版平铺目录中查找清单引用的文件，在 v1 包内保留原文件名。每个包内的运行素材文件名要唯一，独立的导入包可各自使用 `Standing.png`。供人审片的 WebP、参考图和 Blender 文件留在美术工程中。

**制作与交付。** 统一的[单图生成、预览及 Blender 重建工具](../../Art/Pilot/创作模板.md)位于 `Art/Pilot/`。在已有角色目录中可以编辑清单并重新打包。用单图工具从头生成时，指定一个新的输出目录，它会生成相同结构的角色工程及 `character.petpack`。打包和桌宠导入步骤见[角色包与播放流程](../../Art/角色包与播放流程.md)。
