using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

// Export only. Installing or trusting a hook is a separate action in the host.
internal static class AgentSetup
{
    private const string Id = "desktop-pet";

    internal static string McpConfiguration()
    {
        var server = new { command = Assembly.GetExecutingAssembly().Location, args = new[] { "--agent-mcp" } };
        return new JavaScriptSerializer().Serialize(new { mcpServers = new { desktopPet = server } });
    }

    internal static string SampleCommand()
    {
        var path = Assembly.GetExecutingAssembly().Location.Replace("'", "''");
        return "& '" + path + "' --agent-event MyAgent job-1 working";
    }

    internal static string ExportCodex(string root)
    {
        var json = new JavaScriptSerializer();
        var hooks = AgentHook.Configuration("Codex");
        var marketplace = new {
            name = "sweet-dream-pet",
            plugins = new[] { new {
                name = Id, source = new { source = "local", path = "./plugins/" + Id },
                policy = new { installation = "AVAILABLE", authentication = "ON_INSTALL" }, category = "Productivity"
            } }
        };
        var plugin = new { name = Id, version = "1.0.0", description = "将本轮工作状态发送给本机桌宠。仅提醒，不代为授权。" };
        var folder = Path.Combine(root, "CodexPet");
        string relative = "plugins\\" + Id + "\\";
        Write(folder, relative + "hooks\\hooks.json", hooks);
        Write(folder, relative + ".codex-plugin\\plugin.json", json.Serialize(plugin));
        Write(folder, ".agents\\plugins\\marketplace.json", json.Serialize(marketplace));
        return folder;
    }

    private static void Write(string root, string relative, string content)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (File.Exists(path))
        {
            if (File.ReadAllText(path) != content)
                throw new IOException("本地插件已存在且内容不同，请先备份并移走 CodexPet 目录。");
            return;
        }
        using (var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false)))
            writer.Write(content);
    }
}
