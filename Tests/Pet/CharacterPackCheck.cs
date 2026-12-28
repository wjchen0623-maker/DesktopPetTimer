using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class CharacterPackCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object Get(object target,string field) { return target.GetType().GetField(field,Flags).GetValue(target); }
    static object Call(object target,string method,params object[] args)
    {
        return target.GetType().GetMethod(method,Flags,null,args.Select(a=>a.GetType()).ToArray(),null).Invoke(target,args);
    }
    static void Require(bool ok,string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(4);
        } while (clock.ElapsedMilliseconds < ms);
    }

    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }

    static void CheckTimerFace(PetWindow pet, PetAppearance look)
    {
        var screen = (Grid)Get(pet, "screen");
        var digits = (TextBlock)Get(pet, "digits");
        var ink = (SolidColorBrush)digits.Foreground;
        Require(ink.IsFrozen && ink.Color == (Color)ColorConverter.ConvertFromString(look.Character.theme.timerInk),
            "Timer uses the configured character color: " + look.Id);
        var frame = new FormatConvertedBitmap(look.Image, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        foreach (var offset in new[] { .2, .5, .8 })
        {
            frame.CopyPixels(new Int32Rect((int)((look.Screen.X + offset * look.Screen.Width) * frame.PixelWidth),
                (int)((look.Screen.Y + .5 * look.Screen.Height) * frame.PixelHeight),1,1),pixel,4,0);
            Require(CharacterStyle.Contrast(ink.Color, Color.FromRgb(pixel[2],pixel[1],pixel[0])) >= 7,
                "Readable timer ink: " + look.Id);
        }
        string role = look.Character.id;
        if (role == "keqing" || role == "shigurekira")
        {
            var layer = look.Character.poses.Single(p => p.id == look.Id).timerCase;
            Require(layer != null && layer.asset == (role == "keqing" ? "KT2.png" : "RT2.png") &&
                digits.FontFamily.Source == "Arial", "Selected timer: " + look.Id);
            // Before live text is drawn, the central display must be opaque, dark and empty.
            var bitmap = look.Image;
            var face = look.Screen;
            var area = new Int32Rect((int)((face.X + .15 * face.Width) * bitmap.PixelWidth),
                (int)((face.Y + .2 * face.Height) * bitmap.PixelHeight),
                (int)(face.Width * .7 * bitmap.PixelWidth), (int)(face.Height * .6 * bitmap.PixelHeight));
            var pixels = new byte[area.Width * area.Height * 4];
            bitmap.CopyPixels(area, pixels, area.Width * 4, 0);
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i] > 140 || pixels[i + 1] > 90 || pixels[i + 2] > 90 || pixels[i + 3] < 240)
                    throw new Exception("Obstructed timer face: " + look.Id);
        }
        else Require(digits.FontFamily == PetWindow.TimerFontFamily, "Restore timer font: " + look.Id);
        var sample = new TextBlock { FontFamily = digits.FontFamily, FontWeight = digits.FontWeight,
            FontSize = digits.FontSize };
        var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (string reading in new[] { "00:00:00", "03:45:12", "88:58:58", "99:59:59" })
        {
            // Measure without clipping to the grid. A constrained text block
            // can report a successful fit even when the last digit is hidden.
            sample.Text = reading;
            sample.Measure(unconstrained);
            Require(sample.DesiredSize.Width <= screen.Width && sample.DesiredSize.Height <= screen.Height,
                string.Format("{0} {1} needs {2}, timer face is {3} x {4}", look.Id, reading,
                    sample.DesiredSize, screen.Width, screen.Height));
        }
        Console.WriteLine("Timer {0} at 100%: {1:F1} x {2:F1} DIP, font {3:F2}",
            look.Id, screen.Width, screen.Height, digits.FontSize);
    }

    static void Run()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"characters-test");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder,"reader.petpack"), bad = Path.Combine(folder,"bad.petpack");
        string prefs = Path.Combine(folder,"settings.txt");
        File.WriteAllLines(prefs,new[] {"True","False","portrait-original","0","100","False","0","False"});
        Fixture(path,"书房",false, includeAlerts: false);
        Fixture(bad,"损坏包",true);
        string installedFolder = Path.Combine(folder,"Characters");
        Directory.CreateDirectory(installedFolder);
        Fixture(Path.Combine(installedFolder,"pack-archivist.petpack"),"青栞",false,"archivist");
        var pet = new PetWindow(prefs); pet.Show(); Pump(20);
        var animator = (PetIdleAnimator)Get(pet,"idleAnimator");
        var lib = (PetCharacterLibrary)Get(pet,"characters");
        int bundledCount = PetAppearance.All.Length;
        Require(!animator.IsPlaying && lib.Appearances.Count()==bundledCount &&
            ((PetAppearance)Get(pet,"appearance")).Id=="portrait-original","Old preferences start in the original standing pose");
        Require(!lib.Issues.Any() && lib.Find("pack:archivist/archivist").Id=="archivist",
            "A previously imported role now resolves to the bundled pose without a duplicate or load error");
        var retired = new Dictionary<string,string> {
            { "keqing", "keqing-lead" }, { "shigurekira", "shigurekira-encore" }
        };
        foreach (var entry in retired)
        {
            var first = PetAppearance.All.First(a => a.Character.id == entry.Key);
            Require(lib.Find(entry.Value,retired) == first &&
                lib.Find("pack:" + entry.Key + "/" + entry.Value) == first,
                "A retired pose keeps its character: " + entry.Key);
        }
        Require(lib.Find("missing-role",retired) == PetAppearance.All[0], "Missing role falls back safely");
        Call(pet,"StartCountdown",TimeSpan.FromMinutes(3));
        object deadline = Get(pet,"deadline");
        Gallery(pet,delegate(AppearanceDialog dialog)
        {
            var roles = (ComboBox)Get(dialog,"character");
            var styles = (ComboBox)Get(dialog,"style");
            var poses = (ComboBox)Get(dialog,"expression");
            foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
            {
                Require(roles.Items.Contains(role),"Bundled role appears in the selector: " + role.id);
                roles.SelectedItem = role;
                // Check before selecting a pose explicitly. Older pose IDs do not
                // always describe the art (keqing-standing is the akimbo pose).
                var initial = (PetAppearance)Get(pet,"appearance");
                Require(initial == role.Appearances[0], "First visit uses the default of " + role.id);
                if (role.id == "keqing" || role.id == "shigurekira")
                    Require(initial.Id == (role.id == "keqing" ? "keqing-paired" : "shigurekira-standing"),
                        "First visit should show the selected default pose for " + role.id);
                foreach (var look in role.Appearances)
                {
                    styles.SelectedItem = look.Style;
                    poses.SelectedItem = look;
                    Require(ReferenceEquals(Get(pet,"appearance"),look) && ReferenceEquals(((Image)Get(pet,"sprite")).Source,look.Image) &&
                        ReferenceEquals(((Image)Get(dialog,"preview")).Source,look.Image),"Show selected bundled pose: " + look.Id);
                    Require(File.ReadAllLines(prefs)[2] == look.Id && ReferenceEquals(lib.Find(look.Id),look),
                        "Saved selection resolves to the same bundled pose: " + look.Id);
                    CheckTimerFace(pet, look);
                    Require(((TextBlock)Get(pet,"digits")).Foreground == ((TextBlock)Get(dialog,"digits")).Foreground,
                        "Preview and live timer share the same ink: " + look.Id);
                }
            }
        });
        Gallery(pet, delegate(AppearanceDialog dialog)
        {
            var roles = (ComboBox)Get(dialog, "character");
            var first = PetAppearance.All[0].Character;
            roles.SelectedItem = first;
            Require(Get(pet,"appearance") == first.Appearances.Last(), "Gallery remembers the last pose of each role");
        });
        Require(deadline.Equals(Get(pet,"deadline")),"Switching bundled roles preserves the countdown");
        Gallery(pet,delegate(AppearanceDialog dialog)
        {
            Require(dialog.ImportPack(path),"Import through gallery");
            var installed = (PetAppearance)Get(pet,"appearance");
            Require(installed.Character.AlertEffects.Length == 1 && installed.Character.AlertEffects[0].id == "soft-glow",
                "An older pack has its own neutral reminder");
            Require(installed.Character.ThoughtArt.Badge == null && installed.Character.ThoughtArt.Outlines == null,
                "A pack without a thought skin uses the default cloud");
            Require(installed.Id=="pack:reader/archivist" && installed.Character.name=="书房","Select installed role immediately");
            var chatRoles = (IList<ChatCharacter>)Call(pet, "AvailableChatCharacters");
            Require(chatRoles.Any(role => role.Id == "reader" && role.Name == "书房"), "An imported role is available in the chat picker");
            Call(pet,"SetActionIncluded",installed.IdleActions[0],false);
            Require(!dialog.ImportPack(bad) && ReferenceEquals(Get(pet,"appearance"),installed),"Bad update leaves current role live");
            Fixture(path,"书房修订",false);
            Require(dialog.ImportPack(path) && lib.Appearances.Count()==bundledCount+1 && ((PetAppearance)Get(pet,"appearance")).Character.name=="书房修订",
                "Reimport replaces the matching ID once");
            Require(((PetAppearance)Get(pet,"appearance")).Character.ThoughtArt.Outlines.Length == 3, "An installed pack can supply its own thought shapes");
            chatRoles = (IList<ChatCharacter>)Call(pet, "AvailableChatCharacters");
            Require(chatRoles.Count(role => role.Id == "reader") == 1 && chatRoles.Any(role => role.Id == "reader" && role.Name == "书房修订"),
                "Updating a role updates its chat label while keeping its key");
        });
        var selected = (PetAppearance)Get(pet,"appearance");
        Require(deadline.Equals(Get(pet,"deadline")),"Import and update preserve countdown");
        Require(!animator.PlayNow(),"Reimport preserves a previously excluded action");
        Require(animator.PlayNow(selected.IdleActions[0].Clip),"Imported rig can play");
        CheckRunner.Until(() => Get(pet, "idleFrame") != null && ((PetAnimationFrame)Get(pet, "idleFrame")).Layers != null, "Imported rig did not render");
        Require(((PetAnimationFrame)Get(pet,"idleFrame")).Layers != null,"External textures use the layered renderer");
        animator.Cancel();
        Require(ReferenceEquals(((Image)Get(pet,"sprite")).Source,selected.Image),"Cancelling restores exact imported still");
        string generated = Environment.GetEnvironmentVariable("DESKTOP_PET_TEST_PACK");
        if (!string.IsNullOrEmpty(generated))
        {
            Gallery(pet,delegate(AppearanceDialog d)
            {
                Require(d.ImportPack(generated),"Source-image generator pack imports");
                var selector = (ComboBox)Get(d,"expression");
                Require(selector.Items.Count==2,"Both generated poses appear in the gallery");
                selector.SelectedIndex=1;
                Require(!((PetAppearance)Get(pet,"appearance")).SupportsIdleAnimation,"Selecting a static pose updates the pet");
                selector.SelectedIndex=0;
                d.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(d.ActualWidth),(int)Math.Ceiling(d.ActualHeight),96,96,PixelFormats.Pbgra32);
                bitmap.Render(d);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var shot = File.Create(Path.Combine(folder,"gallery.png"))) encoder.Save(shot);
            });
            var sample = (PetAppearance)Get(pet,"appearance");
            Require(sample.Character.Appearances.Length==2 && animator.PlayNow(sample.IdleActions[0].Clip),"Generated role exposes both poses and a playable greeting");
            Pump(220); animator.Cancel();
            Call(pet,"SetAppearance",sample.Character.Appearances[1]);
            Require(!animator.PlayNow() && (bool)Call(pet,"PlayEntrance"),"Static-only pose still supports its character entrance");
            animator.Cancel(); Call(pet,"SetAppearance",selected);
        }
        Call(pet,"SetStartupEntrance",true);
        pet.Close();
        File.WriteAllBytes(Path.Combine(folder,"Characters","broken.petpack"),new byte[] {1,2,3});
        pet = new PetWindow(prefs); pet.Show();
        animator = (PetIdleAnimator)Get(pet,"idleAnimator");
        selected = (PetAppearance)Get(pet,"appearance");
        lib = (PetCharacterLibrary)Get(pet,"characters");
        Require(selected.Character.name=="书房修订" && lib.Issues.Count()==1 && animator.IsPlaying,"Restart restores selected revision and runs entrance with idle disabled");
        var sprite = (Image)Get(pet,"sprite"); var screen = (Grid)Get(pet,"screen");
        var clip = PetIdleClip.Entrance(selected);
        Call(pet,"ShowIdleFrame",clip.Sample(510));
        var shift = (TranslateTransform)sprite.RenderTransform;
        Require(ReferenceEquals(shift,screen.RenderTransform) && Math.Abs(shift.Y - .84*sprite.Height)<.01,"Digits and artwork share the exact entry offset");
        animator.Cancel();
        Require(shift.X==0 && shift.Y==0 && ReferenceEquals(sprite.Source,selected.Image) && !animator.PlayNow(),"Disabled selections survive update and restart");
        foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
        {
            Call(pet, "SelectChatCharacter", role.id);
            Require(Get(pet, "appearance") == role.Appearances.Last(),
                "Chat role picker restores the saved pose after restart for " + role.id);
        }
        Call(pet, "SetAppearance", selected);
        Require((bool)Call(pet,"PlayEntrance"),"Entrance can be replayed");
        CheckRunner.Until(() => !animator.IsPlaying, "Entrance did not finish", clip.Duration + 2000);
        Require(!animator.IsPlaying && shift.Y==0 && ReferenceEquals(sprite.Source,selected.Image),"Natural entrance returns to standing");
        Call(pet,"StartCountdown",TimeSpan.FromSeconds(1));
        Require((bool)Call(pet,"PlayEntrance"),"Enter during countdown"); CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
        Require((bool)Get(pet,"alerting") && !animator.IsPlaying && shift.Y==0,"Timer expiry preempts entrance and restores anchors");
        pet.Close();
        Console.WriteLine("PASS pack import, update, broken-pack isolation, persistence, scoped action choices, entrance playback, timer priority and exact restoration");
        CheckRoleAlerts(folder);
    }

    static void CheckRoleAlerts(string folder)
    {
        var firefly = PetAppearance.All.First(p => p.Character.id == "firefly").Character;
        var sparxie = PetAppearance.All[0].Character;
        string prefs = Path.Combine(folder, "role-alerts.txt");
        File.WriteAllLines(prefs, new[] { "True", "False", firefly.Appearances[0].Id, "2" });
        var pet = new PetWindow(prefs);
        pet.Show();
        Call(pet, "StartCountdown", TimeSpan.FromHours(1));
        var deadline = Get(pet, "deadline");
        Call(pet, "OpenSettings");
        var settings = (TimerDialog)Get(pet, "settingsDialog");
        var picker = (ComboBox)Get(settings, "effects");
        Require(picker.SelectedItem == firefly.AlertEffects[0], "Old global rabbit choice does not leak into Firefly");
        var expected = new Dictionary<string, PetAlertEffect>();
        Gallery(pet, delegate(AppearanceDialog gallery)
        {
            var roles = (ComboBox)Get(gallery, "character");
            var roomPicker = (ComboBox)Get(gallery, "effects");
            var roomPreview = ((DockPanel)roomPicker.Parent).Children.OfType<Button>().Single();
            ((RadioButton)Get(gallery, "playbackTab")).IsChecked = true;
            var randomActions = (System.Windows.Controls.Primitives.ToggleButton)Get(Get(pet, "animationSettingsPanel"), "enabledToggle");
            var idleItem = (MenuItem)Get(pet, "idleItem");
            randomActions.IsChecked = !idleItem.IsChecked;
            randomActions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(idleItem.IsChecked == randomActions.IsChecked, "Room changes the shared idle-action setting");
            idleItem.IsChecked = !idleItem.IsChecked;
            idleItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(randomActions.IsChecked == idleItem.IsChecked, "Menu change updates the visible room");
            foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
            {
                roles.SelectedItem = role;
                Require(((TextBlock)Get(settings, "effectTitle")).ToolTip.ToString().Contains(role.name) &&
                    picker.Items.Cast<PetAlertEffect>().SequenceEqual(role.AlertEffects), "Live picker belongs to " + role.id);
                if (role == sparxie) Require(((PetAlertEffect)picker.SelectedItem).id == "rabbits", "Legacy numeric option migrates to Sparxie");
                foreach (var effect in role.AlertEffects)
                {
                    if (Array.IndexOf(role.AlertEffects, effect) % 2 == 0) roomPicker.SelectedItem = effect;
                    else picker.SelectedItem = effect;
                    Require(roomPicker.SelectedItem == effect && picker.SelectedItem == effect, "Both effect pickers reflect the current role and choice");
                    roomPreview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(80);
                    CheckPlaying(pet, effect);
                }
                expected.Add(role.id, (PetAlertEffect)picker.SelectedItem);
            }
            roles.SelectedItem = firefly;
            CheckPlaying(pet, expected[firefly.id]);
            Call(pet, "SetEffect", sparxie.AlertEffects[1]);
            CheckPlaying(pet, expected[firefly.id]);
        });
        Require(deadline.Equals(Get(pet, "deadline")), "Effect previews and character switches preserve the countdown");
        Call(pet, "SetAppearance", firefly.Appearances.Last());
        CheckPlaying(pet, expected[firefly.id]);
        Call(pet, "StartCountdown", TimeSpan.Zero);
        Require((bool)Get(pet, "alerting"), "Countdown expired");
        CheckPlaying(pet, expected[firefly.id]);
        Call(pet, "SetAppearance", sparxie.Appearances[0]);
        CheckPlaying(pet, expected[sparxie.id]);
        pet.Close();

        pet = new PetWindow(prefs);
        pet.Show();
        Call(pet, "OpenSettings");
        picker = (ComboBox)Get(Get(pet, "settingsDialog"), "effects");
        foreach (var role in PetAppearance.All.Select(p => p.Character).Distinct())
        {
            Call(pet, "SetAppearance", role.Appearances[0]);
            Require(picker.SelectedItem == expected[role.id], "Restart restores " + role.id + " independently");
        }
        pet.Close();
        Console.WriteLine("PASS role-specific picker, all effect previews, stale selection isolation, pose and live expiry switches, legacy migration and restart");
    }

    static void CheckPlaying(PetWindow pet, PetAlertEffect effect)
    {
        Require(((System.Windows.Media.Effects.DropShadowEffect)Get(pet, "glow")).Color == effect.Glow, "Correct outline colour: " + effect.id);
        var overlay = (Window)Get(pet, "effectsWindow");
        Require(overlay != null && ReferenceEquals(Get(overlay, "effect"), effect), "Playing current role's selection: " + effect.id);
        if (effect.Sprite != null || effect.Textures != null)
        {
            Pump(50);
            var rendered = ((Canvas)overlay.Content).Children.OfType<Image>().Select(i => i.Source).ToArray();
            Require(effect.Textures == null ? rendered.Contains(effect.Sprite) : effect.Textures.All(rendered.Contains),
                "Render every motif of the current effect: " + effect.id);
        }
    }

    static void Gallery(PetWindow pet,Action<AppearanceDialog> run)
    {
        Call(pet,"OpenAppearance");
        var dialog = (AppearanceDialog)Get(pet,"appearanceDialog");
        try { run(dialog); } finally { dialog.Close(); }
    }

    static void Fixture(string path,string name,bool invalid,string id = "reader", bool includeAlerts = true)
    {
        using (var file = File.Create(path))
        using (var zip = new ZipArchive(file,ZipArchiveMode.Create))
        {
            string manifest;
            using (var r = new StreamReader(AppResources.Open("Characters.archivist.pet.json"))) manifest = r.ReadToEnd();
            var json = new JavaScriptSerializer();
            var definition = json.Deserialize<Dictionary<string,object>>(manifest);
            definition["id"] = id;
            definition["name"] = name;
            if (!includeAlerts)
            {
                definition.Remove("alertEffects");
                definition.Remove("thoughtBubble");
            }
            if (invalid) definition["entrance"] = "missing.json";
            manifest = json.Serialize(definition);
            using (var w = new StreamWriter(zip.CreateEntry("pet.json").Open())) w.Write(manifest);
            if (includeAlerts)
                using (var output = zip.CreateEntry("ThoughtBubble.json").Open())
                using (var input = AppResources.Open("Characters.archivist.ThoughtBubble.json")) input.CopyTo(output);
            foreach (string resource in new[]{"Archivist.png","PeekEntrance.json","ArchivistAlerts.json","ArchivistNod.json","ArchivistNod-body.png","ArchivistNod-head.png"})
            {
                if (!includeAlerts && resource == "ArchivistAlerts.json") continue;
                using (var output = zip.CreateEntry(resource,CompressionLevel.NoCompression).Open())
                using (var input = AppResources.Open(resource)) input.CopyTo(output);
            }
        }
    }
}
