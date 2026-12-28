using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

internal sealed partial class PetWindow
{
    private string ChatFolder { get { return Path.Combine(Path.GetDirectoryName(preferencesPath), "Chat"); } }

    private void InitializeChat()
    {
        try { ChatCharacter.Sparxie.OpenStorage(ChatFolder); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (System.UnauthorizedAccessException) { }
        RestoreProactiveChat();
    }

    private void RestoreProactiveChat()
    {
        try
        {
            var root = new ChatStorage(ChatFolder);
            var role = new ChatStorage(Path.Combine(ChatFolder, "characters", "role-" + appearance.Character.id), appearance.Character.id);
            string active = role.LoadActiveConversation();
            System.Guid activeId;
            if (active != ChatStorage.DefaultConversationId && !System.Guid.TryParseExact(active, "N", out activeId)) active = ChatStorage.DefaultConversationId;
            if (root.HasProactiveConsent() || role.LoadConversationOptions(active).AutomaticMemoryAnalysis || ChatKnowledgeSync.Load(role).Options.Automatic)
                EnsureChatController();
        }
        catch (ChatException) { }
        catch (IOException) { }
        catch (System.UnauthorizedAccessException) { }
    }

    private void EnsureChatController()
    {
        if (chat != null) return;
        var character = DescribeChatCharacter(appearance.Character);
        var shared = new ChatStorage(ChatFolder);
        var local = character.OpenStorage(ChatFolder);
        var session = new ChatSession(local, new ChatModelClient(), character: character, sharedStorage: shared);
        chat = new ChatController(this, ChatAnchor, session, new ChatModelClient(), GetProactiveAvailability,
            ReminderHint, AvailableChatCharacters, SelectChatCharacter, ClaimReminderHint, ReminderHintCurrent, OpenAppearance);
        chat.FollowReminder = (owner,hint) => OpenReminderFollowUp(owner,hint,null);
        if (alerting) chat.SetAlertActive(true);
    }

    private static ChatCharacter DescribeChatCharacter(PetCharacterPack pack)
    {
        string persona = pack.chatPersona;
        if (persona == null && pack.Assets.IsEmbedded)
        {
            var stream = typeof(PetWindow).Assembly.GetManifestResourceStream("Characters." + pack.id + ".Persona.md");
            if (stream != null)
                using (var reader = new StreamReader(stream)) persona = reader.ReadToEnd();
        }
        return new ChatCharacter(pack.id, pack.name, persona, delegate
        {
            var pose = pack.Appearances[0];
            return CharacterStyle.CropPortrait(pack.Assets.Thumbnail(pose.ResourceName), pose.Head);
        }, pack);
    }

    private IList<ChatCharacter> AvailableChatCharacters()
    {
        return characters.Appearances.GroupBy(item => item.Character.id)
            .Select(group => DescribeChatCharacter(group.First().Character)).ToList();
    }

    private void SelectChatCharacter(string id)
    {
        if (id == appearance.Character.id) return;
        if (chat != null && chat.BackupBusy) throw new ChatException("请等当前备份或同步结束后再切换角色。");
        var next = characters.Appearances.FirstOrDefault(item => item.Character.id == id);
        if (next == null) throw new ChatException("这个角色已不可用，请重新打开聊天窗口。");
        bool bubble = chat != null && chat.VisibleChatMode == false;
        SetAppearance(RememberedLook(next.Character));
        EnsureChatController();
        if (bubble) chat.ResumeInMode(false, true);
        else chat.OpenConversationList();
    }

    private void RebindChatAfterAppearance()
    {
        if (dialogRoles != null) dialogRoles.Close();
        var settings = chat == null ? null : chat.DetachSettings();
        if (chat != null)
        {
            chat.Dispose();
            chat = null;
        }
        RefreshReminderText();
        RestoreProactiveChat();
        if (settings != null)
        {
            EnsureChatController();
            chat.AttachSettings(settings);
        }
    }

    private ProactiveAvailability GetProactiveAvailability()
    {
        if (!IsVisible || !IsEnabled || WindowState == WindowState.Minimized || deadline.HasValue || alerting || previewing ||
            reminderShowing || previewingMotion || pressPoint.HasValue || singleClick.IsEnabled || sprite.ContextMenu.IsOpen)
            return ProactiveAvailability.Busy;
        foreach (Window window in OwnedWindows) if (window != actionCue && window.IsVisible) return ProactiveAvailability.Busy;
        return idleFrame == null ? ProactiveAvailability.Ready : ProactiveAvailability.IdleAnimation;
    }
}
