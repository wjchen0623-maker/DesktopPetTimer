using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatKnowledgeSyncPanel : StackPanel
{
    private readonly ChatSession session;
    private readonly TextBlock directory, feedback;
    private readonly CheckBox memories, profile, persona, automatic;

    internal ChatKnowledgeSyncPanel(ChatSession session, Func<string, string> chooseFolder)
    {
        this.session = session;
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(0, 6, 0, 4);
        Children.Add(ChatUi.Hint("当前角色的资料交换。两台设备选择同一个共享文件夹，分别勾选允许交换的内容。"));
        directory = ChatUi.Hint("");
        Children.Add(directory);
        Children.Add(ChatUi.Button("选择资料交换文件夹", delegate
        {
            string chosen = chooseFolder(directory.Text);
            if (chosen != null) directory.Text = chosen;
        }));
        var scopes = new WrapPanel();
        memories = new CheckBox { Content = "确认记忆", Margin = new Thickness(0, 4, 12, 4) };
        profile = new CheckBox { Content = "基础画像", Margin = new Thickness(0, 4, 12, 4) };
        persona = new CheckBox { Content = "默认性格", Margin = new Thickness(0, 4, 0, 4) };
        scopes.Children.Add(memories); scopes.Children.Add(profile); scopes.Children.Add(persona);
        Children.Add(scopes);
        automatic = new CheckBox { Content = "空闲时自动交换（至少间隔 5 分钟）", Margin = new Thickness(0, 4, 0, 4) };
        Children.Add(automatic);
        Children.Add(ChatUi.Hint("本机现有资料优先，新记忆需授权会话。取消勾选可停止后续交换，已经发布的文件仍在共享目录。"));
        var actions = new WrapPanel();
        actions.Children.Add(ChatUi.Button("保存资料交换设置", Save));
        actions.Children.Add(ChatUi.Button("保存并交换一次", Exchange, true));
        Children.Add(actions);
        feedback = ChatUi.Hint("");
        Children.Add(feedback);
    }

    internal void Toggle()
    {
        if (Visibility == Visibility.Visible) { Visibility = Visibility.Collapsed; return; }
        Visibility = Visibility.Visible;
        try
        {
            var state = session.LoadKnowledgeSync();
            var options = state.Options;
            directory.Text = options.Directory ?? session.LastSyncFolder ?? "";
            memories.IsChecked = options.Memories; profile.IsChecked = options.Profile;
            persona.IsChecked = options.Persona; automatic.IsChecked = options.Automatic;
            feedback.Text = state.LastSuccessUtcTicks > 0 && state.LastSuccessUtcTicks <= DateTimeOffset.MaxValue.UtcTicks
                ? "上次完成：" + new DateTimeOffset(state.LastSuccessUtcTicks, TimeSpan.Zero).ToLocalTime().ToString("g") : "尚未交换资料。";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void SaveOptions()
    {
        session.SaveKnowledgeSyncOptions(new ChatKnowledgeSyncOptions { Directory = directory.Text, Memories = memories.IsChecked == true,
            Profile = profile.IsChecked == true, Persona = persona.IsChecked == true, Automatic = automatic.IsChecked == true });
    }

    private void Save()
    {
        try { SaveOptions(); feedback.Text = "资料交换设置已保存。"; }
        catch (Exception error) { ShowError(error); }
    }

    private async void Exchange()
    {
        try
        {
            SaveOptions();
            feedback.Text = "正在交换资料…";
            int added = await session.ExchangeKnowledgeAsync();
            feedback.Text = "资料交换完成，新增 " + added + " 条确认记忆。";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ShowError(Exception error)
    {
        feedback.Text = error is ChatException ? error.Message : "资料交换未完成，请检查文件夹及文件权限后重试。";
    }
}
