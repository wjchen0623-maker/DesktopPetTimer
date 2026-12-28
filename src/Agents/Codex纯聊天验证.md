# Codex 纯聊天来源 · 离线验证

2026-12-28，Windows。**桌面后端升级后，回环模拟服务仍只收到三条预设消息，工具清单为空。** 聊天模块维持未开放。

## 接口声明与本机证据

| 检查 | 结果 |
| --- | --- |
| 本机协议定义 | 桌面后端从 `0.179.0-alpha.5.1` 升到 `0.180.0-alpha.5.1`，两版均只在实验定义的 `ThreadStartParams` 和 `ThreadStartResponse` 中提供 `isolatedDynamicTools`。12 月 26 日测过的 PATH 版 `0.136.0` 缺少该字段，本轮未重测旧版。 |
| 字段含义 | 桌面后端本机定义声明排除继承指令、MCP 和内置工具，响应为真表示宿主已应用启动策略。这是版本相关的实验契约。 |
| 空线程实测 | 显式给出两段合成的 `baseInstructions` 和 `developerInstructions`，动态工具、环境、工作区根目录传空数组。返回 `isolatedDynamicTools=true`、`ephemeral=true`、路径为空、零轮次、环境及工作区根目录为空、指令来源为空。合成目录含标记 AGENTS.md。`thread/read` 再次确认临时线程和空环境。 |
| MCP 对照 | 同一进程的 `mcpServerStatus/list` 可见合成服务 `pet_marker` 的 `probe_mcp_marker_5cab` 工具。附带线程 ID 后返回零项且无下一页。宿主仍可启动 MCP 服务。 |
| 请求实测 | 隔离检查通过后仅发一次 `turn/start`。模拟服务收到 Responses POST，模型为 `probe-offline`，`tools=[]`，`tool_choice="auto"`。观察到这次请求未提供任何工具，不能据此保证所有提供方都强制禁用工具。 |
| 上下文实测 | 顶层无非空指令。三条输入依次为 developer、developer、user，文本与两段显式指令和一条合成消息逐项匹配。请求正文未发现临时 CODEX_HOME 和项目目录两份 AGENTS.md 的独立标记、合成工作目录路径、MCP 服务名或工具名。 |
| 对照限制 | 同一权限下，普通临时线程加载 AGENTS.md 时，Windows 受限令牌沙箱无法执行分区读取限制，拒绝启动。探针记录 `LIMIT`，不放宽权限，不向对照线程发消息。因此能确认样本中没有标记，无法单独归因于隔离开关。测试配置关闭了 Hooks，未验证已信任 Hook 的执行行为。 |
| 文件权限 | 临时配置将 `:root` 设为 `deny`，禁网。响应确认 `no-files` 配置及 `networkAccess=false`，兼容摘要仅为 `readOnly`。线程仍有合成 cwd。空根目录、空指令来源和禁止审批均不能证明进程完全无法读文件。 |

## 复现

从仓库根目录用 Windows Python 3.10+ 运行。后端路径取自正在运行的桌面端，未找到时停止。

```powershell
python -I -B Tests/Agents/CodexChatProbe.py (Get-Command codex).Source
$backend = (Get-Process codex | Where-Object { $_.Path -like "$env:LOCALAPPDATA\OpenAI\Codex\bin\*\codex.exe" } | Select-Object -First 1).Path
if (!$backend) { throw "未找到桌面后端" }
python -I -B Tests/Agents/CodexChatProbe.py --capture $backend
```

探针使用独立临时 CODEX_HOME、合成工作目录和无凭据的子进程环境。默认只检查启动能力，`--control` 增加合成 MCP 对照。`--capture` 包含该对照，并仅在 `127.0.0.1` 临时端口、随机路径收取一次请求。模拟端故意返回 HTTP 400 结束测试，关闭重试和提供方回退，不生成回答，不落盘请求正文。临时目录随退出清理。末行 `BLOCKED` 表示仍未放行。

## 开放前还缺什么

未验证已登录账号复用、真实提供方行为、模型回答、运行时文件拒读或宿主级 Hook 行为。未执行工具或尝试访问工作文件。开放前还需确认这些边界，不能把单次回环请求当成完整的隔离保证。

官方参考见 [App Server 协议](https://developers.openai.com/codex/app-server/) 和 [权限配置](https://developers.openai.com/codex/permissions/)。实验字段以各版本本地导出的定义为准。
