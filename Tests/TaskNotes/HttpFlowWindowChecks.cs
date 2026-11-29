using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaestriniDev.Services;
using MaestriniDev.Windows;

internal static class HttpFlowWindowChecks
{
    public static void Run(string tempRoot, Action<bool, string> check)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            TestApiWindow(tempRoot, check);
            TestFlowWindow(check);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static void TestApiWindow(string tempRoot, Action<bool, string> check)
    {
        using var http = new WindowScope(new ApiWindow(new NativeRequestStore(Path.Combine(tempRoot, "http-smoke.json"))));
        var window = http.Window;
        window.Show();
        var url = Control<TextBox>(window, "UrlBox");
        var query = Control<TextBox>(window, "QueryBox");
        var status = Control<TextBlock>(window, "StatusText");
        var send = Control<Button>(window, "SendButton");

        url.Text = "http://localhost/?q=a+b&q=a%20b#section";
        check(query.Text.Replace("\r\n", "\n", StringComparison.Ordinal) == "q=a+b\nq=a%20b",
            "HTTP WPF displays the encoded query and repeated fields");

        query.Text = "q=invalid value";
        Click(send);
        check(url.Text == "http://localhost/?q=a+b&q=a%20b#section" && status.Text.Contains("%20")
            && !Control<Button>(window, "CancelButton").IsEnabled, "HTTP WPF blocks sending an invalid query draft");

        query.Text = "q=a+b\r\nq=a%20b\r\nflag";
        check(url.Text == "http://localhost/?q=a+b&q=a%20b&flag#section",
            "HTTP WPF applies corrected parameters with Windows line endings");
        http.Close();
        check(http.Closed, "HTTP WPF closes after editing a request");
    }

    private static void TestFlowWindow(Action<bool, string> check)
    {
        ApiTrafficMonitor.Clear();
        try
        {
            using var flow = OpenFlow();
            var window = flow.Window;
            var pause = Control<Button>(window, "PauseButton");
            var requests = Control<DataGrid>(window, "RequestsGrid");
            check(Control<CheckBox>(window, "IncludeExportDetails").IsChecked == false
                && requests.Items.Count == 0, "Flow WPF opens with an empty history and detailed export disabled");

            Click(pause);
            ApiTrafficMonitor.BeginExternal("GET", "http://localhost/flow-smoke", "WPF test", "");
            check(requests.Items.Count == 0 && Control<TextBlock>(window, "CountText").Text.Contains("pausada"),
                "Flow WPF pause freezes the displayed history");
            Click(pause);
            check(requests.Items.Count == 1, "Flow WPF resume displays the request recorded during pause");

            flow.Close();
            check(flow.Closed, "Flow WPF completes its asynchronous close");
            using var reopened = OpenFlow();
            check(Control<DataGrid>(reopened.Window, "RequestsGrid").Items.Count == 1,
                "Reopening Flow WPF shows the existing session history");
        }
        finally { ApiTrafficMonitor.Clear(); }
    }

    private static WindowScope OpenFlow()
    {
        var scope = new WindowScope(new WorkflowsWindow(new SystemNetworkMonitor(() => [], TimeProvider.System)));
        scope.Window.Show();
        // Let Loaded handlers run before asserting on data binding.
        scope.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        return scope;
    }

    private static T Control<T>(Window window, string name) where T : FrameworkElement =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"Could not find WPF control {name}.");

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class WindowScope : IDisposable
    {
        public Window Window { get; }
        public bool Closed { get; private set; }

        public WindowScope(Window window)
        {
            Window = window;
            Window.Closed += (_, _) => Closed = true;
        }

        public void Close()
        {
            if (Closed) return;
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timeout.Tick += (_, _) => frame.Continue = false;
            EventHandler onClosed = (_, _) => frame.Continue = false;
            Window.Closed += onClosed;
            try
            {
                Window.Close();
                if (!Closed)
                {
                    timeout.Start();
                    Dispatcher.PushFrame(frame);
                }
                if (!Closed) throw new TimeoutException("HTTP/Flow WPF window did not close.");
            }
            finally
            {
                timeout.Stop();
                Window.Closed -= onClosed;
            }
        }

        public void Dispose() => Close();
    }
}
