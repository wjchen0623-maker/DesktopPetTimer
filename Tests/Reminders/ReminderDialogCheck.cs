using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>
/// P4 检查：日程管理窗口能列出、新建、编辑事件，校验错误可读，
/// 保存经由 PetWindow 写入本地文件。
/// </summary>
internal static class ReminderDialogCheck
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            TimeParsing();
            SaveAndEdit();
            FoldedList();
            HistoryDetails();
            BackupInteraction();
            RecoveryInteraction();
            GreetingScope();
            StudyAndTimeFormat();
            app.Shutdown();
            Console.WriteLine("All reminder dialog checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            app.Shutdown();
            return 1;
        }
    }

    private static void TimeParsing()
    {
        TimeSpan value;
        Require(ReminderDialog.TryParseTime("15:00", out value) && value == new TimeSpan(15, 0, 0), "解析 15:00");
        Require(ReminderDialog.TryParseTime("9:05", out value) && value == new TimeSpan(9, 5, 0), "解析 9:05");
        Require(ReminderDialog.TryParseTime("15", out value) && value == new TimeSpan(15, 0, 0), "解析 15");
        Require(!ReminderDialog.TryParseTime("24:00", out value), "拒绝 24:00");
        Require(!ReminderDialog.TryParseTime("15:60", out value), "拒绝 15:60");
        Require(!ReminderDialog.TryParseTime("abc", out value), "拒绝非时间文本");
        Require(!ReminderDialog.TryParseTime("", out value), "拒绝空文本");
        Console.WriteLine("PASS 时间输入解析与边界");
    }

    private static void SaveAndEdit()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "1", "100", "False", "0", "False" });
        var pet = new PetWindow(prefs);
        pet.ShowActivated = false;
        pet.Show();
        Pump(120);
        try
        {
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            ReminderSaveHandler save = delegate(ReminderEvent evt, out string error)
            {
                object[] args = { evt, null };
                bool ok = (bool)typeof(PetWindow).GetMethod("SaveReminder", Flags).Invoke(pet, args);
                error = (string)args[1];
                return ok;
            };
            Func<string, bool> remove = delegate(string id)
            {
                return (bool)typeof(PetWindow).GetMethod("DeleteReminder", Flags).Invoke(pet, new object[] { id });
            };
            var dialog = new ReminderDialog(events, save, remove, DateTime.Now) { Owner = pet };
            dialog.ShowActivated = false;
            dialog.Show();
            Pump(150);

            foreach (var sample in new[] { new[] { "03:14", "05:00" }, new[] { "03:00", "04:00" }, new[] { "23:14", "01:00" } })
            {
                var time = DateTime.Today.Add(TimeSpan.Parse(sample[0]));
                Invoke(dialog, "ResetEditor", time);
                Require(((ReminderDateTimeInput)Get(dialog, "start")).Text == sample[0] && ((ReminderDateTimeInput)Get(dialog, "end")).Text == sample[1],
                    "按当前分钟和向上取整后的整点生成默认时段");
            }
            // 空标题：保存被拒绝且显示可读错误。
            var title = (TextBox)Get(dialog, "title");
            var placeholder = (TextBlock)title.Template.FindName("Zero", title);
            Require(placeholder.Text == "", "空标题不显示计时器的数字占位");
            title.Text = "";
            dialog.Activate();
            title.Focus();
            Enter(dialog);
            Pump(80);
            var errorBlock = (TextBlock)Get(dialog, "error");
            Require(errorBlock.Visibility == Visibility.Visible && errorBlock.Text.Contains("标题"), "空标题保存被拒绝");
            Require(events.Count == 0, "校验失败不写入事件");

            // 填写第三档事件并保存；日期可任意输入，不受 120 天限制。
            title.Text = "整理实验记录";
            var dateText = (ReminderDateTimeInput)Get(dialog, "dateText");
            DateTime chosen = new DateTime(DateTime.Today.Year + 1, 6, 15);
            dateText.Text = chosen.ToString("yyyy-MM-dd");
            ((ReminderDateTimeInput)Get(dialog, "start")).Text = "15:00";
            ((ReminderDateTimeInput)Get(dialog, "end")).Text = "16:00";
            var level = (ComboBox)Get(dialog, "level");
            level.SelectedIndex = 2;
            var unit = (ComboBox)Get(dialog, "leadUnit");
            var arrow = Descendants(unit).OfType<System.Windows.Shapes.Path>().Single(p => p.Name == "Arrow");
            unit.IsDropDownOpen = true; Pump(50);
            Require(arrow.IsVisible && arrow.RenderTransform.Value.M22 < 0 && arrow.ActualWidth == 10 &&
                arrow.Fill == dialog.FindResource("Accent"), "单位展开时显示向上的实心强调色箭头");
            unit.IsDropDownOpen = false; Pump(50);
            Require(arrow.IsVisible && arrow.RenderTransform.Value.M22 > 0 && arrow.Fill == dialog.FindResource("DisclosureTint"),
                "单位收起后恢复向下的圆角箭头");
            var interval = (TextBox)Get(dialog, "repeat");
            var unitLabel = (TextBlock)Get(dialog, "repeatUnit");
            unit.SelectedIndex = 2;
            Require(unitLabel.Text.Trim() == "天提醒" && interval.Text == "1", "按天时默认每天提醒");
            ((TextBox)Get(dialog, "lead")).Text = "7";
            interval.Text = "2";
            unit.SelectedIndex = 0;
            Require(unitLabel.Text.Trim() == "分钟提醒" && interval.Text == "30", "切换到分钟恢复分钟间隔");
            interval.Text = "45";
            unit.SelectedIndex = 1;
            Require(unitLabel.Text.Trim() == "分钟提醒" && interval.Text == "45", "按小时提前也以分钟重复");
            unit.SelectedIndex = 2;
            Require(interval.Text == "2", "切回天保留输入");
            interval.Text = "366";
            Click(dialog, "保存事件");
            Require(events.Count == 0 && errorBlock.Text.Contains("365 天"), "日间隔超限不能保存");
            interval.Text = "2";
            ((ComboBox)Get(dialog, "ask")).SelectedIndex = 0;
            dialog.UpdateLayout();
            Pump(60);
            foreach (string field in new[] { "dateText", "start", "end", "lead", "repeat" })
            {
                var input = (FrameworkElement)Get(dialog, field);
                foreach (var box in new[] { input }.Concat(Descendants(input).OfType<FrameworkElement>()).OfType<TextBox>())
                {
                    var host = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
                    Require(host != null && host.ExtentHeight <= host.ViewportHeight + 0.5, field + " 数字完整可见");
                }
            }
            level.SelectedIndex = 0;
            dialog.UpdateLayout();
            Pump(60);
            var remindBox = (ReminderDateTimeInput)Get(dialog, "remind");
            var startBox = (ReminderDateTimeInput)Get(dialog, "start");
            Require(remindBox.Text == startBox.Text, "切换第一档时已经填入开始时间");
            startBox.Text = "14:37";
            Require(remindBox.Text == "14:37", "默认提醒随开始时间变化");
            remindBox.Text = "12:42";
            level.SelectedIndex = 1;
            startBox.Text = "15:00";
            level.SelectedIndex = 0;
            Require(remindBox.Text == "12:42", "手动定点在改开始时间和切档后仍保留");
            var clockParts = Descendants((ReminderDateTimeInput)Get(dialog, "start")).OfType<TextBox>().ToArray();
            var endHour = Descendants((ReminderDateTimeInput)Get(dialog, "end")).OfType<TextBox>().First();
            clockParts[0].Focus();
            CheckRunner.Wheel(clockParts[1], -120);
            Require(clockParts[1].Text == "59", "滚轮与方向键一样循环调整分钟");
            CheckRunner.Wheel(clockParts[1], 120);
            CheckRunner.Wheel(clockParts[0], -1920);
            Require(startBox.Text == "23:00", "小时连续滚动跨零点");
            CheckRunner.Wheel(clockParts[0], 1920);
            Press(clockParts[0], System.Windows.Input.Key.Up);
            Require(clockParts[0].Text == "16", "上方向键调整小时，实际 " + clockParts[0].Text + "，修饰键 " + Keyboard.Modifiers);
            Press(clockParts[0], System.Windows.Input.Key.Down);
            Press(clockParts[0], System.Windows.Input.Key.Right);
            Require(clockParts[1].IsKeyboardFocused, "向右切换分钟");
            Press(clockParts[1], System.Windows.Input.Key.Down);
            Require(clockParts[1].Text == "59", "分钟按一递减");
            Press(clockParts[1], System.Windows.Input.Key.Up);
            Press(clockParts[1], System.Windows.Input.Key.Right);
            Require(endHour.IsKeyboardFocused, "跨框切换至结束小时");
            Press(endHour, System.Windows.Input.Key.Left);
            Require(clockParts[1].IsKeyboardFocused, "向左回到开始分钟");
            clockParts[0].Focus();
            Type(clockParts[0], "９"); Type(clockParts[0], "：");
            Require(clockParts[1].IsKeyboardFocused, "一位小时后也可键入中文冒号跳到分钟");
            Type(clockParts[1], "０"); Type(clockParts[1], "７");
            Require(((ReminderDateTimeInput)Get(dialog, "start")).Text == "9:07", "全角数字分段录入");
            clockParts[1].RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "１５：００"), false, DataFormats.UnicodeText));
            Require(((ReminderDateTimeInput)Get(dialog, "start")).Text == "15:00", "在分钟段粘贴完整中文时间");
            var dateParts = Descendants(dateText).OfType<TextBox>().ToArray();
            dateText.Text = "2024-01-31";
            CheckRunner.Wheel(dateParts[1], 120);
            Require(dateText.Text == "2024-02-29", "滚轮调月保留合法日期");
            CheckRunner.Wheel(dateParts[0], 120);
            Require(dateText.Text == "2025-02-28", "平年二月没有 29 日");
            CheckRunner.Wheel(dateParts[2], -120);
            Require(dateText.Text == "2025-02-27", "滚轮调日");
            dateParts[2].Focus(); Press(dateParts[2], Key.Up);
            Require(dateText.Text == "2025-02-28", "日期方向键与滚轮步长一致");
            dateText.Text = chosen.ToString("yyyy-MM-dd");
            Press(dateParts[2], Key.Right);
            Require(clockParts[0].IsKeyboardFocused, "日期与开始时刻也能用方向键跨框");
            var endMinute = Descendants((ReminderDateTimeInput)Get(dialog, "end")).OfType<TextBox>().Last();
            endMinute.Focus(); Press(endMinute, Key.Right);
            Require(Descendants(remindBox).OfType<TextBox>().First().IsKeyboardFocused, "第一档进入提醒时刻");
            TimeSpan pasted;
            Require(ReminderDialog.TryParseTime("１５：０６", out pasted) && pasted.Minutes == 6, "兼容全角时间");
            level.SelectedIndex = 2;
            dialog.UpdateLayout();
            Pump(40);

            var leadInput = (TextBox)Get(dialog, "lead");
            endMinute.Focus(); Press(endMinute, Key.Right);
            Require(leadInput.IsKeyboardFocused, "跳过隐藏的提醒时刻");
            Press(leadInput, Key.Right);
            Require(interval.IsKeyboardFocused && interval.SelectionLength == interval.Text.Length, "全选重复间隔");
            Press(interval, Key.Right);
            Require(interval.IsKeyboardFocused, "隐藏的询问提前量不会获得焦点");
            CheckRunner.Wheel(leadInput, 120);
            Require(leadInput.Text == "8", "提前量按当前单位调整");
            CheckRunner.Wheel(leadInput, -120);
            CheckRunner.Wheel(interval, -120); Press(interval, Key.Down);
            Require(interval.Text == "1", "按天重复的下限");
            Press(interval, Key.Up);
            Press(interval, Key.Left);
            Require(leadInput.IsKeyboardFocused && interval.Text == "2", "返回提前量");

            // 日历弹层：打开、显示 6×7 天、点选回填。
            Invoke(dialog, "OpenCalendar");
            Pump(60);
            var popup = (Popup)Get(dialog, "datePopup");
            Require(popup.IsOpen, "日历弹层可以打开");
            Invoke(dialog, "ShiftMonth", 1);
            Require(((TextBlock)Get(dialog, "monthLabel")).Text == chosen.AddMonths(1).ToString("yyyy年M月"), "日历可以翻月");
            Invoke(dialog, "ShiftMonth", -1);
            Require(((TextBlock)Get(dialog, "monthLabel")).Text == chosen.ToString("yyyy年M月"), "日历可以翻回");
            var dayGrid = (UniformGrid)Get(dialog, "dayGrid");
            Require(dayGrid.Children.Count == 42, "日历为 6×7 网格");
            var pick = dayGrid.Children.OfType<Button>().First(item => ((DateTime)item.Tag).Date == chosen);
            pick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(40);
            Require(dateText.Text == chosen.ToString("yyyy-MM-dd"), "点选日期回填到输入框");
            Require(!popup.IsOpen, "选好后弹层收起");

            level.Focus();
            level.IsDropDownOpen = true;
            Pump(40);
            Enter(dialog);
            Require(!level.IsDropDownOpen && events.Count == 0, "下拉框的回车确认选项");
            ((ComboBox)Get(dialog, "ask")).SelectedIndex = 2;
            dialog.UpdateLayout();
            interval.Focus(); Press(interval, Key.Right);
            var offsetBox = (TextBox)Get(dialog, "askLead");
            Require(offsetBox.IsKeyboardFocused, "可见时进入询问提前量");
            offsetBox.Text = "34";
            CheckRunner.Wheel(offsetBox, 120);
            Require(offsetBox.Text == "35", "询问提前量按分钟调整");
            ((CheckBox)Get(dialog, "important")).IsChecked = true;
            ((CheckBox)Get(dialog, "modelGreeting")).IsChecked = true;
            title.Focus();
            Enter(dialog);
            Require(events.Count == 1, "标题框回车后只保存一条事件");
            ReminderEvent saved = events[0];
            Require(saved.Title == "整理实验记录", "标题保存正确");
            Require(saved.Level == ReminderLevel.RepeatWithAsk && saved.AskTiming == ReminderAskTiming.BeforeStart &&
                saved.AskLeadMinutes == 35 && saved.Important && saved.AllowModelGreeting, "单独询问时机、重要性与模型许可保存正确");
            Require(saved.LocalStart == chosen.AddHours(15) && saved.LocalEnd == chosen.AddHours(16),
                "任意日期与时段保存正确");
            Require(saved.LeadMinutes == 7 * 1440 && saved.RepeatMinutes == 2 * 1440, "天间隔与提前量均以分钟持久化");
            var store = new ReminderStore(folder);
            Require(store.Load().Single().RepeatMinutes == 2 * 1440 &&
                File.ReadAllText(Path.Combine(store.DaysDirectory, chosen.ToString("yyyy-MM-dd") + ".txt")).Contains("提前 7 天，每 2 天提醒"), "存档与按日文本一致");
            Require(title.Text == "", "保存后编辑区重置为空");
            Render(dialog, "reminder-dialog.png");

            // 编辑：改标题后保存，不新增重复事件。
            var loaded = events[0];
            Invoke(dialog, "LoadEditor", loaded);
            Pump(60);
            Require(unit.SelectedIndex == 2 && ((TextBox)Get(dialog, "lead")).Text == "7" && interval.Text == "2", "按天提前和重复回显");
            title.Text = "整理实验记录（改）";
            interval.Focus();
            Enter(dialog);
            Pump(120);
            Require(events.Count == 1, "编辑不新增重复事件");
            Require(events[0].Title == "整理实验记录（改）", "编辑后的标题已更新");
            Require(store.Load()[0].Title == "整理实验记录（改）", "编辑结果写入本地文件");
            events[0].RepeatMinutes = 30;
            Invoke(dialog, "LoadEditor", events[0]);
            Require(unit.SelectedIndex == 1 && ((TextBox)Get(dialog, "lead")).Text == "168" && interval.Text == "30",
                "旧版提前七天、每半小时提醒以等价的 168 小时回显");
            Click(dialog, "保存事件");
            Require(store.Load().Single().LeadMinutes == 7 * 1440 && events[0].RepeatMinutes == 30, "旧日程再次保存保留原频率");

            // 删除：回调移除并刷新。
            Require(remove(events[0].Id), "删除回调成功");
            Require(events.Count == 0, "删除后列表清空");
            title.Text = "跨午夜观测";
            dateText.Text = chosen.ToString("yyyy-MM-dd");
            ((ReminderDateTimeInput)Get(dialog, "start")).Text = "23:50";
            ((ReminderDateTimeInput)Get(dialog, "end")).Text = "00:20";
            level.SelectedIndex = 0;
            remindBox.Text = "25:00";
            Click(dialog, "保存事件");
            Require(events.Count == 0 && errorBlock.IsVisible, "无效的定点时间要先修正");
            remindBox.Text = "";
            Click(dialog, "保存事件");
            var overnight = store.Load().Single();
            Require(overnight.LocalRemindAt == chosen.AddHours(23).AddMinutes(50) &&
                overnight.LocalEnd == chosen.AddDays(1).AddMinutes(20), "跨午夜时段与默认提醒时刻能通过表单保存");
            Invoke(dialog, "LoadEditor", overnight);
            startBox.Text = "23:41";
            Require(remindBox.Text == "23:41", "重开编辑同时间的定点日程继续跟随");
            remindBox.Text = "22:40";
            Click(dialog, "保存事件");
            Invoke(dialog, "LoadEditor", store.Load().Single());
            startBox.Text = "23:43";
            Require(remindBox.Text == "22:40", "重开编辑自定义定点日程保留时刻");
            remindBox.Text = "00:10";
            Click(dialog, "保存事件");
            overnight = store.Load().Single();
            Require(overnight.LocalRemindAt == chosen.AddDays(1).AddMinutes(10) &&
                ReminderStore.LevelDetail(overnight).Contains("次日"), "跨午夜自定义定点保存到次日");
            Invoke(dialog, "LoadEditor", overnight);
            title.Text = "跨午夜观测（改）";
            Click(dialog, "保存事件");
            Require(store.Load().Single().LocalRemindAt == overnight.LocalRemindAt, "再次编辑保留次日时刻");
            Console.WriteLine("PASS 日程窗口新建/编辑/删除与本地持久化");

            var bubble = new ReminderBubbleWindow("完成询问", "今天 15:00 的整理实验记录完成了吗？", "这段时间的事，做完了就告诉我。",
                delegate { }, delegate { }, delegate { }) { Owner = pet };
            bubble.Show();
            Pump(120);
            Render(bubble, "reminder-bubble.png");
            bubble.Close();
            dialog.Close();
            CheckQuietEditor(pet, folder);
            Require(remove(overnight.Id),"清理普通日程");
            CheckCycles(pet,events);
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr key, IntPtr flags);

    private static void CheckCycles(PetWindow pet, List<ReminderEvent> events)
    {
        Invoke(pet,"OpenReminders"); Pump(80);
        var dialog = (ReminderDialog)Get(pet,"reminderDialog");
        var store = (ReminderStore)Get(pet,"reminderStore");
        var title = (TextBox)Get(dialog,"title");
        var date = (ReminderDateTimeInput)Get(dialog,"dateText");
        var unit = (ComboBox)Get(dialog,"cycleUnit");
        var scope = (ComboBox)Get(dialog,"cycleScope");
        var every = (TextBox)Get(dialog,"cycleEvery");
        var count = (TextBox)Get(dialog,"cycleCount");
        var preview = (TextBlock)Get(dialog,"cyclePreview");
        DateTime day = new DateTime(DateTime.Today.Year + 1,1,31);
        title.Text = "整理月末观测记录";
        date.Text = day.ToString("yyyy-MM-dd");
        ((ReminderDateTimeInput)Get(dialog,"start")).Text = "19:30";
        ((ReminderDateTimeInput)Get(dialog,"end")).Text = "20:30";
        unit.SelectedIndex = 3;
        every.Text = "0";
        Click(dialog,"保存事件");
        Require(events.Count == 0 && ((TextBlock)Get(dialog,"error")).Text.Contains("重复间隔"),"拒绝无效周期");
        every.Text = "1";
        count.Text = "5";
        ((ComboBox)Get(dialog,"level")).SelectedIndex = 0;
        Require(preview.Text.Contains(day.AddMonths(1).ToString("yyyy/MM/dd")) && preview.Text.Contains("03/31"),"短月预览");
        foreach (var look in PetAppearance.All.GroupBy(a=>a.Character.id).Select(g=>g.First()))
        {
            Invoke(pet,"SetAppearance",look); Pump(55);
            Require(dialog.Icon == CharacterTheme.Current.Style.Portrait && unit.SelectedIndex == 3 &&
                title.Text == "整理月末观测记录" && preview.IsVisible && preview.Text.Contains("03/31") &&
                ((FrameworkElement)Get(dialog,"cycleRow")).ActualWidth >= ((FrameworkElement)Get(dialog,"cycleRow")).DesiredSize.Width,
                "周期表单和草稿跟随 " + look.Character.id);
        }
        Require(!((TextBlock)Get(dialog,"error")).IsVisible, "修正周期后清除过期错误");
        Render(dialog,"cycle-month.png");
        dialog.Activate(); Pump(60);
        var minute = Descendants((ReminderDateTimeInput)Get(dialog,"end")).OfType<TextBox>().Last();
        minute.Focus(); Press(minute,Key.Right);
        Require(every.IsKeyboardFocused,"结束分钟向右进入周期");
        Press(every,Key.Up);
        Require(every.Text == "2","上键改变周期间隔");
        Press(every,Key.Down); Press(every,Key.Right);
        Require(count.IsKeyboardFocused,"周期向右进入次数");
        Press(count,Key.Right);
        var hour = Descendants((ReminderDateTimeInput)Get(dialog,"remind")).OfType<TextBox>().First();
        Require(hour.IsKeyboardFocused,"次数向右进入定点时刻");
        Press(hour,Key.Left);
        Require(count.IsKeyboardFocused,"定点向左回到次数");
        Enter(dialog); Pump(80);
        var first = store.Load().Single();
        Require(first.Recurrence.Total == 5 && unit.SelectedIndex == 0 && !preview.IsVisible,"回车保存并重置周期");
        Click(dialog,"编辑");
        Require(scope.SelectedIndex == 0 && !unit.IsVisible,"默认仅本次");
        title.Text = "提前整理本月记录";
        date.Text = day.AddDays(-1).ToString("yyyy-MM-dd");
        Click(dialog,"保存事件");
        Require(events.Count == 2 && events[0].Recurrence.Closed && events[1].LocalStart.Date == day.AddMonths(1)
            && events[1].Title == first.Title, "单次改期不移动后续");
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
            Click(dialog.OwnedWindows.Cast<Window>().Single(win=>win.IsVisible),"跳过本次");
        }));
        Click(dialog,"跳过"); Pump(80);
        Require(events.Single().Recurrence.Number == 2 && store.ReadHistory().Single().Outcome == "已跳过","跳过并独立归档");
        Click(dialog,"编辑"); scope.SelectedIndex = 1; Pump(80);
        Require(count.Text == "4" && preview.Text.Contains("03/31"),"短月修改保持月末");
        Render(dialog,"cycle-scope.png");
        unit.SelectedIndex = 2;
        every.Text = "2";
        Click(dialog,"保存事件");
        Require(pet.SkipReminder(events.Single().Id) == null && events.Single().LocalStart.Date == day.AddMonths(1).AddDays(14)
            && events.Single().Recurrence.Number == 3, "本次及以后按双周重排");
        dialog.RefreshList();
        Click(dialog,"编辑"); scope.SelectedIndex = 1;
        unit.SelectedIndex = 0;
        Click(dialog,"保存事件");
        Require(store.Load().Single().Recurrence == null && store.ReadHistory().Count == 2,"停止重复不清历史");
        Require(pet.DeleteReminder(events.Single().Id),"移除本次");
        var sample = first.Clone();
        sample.Id = Guid.NewGuid().ToString("N");
        string error;
        Require(pet.SaveReminder(sample,out error), "新建后续删除样本");
        var change = sample.Clone();
        change.Recurrence.Closed = true;
        Require(pet.SaveReminder(change,out error) && events.Count == 2, "单独保留后续");
        var later = events[1];
        later.Muted = true;
        later.UpcomingMentioned = true;
        Invoke(dialog,"LoadEditor",change);
        scope.SelectedIndex = 1;
        title.Text = "修改全组标题";
        Click(dialog,"保存事件");
        Require(events.Count == 2 && events[1].Id == later.Id && events[1].Muted && events[1].UpcomingMentioned &&
            events[1].Title == "修改全组标题" && events[0].Recurrence.Closed, "整组改名不重新提醒");
        Require(pet.DeleteReminder(change.Id) && !events.Any() && store.ReadHistory().Count == 2, "删除本次及以后");
        CycleTitleProgress(pet,dialog,events);
        dialog.Close();
        Console.WriteLine("PASS 周期预览、跨角色保留草稿、回车、编辑范围、跳过、停止与删除");
    }

    // 将轮询推进到第一期结束后，再回拨到可编辑时段。第二期已提前提醒并确认。
    private static void CycleTitleProgress(PetWindow pet, ReminderDialog dialog, List<ReminderEvent> events)
    {
        var store = (ReminderStore)Get(pet,"reminderStore");
        var queue = (ReminderQueue)Get(pet,"reminderQueue");
        var zone = TimeZoneInfo.Local;
        var start = DateTime.Today.AddDays(7).AddHours(10);
        var first = new ReminderEvent { Title = "周期记录", LocalStart = start, LocalEnd = start.AddMinutes(10),
            LocalRemindAt = start, Level = ReminderLevel.Repeat, LeadMinutes = 1440, RepeatMinutes = 1440,
            Recurrence = ReminderRecurrence.Start(start,1,1,3) };
        string error;
        Require(pet.SaveReminder(first,out error),"创建每日提醒");
        var wake = ReminderSchedule.ToUtc(start,zone).AddMinutes(15);
        Require(store.ArchiveEnded(events,null,wake,zone,queue) && events.Count == 2,"跨日后保留过期待回应项并续排");
        var second = events.Single(e => e.Recurrence.Number == 2);
        bool resumed;
        var advance = queue.Select(events,null,wake,zone,null,out resumed,second);
        Require(advance != null && advance.Event == second && !resumed,"第二期提前点可用");
        ReminderSchedule.MarkShown(second,advance,wake);
        ReminderSchedule.Acknowledge(second,wake);
        var late = queue.Select(events,null,wake,zone,null,out resumed);
        Require(late != null && late.Event == first && late.IsTerminal,"第一期为过期补发卡");
        ReminderSchedule.MarkShown(first,late,wake);
        Require(store.TrySave(events),"保存两期不同进度");

        foreach (bool series in new[] { false, true })
        {
            var old = events.Single(e => e.Id == first.Id);
            Invoke(dialog,"LoadEditor",old);
            ((ComboBox)Get(dialog,"cycleScope")).SelectedIndex = series ? 1 : 0;
            string name = series ? "整组改名" : "单次改名";
            ((TextBox)Get(dialog,"title")).Text = name;
            Click(dialog,"保存事件");
            var edited = events.Single(e => e.Id == first.Id);
            Require(edited.Title == name && edited.TerminalCard && !queue.KeepTerminal(old,wake) &&
                queue.KeepTerminal(edited,wake.AddSeconds(59)) && !queue.KeepTerminal(edited,wake.AddMinutes(1)),
                name + "保留首次展示截止时间");
            var saved = store.Load();
            var following = saved.Single(e => e.Id == second.Id);
            Require(saved.Count == 2 && following.Title == (series ? name : second.Title) && following.Muted &&
                following.LastFiredUtcTicks == advance.ReminderSlotTicks && following.Recurrence.HasNext,
                name + "保留后续已收到状态及续排规则");
            Require(!new ReminderQueue().Pending(saved,wake.AddMinutes(-9),zone,null).Any() &&
                !ReminderSchedule.Evaluate(saved,wake,zone).Any(),"重读后无旧卡或重复提醒");
        }
        Require(store.ArchiveEnded(events,null,wake.AddMinutes(1),zone,queue) &&
            events.Single().Id == second.Id && store.ReadHistory().Count(h => h.Event.Id == first.Id) == 1,
            "到期只归档一次，后续不丢失");
        Console.WriteLine("PASS 周期单次及整组改名，保留已确认实例和原应答期限，重读不恢复过期卡");
    }

    private static void CheckQuietEditor(PetWindow pet, string folder)
    {
        Invoke(pet, "OpenReminders");
        var live = (ReminderDialog)Get(pet, "reminderDialog");
        Exception failure = null;
        live.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
            Window editor = null;
            try
            {
                editor = live.OwnedWindows.Cast<Window>().Single(w => w.Title == "日程免打扰");
                editor.UpdateLayout();
                Descendants(editor).OfType<CheckBox>().Single().IsChecked = true;
                var inputs = Descendants(editor).OfType<ReminderDateTimeInput>().ToArray();
                inputs[0].Text = "21:35";
                inputs[1].Text = "07:10";
                var minute = Descendants(inputs[0]).OfType<TextBox>().Last();
                minute.Focus(); Press(minute, Key.Right);
                Require(Descendants(inputs[1]).OfType<TextBox>().First().IsKeyboardFocused, "免打扰时段跨框切换");
                Click(editor, "保存设置");
            }
            catch (Exception e) { failure = e; }
            finally { if (editor != null && editor.IsVisible) editor.Close(); }
        }));
        Click(live, "免打扰");
        if (failure != null) throw failure;
        var store = new ReminderStore(folder);
        store.Load();
        Require(store.QuietHours.Enabled && store.QuietHours.StartMinute == 1295 && store.QuietHours.EndMinute == 430, "真实设置入口保存分钟级跨日时段");
        live.Close();
    }

    private static void Enter(Window dialog)
    {
        SendKey(dialog, 13, 0x1C);
    }

    private static void SendKey(Window dialog, int virtualKey, int scanCode)
    {
        IntPtr window = new WindowInteropHelper(dialog).Handle;
        int flags = (scanCode << 16) | 1;
        Require(PostMessage(window, 0x100, new IntPtr(virtualKey), new IntPtr(flags)) &&
            PostMessage(window, 0x101, new IntPtr(virtualKey), new IntPtr(flags | unchecked((int)0xC0000000))), "向测试窗口发送按键");
        Pump(100);
    }

    private static void Type(TextBox box, string text)
    {
        var composition = new TextComposition(InputManager.Current, box, text);
        box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
    }

    private static void Press(TextBox box, System.Windows.Input.Key key)
    {
        box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(box), Environment.TickCount, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
    }

    private static void FoldedList()
    {
        string prefs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "list-data", "prefs.txt");
        var pet = new PetWindow(prefs) { ShowActivated = false };
        pet.Show(); Pump(80);
        try
        {
            for (int i = 0; i < 5; i++)
            {
                var day = DateTime.Today.AddDays(i + 1).AddHours(12);
                string error;
                Require(pet.SaveReminder(new ReminderEvent { Title = "列表事件" + i, LocalStart = day,
                    LocalEnd = day.AddHours(1), LocalRemindAt = day, Important = i == 0, AllowModelGreeting = i == 0 },
                    out error), "保存列表事件");
            }
            Invoke(pet, "SetScalePercent", 20);
            Invoke(pet, "OpenReminders");
            var dialog = (ReminderDialog)Get(pet, "reminderDialog");
            var lead = (TextBox)Get(dialog, "lead");
            ((ComboBox)Get(dialog, "leadUnit")).SelectedIndex = 0;
            lead.Text = ReminderEvent.MaxLeadMinutes.ToString();
            var level = (ComboBox)Get(dialog, "level");
            foreach (string field in new[] { "lead", "repeat", "dateText", "start", "end", "remind" })
            {
                if (field == "remind") level.SelectedIndex = 0;
                dialog.UpdateLayout();
                var control = (FrameworkElement)Get(dialog, field);
                foreach (var box in new[] { control }.Concat(Descendants(control).OfType<FrameworkElement>()).OfType<TextBox>())
                {
                    var host = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
                    Require(box.IsVisible && box.FontSize >= 18 && host.ViewportWidth > 0 &&
                        host.ExtentWidth <= host.ViewportWidth + 0.5 && host.ExtentHeight <= host.ViewportHeight + 0.5,
                        field + " 在最小桌宠尺寸下字号清晰，数字横向和纵向完整");
                }
            }
            Invoke(dialog, "ResetEditor", DateTime.Now);
            var list = (StackPanel)Get(dialog, "listPanel");
            var more = (Button)Get(dialog, "overflowButton");
            Require(list.Children.Count == 3 && more.IsVisible, "五项中默认显示三项");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(80);
            var side = (Window)Get(dialog, "allWindow");
            Require(side.IsVisible && side.Owner == dialog && ((StackPanel)Get(dialog, "allRows")).Children.Count == 5,
                "侧框完整展示五项");
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            var expiring = events[0];
            foreach (var root in new DependencyObject[] { list, side })
                Require(Descendants(root).OfType<TextBlock>().Any(t => t.Text.Contains("下次提醒") &&
                    t.Text.Contains("12:00") && t.Text.Contains("忽略免打扰") && t.Text.Contains("模型问候授权本次")),
                    "主列表与侧栏显示下次提醒、重要性和问候授权");
            expiring.LastFiredUtcTicks = ReminderSchedule.ToUtc(expiring.LocalRemindAt,TimeZoneInfo.Local).UtcTicks;
            dialog.RefreshPreviews(DateTimeOffset.Now, expiring);
            Require(Descendants(list).OfType<TextBlock>().Any(t => t.Text.Contains("本次无后续提醒")), "消费定点后更新摘要");
            expiring.LastFiredUtcTicks = 0;
            expiring.LocalEnd = DateTime.Now.AddSeconds(1);
            dialog.RefreshList();
            CheckRunner.Until(() => !Descendants(list).OfType<TextBlock>().Any(t => t.Text == expiring.Title) &&
            !Descendants(side).OfType<TextBlock>().Any(t => t.Text == expiring.Title), "到期事件仍在列表中", 4000);
            Require(!Descendants(list).OfType<TextBlock>().Any(t => t.Text == expiring.Title) &&
                !Descendants(side).OfType<TextBlock>().Any(t => t.Text == expiring.Title), "打开的主列表和侧框均自动收起到期事件");
            expiring.LocalEnd = expiring.LocalStart.AddHours(1);
            dialog.RefreshList();
            Render(dialog, "reminder-list.png");
            Render(side, "reminder-all.png");
            side.Close();
            ((ComboBox)Get(dialog, "countPicker")).SelectedIndex = 5;
            Require(list.Children.Count == 5 && !more.IsVisible, "全部容纳时收起入口消失");
            pet.Close(); Pump(50);
            pet = new PetWindow(prefs) { ShowActivated = false };
            pet.Show(); Pump(80);
            Invoke(pet, "OpenReminders");
            dialog = (ReminderDialog)Get(pet, "reminderDialog");
            Require(((ComboBox)Get(dialog, "countPicker")).SelectedIndex == 5 &&
                ((StackPanel)Get(dialog, "listPanel")).Children.Count == 5, "重启后仍使用指定数量");
        }
        finally { pet.Close(); Pump(60); }
        Console.WriteLine("PASS 列表收纳、全部日程侧框、数量与偏好重启恢复");
    }

    private static void HistoryDetails()
    {
        string prefs = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history-data", "prefs.txt");
        var pet = new PetWindow(prefs) { ShowActivated = false };
        pet.Show(); Pump(80);
        try
        {
            Invoke(pet, "OpenReminders");
            var dialog = (ReminderDialog)Get(pet, "reminderDialog");
            var title = (TextBox)Get(dialog, "title");
            title.Text = "尚未保存的草稿";
            Click(dialog, "历史日程"); Pump(60);
            var side = (Window)Get(dialog, "allWindow");
            var store = (ReminderStore)Get(pet, "reminderStore");
            Require(side.IsVisible && side.Owner == dialog && Descendants(side).OfType<TextBlock>().Any(t => t.Text == "暂无历史日程")
                && !File.Exists(store.HistoryPath), "初次查看空历史不生成文件");
            Click(dialog, "历史日程"); Pump(40);
            Require(!side.IsVisible && Get(dialog, "allWindow") == null && title.Text == "尚未保存的草稿",
                "再点同一按钮只收起侧栏，保留编辑草稿");
            Click(dialog, "历史日程"); Pump(40);
            side = (Window)Get(dialog, "allWindow");
            Require(side.IsVisible && side.Owner == dialog, "收起后可用同一按钮再次打开");
            Directory.CreateDirectory(Path.GetDirectoryName(store.HistoryPath));
            File.WriteAllText(store.HistoryPath, "{broken");
            dialog.RefreshList(); Pump(40);
            Require(Descendants(side).OfType<TextBlock>().Any(t => t.Text.StartsWith("无法读取历史日程")) &&
                File.ReadAllText(store.HistoryPath) == "{broken", "读取异常显示原因并保留历史文件");
            File.Delete(store.HistoryPath);
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            DateTime night = DateTime.Today.AddDays(-3).AddHours(23);
            var finished = new ReminderEvent { Title = "整理观测记录", Level = ReminderLevel.RepeatWithAsk,
                LocalStart = night, LocalEnd = night.AddHours(2), LocalRemindAt = night, LeadMinutes = 2 * 1440, RepeatMinutes = 1440 };
            ReminderSchedule.Complete(finished, DateTimeOffset.Now);
            events.Add(finished);
            events.Add(new ReminderEvent { Title = "校对读书笔记", LocalStart = night.AddDays(-1), LocalEnd = night.AddDays(-1).AddHours(1),
                LocalRemindAt = night.AddDays(-1) });
            Invoke(pet, "CheckReminders"); Pump(80);
            var rows = Descendants(side).OfType<Expander>().ToList();
            Require(rows.Count == 2 && rows.All(r => !r.IsExpanded) && Descendants(rows[0]).OfType<TextBlock>().Any(t => t.Text == finished.Title) &&
                Descendants(rows[1]).OfType<TextBlock>().Any(t => t.Text.Contains("完成情况未确认")), "已打开的历史侧栏自动展示归档结果");
            var toggle = Descendants(rows[0]).OfType<ToggleButton>().First();
            side.Activate(); toggle.Focus();
            SendKey(side, 32, 0x39);
            string detail = Descendants((DependencyObject)rows[0].Content).OfType<TextBlock>().First().Text;
            Require(rows[0].IsExpanded && detail.Contains(night.AddHours(2).ToString("yyyy-MM-dd HH:mm")) &&
                detail.Contains("每 1 天提醒") && detail.Contains("归档") && !Descendants(rows[0]).OfType<Button>().Any(b => Equals(b.Content, "恢复提醒")),
                "展开详情列出跨午夜时段、提醒规则和归档时刻");
            Render(side, "reminder-history.png");
            var picker = Descendants((DependencyObject)rows[0].Content).OfType<ComboBox>().Single();
            Require(picker.SelectedIndex == 1, "提前完成的记录到点后允许更正");
            picker.SelectedIndex = 2;
            Click(side,"保存结果"); Pump(70);
            Require(store.ReadHistory().Single(item=>item.Event.Id == finished.Id).Outcome == "未完成" &&
                Descendants(side).OfType<Expander>().First().IsExpanded && title.Text == "尚未保存的草稿", "补记后保留详情与草稿");
            Render(side,"history-outcome.png");
            picker = Descendants((DependencyObject)Descendants(side).OfType<Expander>().First().Content).OfType<ComboBox>().Single();
            picker.SelectedIndex = 1;
            Click(side,"保存结果"); Pump(50);
            Require(store.ReadHistory().Single(item=>item.Event.Id == finished.Id).Outcome == "已完成","允许纠正误点");
            for (int i = 0; i < 19; i++)
            {
                var day = night.AddDays(-2 - i);
                events.Add(new ReminderEvent { Title = "旧日程 " + i, LocalStart = day, LocalEnd = day.AddHours(1), LocalRemindAt = day });
            }
            Invoke(pet, "CheckReminders"); Pump(80);
            Require(Descendants(side).OfType<Expander>().Count() == 20, "较长历史分批显示");
            var search = (TextBox)Get(dialog,"historySearch");
            var period = (ComboBox)Get(dialog,"historyPeriod");
            var result = (ComboBox)Get(dialog,"historyResult");
            search.Text = "旧日程 18"; Pump(45);
            Require(Descendants(side).OfType<Expander>().Count() == 1 &&
                ((TextBlock)Get(dialog,"historyCount")).Text.Contains("1 / 21"), "全量检索包含未加载的历史");
            period.SelectedIndex = 2; Pump(40);
            Require(!Descendants(side).OfType<Expander>().Any(), "日期与标题组合筛选");
            search.Text = night.AddHours(2).ToString("yyyy-MM-dd");
            result.SelectedItem = "已完成"; Pump(40);
            Require(Descendants(side).OfType<Expander>().Single().IsExpanded, "跨日可用结束日期查询并保留展开状态");
            search.Text = "";
            result.SelectedItem = "未确认"; Pump(45);
            Require(Descendants(side).OfType<Expander>().Count() == 4, "近七天含跨日和未确认结果");
            var other = PetAppearance.All.First(look => look.Character != PetAppearance.All[0].Character);
            Invoke(pet,"SetAppearance",other); Pump(70);
            Require(side.Icon == CharacterTheme.Current.Style.Portrait && result.SelectedIndex == 1 &&
                Descendants(side).OfType<Expander>().Count() == 4, "换角色同步主题且保留筛选");
            Render(side,"history-filter.png");
            Click(side, "重置"); Pump(60);
            Require(Descendants(side).OfType<Expander>().Count() == 20 && period.SelectedIndex == 0 &&
                result.SelectedIndex == 0 && search.Text == "", "一键重置和分批显示");
            Console.WriteLine("PASS 全量搜索、跨午夜、组合筛选、角色主题切换及重置");
            Click(side, "再显示 1 项"); Pump(80);
            var expanded = Descendants(side).OfType<Expander>().Single(r => r.IsExpanded);
            Require(Descendants(side).OfType<Expander>().Count() == 21 && Descendants(expanded).OfType<TextBlock>().Any(t => t.Text == finished.Title)
                && events.Count == 0 && title.Text == "尚未保存的草稿", "加载更多及操作侧栏保留展开项和表单草稿");
            side.Close();
            pet.Close(); Pump(40);
            pet = new PetWindow(prefs) { ShowActivated = false };
            pet.Show(); Pump(40);
            Invoke(pet, "OpenReminders");
            dialog = (ReminderDialog)Get(pet, "reminderDialog");
            Click(dialog, "历史日程"); Pump(60);
            side = (Window)Get(dialog, "allWindow");
            Require(Descendants(side).OfType<Expander>().Count() == 20, "重启后可查看原有归档");
            Console.WriteLine("PASS 历史入口、空状态、实时归档、展开详情、跨日、分批查看及重启");
        }
        finally { pet.Close(); Pump(50); }
    }

    private static void BackupInteraction()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"merge-ui");
        var pet = new PetWindow(Path.Combine(folder,"prefs.txt")) { ShowActivated = false };
        pet.Show(); Pump(80);
        try
        {
            var now = DateTime.Now;
            var active = (List<ReminderEvent>)Get(pet,"reminderEvents");
            var store = (ReminderStore)Get(pet,"reminderStore");
            var existing = new ReminderEvent { Title = "本机记录", LocalStart = now.AddHours(2),
                LocalEnd = now.AddHours(3), LocalRemindAt = now.AddHours(2) };
            active.Add(existing);
            Require(store.TrySave(active),"本地样本");
            var other = new ReminderStore(Path.Combine(folder,"source"));
            var source = new List<ReminderEvent> { existing.Clone() };
            foreach (var title in new[] { "准备组会", "整理笔记", "提交报告" })
            {
                var start = now.AddDays(source.Count == 1 ? 1 : -3);
                source.Add(new ReminderEvent { Title = title, LocalStart = start, LocalEnd = start.AddHours(1), LocalRemindAt = start });
            }
            string path = Path.Combine(folder,"preview.json");
            Require(other.ExportBackup(path,source,DateTimeOffset.Now),"准备恢复预览");
            Invoke(pet,"OpenReminders"); Pump(80);
            var dialog = (ReminderDialog)Get(pet,"reminderDialog");
            ((TextBox)Get(dialog,"title")).Text = "还在编辑的日程";
            Click(dialog,"历史日程"); Pump(60);
            var side = (Window)Get(dialog,"allWindow");
            foreach (var look in PetAppearance.All.GroupBy(a=>a.Character.id).Select(g=>g.First()))
            {
                Invoke(pet,"SetAppearance",look); Pump(40);
                Require(side.Icon == CharacterTheme.Current.Style.Portrait &&
                    Descendants(side).OfType<Button>().Any(button=>Equals(button.Content,"备份与恢复")),
                    "历史与备份跟随 " + look.Character.id);
            }
            var plan = store.PreviewBackup(path,active,DateTimeOffset.Now,TimeZoneInfo.Local);
            Require(plan != null && plan.History.Count == 2 && plan.Active.Count == 1 && plan.Skipped == 1,"预览合并统计");
            var previewMethod = typeof(ReminderDialog).GetMethod("MergeWindow",Flags);
            foreach (bool confirm in new[] { false,true })
            {
                var viewer = (Window)previewMethod.Invoke(dialog,new object[] { side,plan });
                viewer.ContentRendered += delegate {
                    Require(Descendants(viewer).OfType<CheckBox>().Single().IsChecked != true,"默认保留本机时段");
                    if (!confirm) Render(viewer,"history-preview.png");
                    Click(viewer,confirm ? "确认恢复" : "取消");
                };
                Require(viewer.ShowDialog() == confirm,"确认与取消按钮");
                Pump(80);
                Require(active.Count == (confirm ? 2 : 1) && store.ReadHistory().Count == (confirm ? 2 : 0) &&
                    Descendants(side).OfType<Expander>().Count() == (confirm ? 2 : 0) &&
                    ((TextBox)Get(dialog,"title")).Text == "还在编辑的日程", "导入刷新且不清空表单，取消无改动");
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                var menu = side.OwnedWindows.OfType<Window>().Single(window=>window.Title == "备份与恢复");
                Render(menu,"history-backup.png");
                Require(Descendants(menu).OfType<Button>().Any(button=>Equals(button.Content,"导出列表") && button.IsEnabled),
                    "存在匹配项时 CSV 可用");
                menu.Close();
            }));
            Click(side,"备份与恢复"); Pump(60);
            Console.WriteLine("PASS 六个角色共用历史、备份菜单、预览取消、确认合并与草稿保护");
        }
        finally { pet.Close(); Pump(60); }
    }

    private static void StudyAndTimeFormat()
    {
        var pet = new PetWindow(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"study-edit","prefs.txt"));
        var original = Thread.CurrentThread.CurrentCulture;
        pet.Show(); Pump(80);
        try
        {
            var date = DateTime.Today.AddDays(1);
            var store = (ReminderStore)Get(pet,"reminderStore");
            var list = (List<ReminderEvent>)Get(pet,"reminderEvents");
            var plan = new Dictionary<string,string> { { "日/" + date.ToString("yyyy-MM-dd"),"09:00-10:30 测试课程" } };
            Require(store.ApplyStudy(list,plan,date),"准备学习事件");
            var previous = list.Single();
            var custom = (System.Globalization.CultureInfo)original.Clone();
            custom.DateTimeFormat.TimeSeparator = ".";
            Thread.CurrentThread.CurrentCulture = custom;
            Invoke(pet,"OpenReminders"); Pump(60);
            var dialog = (ReminderDialog)Get(pet,"reminderDialog");
            Invoke(dialog,"LoadEditor",previous);
            Require(((ReminderDateTimeInput)Get(dialog,"start")).Text=="10:30","系统点号不影响回填");
            ((CheckBox)Get(dialog,"important")).IsChecked = true;
            Click(dialog,"保存事件");
            var saved = list.Single();
            Require(saved.Important && !string.IsNullOrEmpty(saved.StudyToken) && saved.StudyToken==previous.StudyToken &&
                saved.StudyState==previous.StudyState,"编辑保留学习关联");
            Console.WriteLine("PASS 系统时间分隔符和学习日程编辑");
        }
        finally { Thread.CurrentThread.CurrentCulture = original; pet.Close(); Pump(60); }
    }

    private static void GreetingScope()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"greeting-scope");
        var pet = new PetWindow(Path.Combine(folder,"prefs.txt")) { ShowActivated = false };
        pet.Show(); Pump(80);
        try
        {
            Invoke(pet,"OpenReminders"); Pump(60);
            var dialog = (ReminderDialog)Get(pet,"reminderDialog");
            var active = (List<ReminderEvent>)Get(pet,"reminderEvents");
            var grant = (CheckBox)Get(dialog,"modelGreeting");
            var title = (TextBox)Get(dialog,"title");
            var unit = (ComboBox)Get(dialog,"cycleUnit");
            var day = DateTime.Today.AddDays(2).AddHours(10);
            var item = new ReminderEvent { Title = "原有授权", LocalStart = day, LocalEnd = day.AddHours(1),
                LocalRemindAt = day, AllowModelGreeting = true };
            active.Add(item);
            foreach (var look in PetAppearance.All.GroupBy(a=>a.Character.id).Select(g=>g.First()))
            {
                Invoke(dialog,"LoadEditor",item);
                Require(grant.IsChecked == true,"原有授权正确回填");
                Invoke(pet,"SetAppearance",look); Pump(25);
                title.Text = "另存草稿";
                Invoke(dialog,"RefreshListAt",new DateTimeOffset(day.AddHours(1)));
                Require(grant.IsChecked == false && Get(dialog,"editingId") == null && title.Text == "另存草稿",
                    "到期转新建清除授权，保留草稿 " + look.Character.id);
            }
            ((ReminderDateTimeInput)Get(dialog,"dateText")).Text = day.AddDays(1).ToString("yyyy-MM-dd");
            Click(dialog,"保存事件");
            Require(active.Count == 2 && active[1].Id != item.Id && !active[1].AllowModelGreeting && item.AllowModelGreeting,
                "新编号不继承授权");
            Invoke(dialog,"LoadEditor",item);
            unit.SelectedIndex = 1;
            Require(grant.IsChecked == false && grant.Content.ToString().Contains("本次及以后"),"单次转周期需重新选择");
            grant.IsChecked = true;
            Click(dialog,"保存事件");
            var series = active[0];
            Require(series.Recurrence.Next(series).AllowModelGreeting,"明确授权周期沿用");
            Invoke(dialog,"LoadEditor",series);
            Require(!grant.Content.ToString().Contains("以后"),"默认只改本次");
            grant.IsChecked = false;
            Click(dialog,"保存事件");
            Require(!active[0].AllowModelGreeting && active.Last().AllowModelGreeting,"本次撤回不改后续");
            Console.WriteLine("PASS 到期转新建清除模型授权，切换角色保留草稿，单次及周期范围分明");
        }
        finally { pet.Close(); Pump(60); }
    }

    private static void RecoveryInteraction()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"recovery-ui");
        var seed = new ReminderStore(folder);
        var start = DateTime.Today.AddDays(2).AddHours(11);
        var first = new ReminderEvent { Title = "保留的日程", LocalStart = start, LocalEnd = start.AddHours(1), LocalRemindAt = start };
        var second = new ReminderEvent { Title = "从副本找回", LocalStart = start, LocalEnd = start.AddHours(2),
            Level = ReminderLevel.Repeat, LocalRemindAt = start, AllowModelGreeting = true };
        for (int i = 0; i < 4; i++)
        {
            first.Title = "保留的日程" + i;
            Require(seed.TrySave(new[] { first,second }),"保存本机副本");
        }
        var copies = Directory.GetFiles(seed.RecoveryDirectory,"*.json");
        Require(copies.Length == 3 && copies.All(p=>!File.ReadAllText(p).Contains("\"AllowModelGreeting\":true")) &&
            second.AllowModelGreeting,"只留三份，移除副本授权且不改变原日程");
        string damaged = File.ReadAllText(seed.FilePath).Replace("\"Level\":2","\"Level\":\"wrong\"");
        File.WriteAllText(seed.FilePath,damaged);
        var pet = new PetWindow(Path.Combine(folder,"prefs.txt")) { ShowActivated = false };
        pet.Show(); Pump(100);
        try
        {
            var active = (List<ReminderEvent>)Get(pet,"reminderEvents");
            var store = (ReminderStore)Get(pet,"reminderStore");
            Require(active.Single().Id == first.Id && ((DispatcherTimer)Get(pet,"reminderTimer")).IsEnabled,
                "坏记录不阻断启动");
            Invoke(pet,"OpenReminders"); Pump(80);
            var dialog = (ReminderDialog)Get(pet,"reminderDialog");
            foreach (bool confirm in new[] { false,true })
            {
                Require(((Button)Get(dialog,"repairButton")).IsVisible,"修复入口可见");
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                    var prompt = dialog.OwnedWindows.OfType<Window>().Single(w=>w.Title == "修复日程");
                    Require(Descendants(prompt).OfType<Button>().Single(b=>b.IsDefault).Content.Equals("取消"),"默认取消");
                    if (confirm) Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                        dialog.OwnedWindows.OfType<Window>().Single(w=>w.Title=="已解除只读").Close();
                    }));
                    Click(prompt,confirm ? "确认修复" : "取消");
                }));
                Click(dialog,"修复日程"); Pump(60);
                Require(store.ReadOnly != confirm && (File.ReadAllText(store.FilePath)==damaged) != confirm,"确认前原件不变");
            }
            Require(!((Button)Get(dialog,"repairButton")).IsVisible,"修复后隐藏入口");
            var plan = store.PreviewBackup(copies[0],active,DateTimeOffset.Now,TimeZoneInfo.Local);
            Require(plan != null && plan.Active.Count == 1 && store.MergeBackup(plan,active,false,DateTimeOffset.Now,TimeZoneInfo.Local)
                && active.Count == 2 && !active.Single(e=>e.Id==second.Id).AllowModelGreeting && active[0].Title==first.Title,
                "只补缺项且模型授权关闭");
            Console.WriteLine("PASS 异常数据不中断启动、三份副本、确认修复与补回授权隔离");
        }
        finally { pet.Close(); Pump(60); }
    }

    private static void Render(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2),
            (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name))) encoder.Save(file);
    }

    private static void Click(Window root, string label)
    {
        Button button = Descendants(root).OfType<Button>().FirstOrDefault(item => (item.Content as string) == label);
        if (button == null) throw new InvalidOperationException("找不到按钮：" + label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }

    private static object Get(object target, string name)
    {
        return target.GetType().GetField(name, Flags).GetValue(target);
    }

    private static void Invoke(object target, string name, params object[] args)
    {
        target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAILED: " + message);
    }

    private static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        } while (clock.ElapsedMilliseconds < milliseconds);
    }
}
