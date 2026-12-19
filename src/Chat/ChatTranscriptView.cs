using System;
using System.Windows;
using System.Windows.Controls;

// Keep completed message controls alive while only the request status or draft changes.
internal sealed class ChatTranscriptView : StackPanel
{
    private int renderedCount = -1;
    private ChatTurn lastRendered;
    private StackPanel pending;
    private string pendingText, pendingSticker;
    private TextBox partialReply;

    internal bool Refresh(ChatSession session)
    {
        var history = session.History;
        int count = history.Count;
        ChatTurn last = count == 0 ? null : history[count - 1];
        bool changed = renderedCount != count || !ReferenceEquals(last, lastRendered);
        if (changed)
        {
            RemovePending();
            bool appended = renderedCount >= 0 && count == renderedCount + 1 &&
                (renderedCount == 0 || ReferenceEquals(history[count - 2], lastRendered));
            if (appended)
            {
                if (renderedCount == 0) Children.Clear();
                else if (count > 100) Children.RemoveAt(0);
                AddTurn(session.Stickers, last, session.Character.Name);
            }
            else
            {
                Children.Clear();
                if (count == 0) Children.Add(ChatUi.Hint("聊天记录会出现在这里。可以从一句问候开始。"));
                for (int i = Math.Max(0, count - 100); i < count; i++) AddTurn(session.Stickers, history[i], session.Character.Name);
            }
            renderedCount = count;
            lastRendered = last;
        }
        if (session.Busy)
        {
            if (pending == null || pendingText != session.LastInput || pendingSticker != session.LastInputStickerId)
            {
                RemovePending();
                pending = new StackPanel();
                pendingText = session.LastInput;
                pendingSticker = session.LastInputStickerId;
                AddMessage(pending, session.Stickers, "我", pendingText, pendingSticker);
                Children.Add(pending);
                changed = true;
            }
            if (!string.IsNullOrEmpty(session.StreamingReply))
            {
                if (partialReply == null)
                {
                    pending.Children.Add(ChatUi.Hint(session.Character.Name + " · 正在回复"));
                    partialReply = ChatUi.ReplyText("", double.PositiveInfinity);
                    pending.Children.Add(partialReply);
                }
                if (partialReply.Text != session.StreamingReply) { partialReply.Text = session.StreamingReply; changed = true; }
            }
        }
        else if (pending != null) { RemovePending(); changed = true; }
        return changed;
    }

    private void RemovePending()
    {
        if (pending != null) Children.Remove(pending);
        pending = null; pendingText = pendingSticker = null;
        partialReply = null;
    }

    internal void AddTurn(ChatStickerLibrary library, ChatTurn turn, string characterName)
    {
        var panel = new StackPanel();
        if (turn.ConflictedFromId != null) panel.Children.Add(ChatUi.Hint("同步冲突副本"));
        if (!turn.IsOpening) AddMessage(panel, library, "我", turn.User, turn.UserStickerId);
        AddMessage(panel, library, turn.IsOpening ? characterName + " · 主动搭话" : characterName,
            turn.Assistant, turn.AssistantStickerId);
        if (turn.TopicMaterial != null) panel.Children.Add(ChatUi.TopicAttribution(turn.TopicMaterial));
        Children.Add(panel);
    }

    private static void AddMessage(Panel panel, ChatStickerLibrary library, string name, string text, string stickerId)
    {
        var label = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 3) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        panel.Children.Add(label);
        if (!string.IsNullOrEmpty(text)) panel.Children.Add(ChatUi.ReplyText(text, double.PositiveInfinity));
        if (!string.IsNullOrEmpty(stickerId)) panel.Children.Add(ChatUi.Sticker(library, stickerId, 82));
    }
}
