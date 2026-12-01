using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatWebDavPanel : StackPanel
{
    private readonly ChatSession session;
    private readonly TextBox address, user;
    private readonly PasswordBox password;
    private readonly CheckBox remember;
    private readonly TextBlock feedback;
    private bool loaded;

    internal ChatWebDavPanel(ChatSession session)
    {
        this.session = session;
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(0, 6, 0, 4);
        Children.Add(ChatUi.Hint("选择一个已存在的 WebDAV 文件夹。测试只读取目录信息，点击同步才会传输聊天记录和表情附件。"));
        address = AddField("HTTPS WebDAV 文件夹地址", 2048);
        user = AddField("WebDAV 账号", 256);
        Children.Add(ChatUi.Hint("WebDAV 口令或应用密码"));
        password = new PasswordBox { Height = 36, MaxLength = 4096 };
        System.Windows.Automation.AutomationProperties.SetName(password, "WebDAV 口令或应用密码");
        Children.Add(password);
        remember = new CheckBox { Content = "在本机加密保存口令", Margin = new Thickness(0, 8, 0, 6) };
        Children.Add(remember);
        var actions = new WrapPanel();
        actions.Children.Add(ChatUi.Button("保存 WebDAV 设置", Save));
        actions.Children.Add(ChatUi.Button("测试读取", Test));
        actions.Children.Add(ChatUi.Button("立即同步", Synchronize, true));
        Children.Add(actions);
        feedback = ChatUi.Hint("");
        Children.Add(feedback);
    }

    internal void Toggle()
    {
        if (Visibility == Visibility.Visible) { Visibility = Visibility.Collapsed; return; }
        Visibility = Visibility.Visible;
        if (loaded) return;
        loaded = true;
        try
        {
            var saved = session.LoadWebDavSettings();
            address.Text = saved.Address ?? "";
            user.Text = saved.UserName ?? "";
            password.Password = saved.Password ?? "";
            remember.IsChecked = saved.RememberPassword;
            if (saved.RememberPassword && !string.IsNullOrEmpty(saved.ProtectedPassword) && password.Password.Length == 0)
                feedback.Text = "已保存的口令需要重新填写。";
        }
        catch (ChatException e) { feedback.Text = e.Message; }
        catch (IOException) { feedback.Text = "WebDAV 设置暂时无法读取。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "WebDAV 设置暂时无法读取。"; }
    }

    private TextBox AddField(string label, int limit)
    {
        Children.Add(ChatUi.Hint(label));
        var field = ChatUi.Input("", false, 36);
        field.MaxLength = limit;
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        Children.Add(field);
        return field;
    }

    private ChatWebDavSettings ReadSettings()
    {
        return new ChatWebDavSettings { Address = address.Text.Trim(), UserName = user.Text, Password = password.Password, RememberPassword = remember.IsChecked == true };
    }

    private async void Save()
    {
        await Run(delegate
        {
            session.SaveWebDavSettings(ReadSettings());
            return Task.FromResult("WebDAV 设置已保存到本机。");
        }, "正在保存设置…");
    }

    private async void Test()
    {
        await Run(async delegate
        {
            await session.CheckWebDavAsync(ReadSettings());
            return "已读取 WebDAV 文件夹。可以再执行同步检验写入权限。";
        }, "正在测试读取…");
    }

    private async void Synchronize()
    {
        await Run(async delegate
        {
            var result = await session.SyncWebDavAsync(ReadSettings());
            return "WebDAV 同步完成。本机更新了 " + result.UpdatedConversations + " 个对话，共有 " + result.ConflictCopies + " 条冲突副本。";
        }, "正在通过 WebDAV 同步…");
    }

    private async Task Run(Func<Task<string>> operation, string progress)
    {
        feedback.Text = progress;
        IsEnabled = false;
        const string pathError = "操作未完成，请检查网络、同步文件和本机数据目录权限。";
        const string formatError = "云端的聊天同步包格式无法读取。";
        try { feedback.Text = await operation(); }
        catch (ChatException e) { feedback.Text = e.Message; }
        catch (InvalidDataException) { feedback.Text = formatError; }
        catch (IOException) { feedback.Text = pathError; }
        catch (UnauthorizedAccessException) { feedback.Text = pathError; }
        catch (System.Security.Cryptography.CryptographicException) { feedback.Text = "Windows 暂时无法加密保存 WebDAV 口令。"; }
        catch (ArgumentException) { feedback.Text = formatError; }
        catch (InvalidOperationException) { feedback.Text = formatError; }
        catch (NotSupportedException) { feedback.Text = formatError; }
        finally { IsEnabled = true; }
    }
}
