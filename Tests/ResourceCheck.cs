using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class ResourceCheck
{
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Require(ReferenceEquals(AppResources.Theme("DialogTheme.xaml"), AppResources.Theme("DialogTheme.xaml")), "Theme dictionary reused");
            var icon = AppResources.Image("AppIcon.ico");
            Require(icon.IsFrozen && icon.PixelWidth == 256 && ReferenceEquals(icon, AppResources.Image("AppIcon.ico")), "Cached high-resolution ICO image");
            Require(!typeof(PetWindow).Assembly.GetManifestResourceNames().Contains("AppIcon.png"), "Full-size icon master is not embedded twice");
            foreach (string name in new[] { "SparxieSparklyRabbit.png", "SparxieFireShroom.png", "SparkleFoxMask.png" })
            {
                var motif = AppResources.Image(name);
                Require(motif.PixelWidth == 256 && motif.PixelHeight == 256 && motif.IsFrozen &&
                    ReferenceEquals(motif, AppResources.Image(name)), "Motif decoded once at effect resolution: " + name);
            }
            var visible = PetAppearance.All[0].Image;
            var portraits = PetAppearance.All.Select(LoadPortrait).ToArray();
            // Only the test forces collection. A live sprite must survive eviction from the recent list.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            int alive = portraits.Count(p => p.IsAlive);
            Require(alive <= 5, "Unused full-size portraits remain pinned: " + alive);
            Require(ReferenceEquals(visible, PetAppearance.All[0].Image), "Visible artwork reused after cycling through other characters");
            Console.WriteLine("PASS cached icons, original-resolution artwork and release of unused portraits ({0}/{1} retained)", alive, portraits.Length);

            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "resource-check");
            var storage = new ChatStorage(root);
            storage.SaveDraft("same draft");
            string draft = Path.Combine(root, "draft.json");
            DateTime marker = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(draft, marker);
            storage.SaveDraft("same draft");
            Require(File.GetLastWriteTimeUtc(draft) == marker, "Unchanged draft is not rewritten");
            storage.SaveDraft("changed draft");
            Require(storage.LoadDraft() == "changed draft", "Changed draft is persisted");

            storage.SaveSettings(new ChatSettings { ServiceUrl = "http://localhost/v1", Model = "test" });
            var turns = Enumerable.Range(0, 101).Select(i => new ChatTurn { User = "question " + i, Assistant = "reply " + i }).ToList();
            storage.SaveHistory(turns);
            var model = new PendingModel();
            using (var session = new ChatSession(storage, model))
            {
                Require(ReferenceEquals(session.History, session.History), "History view is not allocated repeatedly");
                var transcript = new ChatTranscriptView();
                Require(transcript.Refresh(session) && transcript.Children.Count == 100, "Visible history stays bounded at 100 pairs");
                var first = transcript.Children[0]; var second = transcript.Children[1];
                Require(!transcript.Refresh(session) && ReferenceEquals(first, transcript.Children[0]), "Unchanged history preserves existing controls");
                Task pending = session.SendAsync("new question");
                Require(transcript.Refresh(session) && transcript.Children.Count == 101 && ReferenceEquals(first, transcript.Children[0]), "Waiting message does not rebuild completed history");
                model.Result.SetResult("new reply");
                while (!pending.IsCompleted)
                {
                    var frame = new DispatcherFrame();
                    Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
                    Dispatcher.PushFrame(frame);
                }
                pending.GetAwaiter().GetResult();
                Require(transcript.Refresh(session) && transcript.Children.Count == 100 && ReferenceEquals(second, transcript.Children[0]), "Appending one turn only removes the oldest visible turn");
                Require(session.History.Count == 102 && storage.LoadHistory().Count == 102, "Full local history retained");
                session.ClearHistory(); transcript.Refresh(session);
                Require(transcript.Children.Count == 1 && transcript.Children[0] is TextBlock, "Clear renders empty state correctly");
            }
            Console.WriteLine("PASS unchanged draft write suppression and incremental transcript rendering without losing stored history");
            app.Shutdown(); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static WeakReference LoadPortrait(PetAppearance look)
    {
        CharacterTheme.Use(look.Character);
        var avatar = CharacterTheme.Current.Style.Portrait;
        Require(avatar.IsFrozen && avatar.PixelWidth == 96, "Theme avatar: " + look.Id);
        var image = look.Image;
        Require(image.PixelWidth >= 1024 && image.IsFrozen && ReferenceEquals(image, AppResources.Image(look.ResourceName)),
            "Original artwork resolution preserved: " + look.Id);
        return new WeakReference(image);
    }
    static void Require(bool yes, string message) { if (!yes) throw new InvalidOperationException(message); }
    sealed class PendingModel : IChatModelClient
    {
        internal readonly TaskCompletionSource<string> Result = new TaskCompletionSource<string>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken token) { return Result.Task; }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken token) { return Task.FromResult<IList<string>>(new string[0]); }
        public void Dispose() { }
    }
}
