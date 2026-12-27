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
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class InteractionCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Application app;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr flags, IntPtr position);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [STAThread] static int Main()
    {
        app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Run()
    {
        string folder = Path.Combine(output, "interaction-check-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
        Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "True", "False", "portrait-original", "0", "100", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(30);
        var sprite = (Image)Get(pet, "sprite");
        CheckLayerGestures(pet, sprite.ContextMenu);
        int wait = (int)((DispatcherTimer)Get(pet, "singleClick")).Interval.TotalMilliseconds;
        Require(wait > 0 && wait <= 180, "Single-click arbitration is capped at 180 ms");
        bool unexpectedSettings = false;
        var modalGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        modalGuard.Tick += delegate
        {
            var dialog = Get(pet, "settingsDialog") as TimerDialog;
            if (dialog != null && dialog.IsVisible) { unexpectedSettings = true; dialog.Close(); }
        };
        modalGuard.Start();
        Click(sprite, 1);
        Require(Get(pet, "settingsDialog") == null && ((DispatcherTimer)Get(pet, "singleClick")).IsEnabled, "Single click waits for double-click decision");
        Pump(Math.Min(80, wait / 3)); Click(sprite, 2); Pump(wait + 80);
        var controller = (ChatController)Get(pet, "chat");
        Require(!unexpectedSettings && controller != null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible && Get(pet, "settingsDialog") == null, "Double click opens chat without a timer dialog");
        Call(controller, "Dismiss");

        // Capture loss is the path used when dragging releases the image's capture.
        Press(sprite, 1); sprite.ReleaseMouseCapture(); Release(sprite); Pump(wait + 50);
        Require(!((DispatcherTimer)Get(pet, "singleClick")).IsEnabled && Get(pet, "settingsDialog") == null, "A cancelled/dragged press does not trigger a click action");
        Console.WriteLine("PASS single/double click discrimination and capture-loss cancellation");
        modalGuard.Stop();

        int doubleTime = System.Windows.Forms.SystemInformation.DoubleClickTime;
        foreach (int interval in new[] { 300, doubleTime - 50 }.Distinct().Where(ms => ms > wait && ms < doubleTime))
        {
            Click(sprite, 1); Pump(interval);
            var displayed = Get(pet, "settingsDialog") as TimerDialog;
            Require(displayed != null && displayed.IsVisible && IsWindowEnabled(new WindowInteropHelper(pet).Handle), "Early settings remain modeless and the pet accepts a second click");
            Click(sprite, 1); Pump(40); // Window focus changes need not preserve WPF's native ClickCount.
            Require(Get(pet, "settingsDialog") == null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible,
                "Normal double click at " + interval + " ms replaces settings with chat");
            Call(controller, "Dismiss");
            Console.WriteLine("PASS normal double click at " + interval + " ms after quick settings display");
        }

        // Reproduce the second click being delivered to the settings window at the same screen point.
        // Routed mouse events use the actual cursor. Place both windows under it
        // in turn so capturing the second click does not look like a drag.
        var cursor = System.Windows.Forms.Cursor.Position;
        Point screenPoint = new Point(cursor.X, cursor.Y);
        Point relative = pet.PointFromScreen(screenPoint);
        pet.Left += relative.X - pet.ActualWidth / 2;
        pet.Top += relative.Y - pet.ActualHeight / 2;
        Pump(35);
        Click(sprite, 1); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        var overlap = (TimerDialog)Get(pet, "settingsDialog");
        relative = overlap.PointFromScreen(screenPoint);
        overlap.Left += relative.X - overlap.ActualWidth / 2;
        overlap.Top += relative.Y - overlap.ActualHeight / 2;
        Pump(35);
        var down = Args(1, UIElement.PreviewMouseDownEvent);
        overlap.RaiseEvent(down);
        Require(down.Handled, "Overlapping settings intercept the continuation before controls receive it");
        var up = Args(1, UIElement.PreviewMouseUpEvent); overlap.RaiseEvent(up); Pump(30);
        Require(up.Handled && !overlap.Accepted && Get(pet, "settingsDialog") == null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible,
            "Second click on overlapping settings switches to chat without submitting a timer");
        Call(controller, "Dismiss");

        var gesture = new PetClickGesture();
        Point origin = new Point(100, 100);
        Require(!gesture.Begin(1000, origin) && gesture.Begin(1000 + doubleTime, origin), "System double-click time inclusive boundary");
        gesture.Begin(2000, origin);
        Require(!gesture.IsContinuation(2000 + doubleTime + 1, origin), "Late second click rejected");
        Require(!gesture.IsContinuation(2001, new Point(130, 100)), "Distant second click rejected");
        gesture.Cancel(); Require(!gesture.IsContinuation(2002, origin), "Cancelled gesture rejected");
        gesture.Begin(int.MaxValue - 50, origin);
        Require(gesture.IsContinuation(unchecked(int.MaxValue + 50), origin), "Timestamp wrap remains correct");
        Console.WriteLine("PASS popup overlap interception, system timing/distance limits and cancelled gestures");

        bool opened = false, presetHidden = false;
        var clickLatency = new Stopwatch();
        double visibleAfter = 0;
        var observer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        observer.Tick += delegate
        {
            var dialog = Get(pet, "settingsDialog") as TimerDialog;
            if (dialog == null || !dialog.IsVisible) return;
            opened = true;
            visibleAfter = clickLatency.Elapsed.TotalMilliseconds;
            presetHidden = !Descendants(dialog).OfType<TextBlock>().Any(t => t.Text == "快捷时长");
            SaveImage(dialog, "interaction-timer.png");
            dialog.Close(); observer.Stop();
        };
        observer.Start(); clickLatency.Start(); Click(sprite, 1); CheckRunner.Until(() => opened, "Single click not observed"); observer.Stop();
        Require(opened && presetHidden, "Single click still opens the custom-duration settings after the wait");
        Console.WriteLine("PASS delayed single-click settings and hidden presets");
        Console.WriteLine("Single-click dialog visible after " + Math.Round(visibleAfter) + " ms (arbitration " + wait + " ms)");

        Call(pet, "OpenSettings"); Pump(30);
        var startDialog = (TimerDialog)Get(pet, "settingsDialog");
        ((TextBox)Get(startDialog, "hours")).Text = "0";
        ((TextBox)Get(startDialog, "minutes")).Text = "2";
        ((TextBox)Get(startDialog, "seconds")).Text = "3";
        Descendants(startDialog).OfType<Button>().Single(b => (string)b.Content == "开始计时").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(startDialog.Accepted && Get(pet, "deadline") != null && Get(pet, "settingsDialog") == null, "Modeless Start submits countdown and closes settings");
        object deadline = Get(pet, "deadline");
        Click(sprite, 1); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open"); Click(sprite, 1); Pump(30);
        Require(deadline.Equals(Get(pet, "deadline")) && Get(pet, "settingsDialog") == null, "Double-click conversion preserves active countdown");
        Call(controller, "Dismiss");
        Call(pet, "OpenSettings"); Pump(30);
        var stopDialog = (TimerDialog)Get(pet, "settingsDialog");
        Descendants(stopDialog).OfType<Button>().Single(b => (string)b.Content == "停止计时").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(stopDialog.Accepted && Get(pet, "deadline") == null && Get(pet, "settingsDialog") == null, "Modeless Stop stops countdown and closes settings");
        Console.WriteLine("PASS modeless Start/Stop and unchanged countdown while converting a second click to chat");

        CheckWindowSwitching(pet, sprite, controller, wait);
        CheckAppearanceInteraction(pet, sprite, controller, wait);

        var menu = sprite.ContextMenu;
        Click(sprite, 1); menu.PlacementTarget = sprite; menu.IsOpen = true; Pump(50);
        Require(!((DispatcherTimer)Get(pet, "singleClick")).IsEnabled, "Right menu cancels a pending single click");
        Require(menu.Style != null && menu.Template != null, "Themed WPF context menu loaded");
        SaveImage(menu, "interaction-menu.png");
        Require(!menu.Items.OfType<MenuItem>().Any(i => Equals(i.Header, "确认到时提醒")), "Redundant acknowledgement removed");
        menu.IsOpen = false;
        var talk = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "闲谈对话");
        talk.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(40);
        Require(((ChatBubbleWindow)Get(controller, "bubble")).IsVisible, "Themed menu retains chat command");
        var tray = (System.Windows.Forms.NotifyIcon)Get(pet, "tray");
        Call(tray, "ShowContextMenu"); Pump(35);
        Require(menu.IsOpen && !tray.ContextMenuStrip.Visible, "Tray uses the same themed WPF context menu");
        menu.IsOpen = false; Pump(180);
        CheckMenuAvatar(pet, menu, controller);
        CheckLayerSwitch(pet, menu, prefs);
        CheckDialogRoles(pet);
        Console.WriteLine("PASS rendered menu, right-click cancellation, layer check and chat command");
        pet.Close(); Pump(30);
        Require(app.Windows.Count == 0, "Cleanup");
    }

    static void CheckMenuAvatar(PetWindow pet, ContextMenu menu, ChatController controller)
    {
        const int move = 0x200, down = 0x201, up = 0x202;
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        var session = (ChatSession)Get(controller, "session");
        ((TextBox)Get(bubble,"input")).Text = "右键换人前的草稿";
        menu.IsOpen = true; Pump(60);
        var avatar = (Button)menu.Template.FindName("RoleButton", menu);
        Require(avatar.IsVisible && avatar.ActualHeight == avatar.ActualWidth, "Square menu portrait button");
        MouseAt(avatar, .5, move); MouseAt(avatar, .5, down); MouseAt(avatar, .5, up);
        var sidebar = Descendants(menu).OfType<ChatRoleSidebar>().SingleOrDefault();
        Require(menu.IsOpen && sidebar != null && sidebar.IsVisible, "Native avatar click opens inline menu sidebar");
        Require(sidebar.Roles.Items.Cast<ChatCharacter>().Select(c => c.Id).SequenceEqual(session.SidebarOrder.Load()),
            "Menu shares saved chat order");
        SaveImage(menu, "menu-role-sidebar.png");
        MouseAt(avatar, .5, move); MouseAt(avatar, .5, down); MouseAt(avatar, .5, up);
        Require(menu.IsOpen && !sidebar.IsVisible, "Repeated avatar click closes only the sidebar");
        MouseAt(avatar, .5, move); MouseAt(avatar, .5, down); MouseAt(avatar, .5, up);
        sidebar = Descendants(menu).OfType<ChatRoleSidebar>().Single();
        var target = sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id != session.Character.Id);
        sidebar.Roles.ScrollIntoView(target); Pump(35);
        var item = (ListBoxItem)sidebar.Roles.ItemContainerGenerator.ContainerFromItem(target);
        MouseAt(item, .5, move); MouseAt(item, .5, down); MouseAt(item, .5, up);
        var next = (ChatController)Get(pet, "chat");
        Require(!menu.IsOpen && ((PetAppearance)Get(pet,"appearance")).Character.id == target.Id &&
            next != null && next.VisibleChatMode == false, "Menu role switch preserves chat mode");
        Call(next, "Dismiss");
        menu.IsOpen = true; Pump(50);
        avatar = (Button)menu.Template.FindName("RoleButton", menu);
        avatar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(50);
        sidebar = Descendants(menu).OfType<ChatRoleSidebar>().Single();
        sidebar.Roles.ScrollIntoView(sidebar.Roles.Items.Cast<ChatCharacter>().Single(c => c.Id == session.Character.Id)); Pump(30);
        item = (ListBoxItem)sidebar.Roles.ItemContainerGenerator.ContainerFromIndex(Array.IndexOf(session.SidebarOrder.Load(),session.Character.Id));
        MouseAt(item, .5, move); MouseAt(item, .5, down); MouseAt(item, .5, up);
        var restored = (ChatController)Get(pet, "chat");
        Require(!menu.IsOpen && ((PetAppearance)Get(pet,"appearance")).Character.id == session.Character.Id &&
            (restored == null || restored.VisibleChatMode == null), "Menu switches without opening a closed chat");
        Console.WriteLine("PASS avatar sidebar, saved order, repeated opening and visible/hidden chat switching");
    }

    static void NativeClick(FrameworkElement item)
    {
        Mouse.Capture(Window.GetWindow(item), CaptureMode.SubTree);
        MouseAt(item, .5, 0x200); MouseAt(item, .5, 0x201); MouseAt(item, .5, 0x202);
    }

    static ChatRoleSidebar OpenRoles(PetWindow pet, Window dialog)
    {
        Pump(55);
        var avatar = Descendants(dialog).OfType<Button>().Single(b => b.Style == dialog.FindResource("RoleAvatarButton"));
        NativeClick(avatar);
        var side = (Window)Get(pet, "dialogRoles");
        Require(((SolidColorBrush)dialog.FindResource("WindowFill")).Color == CharacterTheme.Current.Style.Ground,
            "Dialog palette matches the current character: " + dialog.Title);
        Require(side != null && side.IsVisible && side.Owner == dialog && side.Topmost == dialog.Topmost &&
            Equals(avatar.Tag, "Open"), "Owned avatar sidebar in " + dialog.Title + " visible=" + (side != null && side.IsVisible) + " tag=" + avatar.Tag);
        Require(side.Left + side.ActualWidth <= dialog.Left + 1 || side.Left >= dialog.Left + dialog.ActualWidth - 1,
            "Side panel leaves dialog controls clear");
        return (ChatRoleSidebar)side.Content;
    }

    static void PickRole(ChatRoleSidebar sidebar, ChatCharacter choice)
    {
        sidebar.Roles.ScrollIntoView(choice); CheckRunner.Until(() => sidebar.Roles.ItemContainerGenerator.ContainerFromItem(choice) != null, "Role not realized");
        NativeClick((ListBoxItem)sidebar.Roles.ItemContainerGenerator.ContainerFromItem(choice));
        Require(!sidebar.IsVisible, "Sidebar closes on selection");
    }

    static void CheckRoomOrder(PetWindow pet, Window room)
    {
        const int move = 0x200, down = 0x201, up = 0x202;
        var box = (ComboBox)Get(room, "character");
        var store = (PickerOrder)Get(room, "roleOrder");
        var current = box.SelectedItem;
        var before = box.Items.Cast<PetCharacterPack>().Select(c => c.id).ToList();
        Require(before.SequenceEqual(store.Load()), "Room opens in saved sidebar order");
        Action open = delegate
        {
            // A real click establishes ComboBox capture and keyboard focus on the isolated desktop.
            NativeClick(box);
            var popup = (System.Windows.Controls.Primitives.Popup)box.Template.FindName("PART_Popup",box);
            CheckRunner.Until(() => popup.IsOpen && popup.Child.IsVisible && popup.Child.IsArrangeValid &&
                box.ItemContainerGenerator.ContainerFromIndex(2) != null, "Room list did not open");
            // SendMessage below targets the popup's own HWND, not the owner HWND.
            Mouse.Capture(popup.Child, CaptureMode.SubTree);
        };
        open();
        Func<int,ComboBoxItem> row = index => (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(index);
        var first = row(0);
        var third = row(2);
        MouseAt(third, .4, move); MouseAt(third, .4, down); MouseAt(first, .4, move, true);
        Require(((Border)first.Template.FindName("DropLine",first)).IsVisible, "Room drag shows insertion marker");
        MouseAt(first, .4, up);
        var desired = before[2];
        before.RemoveAt(2);
        before.Insert(0,desired);
        Require(box.IsDropDownOpen && current == box.SelectedItem && ((PetAppearance)Get(pet,"appearance")).Character == current &&
            before.SequenceEqual(store.Load()) && before.SequenceEqual(box.Items.Cast<PetCharacterPack>().Select(c => c.id)),
            "Room drag keeps the selected character and persists order without closing");
        first = row(0); third = row(2);
        MouseAt(first, .4, move); MouseAt(first, .4, down); MouseAt(third, .4, move, true);
        box.IsDropDownOpen = false;
        MouseAt(box, .4, up);
        Require(before.SequenceEqual(store.Load()), "Closing the picker cancels unfinished drag");
        var sidebar = OpenRoles(pet,room);
        Require(before.SequenceEqual(sidebar.Roles.Items.Cast<ChatCharacter>().Select(c => c.Id)), "Shared room and sidebar order");
        PickRole(sidebar, (ChatCharacter)sidebar.Roles.SelectedItem);
        open();
        int other = box.SelectedIndex == 0 ? 1 : 0;
        var target = (PetCharacterPack)box.Items[other];
        MouseAt(row(other), .4, move); MouseAt(row(other), .4, down); MouseAt(row(other), .4, up);
        Require(!box.IsDropDownOpen && ((PetAppearance)Get(pet,"appearance")).Character == target,
            "A simple click still selects the role after a drag");
        box.SelectedItem = current;
        Console.WriteLine("PASS room role drag, marker, cancellation, shared order and normal click");

        var rolePicker = box;
        var style = (ComboBox)Get(room,"style");
        var previous = (PetAppearance)Get(pet,"appearance");
        var roleIds = store.Load();
        box = (ComboBox)Get(room,"expression");
        Action<int> pin = delegate(int index)
        {
            var pose = box.Items[index];
            var active = box.SelectedItem;
            open();
            var item = row(index);
            var top = row(0);
            MouseAt(item, .45, move); MouseAt(item, .45, down); MouseAt(top, .45, move, true);
            Require(((Border)top.Template.FindName("DropLine",top)).IsVisible, "Pose insertion marker");
            MouseAt(top, .45, up);
            Require(box.IsDropDownOpen && box.Items[0] == pose && box.SelectedItem == active &&
                Get(pet,"appearance") == active, "Pose drag keeps active pose");
            box.IsDropDownOpen = false;
        };
        var kira = PetAppearance.Find("shigurekira-heart");
        var firefly = PetAppearance.Find("standing-timer");
        rolePicker.SelectedItem = kira.Character;
        style.SelectedItem = kira.Style;
        pin(box.Items.IndexOf(kira));
        rolePicker.SelectedItem = firefly.Character;
        style.SelectedItem = firefly.Style;
        Require(box.Items[0] == firefly, "Other role order unaffected");
        var standard = box.Items[1];
        pin(1);
        style.SelectedIndex = 1;
        var chibi = box.Items[2];
        pin(2);
        style.SelectedIndex = 0;
        Require(box.Items[0] == standard, "Q poses do not replace standard pose order");
        rolePicker.SelectedItem = kira.Character;
        Require(box.Items[0] == kira, "Switching back restores preferred pose order");
        open();
        MouseAt(row(0), .45, move); MouseAt(row(0), .45, down); MouseAt(row(0), .45, up);
        Require(!box.IsDropDownOpen && Get(pet,"appearance") == kira, "Click selects pinned pose");
        rolePicker.SelectedItem = firefly.Character;
        style.SelectedIndex = 1;
        Require(box.Items[0] == chibi && store.Load().SequenceEqual(roleIds), "Q order retained, role order unchanged");
        CallResult(pet,"SetAppearance",previous);
        Console.WriteLine("PASS pose drag and selection with separate role/style order");
    }

    static void CheckDialogRoles(PetWindow pet)
    {
        var timer = (TimerDialog)Get(pet, "settingsDialog");
        var hours = (TextBox)Get(timer, "hours");
        hours.Text = "7";
        CallResult(pet, "StartCountdown", TimeSpan.FromHours(2));
        object deadline = Get(pet, "deadline");
        var sidebar = OpenRoles(pet, timer);
        SaveDialogRoles(timer, sidebar, "timer-roles.png");
        double before = timer.Top;
        timer.Top += 12; Pump(40);
        Require(Math.Abs(Window.GetWindow(sidebar).Top - timer.Top) < 2, "Sidebar tracks its dialog");
        timer.Top = before;
        NativeClick(sidebar.Trigger);
        Require(!sidebar.IsVisible && timer.IsVisible, "Second avatar click closes only the panel");
        sidebar = OpenRoles(pet, timer);
        var first = sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id != (string)sidebar.Roles.SelectedValue);
        PickRole(sidebar, first);
        Require(((PetAppearance)Get(pet, "appearance")).Character.id == first.Id && timer.IsVisible &&
            hours.Text == "7" && deadline.Equals(Get(pet,"deadline")), "Timer draft and running deadline survive role selection");
        Call(pet, "OpenReminders");
        var reminder = (Window)Get(pet, "reminderDialog");
        sidebar = OpenRoles(pet, reminder);
        reminder.Close(); Pump(35);
        Require(!sidebar.IsVisible && Get(pet, "dialogRoles") == null, "Owner close cleans up panel");
        Call(pet, "OpenAppearance");
        var room = (Window)Get(pet, "appearanceDialog");
        sidebar = OpenRoles(pet, room);
        PickRole(sidebar, (ChatCharacter)sidebar.Roles.SelectedItem);
        CheckRoomOrder(pet, room);
        Require(deadline.Equals(Get(pet,"deadline")), "Room reorder keeps countdown deadline");
        room.Close();

        CallResult(pet, "OpenChat", true);
        var editor = (ChatSettingsWindow)Get(Get(pet, "chat"), "settings");
        ((ChatSettingsTabs)Get(editor, "tabs")).Select(ChatSettingsPage.Dialogue);
        var persona = (TextBox)Get(editor, "persona");
        var rounds = (TextBox)Get(editor, "rounds");
        rounds.Text = "11";
        sidebar = OpenRoles(pet, editor);
        SaveDialogRoles(editor, sidebar, "settings-roles.png");
        var second = sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id != first.Id);
        persona.Text = "角色一草稿";
        PickRole(sidebar, second);
        Require(Get(Get(pet, "chat"), "settings") == editor && editor.IsVisible && persona.IsVisible &&
            editor.Title.EndsWith(second.Name) && persona.Text != "角色一草稿" && rounds.Text == "11",
            "Switch in place without mixing persona drafts or losing global fields");
        persona.Text = "角色二草稿";
        sidebar = OpenRoles(pet, editor);
        PickRole(sidebar, sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id == first.Id));
        Require(persona.Text == "角色一草稿" && editor.Title.EndsWith(first.Name), "Return to first role draft");
        Call(editor, "Save"); Pump(40);
        var folder = (string)typeof(PetWindow).GetProperty("ChatFolder", Flags).GetValue(pet, null);
        Require(!editor.IsVisible && first.OpenStorage(folder).LoadRoleSettings().Persona == "角色一草稿" &&
            second.OpenStorage(folder).LoadRoleSettings().Persona == "角色二草稿", "Save personas to separate role files");
        Call(Get(pet, "chat"), "OpenConversationList");
        var full = (Window)Get(Get(pet,"chat"), "full");
        sidebar = OpenRoles(pet, full);
        PickRole(sidebar, sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id == second.Id));
        Require(((ChatController)Get(pet, "chat")).VisibleChatMode == true && deadline.Equals(Get(pet, "deadline")),
            "Full chat mode and countdown survive");
        Call(Get(pet, "chat"), "OpenSettings");
        editor = (ChatSettingsWindow)Get(Get(pet, "chat"), "settings");
        sidebar = OpenRoles(pet, editor);
        PickRole(sidebar, sidebar.Roles.Items.Cast<ChatCharacter>().First(c => c.Id == first.Id));
        Require(editor.IsVisible && editor.Owner == Get(Get(pet, "chat"), "full") &&
            ((TextBox)Get(editor, "persona")).Text == "角色一草稿", "Settings follows recreated full chat owner");
        ((TextBox)Get(editor, "persona")).Text = "未保存";
        editor.Close();
        Require(first.OpenStorage(folder).LoadRoleSettings().Persona == "角色一草稿", "Closing discards unsaved changes");
        Console.WriteLine("PASS five dialog avatar buttons, active timer, role-specific drafts and explicit save");
    }

    static void CheckLayerSwitch(PetWindow pet, ContextMenu menu, string prefs)
    {
        Call(pet, "OpenSettings");
        var picker = (ComboBox)Get(Get(pet, "settingsDialog"), "layer");
        var item = menu.Items.OfType<LayerSwitchMenuItem>().Single();
        Require(item.IsCheckable && item.StaysOpenOnClick, "One accessible two-state switch");
        foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
        {
            CallResult(pet, "SetAppearance", role.Appearances[0]);
            menu.IsOpen = true; Pump(40);
            var rail = (Border)item.Template.FindName("Rail", item);
            var knob = (Border)item.Template.FindName("Knob", item);
            var label = (TextBlock)item.Template.FindName("Label", item);
            foreach (bool top in new[] { false, true })
            {
                Key key = top ? Key.Right : Key.Left;
                item.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(item),
                    Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                CheckRunner.Until(() => (((TranslateTransform)knob.RenderTransform).X > 0) == top, "Layer knob did not follow keyboard");
                Require(item.IsChecked == top && pet.Topmost == top && picker.SelectedIndex == (top ? 0 : 1) &&
                    bool.Parse(File.ReadLines(prefs).First()) == top, "Switch, timer, window and saved layer agree");
                var fill = ((SolidColorBrush)rail.Background).Color;
                Require(fill == ((SolidColorBrush)item.FindResource(top ? "Accent" : "Surface")).Color &&
                    CharacterStyle.Contrast(fill, ((SolidColorBrush)knob.Background).Color) >= 4.5,
                    role.name + ": switch follows costume and keeps the thumb legible");
                Require(label.Text == (top ? "始终置顶" : "保持底层") && (((TranslateTransform)knob.RenderTransform).X > 0) == top,
                    "State is also shown by its label and knob position");
            }
            menu.IsOpen = false; Pump(20);
        }
        picker.SelectedIndex = 1;
        Require(!item.IsChecked && !pet.Topmost, "Changing the timer's layer updates the menu");
        Console.WriteLine("PASS keyboard, saved layer, timer synchronization and both switch states for every character");
    }

    static void CheckLayerGestures(PetWindow pet, ContextMenu menu)
    {
        double left = pet.Left, top = pet.Top;
        pet.Left = SystemParameters.WorkArea.Left + 80;
        pet.Top = SystemParameters.WorkArea.Top + 120;
        menu.IsOpen = true; Pump(50);
        var item = menu.Items.OfType<LayerSwitchMenuItem>().Single();
        var track = (Border)item.Template.FindName("Rail", item);
        var thumb = (Border)item.Template.FindName("Knob", item);
        // Target the popup's own HWND. The test never moves the user's pointer.
        const int move = 0x200, down = 0x201, up = 0x202;
        MouseAt(track, .73, move); MouseAt(track, .73, down); MouseAt(track, .56, move, true);
        double offset = ((TranslateTransform)thumb.RenderTransform).X;
        Require(offset > 0 && offset < thumb.ActualWidth && pet.Topmost, "Thumb tracks motion before committing the window layer");
        MouseAt(track, .2, move, true); MouseAt(track, .2, up);
        Require(!item.IsChecked && !pet.Topmost && menu.IsOpen, "Dragging left lowers the pet");
        MouseAt(track, .25, down); MouseAt(track, .8, move, true); MouseAt(track, .25, move, true); MouseAt(track, .25, up);
        Require(!pet.Topmost && menu.IsOpen, "Dragging back keeps the original layer");
        MouseAt(track, .25, down); MouseAt(track, .8, move, true); MouseAt(track, .8, up);
        Require(item.IsChecked && pet.Topmost && menu.IsOpen, "Dragging right raises the pet");
        MouseAt(track, .73, down); MouseAt(track, .73, up);
        Require(!item.IsChecked && !pet.Topmost, "Tapping the knob toggles once");
        MouseAt(item, .28, move); MouseAt(item, .28, down); MouseAt(item, .28, up);
        Require(item.IsChecked && pet.Topmost && menu.IsOpen, "Tapping the label toggles once");
        menu.IsOpen = false;
        pet.Left = left; pet.Top = top; Pump(40);
        Console.WriteLine("PASS native mouse clicks, continuous drag, drag reversal and layer commit on release");
    }

    static void MouseAt(FrameworkElement target, double fraction, int message, bool held = false, double vertical = .5)
    {
        var source = (HwndSource)PresentationSource.FromVisual(target);
        var local = new Point(target.ActualWidth * fraction, target.ActualHeight * vertical);
        var client = target.TransformToAncestor((Visual)source.RootVisual).Transform(local);
        var pixels = source.CompositionTarget.TransformToDevice.Transform(client);
        int coords = ((int)pixels.Y << 16) | ((int)pixels.X & 0xffff);
        bool pressed = held || message == 0x201;
        // SendMessage does not update the per-thread VK_LBUTTON state queried by WPF.
        var keys = new byte[256];
        GetKeyboardState(keys);
        keys[1] = (byte)(pressed ? 0x80 : 0);
        SetKeyboardState(keys);
        SendMessage(source.Handle, message, new IntPtr(pressed ? 1 : 0), new IntPtr(coords));
        Pump(message == 0x202 ? 170 : 40);
    }
    static void CheckAppearanceInteraction(PetWindow pet, Image sprite, ChatController controller, int wait)
    {
        var menu = sprite.ContextMenu;
        var command = menu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "角色小屋");
        bool blocked = false;
        // A reintroduced ShowDialog would otherwise hang the check in its nested message loop.
        pet.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
        {
            var open = (AppearanceDialog)Get(pet, "appearanceDialog");
            if (open != null && !IsWindowEnabled(new WindowInteropHelper(pet).Handle))
            { blocked = true; open.Close(); }
        }));
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(35);
        var gallery = (AppearanceDialog)Get(pet, "appearanceDialog");
        var roomWork = ((PetChatAnchor)CallResult(pet, "ChatAnchor")).WorkArea;
        Require(gallery != null && roomWork.Contains(new Rect(gallery.Left, gallery.Top, gallery.ActualWidth, gallery.ActualHeight)),
            "Right-click room fits the current work area on first open");
        Require(!blocked && gallery != null && gallery.IsVisible && gallery.Owner == pet, "Gallery leaves the pet's native input enabled");
        pet.Top = roomWork.Bottom - pet.Height; Pump(60);
        var bottom = gallery.Top;
        pet.Top -= 20; Pump(60);
        Require(Math.Abs(gallery.Top - Math.Max(roomWork.Top + 8, bottom - 20)) < 2, "Room follows the first upward movement at the lower edge");
        pet.Top = roomWork.Top; Pump(60);
        var upper = gallery.Top;
        pet.Top += 18; Pump(60);
        Require(Math.Abs(gallery.Top - Math.Min(roomWork.Bottom - 8 - gallery.ActualHeight, upper + 18)) < 2,
            "Room follows immediately when reversing at the upper edge");
        menu.IsOpen = true; Pump(30);
        Require(menu.IsOpen && command.IsEnabled, "Pet menu reopens while the gallery stays visible");
        menu.IsOpen = false;
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(Get(pet, "appearanceDialog") == gallery, "Menu reuses the visible gallery");
        Call(pet, "CancelClickGesture"); Click(sprite, 1); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        var timer = (TimerDialog)Get(pet, "settingsDialog");
        Require(timer != null && timer.IsVisible && gallery.IsVisible, "Single click opens the timer alongside the gallery");
        Descendants(gallery).OfType<Button>().Single(b => (string)b.Content == "完成").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!gallery.IsVisible && Get(pet, "appearanceDialog") == null && timer.IsVisible, "Done releases only the gallery");
        Descendants(timer).OfType<Button>().Single(b => (string)b.Content == "角色小屋").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        gallery = (AppearanceDialog)Get(pet, "appearanceDialog");
        Require(gallery != null && gallery.IsVisible && gallery.Owner == pet, "Timer entry opens an independent gallery");
        Call(pet, "CancelClickGesture"); Click(sprite, 1); Pump(35); Click(sprite, 2); Pump(wait + 40);
        Require(Get(pet, "settingsDialog") == null && ((ChatBubbleWindow)Get(controller,"bubble")).IsVisible && gallery.IsVisible,
            "Double click switches the timer to chat without closing its gallery");
        var pose = PetAppearance.Find("portrait-happy");
        CallResult(pet, "SetAppearance", pose); Pump(20);
        Require(((ComboBox)Get(gallery,"expression")).SelectedItem == pose, "Open gallery follows external pose selection");
        var session = (ChatSession)Get(controller, "session");
        CallResult(session, "BeginBackup", false);
        try
        {
            ((ComboBox)Get(gallery,"character")).SelectedItem = PetAppearance.All.First(p => p.Character != pose.Character).Character;
            Require(Get(pet,"appearance") == pose && ((ComboBox)Get(gallery,"expression")).SelectedItem == pose,
                "A busy backup preserves the active character and the gallery selection");
        }
        finally { Call(session,"EndBackup"); }
        gallery.Close();
        Call(controller, "Dismiss");
        Console.WriteLine("PASS gallery from both entries, native input, repeated menu, single/double clicks, close/reopen and live selection");
    }

    static void CheckWindowSwitching(PetWindow pet, Image sprite, ChatController controller, int wait)
    {
        var session = (ChatSession)Get(controller, "session");
        controller.Open(); Pump(30);
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        CheckRoleDrag(bubble, session);
        ((TextBox)Get(bubble, "input")).Text = "切换计时框后仍保留的草稿";
        Click(sprite, 1); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        var dialog = (TimerDialog)Get(pet, "settingsDialog");
        Require(dialog != null && dialog.IsVisible && !bubble.IsVisible, "Single click replaces a visible chat bubble with timer settings");
        Require(session.Draft.Contains("仍保留") && session.History.Count == 0, "Switching preserves draft and conversation");
        ((TextBox)Get(dialog, "hours")).Text = "4";

        var anchor = (PetChatAnchor)CallResult(pet, "ChatAnchor");
        pet.Left = anchor.WorkArea.Left + 20; pet.Top = anchor.WorkArea.Top + 40; Pump(50);
        Point before = new Point(dialog.Left, dialog.Top);
        pet.Left += 35; pet.Top += 35; Pump(50);
        Require(Math.Abs(dialog.Left - before.X - 35) < 2 && Math.Abs(dialog.Top - before.Y - 35) < 2,
            "Timer settings follow a drag in both directions");
        foreach (int scale in new[] { 20, 120, 100 })
        {
            CallResult(pet, "SetScalePercent", scale); Pump(50);
            var work = ((PetChatAnchor)CallResult(pet, "ChatAnchor")).WorkArea;
            foreach (Point edge in new[] { work.TopLeft, new Point(work.Right - pet.Width, work.Bottom - pet.Height) })
            {
                pet.Left = edge.X; pet.Top = edge.Y; Pump(50);
                Require(work.Contains(new Rect(dialog.Left, dialog.Top, dialog.ActualWidth, dialog.ActualHeight)),
                    "Following settings remain inside the monitor at screen edges and all tested scales");
            }
        }
        Require(ReferenceEquals(dialog, Get(pet, "settingsDialog")) && ((TextBox)Get(dialog, "hours")).Text == "4" && Get(pet, "deadline") == null,
            "Following reuses the dialog without submitting or clearing entered time");

        Call(pet, "CancelClickGesture"); Click(sprite, 1); Pump(wait + 50); Click(sprite, 1); Pump(40);
        Require(Get(pet, "settingsDialog") == null && bubble.IsVisible && !dialog.Accepted && session.Draft.Contains("仍保留"),
            "Normal double click closes existing timer settings and restores the chat draft");
        for (int i = 0; i < 3; i++)
        {
            Call(pet, "OpenSettings"); Pump(20);
            var previous = (TimerDialog)Get(pet, "settingsDialog");
            pet.Left += 1; // Leave a placement callback queued while closing the window.
            CallResult(pet, "OpenChat", false); Pump(30);
            Require(!previous.IsVisible && bubble.IsVisible && Get(pet, "settingsDialog") == null && Get(pet, "deadline") == null,
                "Every chat entry replaces settings and cancels pending follow callbacks");
        }

        session.Settings.FullWindow = true; controller.Open(); Pump(30);
        var full = (ChatWindow)Get(controller, "full");
        ((TextBox)Get(full, "input")).Text = "完整窗口也保留草稿";
        controller.OpenSettings(); Pump(30);
        var modelSettings = (ChatSettingsWindow)Get(controller, "settings");
        CheckVisibleSettings(modelSettings);
        CheckChatTabDrag(controller, modelSettings, session);
        modelSettings = (ChatSettingsWindow)Get(controller, "settings");
        ((TextBox)Get(modelSettings, "persona")).Text = "尚未保存的人设编辑";
        Click(sprite, 1); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        Require(!full.IsVisible && !modelSettings.IsVisible && ((TimerDialog)Get(pet, "settingsDialog")).IsVisible,
            "Single click also conceals full chat and its model settings");
        CallResult(pet, "OpenChat", true); Pump(30);
        Require(modelSettings.IsVisible && ((TextBox)Get(modelSettings, "persona")).Text == "尚未保存的人设编辑" && Get(pet, "settingsDialog") == null,
            "Model settings can reopen with unsubmitted edits intact");
        modelSettings.Close();
        CallResult(pet, "OpenChat", false); Pump(30);
        Require(full.IsVisible && ((TextBox)Get(full, "input")).Text == "完整窗口也保留草稿", "Full chat reopens with its draft intact");
        session.Settings.FullWindow = false; controller.Open(); Pump(20); Call(controller, "Dismiss");
        Console.WriteLine("PASS exclusive bubble/full/settings switching, preserved drafts, model settings edits, follow while moving/scaling and queued callback cleanup");
    }
    static void CheckRoleDrag(ChatBubbleWindow bubble, ChatSession session)
    {
        var sidebar = (ChatRoleSidebar)Get(bubble, "sidebar");
        sidebar.Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(60);
        var roles = sidebar.Roles;
        var first = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromIndex(0);
        var third = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromIndex(2);
        var target = (ChatCharacter)roles.Items[2];
        const int move = 0x200, down = 0x201, up = 0x202;
        Mouse.Capture(bubble, CaptureMode.SubTree);
        MouseAt(third, .4, move); MouseAt(third, .4, down); MouseAt(first, .4, move, true);
        MouseAt(first, .4, up);
        Require(sidebar.Open && roles.Items[0] == target && session.SidebarOrder.Load().FirstOrDefault() == target.Id &&
            Equals(roles.SelectedValue, session.Character.Id), "Native drag moves a role to the top without switching conversations");
        SaveImage(bubble, "sidebar-order.png");
        var saved = session.SidebarOrder.Load();
        first = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromIndex(0);
        third = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromIndex(2);
        Mouse.Capture(bubble, CaptureMode.SubTree);
        MouseAt(first, .4, move); MouseAt(first, .4, down); MouseAt(third, .4, move, true);
        roles.ReleaseMouseCapture(); MouseAt(third, .4, up);
        Require(sidebar.Open && session.SidebarOrder.Load().SequenceEqual(saved), "Lost capture cancels role drag");
        var items = roles.Items.Cast<ChatCharacter>().Reverse().ToList();
        items.Add(new ChatCharacter("new-role", "新角色"));
        var restored = new ChatRoleSidebar(new Button(), items, session.Character.Id, session.SidebarOrder, delegate {});
        Require(restored.Roles.Items.Cast<ChatCharacter>().Select(c => c.Id).SequenceEqual(saved.Concat(new[] { "new-role" })),
            "Rebuilding the sidebar restores order by ID and appends new roles");
        var viewer = Descendants(roles).OfType<ScrollViewer>().First();
        if (viewer.ScrollableHeight > 0)
        {
            viewer.ScrollToBottom(); Pump(40);
            var last = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromIndex(roles.Items.Count - 1);
            Mouse.Capture(bubble, CaptureMode.SubTree);
            MouseAt(last, .4, move); MouseAt(last, .4, down); MouseAt(roles, .4, move, true, .04); CheckRunner.Until(() => viewer.VerticalOffset == 0, "Role list did not auto-scroll to the top");
            Require(viewer.VerticalOffset == 0, "Holding a dragged role at the top edge scrolls up");
            MouseAt(roles, .4, up, false, .04);
            Require(session.SidebarOrder.Load().First() == saved.Last(), "Drop after auto-scroll moves the last role to the top");
        }
        sidebar.Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(20);
        Console.WriteLine("PASS native role drag, cancellation, saved order and new roles");
    }

    static void Arrow(TextBox box, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        box.RaiseEvent(args);
        Require(args.Handled, "Handled numeric key " + key);
    }

    static void ClickTextBox(TextBox box, double position)
    {
        Mouse.Capture(Window.GetWindow(box), CaptureMode.SubTree);
        try
        {
            MouseAt(box, position, 0x200);
            MouseAt(box, position, 0x201);
            MouseAt(box, position, 0x202);
        }
        finally { Mouse.Capture(null); }
    }

    static void CheckNumberFields(ChatSettingsWindow window, params string[] names)
    {
        var fields = names.Select(name => (TextBox)Get(window, name)).ToArray();
        ClickTextBox(fields[0], .65);
        Require(fields[0].IsKeyboardFocused && fields[0].SelectedText == fields[0].Text, "Click to select " + names[0]);
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            Require(field.IsKeyboardFocused && (i == 0 || field.SelectionLength == field.Text.Length), "Select " + names[i]);
            var original = field.Text;
            field.SelectedText = "101";
            Require(field.Text == "101", "Replace selected number " + names[i]);
            ((Button)Get(window, "saveButton")).Focus();
            Pump(20);
            double middle = field.GetRectFromCharacterIndex(1).X / field.ActualWidth;
            ClickTextBox(field, middle);
            Require(field.SelectedText == "101", "First click selects all of " + names[i]);
            ClickTextBox(field, middle);
            Require(field.SelectionLength == 0 && field.CaretIndex == 1, "Second click places caret in " + names[i]);
            field.Select(field.CaretIndex, 1);
            field.SelectedText = "2";
            Require(field.Text == "121", "Edit one digit of " + names[i]);
            ClickTextBox(field, .95);
            Require(field.SelectionLength == 0 && field.CaretIndex == 3, "Right padding moves caret to end of " + names[i]);
            field.Text = "11";
            Arrow(field, Key.Up);
            Require(field.Text == "12", "Step " + names[i]);
            Arrow(field, Key.Down);
            Require(field.Text == "11", "Reverse step " + names[i]);
            CheckRunner.Wheel(field, 120);
            Require(field.Text == "12", "Wheel matches up arrow for " + names[i]);
            CheckRunner.Wheel(field, -120);
            Require(field.Text == "11", "Wheel matches down arrow for " + names[i]);
            field.Text = original;
            if (fields.Length > 1) Arrow(field, Key.Right);
        }
        Require(fields.Last().IsKeyboardFocused, "Stop at last visible input");
        for (int i = fields.Length - 1; i > 0; i--) Arrow(fields[i], Key.Left);
        Require(fields[0].IsKeyboardFocused, "Back to first input");
    }

    static void CheckVisibleSettings(ChatSettingsWindow window)
    {
        Console.WriteLine("Chat settings size " + window.ActualWidth + " x " + window.ActualHeight);
        Require(Math.Abs(window.ActualWidth - Math.Min(500, window.MaxWidth)) <= 1 &&
            Math.Abs(window.ActualHeight - Math.Min(570, window.MaxHeight)) <= 1, "Portrait dimensions with DPI rounding");
        var tabs = (ChatSettingsTabs)Get(window, "tabs");
        foreach (ChatSettingsPage id in Enum.GetValues(typeof(ChatSettingsPage)))
        {
            tabs.Select(id); Pump(45);
            var page = Descendants(window).OfType<ScrollViewer>().Single(v => Equals(v.Tag, id));
            SaveImage(window, "chat-page-" + id + ".png");
            if (id == ChatSettingsPage.Connection)
            {
                var note = Descendants(page).OfType<TextBlock>().Single(t => t.Text.StartsWith("接口会收到"));
                var button = (Button)Get(window, "saveButton");
                double gap = button.TranslatePoint(new Point(), window).Y - note.TranslatePoint(new Point(0, note.ActualHeight), window).Y;
                Console.WriteLine("Connection footer gap " + gap);
                Require(gap >= 0 && gap <= 24, "Save button follows the privacy notice");
                var address = (TextBox)Get(window, "address");
                string original = address.Text;
                address.Text = "12345";
                ClickTextBox(address, .7);
                Require(address.IsKeyboardFocused && address.SelectionLength == 0, "Ordinary text retains caret placement");
                address.Text = original;
                CheckNumberFields(window, "timeout");
            }
            if (id == ChatSettingsPage.Dialogue) CheckNumberFields(window, "rounds", "hideSeconds");
            if (id == ChatSettingsPage.Proactive) CheckNumberFields(window, "proactiveInterval", "proactiveLimit", "quietStart", "quietEnd");
            Console.WriteLine("Settings " + id + " height " + page.ExtentHeight + "/" + page.ViewportHeight);
            Require(page.ScrollableHeight == 0 && page.ComputedVerticalScrollBarVisibility != Visibility.Visible,
                "All controls fit the " + id + " page without vertical scrolling");
        }
        tabs.Select(ChatSettingsPage.Proactive); Pump(35);
        var proactive = Descendants(window).OfType<ScrollViewer>().Single(v => Equals(v.Tag, ChatSettingsPage.Proactive));
        foreach (var label in new[] { "话题素材库", "来源与授权", "RSS / Atom 订阅", "手动录入", "返回主动搭话" })
        {
            var control = Descendants(window).OfType<Button>().Single(b => b.IsVisible && Equals(b.Content, label));
            control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(40);
            Require(proactive.ScrollableHeight == 0, "Library fits after " + label);
            if (label == "来源与授权") SaveImage(window, "chat-library-options.png");
        }
        double height = window.Height;
        window.Height = 544;
        var models = (ComboBox)Get(window, "availableModels");
        models.Visibility = Visibility.Visible;
        var status = (TextBlock)Get(window, "status");
        foreach (ChatSettingsPage id in Enum.GetValues(typeof(ChatSettingsPage)))
        {
            tabs.Select(id);
            status.Text = "请求超时应为 10–180 秒。";
            Pump(35);
            Require(status.IsVisible && status.ActualHeight > 0, "Visible validation feedback");
            var page = Descendants(window).OfType<ScrollViewer>().Single(v => Equals(v.Tag, id));
            Require(page.ScrollableHeight == 0, "Compact height fits " + id + " even with fetched models: " +
                page.ExtentHeight + "/" + page.ViewportHeight);
        }
        status.Text = "";
        models.Visibility = Visibility.Collapsed;
        window.Height = 430; Pump(35);
        var fallback = Descendants(window).OfType<ScrollViewer>().Single(v => Equals(v.Tag, ChatSettingsPage.Proactive));
        var save = Descendants(window).OfType<Button>().Single(b => Equals(b.Content, "保存设置"));
        Point before = save.TranslatePoint(new Point(), window);
        var hour = (TextBox)Get(window, "quietStart");
        string previousHour = hour.Text;
        hour.Text = "23";
        CheckRunner.Wheel(hour, 120);
        CheckRunner.Wheel(hour, -120); Pump(25);
        Require(fallback.VerticalOffset == 0 && hour.Text == "22", "Wheel does not scroll the surrounding settings page");
        hour.Text = previousHour;
        fallback.ScrollToEnd(); Pump(25);
        Require(fallback.VerticalOffset > 0 && save.TranslatePoint(new Point(), window) == before,
            "Unusually small work areas retain a reachable footer and scrollable fallback");
        window.Height = height;
        tabs.Select(ChatSettingsPage.Connection); Pump(25);
    }

    static void CheckChatTabDrag(ChatController controller, ChatSettingsWindow window, ChatSession session)
    {
        var tabs = (ChatSettingsTabs)Get(window, "tabs");
        var persona = (TextBox)Get(window, "persona");
        var address = (TextBox)Get(window, "address");
        string savedAddress = session.Settings.ServiceUrl;
        address.Text = "https://draft.invalid/v1";
        const int move = 0x200, down = 0x201, up = 0x202;
        // Route synthetic HWND input to this window without moving the desktop cursor.
        Mouse.Capture(window, CaptureMode.SubTree);
        MouseAt(tabs, .5, move); MouseAt(tabs, .5, down); MouseAt(tabs, .5, up);
        Require(persona.IsVisible && !address.IsVisible, "A native click selects the dialogue tab");
        Mouse.Capture(window, CaptureMode.SubTree);
        MouseAt(tabs, .84, move); MouseAt(tabs, .84, down); MouseAt(tabs, .16, move, true); MouseAt(tabs, .16, up);
        Require(tabs.Children.Cast<Button>().Select(b => b.Content).SequenceEqual(new[] { "主动搭话", "模型连接", "对话设置" }) &&
            persona.IsVisible && address.Text == "https://draft.invalid/v1", "Dragging across two tabs reorders without switching or losing drafts");
        Mouse.Capture(window, CaptureMode.SubTree);
        MouseAt(tabs, .16, move); MouseAt(tabs, .16, down); MouseAt(tabs, .84, move, true); tabs.ReleaseMouseCapture(); MouseAt(tabs, .84, up);
        Require(Equals(((Button)tabs.Children[0]).Content, "主动搭话"), "Losing capture cancels an unfinished drag");
        window.Close(); controller.OpenSettings(); Pump(40);
        var reopened = (ChatSettingsWindow)Get(controller, "settings");
        Require(((CheckBox)Get(reopened, "proactiveEnabled")).IsVisible && ((TextBox)Get(reopened, "address")).Text == savedAddress,
            "Reopening remembers the first tab without saving other settings");
        Console.WriteLine("PASS native chat tab click, reorder, gesture cancellation and independent layout persistence");
    }
    static MouseButtonEventArgs Args(int count, RoutedEvent routed)
    {
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed };
        // WPF supplies ClickCount from native input; reproduce that value for in-process routed-event tests.
        FieldInfo field = typeof(MouseButtonEventArgs).GetFields(Flags).Single(f => f.FieldType == typeof(int) && f.Name.IndexOf("count", StringComparison.OrdinalIgnoreCase) >= 0);
        field.SetValue(e, count); Require(e.ClickCount == count, "WPF test click count"); return e;
    }
    static void Press(Image sprite, int count) { sprite.RaiseEvent(Args(count, UIElement.MouseLeftButtonDownEvent)); }
    static void Release(Image sprite) { sprite.RaiseEvent(Args(1, UIElement.MouseLeftButtonUpEvent)); }
    static void Click(Image sprite, int count) { Press(sprite, count); Release(sprite); }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name) { target.GetType().GetMethod(name, Flags, null, Type.EmptyTypes, null).Invoke(target, null); }
    static object CallResult(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool yes, string message) { if (!yes) throw new InvalidOperationException(message); }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var next in Descendants(child)) yield return next; }
    }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); } while (clock.ElapsedMilliseconds < ms);
    }
    static void SaveDialogRoles(Window dialog, ChatRoleSidebar sidebar, string name)
    {
        var side = Window.GetWindow(sidebar);
        var sample = new Canvas { Width = dialog.ActualWidth + side.ActualWidth, Height = dialog.ActualHeight };
        foreach (Window window in new[] { dialog, side })
        {
            var image = new Image { Width = window.ActualWidth, Height = window.ActualHeight, Source = Snapshot(window) };
            Canvas.SetLeft(image, window.Left - Math.Min(dialog.Left, side.Left));
            sample.Children.Add(image);
        }
        sample.Measure(new Size(sample.Width, sample.Height));
        sample.Arrange(new Rect(sample.DesiredSize));
        SaveImage(sample, name);
    }

    static BitmapSource Snapshot(FrameworkElement element)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2), (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }
    static void SaveImage(FrameworkElement element, string name)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Snapshot(element)));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
