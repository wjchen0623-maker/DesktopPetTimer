using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatConversationPanel : ScrollViewer
{
    private readonly ChatSession session;
    private readonly TextBox persona;
    private readonly TextBlock feedback;
    private string conversationId;

    internal ChatConversationPanel(ChatSession session)
    {
        this.session = session;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var body = new StackPanel();
        Content = body;
        body.Children.Add(ChatUi.Hint("填写这个会话里桌宠的说话方式。留空时使用默认性格。"));
        persona = ChatUi.Input("", true, 90);
        persona.MaxLength = ChatSettings.PersonaLimit;
        System.Windows.Automation.AutomationProperties.SetName(persona, "本会话的性格");
        body.Children.Add(persona);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(ChatUi.Button("保存性格", delegate { Save(persona.Text); }, true));
        actions.Children.Add(ChatUi.Button("使用默认性格", delegate { Save(null); }));
        body.Children.Add(actions);
        feedback = ChatUi.Hint("");
        body.Children.Add(feedback);
    }

    internal void ShowCurrent()
    {
        if (!string.Equals(conversationId, session.CurrentConversation.Id, StringComparison.Ordinal))
        {
            conversationId = session.CurrentConversation.Id;
            persona.Text = session.CurrentOptions.Persona ?? "";
            feedback.Text = "";
        }
    }

    private void Save(string value)
    {
        try
        {
            session.SaveConversationPersona(value);
            persona.Text = session.CurrentOptions.Persona ?? "";
            feedback.Text = session.CurrentOptions.Persona == null ? "当前会话已恢复默认性格。" : "已保存当前会话的性格。";
        }
        catch (ChatException error) { feedback.Text = error.Message; }
        catch (IOException) { feedback.Text = "暂时无法保存性格，请检查本机数据目录。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "暂时无法保存性格，请检查本机数据目录。"; }
    }
}
