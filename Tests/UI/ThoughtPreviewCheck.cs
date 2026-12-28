using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal static class ThoughtPreviewCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint command);
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Run()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preview-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "True", "False", "portrait-original", "0", "100", "False", "0", "False" });
        string originalPreferences = File.ReadAllText(prefs);
        var pet = new PetWindow(prefs); pet.Show(); Pump(50);
        var menu = ((Image)Get(pet, "sprite")).ContextMenu;
        var entry = menu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "开发预览");
        var tray = (Forms.NotifyIcon)Get(pet, "tray");
        string[] commands = { "设置计时", "闲谈对话", "聊天设置…", "日程提醒…", "本节学习" };
        Require(menu.Items.Cast<object>().TakeWhile(item => !(item is Separator)).Cast<MenuItem>()
            .Select(item => (string)item.Header).SequenceEqual(commands) && menu.Items[commands.Length + 1] == entry,
            "Common commands and the contextual study menu precede the development section");
        Call(pet, "StartCountdown", TimeSpan.FromHours(4)); object deadline = Get(pet, "deadline");
        ThoughtPreviewWindow preview = null;
        var items = entry.Items.OfType<MenuItem>().ToArray();
        Require(items.Select(item => (string)item.Header).SequenceEqual(new[] { "思考框", "日程提醒", "角色动作", "角色入场", "关闭预览" }),
            "Only one thought group and four sibling commands");
        var states = items[0].Items.OfType<MenuItem>().Where(i => !i.HasItems).ToArray();
        Require(states.Select(i => (string)i.Header).SequenceEqual(new[] { "随机样式", "等待较久", "连接失败", "回复超时" }),
            "All four states belong to the same thought menu");
        var randomChoice = states[0];
        var close = items.Single(item => (string)item.Header == "关闭预览");
        // Exercise Opening through the public WinForms menu. Invoking NotifyIcon's
        // private shell callback first can strand focus on its hidden HWND on an
        // isolated desktop. Check that hand-off separately after the WPF clicks.
        tray.ContextMenuStrip.Show(Forms.Cursor.Position);
        CheckRunner.Until(() => menu.IsOpen && entry.IsVisible, "Tray menu did not open");
        Require(menu.IsOpen && !tray.ContextMenuStrip.Visible, "Tray opens the pet's shared WPF menu");
        OpenBranch(entry);
        OpenBranch(items[0]);
        var firstCloud = (MenuItem)items[0].Items[2];
        OpenBranch(firstCloud);
        foreach (MenuItem choice in firstCloud.Items.Cast<MenuItem>().Take(2))
        {
            InvokeMenuItem(choice);
            Require(menu.IsOpen && entry.IsSubmenuOpen && items[0].IsSubmenuOpen && firstCloud.IsSubmenuOpen &&
                ((ThoughtBubbleView)Get(Get(pet, "thoughtPreview"), "thought")).Caption == (string)choice.Header,
                "Repeated clicks preserve the whole open path and update the visible caption");
        }
        firstCloud.IsSubmenuOpen = false;
        foreach (var state in states)
        {
            InvokeMenuItem(state);
            Require(menu.IsOpen && entry.IsSubmenuOpen && items[0].IsSubmenuOpen, "Preview stays open for " + state.Header);
        }
        Save((FrameworkElement)((Popup)entry.Template.FindName("PART_Popup", entry)).Child, "developer-menu.png");
        Save((FrameworkElement)((Popup)items[0].Template.FindName("PART_Popup", items[0])).Child, "developer-thought-menu.png");
        items[0].IsSubmenuOpen = false;
        InvokeMenuItem(items.Single(item => (string)item.Header == "日程提醒"));
        Require(menu.IsOpen && entry.IsSubmenuOpen && Get(pet, "reminderPreview") != null, "Reminder preview keeps its menu");
        InvokeMenuItem(close);
        Require(menu.IsOpen && entry.IsSubmenuOpen && Get(pet, "reminderPreview") == null, "Close preview leaves the menu open");
        Require(!((MenuItem)menu.Items[3]).StaysOpenOnClick, "Ordinary commands use standard dismissal");
        menu.IsOpen = false; Pump(30);
        for (int i = 0; i < 4; i++)
        {
            states[i].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(40);
            var current = (ThoughtPreviewWindow)Get(pet, "thoughtPreview");
            Require(current.IsVisible && current.State == (ThoughtPreviewState)i && !current.ShowInTaskbar, "Menu opens requested preview state");
            Require(preview == null || ReferenceEquals(preview, current), "Switching states reuses one preview window"); preview = current;
            Require(ReferenceEquals(Get(pet, "chat"), null) && !Directory.Exists(Path.Combine(folder, "Chat")), "Preview never constructs a chat session or storage");
            Require(deadline.Equals(Get(pet, "deadline")) && File.ReadAllText(prefs) == originalPreferences, "Preview does not alter timer or saved preferences");
            CheckPosition(pet, preview);
            if (i == 3) Save(preview);
        }
        var thought = (ThoughtBubbleView)Get(preview, "thought");
        Click(thought, "重试"); Pump(20);
        Require(preview.State == ThoughtPreviewState.Thinking && Get(pet, "chat") == null, "Preview retry only switches appearance");
        string caption = thought.Caption;
        randomChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        Require(thought.Caption != caption, "Repeated normal preview changes the random style/text");
        for (int shape = 0; shape < ThoughtBubbleView.ShapeCount; shape++)
        {
            var group = (MenuItem)items[0].Items[shape + 2];
            Require(group.Items.Count == ThoughtBubbleView.Captions.Count, "Every caption is available for each outline");
            for (int text = 0; text < ThoughtBubbleView.Captions.Count; text++)
            {
                ((MenuItem)group.Items[text]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
                Require(ReferenceEquals(preview, Get(pet, "thoughtPreview")) && thought.ShapeIndex == shape && thought.Caption == ThoughtBubbleView.Captions[text],
                    "Right-click submenu selects exact outline and caption without parent rerandomization");
            }
        }
        ((MenuItem)((MenuItem)items[0].Items[2]).Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(350);
        Require(thought.ShapeIndex == 0 && thought.Caption == "让我想想…", "Chosen style stays fixed across animation ticks");
        Save(preview, "developer-thought-centered.png");
        Require(Get(pet, "chat") == null && !Directory.Exists(Path.Combine(folder, "Chat")) && deadline.Equals(Get(pet, "deadline")) && File.ReadAllText(prefs) == originalPreferences,
            "Specific style selection remains independent of chat, timer and saved preferences");
        var old = preview; Click(thought, "×"); Pump(30);
        Require(Get(pet, "thoughtPreview") == null && !((DispatcherTimer)Get(old, "animation")).IsEnabled, "Ear close clears preview and its timer");
        InvokeMenuItem(states[1]);
        preview = (ThoughtPreviewWindow)Get(pet, "thoughtPreview");
        Require(preview.State == ThoughtPreviewState.Slow && !((DispatcherTimer)Get(preview, "animation")).IsEnabled, "Tray can open static slow preview immediately");

        var cover = new Window { Title = "Preview layer cover", Width = 350, Height = 300, ShowInTaskbar = false, Background = Brushes.SlateGray };
        cover.Show(); cover.Activate(); Pump(20);
        foreach (bool raised in new[] { false, true })
        {
            Call(pet, "SetLayer", raised); Pump(30);
            Require(preview.Topmost == raised && ((GetWindowLong(Handle(preview), -20) & 8) != 0) == raised && Above(preview, cover) == raised,
                "Preview follows actual native layer relative to another application");
        }
        foreach (int scale in new[] { 20, 100, 120 })
        {
            Call(pet, "SetScalePercent", scale); Pump(30); CheckPosition(pet, preview);
        }
        thought = (ThoughtBubbleView)Get(preview, "thought");
        var cloud = (System.Windows.Shapes.Path)Get(thought, "cloud");
        var crest = (System.Windows.Shapes.Path)Get(thought, "crest");
        var roleCrests = new HashSet<string>();
        foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
        {
            preview.Display(ThoughtPreviewState.Slow, 1, 2);
            Call(pet, "SetAppearance", role.Appearances[0]); Pump(30);
            Require(ReferenceEquals(crest.Data, role.ThoughtArt.Crest), "换角色后框饰同步：" + role.id + " actual=" + crest.Data + " expected=" + role.ThoughtArt.Crest);
            Require(preview.State == ThoughtPreviewState.Slow && thought.ShapeIndex == 1 && thought.Caption == "这次有点慢…",
                "换角色后保留慢响应状态和所选轮廓：" + role.id + " / " + preview.State + " / " + thought.ShapeIndex + " / " + thought.Caption);
            if (role.Assets.IsEmbedded)
                Require(role.thoughtBubble != null && roleCrests.Add(crest.Data.ToString()), "内置角色应有独立框饰：" + role.id);
            var bodies = new HashSet<string>();
            for (int shape = 0; shape < ThoughtBubbleView.ShapeCount; shape++)
            {
                preview.Display(ThoughtPreviewState.ConnectionFailure, shape, 0);
                if (role.ThoughtArt.Outlines != null) Require(ReferenceEquals(cloud.Data, role.ThoughtArt.Outlines[shape]), "角色独立轮廓：" + role.id);
                bodies.Add(cloud.Data.ToString());
                CheckPosition(pet, preview);
            }
            Require(bodies.Count == ThoughtBubbleView.ShapeCount && ((Button)Get(thought, "retry")).IsVisible, "三款轮廓和重试可见：" + role.id);
            Click(thought, "重试");
            Require(preview.State == ThoughtPreviewState.Thinking && ReferenceEquals(crest.Data, role.ThoughtArt.Crest), "重试保留当前角色样式：" + role.id);
        }
        Require(roleCrests.Count >= 6, "至少加载六个内置角色的独立框饰");
        Call(pet, "SetAppearance", PetAppearance.All[5]); Pump(40); CheckPosition(pet, preview);
        preview.Display(ThoughtPreviewState.Slow);
        Rect work = ((PetChatAnchor)Call(pet, "ChatAnchor")).WorkArea;
        pet.Left = work.Left; pet.Top = work.Top; Pump(40); CheckPosition(pet, preview);
        close.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        Require(Get(pet, "thoughtPreview") == null, "Close preview menu works");
        randomChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        old = (ThoughtPreviewWindow)Get(pet, "thoughtPreview");
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        Call(pet, "UpdateCountdown"); Pump(50);
        Require((bool)Get(pet, "alerting") && Get(pet, "thoughtPreview") == null && !((DispatcherTimer)Get(old, "animation")).IsEnabled,
            "Real expiry closes development preview and takes priority");
        randomChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        Require(Get(pet, "thoughtPreview") == null && (bool)Get(pet, "alerting"), "Preview cannot dismiss a live alert");
        Call(pet, "StopAlert");

        Call(pet, "OpenChat", false); Pump(30);
        var controller = Get(pet, "chat"); var session = (ChatSession)Get(controller, "session");
        session.Draft = "开发预览不能改动这段草稿。";
        states[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(30);
        Require(ReferenceEquals(Get(pet, "chat"), controller) && session.Draft.Contains("不能改动") && session.State == ChatState.Ready && session.History.Count == 0,
            "Preview leaves an existing conversation and draft untouched");
        Call(pet, "OpenChat", false); Pump(30); Require(Get(pet, "thoughtPreview") == null, "Explicit real chat closes preview");
        CheckMenuPlacement(pet, menu, entry);
        Call(tray, "ShowContextMenu");
        CheckRunner.Until(() => menu.IsOpen && entry.IsVisible, "Shell callback did not open the shared menu");
        Require(!tray.ContextMenuStrip.Visible && menu.Placement == PlacementMode.MousePoint, "Only WPF menu opens at pointer");
        menu.IsOpen = false;
        CheckRunner.Until(() => menu.Placement == PlacementMode.Custom, "Pet menu placement was not restored");
        randomChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        old = (ThoughtPreviewWindow)Get(pet, "thoughtPreview");
        pet.Close(); cover.Close(); Pump(30);
        Require(!((DispatcherTimer)Get(old, "animation")).IsEnabled && Application.Current.Windows.Count == 0, "Owner exit cleans preview windows and timers");
        Console.WriteLine("PASS right-click/tray previews, all states, all exact outline/caption choices, random refresh, local retry, close, no chat/storage/timer side effects, placement/layers and alert/exit cleanup");
    }
    static Rect ScreenBounds(FrameworkElement element)
    {
        return new Rect(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
    }

    static void CheckMenuPlacement(PetWindow pet, ContextMenu menu, MenuItem development)
    {
        var work = ((PetChatAnchor)Call(pet, "ChatAnchor")).WorkArea;
        var display = Forms.Screen.FromHandle(Handle(pet)).WorkingArea;
        var pixels = new Rect(display.X - 1, display.Y - 1, display.Width + 2, display.Height + 2);
        var styles = (MenuItem)development.Items[0];
        var cloud = (MenuItem)styles.Items[2];
        var sprite = (Image)Get(pet, "sprite");
        Require(ContextMenuService.GetPlacement(sprite) == PlacementMode.Custom && ContextMenuService.GetPlacementTarget(sprite) == pet,
            "The actual sprite right-click uses the pet anchor");
        foreach (int scale in new[] { 20, 100, 120 })
        {
            Call(pet, "SetScalePercent", scale);
            double right = work.Right - pet.Width, bottom = work.Bottom - pet.Height;
            foreach (var location in new[] { work.TopLeft, new Point(right, work.Top), new Point(work.Left, bottom),
                new Point(right, bottom), new Point((work.Left + right) / 2, (work.Top + bottom) / 2) })
            {
                pet.Left = location.X; pet.Top = location.Y; Pump(25);
                menu.IsOpen = true; Pump(30);
                var body = ScreenBounds(sprite);
                CheckPanel(menu, body, pixels, "root at " + location + " scale " + scale);
                foreach (var group in new[] { development, styles, cloud })
                {
                    // Placement is independent of keyboard focus, which a private desktop cannot acquire.
                    group.BringIntoView(); OpenBranch(group);
                    var popup = (Popup)group.Template.FindName("PART_Popup", group);
                    string label = group.Header + " at " + location + " scale " + scale;
                    Require(menu.IsOpen && popup.IsOpen && PresentationSource.FromVisual((Visual)popup.Child) != null,
                        label + ": preview branch must be open");
                    CheckPanel((FrameworkElement)popup.Child, body, pixels, label);
                }
                menu.IsOpen = false; Pump(25);
            }
        }
        Console.WriteLine("PASS pet menu and three nested preview menus clear the sprite at all four corners and center at 20%, 100%, 120%");
    }
    static void CheckPanel(FrameworkElement panel, Rect body, Rect work, string label)
    {
        var bounds = ScreenBounds(panel);
        Require(!bounds.IntersectsWith(body) && work.Contains(bounds),
            label + ": menu " + bounds + " must clear pet " + body + " and fit " + work);
    }
    static void OpenBranch(MenuItem group)
    {
        group.IsSubmenuOpen = true;
        CheckRunner.Until(delegate
        {
            var popup = group.Template == null ? null : group.Template.FindName("PART_Popup", group) as Popup;
            return popup != null && popup.IsOpen && popup.Child != null && popup.Child.IsVisible &&
                popup.Child.IsArrangeValid && popup.Child.RenderSize.Width > 0;
        }, "Submenu did not finish opening: " + group.Header);
    }

    static void InvokeMenuItem(MenuItem item)
    {
        // Exercise WPF menu dismissal logic as well as the routed Click handler.
        Require(item.StaysOpenOnClick, "Preview commands must opt into keeping the menu open");
        CheckRunner.ClickMenu(item);
    }
    static void CheckPosition(PetWindow pet, Window preview)
    {
        var anchor = (PetChatAnchor)Call(pet, "ChatAnchor");
        var bounds = new Rect(preview.Left, preview.Top, preview.ActualWidth, preview.ActualHeight);
        var head = new Rect(anchor.Body.Left, anchor.Body.Top, anchor.Body.Width, anchor.Head.Y - anchor.Body.Top + anchor.Body.Height * .18);
        Require(!bounds.IntersectsWith(head) && anchor.WorkArea.Contains(bounds), "Preview follows pet without covering the head or leaving the screen");
    }
    static void Save(FrameworkElement window, string filename = "developer-thought-preview.png")
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, filename))) encoder.Save(file);
    }
    static void Click(DependencyObject root, string text) { Find(root).OfType<Button>().Single(b => (string)b.Content == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var next in Find(child)) yield return next; } }
    static IntPtr Handle(Window window) { return new WindowInteropHelper(window).Handle; }
    static bool Above(Window candidate, Window reference)
    { for (IntPtr cursor = GetWindow(Handle(reference), 3); cursor != IntPtr.Zero; cursor = GetWindow(cursor, 3)) if (cursor == Handle(candidate)) return true; return false; }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static object Call(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Pump(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(2); } while (watch.ElapsedMilliseconds < milliseconds);
    }
}
