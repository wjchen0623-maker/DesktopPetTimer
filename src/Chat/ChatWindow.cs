using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

internal sealed class ChatWindow : Window
{
    private readonly ChatSession session;
    private readonly Button reminderFollowUp;
    private Action followAction;
    private readonly ChatTranscriptView messages;
    private readonly ScrollViewer scroll;
    private readonly ChatMemoryPanel memory;
    private readonly ChatConversationPanel conversationOptions;
    private readonly ChatStickerPicker stickers;
    private readonly ComboBox conversations;
    private readonly DockPanel renameRow;
    private readonly StackPanel body, backupPanel;
    private readonly TextBox input, conversationTitle;
    private readonly TextBlock status, backupFeedback;
    private readonly Button send, stop, retry, memoryButton, optionsButton, backupButton;
    private readonly DispatcherTimer draftSave = new DispatcherTimer();
    private bool syncing, syncingConversations;

    internal ChatWindow(ChatSession session, Action settings, Action bubbles,
        IList<ChatCharacter> characters = null, Action<string> selectCharacter = null, Action openRoom = null)
    {
        this.session = session;
        Title = "和" + session.Character.Name + "聊天";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowActivated = false;
        body = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        DialogTheme.Apply(this, body);
        ChatUi.Resources(this, false);
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        toolbar.Children.Add(ChatUi.Button("聊天设置", settings));
        if (openRoom != null) toolbar.Children.Add(ChatUi.Button("角色小屋", openRoom));
        toolbar.Children.Add(ChatUi.Button("切换气泡", bubbles));
        toolbar.Children.Add(ChatUi.Button("清空本对话", Clear));
        toolbar.Children.Add(ChatUi.Button("查找记录", delegate { new ChatHistoryWindow(session, this).ShowDialog(); }));
        if (characters != null && characters.Count > 1)
            toolbar.Children.Add(ChatUi.Button("角色互动", delegate { new ChatGroupWindow(session, characters, this).ShowDialog(); }));
        memoryButton = ChatUi.Button("共享记忆", delegate { ToggleConversationPanel(memory); });
        toolbar.Children.Add(memoryButton);
        optionsButton = ChatUi.Button("会话设置", delegate { ToggleConversationPanel(conversationOptions); });
        toolbar.Children.Add(optionsButton);
        backupButton = ChatUi.Button("备份与恢复", delegate
        {
            backupPanel.Visibility = backupPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        });
        toolbar.Children.Add(backupButton);
        reminderFollowUp = ChatUi.Button("日程跟进",delegate { if (followAction != null) followAction(); });
        reminderFollowUp.Visibility = Visibility.Collapsed;
        toolbar.Children.Add(reminderFollowUp);
        body.Children.Add(toolbar);
        if (characters != null && characters.Count > 1 && selectCharacter != null)
            body.Children.Add(CharacterPicker(characters, selectCharacter));
        backupPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        backupPanel.Children.Add(ChatUi.Hint("备份和同步只包含当前角色的聊天数据。同步目录和 WebDAV 连接由所有角色共用。"));
        var transfer = new WrapPanel();
        transfer.Children.Add(ChatUi.Button("打开聊天记录文件夹", OpenHistoryFolder));
        transfer.Children.Add(ChatUi.Button("导出备份", ExportBackup, true));
        transfer.Children.Add(ChatUi.Button("恢复备份", RestoreBackup));
        transfer.Children.Add(ChatUi.Button("导出记忆与画像", ExportKnowledge));
        transfer.Children.Add(ChatUi.Button("导入记忆与画像", ImportKnowledge));
        transfer.Children.Add(ChatUi.Button("同步到文件夹", SyncFolder));
        transfer.Children.Add(ChatUi.Button("处理网页消息", ProcessWebMessage));
        var webDav = new ChatWebDavPanel(session);
        var knowledgeSync = new ChatKnowledgeSyncPanel(session, ChooseKnowledgeFolder);
        transfer.Children.Add(ChatUi.Button("资料自动交换", delegate { webDav.Visibility = Visibility.Collapsed; knowledgeSync.Toggle(); }));
        transfer.Children.Add(ChatUi.Button("WebDAV 同步", delegate { knowledgeSync.Visibility = Visibility.Collapsed; webDav.Toggle(); }));
        backupPanel.Children.Add(transfer);
        backupFeedback = ChatUi.Hint("");
        backupPanel.Children.Add(backupFeedback);
        backupPanel.Children.Add(webDav);
        backupPanel.Children.Add(knowledgeSync);
        body.Children.Add(backupPanel);
        var conversationRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var rename = ChatUi.Button("重命名", EditConversationTitle);
        rename.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(rename, Dock.Right);
        conversationRow.Children.Add(rename);
        var create = ChatUi.Button("新建对话", delegate { ChangeConversation(session.CreateConversation); });
        create.ToolTip = "新对话不继承本角色的独立记忆；公共记忆和画像按新对话默认权限。";
        create.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(create, Dock.Right);
        conversationRow.Children.Add(create);
        var inherit = ChatUi.Button("继承记忆新建", delegate { ChangeConversation(session.CreateInheritedConversation); });
        inherit.ToolTip = "新对话继承当前生效的角色记忆和公共资料使用权限，聊天历史与性格独立。";
        inherit.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(inherit, Dock.Right); conversationRow.Children.Add(inherit);
        conversations = new ComboBox { DisplayMemberPath = "Title", ToolTip = "切换对话会停止当前生成，并保存草稿。" };
        System.Windows.Automation.AutomationProperties.SetName(conversations, "当前对话");
        conversationRow.Children.Add(conversations);
        body.Children.Add(conversationRow);

        renameRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        var cancelRename = ChatUi.Button("取消", CloseRename);
        DockPanel.SetDock(cancelRename, Dock.Right);
        renameRow.Children.Add(cancelRename);
        var saveTitle = ChatUi.Button("保存名称", Rename, true);
        DockPanel.SetDock(saveTitle, Dock.Right);
        renameRow.Children.Add(saveTitle);
        conversationTitle = ChatUi.Input("", false, 34);
        conversationTitle.MaxLength = ChatSession.ConversationTitleLimit;
        conversationTitle.Margin = new Thickness(0, 0, 6, 0);
        System.Windows.Automation.AutomationProperties.SetName(conversationTitle, "对话名称");
        conversationTitle.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { CloseRename(); e.Handled = true; }
            if (e.Key == Key.Enter) { Rename(); e.Handled = true; }
        };
        renameRow.Children.Add(conversationTitle);
        body.Children.Add(renameRow);
        conversations.SelectionChanged += delegate
        {
            var selected = conversations.SelectedItem as ChatConversation;
            if (!syncingConversations && selected != null)
                ChangeConversation(delegate { session.SwitchConversation(selected.Id); });
        };
        messages = new ChatTranscriptView();
        scroll = new ScrollViewer { Content = messages, Height = Math.Max(100, Math.Min(320, SystemParameters.WorkArea.Height - 420)),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(scroll);
        memory = new ChatMemoryPanel(session, characters) { Height = scroll.Height, Visibility = Visibility.Collapsed };
        body.Children.Add(memory);
        conversationOptions = new ChatConversationPanel(session) { Height = scroll.Height, Visibility = Visibility.Collapsed };
        body.Children.Add(conversationOptions);
        status = ChatUi.Hint("");
        body.Children.Add(status);
        input = ChatUi.Input(session.Draft, true, 82);
        System.Windows.Automation.AutomationProperties.SetName(input, "聊天输入");
        input.TextChanged += delegate { if (!syncing) { session.Draft = input.Text; draftSave.Stop(); draftSave.Start(); } };
        input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; Send(); }
        };
        body.Children.Add(input);
        stickers = new ChatStickerPicker(session, true);
        body.Children.Add(stickers);
        body.Children.Add(ChatUi.Hint("Enter 发送 · Shift+Enter 换行；生成期间可以继续写草稿。"));
        var actions = new WrapPanel();
        send = ChatUi.Button("发送", Send, true);
        stop = ChatUi.Button("停止生成", session.Stop);
        retry = ChatUi.Button("重试上一条", async delegate { await session.RetryAsync(); });
        actions.Children.Add(send); actions.Children.Add(stop); actions.Children.Add(retry);
        body.Children.Add(actions);
        session.Changed += OnChanged;
        draftSave.Interval = TimeSpan.FromMilliseconds(600);
        draftSave.Tick += delegate { draftSave.Stop(); session.SaveDraft(); };
        Closed += delegate { session.Changed -= OnChanged; draftSave.Stop(); session.SaveDraft(); };
        Refresh();
    }

    internal void SetReminderFollowUp(Action follow)
    {
        followAction = follow;
        reminderFollowUp.Visibility = follow == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void RefreshAfterReminder(ChatUserProfile previousProfile)
    {
        conversationOptions.MergeReminderProfile(previousProfile);
        Refresh();
    }
    internal void FocusInput() { Activate(); input.Focus(); input.CaretIndex = input.Text.Length; }
    private async void Send() { await session.SendAsync(input.Text, session.DraftStickerId); }

    private void ExportKnowledge()
    {
        var picker = new SaveFileDialog { Title = "导出已确认记忆、用户画像及角色默认性格", Filter = "聊天资料包|*.json", FileName = session.Character.Id + "-knowledge.json" };
        if (picker.ShowDialog(this) != true) return;
        try { session.ExportKnowledge(picker.FileName); backupFeedback.Text = "资料包已导出。"; }
        catch (Exception error) { backupFeedback.Text = error is ChatException ? error.Message : "资料包保存失败。"; }
    }

    private void ImportKnowledge()
    {
        var picker = new OpenFileDialog { Title = "导入当前角色的聊天资料", Filter = "聊天资料包|*.json" };
        if (picker.ShowDialog(this) != true) return;
        if (!DialogTheme.Message(this, "导入聊天资料", "将补充空白画像、默认性格和记忆库。新记忆需由你选择授权给会话。", "导入")) return;
        try { backupFeedback.Text = "已新增 " + session.ImportKnowledge(picker.FileName) + " 条记忆。"; }
        catch (Exception error) { backupFeedback.Text = error is ChatException ? error.Message : "资料包暂时无法导入，可重试。"; }
    }
    private void OnChanged(object sender, EventArgs e) { Refresh(); }
    private void Refresh()
    {
        RefreshConversationPicker();
        body.IsEnabled = !session.BackupBusy;
        backupButton.IsEnabled = backupPanel.IsEnabled = !session.Busy;
        RefreshConversationPanel();
        bool contentChanged = messages.Refresh(session);
        status.Text = session.Busy ? session.Character.Name + "正在想…" : session.State == ChatState.Error ? session.Error :
            session.State == ChatState.Cancelled ? "已停止。可以修改输入后再发送。" : session.Notice ?? "";
        syncing = true;
        if (input.Text != (session.Draft ?? "")) input.Text = session.Draft ?? "";
        syncing = false;
        stickers.Refresh();
        send.IsEnabled = !session.Busy;
        stop.Visibility = session.Busy ? Visibility.Visible : Visibility.Collapsed;
        retry.Visibility = session.State == ChatState.Error ? Visibility.Visible : Visibility.Collapsed;
        if (contentChanged) scroll.ScrollToEnd();
    }

    private DockPanel CharacterPicker(IList<ChatCharacter> characters, Action<string> selectCharacter)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var picker = ChatUi.CharacterPicker(characters, session.Character.Id);
        var change = ChatUi.Button("切换角色", delegate
        {
            var selected = picker.SelectedItem as ChatCharacter;
            if (selected != null && selected.Id != session.Character.Id)
                ChangeConversation(delegate { selectCharacter(selected.Id); });
        });
        change.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(change, Dock.Right);
        row.Children.Add(change);
        row.Children.Add(picker);
        return row;
    }

    private void OpenHistoryFolder()
    {
        try
        {
            string folder = session.PrepareCurrentHistoryFolder();
            var process = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            if (process != null) process.Dispose();
            backupFeedback.Text = folder;
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is Win32Exception)) throw;
            backupFeedback.Text = "暂时无法打开聊天记录文件夹，请检查本机数据目录的访问权限。";
        }
    }

    private async void ExportBackup()
    {
        var picker = new SaveFileDialog { Title = "保存聊天备份", Filter = "桌宠聊天备份（ZIP）|*.zip", DefaultExt = ".zip",
            FileName = session.Character.Id + "-聊天备份-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip",
            AddExtension = true, OverwritePrompt = true };
        if (picker.ShowDialog(this) != true) return;
        await RunBackup(async delegate
        {
            int count = await session.ExportBackupAsync(picker.FileName);
            return "已导出 " + count + " 个对话的备份。";
        }, "正在导出备份…");
    }

    private async void RestoreBackup()
    {
        var picker = new OpenFileDialog { Title = "选择聊天备份", Filter = "桌宠聊天备份（ZIP）|*.zip", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        await RunBackup(async delegate
        {
            var result = await session.RestoreBackupAsync(picker.FileName);
            return "已恢复 " + result.Added + " 个对话（含 " + result.Copies + " 个冲突副本），跳过 " + result.Skipped + " 个重复对话。";
        }, "正在校验并恢复备份…");
    }

    private async void SyncFolder()
    {
        string directory;
        using (var picker = new Forms.FolderBrowserDialog { Description = "选择用于交换聊天同步包的中转文件夹", ShowNewFolderButton = true })
        {
            try
            {
                string previous = session.LastSyncFolder;
                if (Directory.Exists(previous)) picker.SelectedPath = previous;
            }
            catch (IOException) { backupFeedback.Text = "未能读取上次的目录，请重新选择。"; }
            catch (UnauthorizedAccessException) { backupFeedback.Text = "无法访问上次的目录，请重新选择。"; }
            catch (ChatException e) { backupFeedback.Text = e.Message; }
            if (picker.ShowDialog(new FormsOwner(this)) != Forms.DialogResult.OK) return;
            directory = picker.SelectedPath;
        }
        await RunBackup(async delegate
        {
            var result = await session.SyncFolderAsync(directory);
            return "同步完成。本机更新了 " + result.UpdatedConversations + " 个对话，共有 " + result.ConflictCopies + " 条冲突副本。";
        }, "正在校验并同步…", "中转目录中的同步包无法读取。");
    }

    private string ChooseKnowledgeFolder(string previous)
    {
        using (var picker = new Forms.FolderBrowserDialog { Description = "选择允许交换记忆与画像的共享文件夹", ShowNewFolderButton = true })
        {
            if (Directory.Exists(previous)) picker.SelectedPath = previous;
            return picker.ShowDialog(new FormsOwner(this)) == Forms.DialogResult.OK ? picker.SelectedPath : null;
        }
    }

    private async void ProcessWebMessage()
    {
        string directory = session.LastSyncFolder;
        if (string.IsNullOrWhiteSpace(directory)) { backupFeedback.Text = "请先同步到网页连接的文件夹。"; return; }
        await RunBackup(async delegate
        {
            bool processed = await session.ProcessWebMessageAsync(directory);
            return processed ? "网页消息已回复并同步。" : "当前会话没有待处理的网页消息。";
        }, "正在检查网页消息…");
    }

    private sealed class FormsOwner : Forms.IWin32Window
    {
        public IntPtr Handle { get; private set; }
        internal FormsOwner(Window window) { Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle; }
    }

    private async Task RunBackup(Func<Task<string>> operation, string progress, string formatError = "备份格式无法读取，请选择由桌宠导出的 ZIP 文件。")
    {
        backupFeedback.Text = progress;
        const string fileError = "操作未完成，请检查文件权限、磁盘空间及另一端是否正在同步。";
        try { backupFeedback.Text = await operation(); }
        catch (ChatException e) { backupFeedback.Text = e.Message; }
        catch (InvalidDataException) { backupFeedback.Text = formatError; }
        catch (IOException) { backupFeedback.Text = fileError; }
        catch (UnauthorizedAccessException) { backupFeedback.Text = fileError; }
        catch (ArgumentException) { backupFeedback.Text = formatError; }
        catch (InvalidOperationException) { backupFeedback.Text = formatError; }
        catch (NotSupportedException) { backupFeedback.Text = formatError; }
    }

    private void ToggleConversationPanel(FrameworkElement panel)
    {
        bool show = panel.Visibility != Visibility.Visible;
        bool showMemory = show && ReferenceEquals(panel, memory);
        bool showOptions = show && ReferenceEquals(panel, conversationOptions);
        memory.Visibility = showMemory ? Visibility.Visible : Visibility.Collapsed;
        conversationOptions.Visibility = showOptions ? Visibility.Visible : Visibility.Collapsed;
        scroll.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        memoryButton.Content = showMemory ? "返回聊天" : "共享记忆";
        optionsButton.Content = showOptions ? "返回聊天" : "会话设置";
        RefreshConversationPanel();
    }

    private void RefreshConversationPanel()
    {
        if (memory.Visibility == Visibility.Visible) memory.ShowFor(session.CurrentConversation.Id, session.Conversations);
        else
        {
            int pending = session.PendingMemoryCount;
            memoryButton.Content = pending > 0 ? "共享记忆（" + pending + "待确认）" : "共享记忆";
        }
        if (conversationOptions.Visibility == Visibility.Visible) conversationOptions.ShowCurrent();
        else optionsButton.Content = session.PendingProfileRevisionCount > 0 ? "会话设置（" + session.PendingProfileRevisionCount + "画像更正）" : "会话设置";
    }

    private void RefreshConversationPicker()
    {
        syncingConversations = true;
        if (conversations.ItemsSource != session.Conversations) conversations.ItemsSource = session.Conversations;
        if (conversations.SelectedItem != session.CurrentConversation) conversations.SelectedItem = session.CurrentConversation;
        syncingConversations = false;
    }

    private void EditConversationTitle()
    {
        conversationTitle.Text = session.CurrentConversation.Title;
        renameRow.Visibility = Visibility.Visible;
        conversationTitle.Focus();
        conversationTitle.SelectAll();
    }

    private void CloseRename() { renameRow.Visibility = Visibility.Collapsed; }

    private void Rename()
    {
        ChangeConversation(delegate { session.RenameConversation(conversationTitle.Text); });
    }

    private void ChangeConversation(Action change)
    {
        try { change(); CloseRename(); }
        catch (ChatException e) { RefreshConversationPicker(); status.Text = e.Message; }
        catch (IOException) { ShowConversationSaveError(); }
        catch (UnauthorizedAccessException) { ShowConversationSaveError(); }
    }

    private void ShowConversationSaveError()
    {
        RefreshConversationPicker();
        status.Text = "对话或草稿暂时无法保存，请检查聊天目录和磁盘空间。";
    }

    private void Clear()
    {
        if (!DialogTheme.Message(this, "清空本对话", "清空「" + session.CurrentConversation.Title + "」的全部聊天记录？另一端下次同步时也会清空这批消息。", "清空")) return;
        try { session.ClearHistory(); }
        catch { status.Text = "记录未能清空，请检查数据目录权限。"; }
    }
}
