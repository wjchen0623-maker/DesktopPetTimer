using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class ThoughtBubbleCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { CheckPlacement(); CheckUi(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void CheckPlacement()
    {
        foreach (Rect work in new[] { new Rect(0, 0, 1920, 1080), new Rect(-1280, -300, 1280, 720),
            new Rect(0, 0, 800, 600), new Rect(0, 0, 400, 720) })
        foreach (PetAppearance art in PetAppearance.All)
        for (int scale = 20; scale <= 120; scale += 10)
        foreach (double x in new[] { 0.0, .5, 1.0 }) foreach (double y in new[] { 0.0, .5, 1.0 })
        {
            var body = new Rect(work.Left + x * (work.Width - 280 * scale / 100.0),
                work.Top + y * (work.Height - 420 * scale / 100.0), 280 * scale / 100.0, 420 * scale / 100.0);
            var anchor = new PetChatAnchor { Body = body, WorkArea = work,
                Head = new Point(body.Left + body.Width * art.Head.X, body.Top + body.Height * art.Head.Y) };
            var size = new Size(ThoughtBubbleView.NaturalWidth, ThoughtBubbleView.NaturalHeight);
            CheckBounds(new Rect(ChatPlacement.Position(anchor, size, ChatBubbleKind.Thinking), size), anchor);
        }
        Console.WriteLine("PASS thinking placement: {0} poses, 11 scales, 9 positions, four work areas including narrow/negative-coordinate monitors", PetAppearance.All.Length);
    }
    static void CheckUi()
    {
        string folder = Path.Combine(output, "thought-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "0", "100", "False", "0", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(50);
        var storage = new ChatStorage(Path.Combine(folder, "chat"));
        storage.SaveSettings(new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", ApiKey = "fixture", Model = "fixture", AutoHideSeconds = 0 });
        var model = new PendingModel(); var session = new ChatSession(storage, model);
        Func<PetChatAnchor> anchor = delegate { return (PetChatAnchor)Call(pet, "ChatAnchor"); };
        var controller = new ChatController(pet, anchor, session, new PendingModel());
        typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);
        controller.Open(); Pump(30);
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        var thought = (ThoughtBubbleView)Get(bubble, "thought");
        Task request = session.SendAsync("这轮先等一下。"); Pump(40);
        Require(ReferenceEquals(((System.Windows.Shapes.Path)Get(thought, "crest")).Data,
            ((PetAppearance)Get(pet, "appearance")).Character.ThoughtArt.Crest), "The pending chat uses its character's thought skin");
        Require(bubble.Kind == ChatBubbleKind.Thinking && thought.IsVisible && !((Border)Get(bubble, "normalSurface")).IsVisible, "Cloud replaces rectangular surface");
        Require(!Find(thought).OfType<Button>().Any(b => (string)b.Content == "停止" || (string)b.Content == "设置") &&
            Find(thought).OfType<Button>().Count(b => b.IsVisible) == 1, "Thinking cloud contains only the close control");
        string caption = thought.Caption; int shape = thought.ShapeIndex;
        Pump(800);
        Require(thought.Caption == caption && thought.ShapeIndex == shape && bubble.ActualWidth <= ThoughtBubbleView.NaturalWidth + 1 && bubble.ActualHeight <= ThoughtBubbleView.NaturalHeight + 1,
            "Thought caption/outline stay stable across ticks in a compact cloud");
        // A pending conversation belongs to one character. Switching character
        // closes its controller; CheckPlacement above covers every pack's anchors.
        foreach (PetAppearance art in ((PetAppearance)Get(pet,"appearance")).Character.Appearances)
        {
            Call(pet, "SetAppearance", art);
            foreach (int scale in new[] { 20, 100, 120 })
            {
                Call(pet, "SetScalePercent", scale);
                Rect work = anchor().WorkArea;
                foreach (Point p in new[] { work.TopLeft, new Point(work.Right - pet.Width, work.Top),
                    new Point(work.Left, work.Bottom - pet.Height), new Point(work.Right - pet.Width, work.Bottom - pet.Height),
                    new Point(work.Left + (work.Width - pet.Width) / 2, work.Top + (work.Height - pet.Height) / 2) })
                {
                    pet.Left = p.X; pet.Top = p.Y; pet.UpdateLayout(); controller.RefreshPlacement(); Pump(20);
                    CheckBounds(new Rect(bubble.Left, bubble.Top, bubble.ActualWidth, bubble.ActualHeight), anchor());
                    Require(thought.Caption == caption && thought.ShapeIndex == shape, "Movement and resizing do not reroll thinking text");
                }
            }
        }
        Call(pet, "SetAppearance", PetAppearance.All[0]); Call(pet, "SetScalePercent", 100);
        Rect area = anchor().WorkArea;
        pet.Left = area.Left + (area.Width - pet.Width) / 2; pet.Top = area.Top + Math.Min(240, area.Height - pet.Height - 20);
        pet.UpdateLayout(); controller.RefreshPlacement(); Pump(40); SavePair(pet, bubble, "thought-above.png");
        pet.Top = area.Top; pet.UpdateLayout(); controller.RefreshPlacement(); Pump(40); SavePair(pet, bubble, "thought-side.png");
        Require(bubble.Left >= anchor().Body.Right || bubble.Left + bubble.ActualWidth <= anchor().Body.Left, "Top-edge cloud moves to the side, not onto the head");
        controller.OpenSettings(); Pump(40);
        ((Window)Get(controller, "settings")).Close(); Pump(30);
        Require(thought.Caption == caption && thought.ShapeIndex == shape, "Settings refresh keeps this request's thought");
        Call(pet, "StartCountdown", TimeSpan.FromHours(4));
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        Call(pet, "UpdateCountdown"); Pump(50);
        Require(!bubble.IsVisible, "Timer alert temporarily hides thinking");
        Call(pet, "StopAlert"); Pump(50);
        Require(bubble.IsVisible && thought.Caption == caption && thought.ShapeIndex == shape && !bubble.Topmost,
            "Thinking returns at the pet's layer with the same caption");
        CheckBounds(new Rect(bubble.Left, bubble.Top, bubble.ActualWidth, bubble.ActualHeight), anchor());
        model.Pending.SetResult("收到。"); Await(request); Pump(30);
        Require(bubble.Kind == ChatBubbleKind.Reply && !thought.IsVisible && ((Border)Get(bubble, "normalSurface")).IsVisible, "Reply restores regular conversation surface");
        for (int i = 0; i < 12; i++)
        {
            controller.Open(); request = session.SendAsync("第 " + i + " 轮"); Pump(15);
            Require(thought.Caption != caption && thought.ShapeIndex != shape, "New request randomly chooses without immediately repeating text or shape");
            caption = thought.Caption; shape = thought.ShapeIndex;
            if (i < 3) SaveWindow(bubble, "thought-variant-" + i + ".png");
            model.Pending.SetResult("已回复。"); Await(request); Pump(15);
        }
        controller.Open(); request = session.SendAsync("切到完整界面继续等。"); Pump(20);
        caption = thought.Caption; shape = thought.ShapeIndex;
        Call(controller, "SwitchToFull"); model.Pending.SetResult("上一轮完成。"); Await(request); Pump(20);
        request = session.SendAsync("在完整界面开始新一轮，再切回气泡。"); Pump(20);
        Call(controller, "SwitchToBubble"); Pump(20);
        Require(thought.Caption != caption && thought.ShapeIndex != shape, "A new request while the cloud is hidden still gets a new thought when restored");
        session.Stop(); Await(request); Pump(20);
        controller.Open(); request = session.SendAsync("停止后保留我的输入。"); Pump(20); session.Stop(); Await(request); Pump(20);
        Require(bubble.Kind == ChatBubbleKind.Input && session.State == ChatState.Cancelled && session.Draft.Contains("保留"), "Explicit cancellation elsewhere restores input without a failure cloud");
        request = session.SendAsync("关闭后不要弹回来。"); Pump(20); Click(thought, "×");
        model.Pending.SetResult("已完成。"); Await(request); Pump(30);
        Require(!bubble.IsVisible, "Cloud close stays closed on late reply");
        pet.Close(); Pump(30);
        Require(!((DispatcherTimer)Get(bubble, "animation")).IsEnabled, "Closed cloud leaves no animation timer");
        Console.WriteLine("PASS rendered cloud/side placement, per-request variants, stable waiting, close-only controls, reply restoration, timer priority and cleanup");
    }
    static void CheckBounds(Rect bubble, PetChatAnchor anchor)
    {
        var head = new Rect(anchor.Body.Left, anchor.Body.Top, anchor.Body.Width,
            anchor.Head.Y - anchor.Body.Top + anchor.Body.Height * .18);
        Require(!bubble.IntersectsWith(head), "Thought cloud must not intersect head/hair region: " + bubble + " / " + head);
        Rect work = anchor.WorkArea;
        Require(bubble.Left >= work.Left && bubble.Top >= work.Top && bubble.Right <= work.Right + 1 && bubble.Bottom <= work.Bottom + 1,
            "Thought cloud stays inside work area");
    }
    sealed class PendingModel : IChatModelClient
    {
        internal TaskCompletionSource<string> Pending;
        public async Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            var current = Pending = new TaskCompletionSource<string>();
            using (cancellation.Register(delegate { current.TrySetCanceled(); })) return await current.Task;
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { return Task.FromResult<IList<string>>(new[] { "fixture" }); }
        public void Dispose() { }
    }
    static BitmapSource Render(Window window)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(window); return image;
    }
    static void SaveWindow(Window window, string name) { Save(Render(window), name); }
    static void SavePair(Window pet, Window bubble, string name)
    {
        var bounds = new Rect(pet.Left, pet.Top, pet.ActualWidth, pet.ActualHeight);
        bounds.Union(new Rect(bubble.Left, bubble.Top, bubble.ActualWidth, bubble.ActualHeight)); bounds.Inflate(20, 20);
        var drawing = new DrawingVisual();
        using (DrawingContext dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(31, 25, 38)), null, new Rect(0, 0, bounds.Width, bounds.Height));
            dc.DrawImage(Render(pet), new Rect(pet.Left - bounds.Left, pet.Top - bounds.Top, pet.ActualWidth, pet.ActualHeight));
            dc.DrawImage(Render(bubble), new Rect(bubble.Left - bounds.Left, bubble.Top - bounds.Top, bubble.ActualWidth, bubble.ActualHeight));
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * 2), (int)Math.Ceiling(bounds.Height * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(drawing); Save(image, name);
    }
    static void Save(BitmapSource image, string name)
    { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file); }
    static void Click(DependencyObject root, string label)
    { Find(root).OfType<Button>().Single(b => (string)b.Content == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var next in Find(child)) yield return next; } }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static object Call(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Await(Task task) { var clock = Stopwatch.StartNew(); while (!task.IsCompleted && clock.ElapsedMilliseconds < 3000) Pump(5); Require(task.IsCompleted, "Request completed"); task.GetAwaiter().GetResult(); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(2); } while (clock.ElapsedMilliseconds < ms);
    }
}
