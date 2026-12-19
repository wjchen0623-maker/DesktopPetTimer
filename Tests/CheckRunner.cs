using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal static partial class CheckRunner
{
    // Pump the UI until the operation under test completes. Never repeat the operation.
    internal static void Until(Func<bool> ready, string failure, int timeoutMs = 2500)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            if (clock.ElapsedMilliseconds >= timeoutMs)
                throw new TimeoutException(failure + " after " + clock.ElapsedMilliseconds + " ms");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            if (!ready()) System.Threading.Thread.Sleep(4);
        }
    }

    // WPF queues the routed Click after OnClick, even for a menu that stays open.
    internal static void ClickMenu(MenuItem item)
    {
        bool delivered = false;
        RoutedEventHandler observe = delegate { delivered = true; };
        item.AddHandler(MenuItem.ClickEvent, observe, true);
        try
        {
            typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(item, null);
            Until(() => delivered, "Menu click not delivered: " + item.Header);
        }
        finally { item.RemoveHandler(MenuItem.ClickEvent, observe); }
    }

    private const uint FailCriticalErrors = 0x0001;
    private const uint NoApplicationErrorBox = 0x0002;

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [STAThread]
    private static int Main(string[] args)
    {
        SetErrorMode(GetErrorMode() | FailCriticalErrors | NoApplicationErrorBox);
        AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
        {
            Console.Error.WriteLine("Unhandled exception on a test thread.");
            WriteException((Exception)e.ExceptionObject);
        };

        try
        {
            if (args.Length > 0 && args[0] == "--isolated-desktop") return CheckDesktop.Run(args);
            if (Console.IsOutputRedirected) Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo entry = CheckType.GetMethod("Main", flags, null, new[] { typeof(string[]) }, null)
                ?? CheckType.GetMethod("Main", flags, null, Type.EmptyTypes, null);
            if (entry == null || (entry.ReturnType != typeof(int) && entry.ReturnType != typeof(void)))
                throw new InvalidOperationException("The test must define a static Main with an optional string[] argument and a void or int return type.");
            object result = entry.Invoke(null, entry.GetParameters().Length == 0 ? null : new object[] { args });
            return result is int ? (int)result : 0;
        }
        catch (TargetInvocationException error)
        {
            WriteException(error.InnerException ?? error);
            return 1;
        }
        catch (Exception error)
        {
            WriteException(error);
            return 1;
        }
    }

    internal static void Wheel(TextBox box, int delta)
    {
        var focus = Keyboard.FocusedElement;
        box.ApplyTemplate();
        var host = (UIElement)box.Template.FindName("PART_ContentHost", box);
        var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        host.RaiseEvent(e);
        if (!e.Handled || Keyboard.FocusedElement != focus)
            throw new InvalidOperationException("Wheel must stay in the hovered field without moving keyboard focus.");
    }

    private static void WriteException(Exception error)
    {
        try
        {
            Console.Error.WriteLine(error.ToString());
        }
        catch (Exception formattingError)
        {
            Console.Error.WriteLine("{0} (0x{1:X8}). Exception formatting failed: {2}",
                error.GetType().FullName, error.HResult, formattingError.GetType().FullName);
            Console.Error.WriteLine(new StackTrace(error, true));
        }
    }
}
