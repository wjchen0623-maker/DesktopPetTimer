using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class CharacterThemeCheck
{
    const BindingFlags Member = BindingFlags.NonPublic | BindingFlags.Instance;
    [STAThread] static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"theme-check");
        Directory.CreateDirectory(folder);
        var pet = new PetWindow(Path.Combine(folder,"prefs.txt"));
        pet.Show();
        try { Check(pet, folder); }
        finally { pet.Close(); app.Shutdown(); }
    }

    static void Check(PetWindow pet, string folder)
    {
        typeof(PetWindow).GetMethod("OpenSettings",Member,null,Type.EmptyTypes,null).Invoke(pet,null);
        var timer = (TimerDialog)typeof(PetWindow).GetField("settingsDialog",Member).GetValue(pet);
        var hours = (TextBox)typeof(TimerDialog).GetField("hours",Member).GetValue(timer);
        hours.Text = "7";
        var menu = ((Image)typeof(PetWindow).GetField("sprite",Member).GetValue(pet)).ContextMenu;
        var reminder = new ReminderBubbleWindow("日程提醒","测试任务","", delegate {}, delegate {}, delegate {});
        reminder.Show();
        var cloud = new ThoughtBubbleView(delegate {}, delegate {});
        var thought = new Window { Content = cloud, SizeToContent = SizeToContent.WidthAndHeight };
        ChatUi.Resources(thought,true);
        thought.Show();
        var cloudEdge = ((System.Windows.Shapes.Path)typeof(ThoughtBubbleView).GetField("cloud",Member).GetValue(cloud)).Stroke;
        var existing = (SolidColorBrush)timer.FindResource("Accent");
        var accents = new HashSet<Color>();
        var patterns = new HashSet<string>();
        var switchPose = typeof(PetWindow).GetMethod("SetAppearance",Member);
        foreach (var pack in PetAppearance.All.Select(p => p.Character).Distinct())
        {
            CheckReminderLines(pack);
            switchPose.Invoke(pet,new object[]{pack.Appearances[0]});
            menu.IsOpen = true;
            Pump();
            var style = CharacterTheme.Current.Style;
            Require(patterns.Add(pack.theme.pattern), pack.name + " 的标题纹样应与其他内置角色不同");
            if (pack.id == "shigurekira" || pack.id == "keqing")
                Require(style.Header.TileMode == TileMode.None, pack.name + " 使用专属纹样而非默认平铺图案");
            Require(hours.Text == "7" && timer.IsVisible && ReferenceEquals(timer.Icon,style.Portrait), "计时输入和已打开窗口的头像");
            Require(ReferenceEquals(reminder.Icon,style.Portrait) && ReferenceEquals(cloudEdge, existing) && existing.Color == style.Accent, "已打开的日程卡和思考云换色");
            CheckPortraitPosition(timer, style.Portrait, timer.Title);
            CheckPortraitPosition(menu, style.Portrait, pack.name);
            CheckPortraitPosition(reminder, style.Portrait, "日程提醒");
            var header = Visuals(timer).OfType<Border>().Single(b => b.Background == style.Header);
            Require(Visuals(menu).OfType<Border>().Any(b => b.Background == header.Background), "菜单和窗口使用相同纹样");
            Require(accents.Add(existing.Color), pack.name + " 的实际主色与其他内置角色重复：" + existing.Color);
            var start = Visuals(timer).OfType<Button>().Single(b => Equals(b.Content,"开始计时"));
            var body = ((SolidColorBrush)((Border)timer.Content).Background).Color;
            var ink = ((SolidColorBrush)timer.Foreground).Color;
            Require(CharacterStyle.Contrast(ink,body) >= 7, "正文对比度");
            Require(CharacterStyle.Contrast(((SolidColorBrush)start.Foreground).Color,
                ((SolidColorBrush)start.Background).Color) >= 4.5, "实际主按钮文字对比度");
            foreach (var pair in new[]{new[]{"Muted","Surface"}, new[]{"Placeholder","Inset"},
                new[]{"DisclosureTint","Surface"}, new[]{"Error","BubbleFill"}, new[]{"Ink","Primary"}})
                Require(CharacterStyle.Contrast(((SolidColorBrush)timer.FindResource(pair[0])).Color,
                    ((SolidColorBrush)timer.FindResource(pair[1])).Color) >= 4.5, pair[0]+" 对比度");
            if (pack.id == "sparkle") Require(((SolidColorBrush)start.Background).Color == Color.FromRgb(169,20,54),
                "花火主按钮使用立绘衣料的胭脂红");
            string preview = Environment.GetEnvironmentVariable("DESKTOP_PET_THEME_PREVIEWS");
            if (!string.IsNullOrEmpty(preview))
            {
                Directory.CreateDirectory(preview);
                Save(timer,Path.Combine(preview,pack.id+"-timer.png"));
                Save(menu,Path.Combine(preview,pack.id+"-menu.png"));
            }
            menu.IsOpen = false;
            CheckRoom(pet, pack.id, style, preview);
            CheckInputBubble(pet,pack,folder,preview);
            switchPose.Invoke(pet,new object[]{pack.Appearances.Last()});
            Require(ReferenceEquals(style, CharacterTheme.Current.Style),"同角色更换姿态共用主题");
            Console.WriteLine("PASS " + pack.name + " " + existing.Color + " · 计时窗口、菜单、日程、思考云与头像");
        }
        Require(accents.Count >= 6, "应至少覆盖六款内置角色主题");
        var library = (PetCharacterLibrary)typeof(PetWindow).GetField("characters",Member).GetValue(pet);
        string file = Path.Combine(folder,"sample.petpack");
        DateTime eventStart = DateTime.Now.AddSeconds(45);
        var evt = new ReminderEvent { Title = "导入角色测试{start}", LocalStart = eventStart, LocalEnd = eventStart.AddHours(1),
            LocalRemindAt = DateTime.Now, Level = ReminderLevel.AtTime };
        string failure;
        Require(pet.SaveReminder(evt, out failure), failure);
        typeof(PetWindow).GetMethod("CheckReminders",Member).Invoke(pet,null);
        var card = (ReminderBubbleWindow)typeof(PetWindow).GetField("reminderBubble",Member).GetValue(pet);
        Require(card != null && evt.LastFiredUtcTicks > 0, "正常日程入口产生提醒");
        long fired = evt.LastFiredUtcTicks;
        var second = new ReminderEvent { Title = "队列适配", LocalStart = eventStart.AddHours(2), LocalEnd = eventStart.AddHours(3),
            LocalRemindAt = DateTime.Now, Level = ReminderLevel.AtTime };
        Require(pet.SaveReminder(second, out failure), failure);
        typeof(PetWindow).GetMethod("CheckReminders",Member).Invoke(pet,null);
        foreach (var appearance in PetAppearance.All.GroupBy(item => item.Character.id).Select(group => group.First()))
        {
            switchPose.Invoke(pet, new object[] { appearance });
            Pump();
            Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text.Contains("1 / 2")) &&
                card.Icon == CharacterTheme.Current.Style.Portrait && second.LastFiredUtcTicks == 0 && evt.LastFiredUtcTicks == fired,
                "实际队列跟随内置角色且保持进度 " + appearance.Character.id);
        }
        WritePack(file,System.Drawing.Color.FromArgb(40,180,130),true);
        var sample = library.Import(file);
        switchPose.Invoke(pet,new object[]{sample.Appearances[0]});
        var mint = CharacterTheme.Current.Style;
        Pump();
        Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text == "样本通知·" + evt.Title) && card.Icon == mint.Portrait, "导入角色即时接管已展示的日程卡");
        Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text.Contains("1 / 2")) && second.LastFiredUtcTicks == 0,
            "导入角色共用待处理数量，其他日程不被消费");
        var checkAt = typeof(PetWindow).GetMethod("CheckRemindersAt", Member);
        checkAt.Invoke(pet, new object[] { new DateTimeOffset(eventStart) });
        Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text == "样本到点·" + evt.Title) && evt.LastFiredUtcTicks == fired,
            "导入角色在同一张卡上切换阶段台词，不重复触发");
        checkAt.Invoke(pet, new object[] { DateTimeOffset.Now });
        var hint = pet.ReminderHint(true,false);
        Require(hint != null && hint.Greeting == "样本邀约·" + evt.Title && pet.ClaimReminderHint(hint), "新角色使用自身日程开场");
        var chatRole = (ChatCharacter)typeof(PetWindow).GetMethod("DescribeChatCharacter",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,new object[]{sample});
        Require(chatRole.BundledPersona == "样本性格", "同一导入角色提供模型人设");
        Require(mint.Accent.G > mint.Accent.R + 45 && mint.Caption == "桌宠计时","无主题包自动取色");
        WritePack(file,System.Drawing.Color.FromArgb(70,130,180), false,
            "{\"voice\":{\"variants\":{\"advance\":[\"导入一·{title}\",\"导入二·{title}\"]}}," +
            "\"motifs\":[{\"id\":\"mint-light\",\"label\":\"薄荷光\",\"motion\":\"glow\",\"color\":\"#72CCE9\"}]," +
            "\"effects\":{\"advance\":\"mint-light\"}}");
        var custom = library.Import(file);
        switchPose.Invoke(pet,new object[]{custom.Appearances[0]});
        Pump();
        Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text == "导入一·" + evt.Title) &&
            evt.LastFiredUtcTicks == fired && second.LastFiredUtcTicks == 0, "独立 Reminders.json 生效且切换不影响队列");
        var effectField = typeof(PetWindow).GetField("displayedEffect", Member);
        Require(((PetAlertEffect)effectField.GetValue(pet)).id == "mint-light" && custom.AlertEffects.Length == 1,
            "外部角色的专用日程图案不写入计时器特效");
        WritePack(file,System.Drawing.Color.FromArgb(110,110,110));
        var revision = library.Import(file);
        switchPose.Invoke(pet,new object[]{revision.Appearances[0]});
        Pump();
        var gray = CharacterTheme.Current.Style;
        Require(Visuals(card).OfType<TextBlock>().Any(t => t.Text.Contains(evt.Title) && !t.Text.Contains("样本通知")) &&
            card.Icon == gray.Portrait && evt.LastFiredUtcTicks == fired && pet.ReminderHint(true,false) == null,
            "未配置台词自动回退，原提醒与邀请进度共用");
        Require(((PetAlertEffect)effectField.GetValue(pet)).Glow == gray.Accent, "未配置特效自动匹配当前主题");
        WritePack(file,System.Drawing.Color.Navy,false,"{\"effects\":{\"important\":\"missing-effect\"}}");
        bool invalid = false;
        try { PetCharacterPack.Read(PetPackAssets.ReadArchive(File.ReadAllBytes(file)), "pet.json"); }
        catch (InvalidDataException) { invalid = true; }
        Require(invalid, "不能引用未定义的日程特效");
        Require(gray.Accent != mint.Accent && gray.Portrait != mint.Portrait && timer.Icon == gray.Portrait &&
            Math.Abs(gray.Accent.R-gray.Accent.B) <= 25,"同 ID 更新与灰阶回退");
        typeof(PetWindow).GetMethod("OpenReminders",Member).Invoke(pet,null);
        var dialog = (ReminderDialog)typeof(PetWindow).GetField("reminderDialog",Member).GetValue(pet);
        Pump();
        Visuals(dialog).OfType<Button>().Single(btn=>Equals(btn.Content,"历史日程")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        var side = (Window)typeof(ReminderDialog).GetField("allWindow",Member).GetValue(dialog);
        Require(side.IsVisible && side.Icon == gray.Portrait &&
            Visuals(side).OfType<Button>().Any(btn=>Equals(btn.Content,"备份与恢复")),"新导入角色共用历史和备份入口");
        dialog.Close();
        Console.WriteLine("PASS 无主题角色包、灰阶角色、同 ID 更新、既有控件及日程备份实时刷新");
        thought.Close(); reminder.Close();
    }

    static void CheckReminderLines(PetCharacterPack pack)
    {
        var voice = pack.Reminders.voice;
        if (voice == null || voice.variants == null) return;
        var picker = new ReminderLinePicker();
        var start = new DateTime(2026,12,3,15,0,0);
        var evt = new ReminderEvent { Title = "核对记录{start}", LocalStart = start, LocalEnd = start.AddHours(1),
            Level = ReminderLevel.RepeatWithAsk, AskTiming = ReminderAskTiming.BeforeStart };
        var when = new DateTimeOffset(start, TimeSpan.Zero);
        foreach (var entry in voice.variants)
        {
            string key = entry.Key;
            if (key == "reminder") continue;
            var rendered = new HashSet<string>();
            for (int i=0; i<entry.Value.Length; i++)
            {
                string text;
                if (key == "upcoming" || key == "followUp")
                {
                    var hint = new ReminderChatHint { Title = evt.Title, LocalStart = start, LocalEnd = evt.LocalEnd,
                        EventId = "fixture-" + i, Historical = key == "followUp" };
                    text = voice.Greeting(hint, picker);
                }
                else
                {
                    var kind = key == "snooze" ? ReminderOccurrenceKind.Snooze :
                        (key == "ask" || key == "beforeStart") ? ReminderOccurrenceKind.Ask : ReminderOccurrenceKind.Reminder;
                    evt.AskTiming = key == "ask" ? ReminderAskTiming.AtEnd : ReminderAskTiming.BeforeStart;
                    var now = when.AddMinutes(key == "starting" ? 0 : key == "ongoing" ? 20 :
                        (key == "ended" || key == "ask") ? 60 : -30);
                    var card = ReminderSchedule.Build(evt, kind, now.AddTicks(i), 0, 0, now, TimeZoneInfo.Utc);
                    text = voice.Message(card, picker);
                    Require(ReminderVoice.Scene(card) == key && text == voice.Message(card, picker), "实际场景与重绘一致 " + key);
                }
                Require(text.Contains(evt.Title) && rendered.Add(text), pack.name + " 台词轮换及标题原文 " + key);
            }
        }
        Console.WriteLine("PASS " + pack.name + " 日程台词 " + voice.variants.Count + " 个场景，共 " +
            voice.variants.Values.Sum(lines => lines.Length) + " 句");
    }

    static void CheckRoom(PetWindow pet, string id, CharacterStyle style, string preview)
    {
        typeof(PetWindow).GetMethod("OpenAppearance",Member).Invoke(pet,null);
        var room = (AppearanceDialog)typeof(PetWindow).GetField("appearanceDialog",Member).GetValue(pet);
        try
        {
            Pump();
            Require(Visuals(room).OfType<Border>().Any(b => b.Background == style.Header), id + " 角色小屋使用当前角色纹样");
            if (!string.IsNullOrEmpty(preview)) Save(room,Path.Combine(preview,id+"-room.png"));
            if (id != "firefly") return;
            var body = ((SolidColorBrush)((Border)room.Content).Background).Color;
            var artPanel = Visuals(room).OfType<Border>().Single(b => b.Child is Viewbox);
            var panel = ((SolidColorBrush)artPanel.Background).Color;
            var done = Visuals(room).OfType<Button>().Single(b => Equals(b.Content,"完成"));
            Require(body == style.Ground && body.B > body.R && CharacterStyle.Luminance(body) < .08 &&
                panel != body && CharacterStyle.Luminance(panel) < .12, "流萤小屋与立绘预览使用分层的暗底");
            Require(style.Accent.G > style.Accent.R + 40 && style.Trim.R > style.Trim.B + 45 &&
                CharacterStyle.Contrast(((SolidColorBrush)done.Foreground).Color, ((SolidColorBrush)done.Background).Color) >= 4.5,
                "流萤的薄荷青强调、暖金饰边与主按钮文字");
        }
        finally { room.Close(); }
    }

    static void CheckInputBubble(PetWindow pet, PetCharacterPack pack, string folder, string preview)
    {
        var role = new ChatCharacter(pack.id,pack.name);
        using (var session = new ChatSession(role.OpenStorage(Path.Combine(folder,"chat")),new ChatModelClient(),character:role))
        {
            var bubble = new ChatBubbleWindow(pet,session,
                () => new PetChatAnchor { WorkArea=SystemParameters.WorkArea, Body=new Rect(200,200,200,300), Head=new Point(300,230) },
                delegate {},delegate {},delegate {});
            try
            {
                bubble.Display(ChatBubbleKind.Input,false);
                Pump();
                var input = Visuals(bubble).OfType<TextBox>().First(b => !b.IsReadOnly);
                Require(CharacterStyle.Contrast(((SolidColorBrush)input.Foreground).Color,
                    ((SolidColorBrush)input.Background).Color) >= 4.5, "实际聊天输入框文字对比度");
                if (!string.IsNullOrEmpty(preview)) Save(bubble,Path.Combine(preview,pack.id+"-chat.png"));
            }
            finally { bubble.Close(); }
        }
    }

    static void WritePack(string path, System.Drawing.Color color, bool voice = false, string profile = null)
    {
        using (var file = File.Create(path))
        using (var archive = new ZipArchive(file,ZipArchiveMode.Create))
        {
            if (profile != null)
                using (var data = new StreamWriter(archive.CreateEntry("Reminders.json").Open())) data.Write(profile);
            using (var writer = new StreamWriter(archive.CreateEntry("pet.json").Open()))
                writer.Write("{\"version\":1,\"id\":\"sample\",\"name\":\"取色样本\",\"chatPersona\":\"样本性格\"," +
                    (voice ? "\"reminderVoice\":{\"reminder\":\"样本通知·{title}\",\"starting\":\"样本到点·{title}\",\"upcoming\":\"样本邀约·{title}\"}," : "") +
                    "\"poses\":[{\"id\":\"standing\",\"style\":\"立绘\",\"label\":\"站姿\",\"image\":\"Art.png\",\"screen\":[0.4,0.4,0.2,0.1],\"head\":[0.5,0.2]}]}");
            using (var bitmap = new System.Drawing.Bitmap(1024,1536))
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            using (var brush = new System.Drawing.SolidBrush(color))
            using (var output = archive.CreateEntry("Art.png").Open())
            {
                graphics.FillRectangle(brush,280,160,464,1200);
                using (var png = new MemoryStream())
                { bitmap.Save(png,System.Drawing.Imaging.ImageFormat.Png); png.Position=0; png.CopyTo(output); }
            }
        }
    }

    static void CheckPortraitPosition(FrameworkElement view, ImageSource portrait, string title)
    {
        var icon = Visuals(view).OfType<Image>().Single(i => i.Source == portrait);
        var label = Visuals(view).OfType<TextBlock>().First(t => t.Text == title);
        Point iconStart = icon.TranslatePoint(new Point(), view);
        Point labelStart = label.TranslatePoint(new Point(), view);
        Require(icon.IsVisible && icon.ActualWidth > 0 && iconStart.X + icon.ActualWidth <= labelStart.X &&
            iconStart.Y < labelStart.Y + label.ActualHeight && labelStart.Y < iconStart.Y + icon.ActualHeight,
            title + "的角色头像与标题同排，位于标题左侧");
    }

    static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            yield return child;
            foreach (var item in Visuals(child)) yield return item;
        }
    }
    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate { frame.Continue=false; }));
        Dispatcher.PushFrame(frame);
    }
    static void Save(FrameworkElement view, string path)
    {
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var file = File.Create(path)) encoder.Save(file);
    }
    static void Require(bool ok,string message) { if (!ok) throw new InvalidOperationException(message); }
}
