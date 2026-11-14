using System;
using System.Windows;
using System.Windows.Controls;

// Keep completed message controls alive while only the request status or draft changes.
internal sealed class ChatTranscriptView : StackPanel
{
    private int renderedCount = -1;
    private ChatTurn lastRendered;
    private StackPanel pending;
    private string pendingText;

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
                AddTurn(last);
            }
            else
            {
                Children.Clear();
                if (count == 0) Children.Add(ChatUi.Hint("聊天记录会出现在这里。可以从一句问候开始。"));
                for (int i = Math.Max(0, count - 100); i < count; i++) AddTurn(history[i]);
            }
            renderedCount = count;
            lastRendered = last;
        }
        if (session.Busy)
        {
            if (pending == null || pendingText != session.LastInput)
            {
                RemovePending();
                pending = new StackPanel();
                pendingText = session.LastInput;
                AddMessage(pending, "我", pendingText);
                Children.Add(pending);
                changed = true;
            }
        }
        else if (pending != null) { RemovePending(); changed = true; }
        return changed;
    }

    private void RemovePending()
    {
        if (pending != null) Children.Remove(pending);
        pending = null; pendingText = null;
    }

    private void AddTurn(ChatTurn turn)
    {
        var panel = new StackPanel();
        AddMessage(panel, "我", turn.User);
        AddMessage(panel, ChatSettings.CharacterName, turn.Assistant);
        Children.Add(panel);
    }

    private static void AddMessage(Panel panel, string name, string text)
    {
        var label = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 3) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        panel.Children.Add(label);
        panel.Children.Add(ChatUi.ReplyText(text, double.PositiveInfinity));
    }
}
