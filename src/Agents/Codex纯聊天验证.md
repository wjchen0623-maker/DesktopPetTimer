# Codex 纯聊天来源 · 离线验证

2026-12-26，Windows。**聊天模块维持未开放。** 桌面端后端通过临时线程启动检查，尚无执行阶段的文件隔离证据。旧版 CLI 不支持所需契约，禁止自动回退到普通 Agent 会话。

## 接口声明与本机证据

| 检查 | 结果 |
| --- | --- |
| 本机协议定义 | 用各自的 `app-server generate-json-schema` 导出普通和实验定义。PATH 版 `0.136.0` 两者均无 `isolatedDynamicTools`，探针停止。桌面后端 `0.179.0-alpha.5.1` 仅实验定义在 `ThreadStartParams` 和 `ThreadStartResponse` 中提供该字段。 |
| 字段含义 | 桌面后端本机定义声明排除继承指令、MCP 和内置工具，响应为真表示宿主已应用启动策略。这是版本相关的实验契约。 |
| 空线程实测 | 显式给出两段合成的 `baseInstructions` 和 `developerInstructions`，动态工具、环境、工作区根目录传空数组。返回 `isolatedDynamicTools=true`、`ephemeral=true`、路径为空、零轮次、环境及工作区根目录为空、指令来源为空。合成目录含标记 AGENTS.md。`thread/read` 再次确认临时线程和空环境。 |
| MCP 对照 | 同一进程的 `mcpServerStatus/list` 可见合成服务 `pet_marker` 的 `marker` 工具。附带线程 ID 后返回零项且无下一页。只验证该线程的可见清单，宿主仍可启动 MCP 服务。 |
| 文件权限 | 临时配置将 `:root` 设为 `deny`，禁网。响应确认 `no-files` 配置及 `networkAccess=false`，兼容摘要仅为 `readOnly`。线程仍有合成 cwd。空根目录、空指令来源和禁止审批均不能证明进程完全无法读文件。 |

## 复现

从仓库根目录用 Windows Python 3.10+ 运行。第二条使用本次实际后端路径，升级后需换成新版本的绝对路径。

```powershell
python -I -B Tests/CodexChatProbe.py (Get-Command codex).Source
python -I -B Tests/CodexChatProbe.py --control (Get-Command codex).Source
```

探针使用独立临时目录、空白 CODEX_HOME、合成工作目录和指向本机回环的占位提供方。只允许握手、启动空线程、读取线程和查询 MCP 清单。临时目录随退出清理。正常退出表示诊断完成，末行 `BLOCKED` 表示仍未放行。

## 开放前还缺什么

未调用 `turn/start`，未检查真实登录、实际模型请求所带工具、运行时文件拒绝或宿主级 Hook 行为。下一步可在独立沙箱用本机模拟提供方核对最终请求的工具及上下文，另做合成文件拒读验证。确认官方支持的账号复用方式不会引入原项目、插件和 Hook 后再评估开放。任何隔离字段缺失、回显不符或证据不足都应停止。

官方参考见 [App Server 协议](https://developers.openai.com/codex/app-server/) 和 [权限配置](https://developers.openai.com/codex/permissions/)。实验字段以各版本本地导出的定义为准。
