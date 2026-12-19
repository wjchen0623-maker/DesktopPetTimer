using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatPublicMemoryPanel : StackPanel
{
    private readonly ChatSession session;
    private readonly IList<ChatCharacter> characters;
    private readonly CheckBox use;
    private readonly StackPanel rows;
    private readonly TextBlock feedback;
    private readonly TextBlock pageStatus;
    private int page;
    private const int PageSize = 15;

    internal ChatPublicMemoryPanel(ChatSession session, IList<ChatCharacter> characters)
    {
        this.session = session;
        this.characters = characters ?? new[] { session.Character };
        Children.Add(ChatUi.Hint("公共资料由用户明确发布。各角色只能检索获授权的条目，本会话可以随时暂停调用。"));
        use = new CheckBox { Content = "本会话使用公共记忆", Margin = new Thickness(0, 4, 0, 4) };
        System.Windows.Automation.AutomationProperties.SetName(use, "本会话使用公共记忆");
        use.Click += delegate
        {
            TrySave(delegate { session.SetPublicMemoryEnabled(use.IsChecked == true); });
            use.IsChecked = session.UsesPublicMemory;
        };
        Children.Add(use);
        Children.Add(ChatUi.Button("添加公共记忆", delegate { Edit(null, null); }, true));
        feedback = ChatUi.Hint(""); Children.Add(feedback);
        var pages = new WrapPanel();
        pages.Children.Add(ChatUi.Button("上一页", delegate { page = Math.Max(0, page - 1); Refresh(); }));
        pages.Children.Add(ChatUi.Button("下一页", delegate { page++; Refresh(); }));
        pageStatus = ChatUi.Hint(""); pages.Children.Add(pageStatus);
        Children.Add(pages);
        rows = new StackPanel(); Children.Add(rows);
    }

    internal void Refresh()
    {
        use.IsChecked = session.UsesPublicMemory;
        var entries = session.PublicMemory.Reload();
        var profile = ChatProfileMemory.Lines(session.EffectiveUserProfile, ChatProfileMemory.AllFields);
        if (session.PublicMemory.Notice != null) feedback.Text = session.PublicMemory.Notice;
        int pages = Math.Max(1, (entries.Count + PageSize - 1) / PageSize);
        page = Math.Max(0, Math.Min(page, pages - 1));
        pageStatus.Text = (page + 1) + " / " + pages + " 页 · " + entries.Count + " 条";
        rows.Children.Clear();
        foreach (var entry in entries.Skip(page * PageSize).Take(PageSize))
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var edit = ChatUi.Button("编辑权限", delegate { Edit(entry, null); });
            DockPanel.SetDock(edit, Dock.Right); row.Children.Add(edit);
            var remove = ChatUi.Button("删除", delegate
            {
                if (!DialogTheme.Message(Window.GetWindow(this), "删除公共记忆", "删除这条公共记忆及其所有角色权限？角色原始记忆仍保留。", "删除")) return;
                TrySave(delegate { session.PublicMemory.Remove(entry.Id); }); Refresh();
            });
            DockPanel.SetDock(remove, Dock.Right); row.Children.Add(remove);
            string scope = entry.AllRoles ? "所有角色（含以后新增）" : entry.RoleIds.Count == 0 ? "已暂停共享" :
                string.Join("、", entry.RoleIds.Select(id => characters.FirstOrDefault(role => role.Id == id) == null ? id : characters.First(role => role.Id == id).Name));
            string relation = ChatProfileMemory.PublicRelation(entry.Text, profile);
            row.Children.Add(ChatUi.Hint((entry.Allows(session.Character.Id) ? "本角色可用" : "本角色未授权") + " · " + scope +
                (relation == null ? "" : " · " + relation) + "\n" + entry.Text));
            rows.Children.Add(row);
        }
        if (entries.Count == 0) rows.Children.Add(ChatUi.Hint("尚无公共记忆。可以添加资料，也可以从当前角色的已启用记忆中发布。"));
    }

    internal void Publish(ChatMemoryNote note) { Edit(null, note); }

    private void Edit(ChatPublicMemoryEntry existing, ChatMemoryNote source)
    {
        var dialog = new Window { Title = existing == null ? "发布公共记忆" : "编辑公共记忆与权限", Owner = Window.GetWindow(this),
            Width = 390, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16) };
        DialogTheme.Apply(dialog, panel); ChatUi.Resources(dialog, false);
        var editor = ChatUi.Input(existing == null ? source == null ? "" : source.Text : existing.Text, true, 100);
        editor.MaxLength = ChatMemoryLibrary.TextLimit;
        panel.Children.Add(editor);
        var relationHint = ChatUi.Hint(""); panel.Children.Add(relationHint);
        var profile = ChatProfileMemory.Lines(session.EffectiveUserProfile, ChatProfileMemory.AllFields);
        Action refreshRelation = delegate
        {
            string relation = ChatProfileMemory.PublicRelation(editor.Text, profile);
            relationHint.Text = relation == null ? "" : relation + "。调用时按本会话的画像权限处理；可以保留这条公共记录的独立授权。";
        };
        editor.TextChanged += delegate { refreshRelation(); };
        refreshRelation();
        panel.Children.Add(ChatUi.Hint("选择角色授权。全选所有角色会包含以后新增的角色；无勾选将暂停共享。"));
        var all = new CheckBox { Content = "所有角色（含以后新增）", IsChecked = existing != null && existing.AllRoles };
        panel.Children.Add(all);
        var known = characters.ToDictionary(role => role.Id, role => role.Name);
        if (!known.ContainsKey(session.Character.Id)) known[session.Character.Id] = session.Character.Name;
        if (existing != null) foreach (string id in existing.RoleIds) if (!known.ContainsKey(id)) known[id] = id;
        var checks = new Dictionary<string, CheckBox>();
        foreach (var role in known.OrderBy(item => item.Value))
        {
            var check = new CheckBox { Content = role.Value, IsChecked = existing == null ? role.Key == session.Character.Id : existing.RoleIds.Contains(role.Key),
                Margin = new Thickness(8, 4, 0, 0), IsEnabled = all.IsChecked != true };
            checks[role.Key] = check; panel.Children.Add(check);
        }
        all.Click += delegate { foreach (var check in checks.Values) check.IsEnabled = all.IsChecked != true; };
        panel.Children.Add(ChatUi.Hint(source == null ? "公共记忆修改后，获授权角色会使用最新内容。" : "发布后生成独立的公共条目。原角色记忆及授权保持，公共条目可以单独编辑或撤回。"));
        var error = ChatUi.Hint(""); panel.Children.Add(error);
        panel.Children.Add(ChatUi.Button("保存内容和权限", delegate
        {
            var roles = checks.Where(item => item.Value.IsChecked == true).Select(item => item.Key).ToList();
            try
            {
                if (source != null) session.PublishMemory(source.Id, editor.Text, all.IsChecked == true, roles);
                else session.PublicMemory.Save(existing == null ? null : existing.Id, editor.Text, all.IsChecked == true, roles);
                dialog.Close(); Refresh();
            }
            catch (ChatException failure) { error.Text = failure.Message; }
            catch (IOException) { error.Text = "公共记忆暂时无法保存，请稍后重试。"; }
            catch (UnauthorizedAccessException) { error.Text = "公共记忆文件夹无法写入。"; }
        }, true));
        dialog.ShowDialog();
    }

    private void TrySave(Action action)
    {
        try { action(); feedback.Text = ""; }
        catch (ChatException error) { feedback.Text = error.Message; }
        catch (IOException) { feedback.Text = "公共记忆设置暂时无法保存。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "公共记忆设置文件无法写入。"; }
    }
}
