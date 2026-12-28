using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatHistoryWindow : Window
{
    private const int PageSize = 100;
    private readonly ChatSession session;
    private readonly TextBox keyword, date;
    private readonly ChatTranscriptView results = new ChatTranscriptView();
    private readonly TextBlock status;
    private readonly Button older, newer;
    private int page;

    internal ChatHistoryWindow(ChatSession session, Window owner)
    {
        this.session = session;
        Owner = owner;
        Title = "查找记录 · " + session.CurrentConversation.Title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Margin = new Thickness(18) };
        DialogTheme.Apply(this, body);
        ChatUi.Resources(this, false);
        body.Children.Add(ChatUi.Hint("关键词（可选）"));
        keyword = ChatUi.Input("", false, 34);
        body.Children.Add(keyword);
        body.Children.Add(ChatUi.Hint("本地日期（可选，YYYY-MM-DD）"));
        date = ChatUi.Input("", false, 34);
        NumberInputKeys.SelectOnClick(date);
        body.Children.Add(date);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
        actions.Children.Add(ChatUi.Button("查找", delegate { page = 0; RefreshPage(); }, true));
        newer = ChatUi.Button("较新一页", delegate { page--; RefreshPage(); });
        older = ChatUi.Button("较早一页", delegate { page++; RefreshPage(); });
        actions.Children.Add(newer); actions.Children.Add(older);
        body.Children.Add(actions);
        status = ChatUi.Hint("");
        body.Children.Add(status);
        body.Children.Add(new ScrollViewer { Content = results, Height = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        RefreshPage();
    }

    internal static bool Matches(ChatTurn turn, string keyword, DateTime? date)
    {
        if (!string.IsNullOrWhiteSpace(keyword) && (turn.User ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0 &&
            (turn.Assistant ?? "").IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (!date.HasValue) return true;
        DateTimeOffset timestamp;
        return DateTimeOffset.TryParse(turn.UserTimeUtc ?? turn.TimeUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp)
            && timestamp.ToLocalTime().Date == date.Value.Date;
    }

    private void RefreshPage()
    {
        DateTime parsed;
        DateTime? day = null;
        if (!string.IsNullOrWhiteSpace(date.Text))
        {
            if (!DateTime.TryParseExact(date.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
            { status.Text = "请按 YYYY-MM-DD 输入日期。"; return; }
            day = parsed;
        }
        var matched = session.History.Where(turn => Matches(turn, keyword.Text.Trim(), day)).ToList();
        page = Math.Max(0, Math.Min(page, Math.Max(0, (matched.Count - 1) / PageSize)));
        int end = matched.Count - page * PageSize;
        int start = Math.Max(0, end - PageSize);
        results.Children.Clear();
        for (int index = start; index < end; index++)
        {
            DateTimeOffset timestamp;
            if (DateTimeOffset.TryParse(matched[index].UserTimeUtc ?? matched[index].TimeUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp))
                results.Children.Add(ChatUi.Hint(timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));
            results.AddTurn(session.Stickers, matched[index], session.Character.Name);
        }
        status.Text = matched.Count == 0 ? "没有符合条件的记录。" : string.Format("共 {0} 轮，当前显示第 {1}–{2} 轮", matched.Count, start + 1, end);
        newer.IsEnabled = page > 0;
        older.IsEnabled = start > 0;
    }
}
