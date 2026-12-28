using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

internal sealed class SpotifySkipContext : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem statusItem;
    private readonly ToolStripMenuItem pauseItem;
    private readonly System.Windows.Forms.Timer timer;
    private bool paused;
    private int scanRunning;
    private bool adWasVisible;
    private DateTime nextRestart = DateTime.MinValue;
    private long skippedCount;
    private string counterFile;
    private bool detectionIsBrowser;
    private IntPtr detectionWindow;

    private static readonly Regex[] AdMarkerPatterns = new Regex[] {
        new Regex(@"^\s*(?:ad|advertisement)(?:\s+\d+\s+(?:of|/)\s+\d+)?\s*$", RegexOptions.IgnoreCase),
        new Regex(@"^\s*(?:реклама|объявление)(?:\s+\d+\s+из\s+\d+)?\s*$", RegexOptions.IgnoreCase)
    };
    private static readonly Regex[] PremiumOfferPatterns = new Regex[] {
        new Regex(@"^\s*(?:try|get|upgrade to|go to|switch to)\s+(?:spotify\s+)?premium(?:\b.*)?$", RegexOptions.IgnoreCase),
        new Regex(@"^\s*(?:купить|перейти на|попробовать|оформить|подключить)\s+(?:spotify\s+)?(?:premium|премиум)(?:\b.*)?$", RegexOptions.IgnoreCase)
    };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
    private delegate bool EnumWindowsCallback(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private const uint WmAppCommand = 0x0319;
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int AppCommandBrowserRefresh = 3;
    private const int AppCommandMediaPlay = 46;
    private const byte VkMediaPlayPause = 0xB3;
    private const uint KeyeventfKeyup = 0x0002;
    private const int VkF5 = 0x74;

    private enum PlaybackResult { Unavailable, AlreadyPlaying, Started }

    public SpotifySkipContext()
    {
        counterFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifySkip", "test-counters.txt");
        LoadCounters();
        statusItem = new ToolStripMenuItem("Статус: ищу Spotify") { Enabled = false };
        pauseItem = new ToolStripMenuItem("Приостановить") { CheckOnClick = true };
        pauseItem.CheckedChanged += delegate {
            paused = pauseItem.Checked;
            pauseItem.Text = paused ? "Продолжить наблюдение" : "Приостановить";
            statusItem.Text = paused ? "Статус: пауза" : "Статус: ищу Spotify";
        };

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Сохранить диагностику окон", null, delegate { SaveWindowDiagnostics(); });
        menu.Items.Add(pauseItem);
        menu.Items.Add("Выход", null, delegate { ExitThread(); });

        tray = new NotifyIcon();
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray.Text = BuildTooltip();
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += delegate { pauseItem.Checked = !pauseItem.Checked; };

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 3000;
        timer.Tick += delegate { StartScan(); };
        timer.Start();
    }

    private void StartScan()
    {
        if (paused || Interlocked.Exchange(ref scanRunning, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try
            {
                string reason = FindAdText();
                if (reason == null) adWasVisible = false;
                else if (!adWasVisible && DateTime.UtcNow >= nextRestart)
                {
                    adWasVisible = true;
                    nextRestart = DateTime.UtcNow.AddSeconds(60);
                    skippedCount++;
                    SaveCounters();
                    RefreshTooltip();
                    RestartSpotify(reason);
                }
            }
            catch { }
            finally { Interlocked.Exchange(ref scanRunning, 0); }
        });
    }

    private void LoadCounters()
    {
        try
        {
            string[] values = File.ReadAllLines(counterFile);
            if (values.Length > 0) Int64.TryParse(values[0], out skippedCount);
            // Upgrade older two-category test counters without losing their total.
            if (values.Length > 1)
            {
                long oldPremiumCount = 0;
                Int64.TryParse(values[1], out oldPremiumCount);
                skippedCount += oldPremiumCount;
            }
        }
        catch { }
    }

    private void SaveCounters()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(counterFile));
            File.WriteAllText(counterFile, skippedCount.ToString());
        }
        catch { }
    }

    private string BuildTooltip()
    {
        string tooltip = "Spotify Skip by Litom | скипов: " + skippedCount;
        if (tooltip.Length > 63) tooltip = tooltip.Substring(0, 63);
        return tooltip;
    }

    private void RefreshTooltip()
    {
        if (tray == null) return;
        ContextMenuStrip menu = tray.ContextMenuStrip;
        if (menu != null && menu.InvokeRequired)
        {
            try { menu.BeginInvoke(new MethodInvoker(delegate { tray.Text = BuildTooltip(); })); }
            catch { }
        }
        else tray.Text = BuildTooltip();
    }

    private string FindAdText()
    {
        detectionIsBrowser = false;
        detectionWindow = IntPtr.Zero;
        AutomationElement root = AutomationElement.RootElement;
        AutomationElementCollection windows = root.FindAll(TreeScope.Children, Condition.TrueCondition);
        for (int i = 0; i < windows.Count; i++)
        {
            AutomationElement window = windows[i];
            int pid;
            string windowName;
            try
            {
                pid = window.Current.ProcessId;
                windowName = window.Current.Name ?? "";
            }
            catch { continue; }
            string processName;
            try
            {
                using (Process process = Process.GetProcessById(pid))
                    processName = process.ProcessName;
            }
            catch { continue; }

            bool isSpotifyProcess = String.Equals(processName, "Spotify", StringComparison.OrdinalIgnoreCase);
            bool isBrowserProcess = IsBrowserProcess(processName);
            if (!isSpotifyProcess && !isBrowserProcess) continue;
            if (!isSpotifyProcess && windowName.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) < 0) continue;

            List<string> labels = new List<string>();
            try
            {
                string title = window.Current.Name;
                if (!String.IsNullOrEmpty(title)) labels.Add(title);
                AutomationElementCollection descendants = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                for (int j = 0; j < descendants.Count; j++)
                {
                    try
                    {
                        string name = descendants[j].Current.Name;
                        if (!String.IsNullOrEmpty(name)) labels.Add(name);
                    }
                    catch { }
                }
            }
            catch (COMException) { continue; }
            bool explicitAdMarker = HasExplicitAdMarker(labels);
            // Do not restart for Premium promos or ad-related copy elsewhere in the app.
            if (!explicitAdMarker) continue;
            bool premiumOffer = false;
            foreach (string label in labels)
            {
                foreach (Regex pattern in PremiumOfferPatterns)
                    if (pattern.IsMatch(label.Trim())) { premiumOffer = true; break; }
                if (premiumOffer) break;
            }
            SetDetectionTarget(isBrowserProcess, window);
            return premiumOffer ? "реклама Premium" : "реклама";
        }
        return null;
    }

    private static bool HasExplicitAdMarker(List<string> labels)
    {
        foreach (string label in labels)
        {
            foreach (Regex pattern in AdMarkerPatterns)
                if (pattern.IsMatch(label.Trim())) return true;
        }
        return false;
    }

    private void SaveWindowDiagnostics()
    {
        ThreadPool.QueueUserWorkItem(delegate {
            try
            {
                StringBuilder report = new StringBuilder();
                report.AppendLine("Spotify Skip window diagnostics");
                report.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                report.AppendLine("This report lists window titles; inspect it before sharing.");
                report.AppendLine();

                int matches = 0;
                EnumWindowsCallback callback = delegate(IntPtr hWnd, IntPtr lParam) {
                    uint rawPid;
                    GetWindowThreadProcessId(hWnd, out rawPid);
                    int pid = unchecked((int)rawPid);
                    string processName = "unknown";
                    try
                    {
                        using (Process process = Process.GetProcessById(pid)) processName = process.ProcessName;
                    }
                    catch { }

                    StringBuilder titleBuffer = new StringBuilder(1024);
                    GetWindowText(hWnd, titleBuffer, titleBuffer.Capacity);
                    string title = titleBuffer.ToString();
                    bool spotifyProcess = String.Equals(processName, "Spotify", StringComparison.OrdinalIgnoreCase);
                    bool spotifyBrowser = IsBrowserProcess(processName) && title.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!spotifyProcess && !spotifyBrowser) return true;

                    StringBuilder classBuffer = new StringBuilder(256);
                    GetClassName(hWnd, classBuffer, classBuffer.Capacity);
                    report.AppendLine("Process: " + processName + " | PID: " + pid);
                    report.AppendLine("Window: 0x" + hWnd.ToInt64().ToString("X") + " | visible=" + IsWindowVisible(hWnd) + " | minimized=" + IsIconic(hWnd));
                    report.AppendLine("Class: " + classBuffer.ToString());
                    report.AppendLine("Title: " + (String.IsNullOrEmpty(title) ? "<empty>" : title));
                    report.AppendLine();
                    matches++;
                    return true;
                };
                EnumWindows(callback, IntPtr.Zero);
                GC.KeepAlive(callback);
                if (matches == 0) report.AppendLine("No Spotify process window or Spotify-titled browser window was found.");

                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifySkip");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "window-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(path, report.ToString(), Encoding.UTF8);
                Notify("Отчёт окон сохранён в папке LocalAppData\\SpotifySkip.");
            }
            catch { Notify("Не удалось сохранить диагностику окон."); }
        });
    }

    private static bool IsBrowserProcess(string processName)
    {
        return String.Equals(processName, "msedge", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "chrome", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "brave", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "firefox", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "opera", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "msedgewebview2", StringComparison.OrdinalIgnoreCase) ||
               String.Equals(processName, "applicationframehost", StringComparison.OrdinalIgnoreCase);
    }

    private void SetDetectionTarget(bool browser, AutomationElement window)
    {
        detectionIsBrowser = browser;
        try { detectionWindow = new IntPtr(window.Current.NativeWindowHandle); }
        catch { detectionWindow = IntPtr.Zero; }
    }

    private void RestartSpotify(string reason)
    {
        try
        {
            tray.BalloonTipTitle = "Spotify Skip";
            tray.BalloonTipText = "Обнаружено: " + reason + ". Обновляю Spotify.";
            tray.ShowBalloonTip(2500);
            if (detectionIsBrowser)
            {
                ReloadBrowserWindow(detectionWindow);
                WaitForPlayback(true, detectionWindow);
                return;
            }
            foreach (Process process in Process.GetProcessesByName("Spotify"))
            {
                try { process.Kill(); process.WaitForExit(5000); }
                catch { }
                finally { process.Dispose(); }
            }
            Thread.Sleep(1500);
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe");
            string programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Spotify", "Spotify.exe");
            string x86 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Spotify", "Spotify.exe");
            string executable = File.Exists(local) ? local : (File.Exists(programFiles) ? programFiles : (File.Exists(x86) ? x86 : null));
            if (executable != null) Process.Start(executable);
            else Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true });
            WaitForPlayback(false, IntPtr.Zero);
        }
        catch
        {
            try { tray.BalloonTipText = "Не удалось перезапустить Spotify. Откройте его вручную."; tray.ShowBalloonTip(3000); }
            catch { }
        }
    }

    private static void ReloadBrowserWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return;
        if (SendAppCommand(hWnd, AppCommandBrowserRefresh)) return;
        // Post refresh keystrokes to this window; do not move the user's cursor or focus.
        PostMessage(hWnd, WmKeyDown, (IntPtr)VkF5, IntPtr.Zero);
        PostMessage(hWnd, WmKeyUp, (IntPtr)VkF5, IntPtr.Zero);
    }

    private void WaitForPlayback(bool browser, IntPtr browserWindow)
    {
        DateTime started = DateTime.UtcNow;
        DateTime deadline = DateTime.UtcNow.AddSeconds(45);
        bool mediaCommandTried = false;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                AutomationElement window = null;
                if (browser && browserWindow != IntPtr.Zero)
                {
                    try { window = AutomationElement.FromHandle(browserWindow); }
                    catch { }
                }
                if (window == null) window = FindSpotifyWindow(browser);
                if (window != null)
                {
                    PlaybackResult state = TryResumePlayback(window);
                    if (state == PlaybackResult.AlreadyPlaying)
                    {
                        Notify("Spotify уже воспроизводит музыку.");
                        return;
                    }
                    if (state == PlaybackResult.Started)
                    {
                        Notify("Нажал Play через интерфейс Spotify.");
                        return;
                    }
                    // Foreground Spotify can receive a direct Play command. In the background,
                    // use the Windows media key so the current media session can resume without focus.
                    if (!mediaCommandTried && DateTime.UtcNow >= started.AddSeconds(8))
                    {
                        mediaCommandTried = true;
                        IntPtr hWnd = new IntPtr(window.Current.NativeWindowHandle);
                        bool spotifyIsForeground = GetForegroundWindow() == hWnd;
                        if (spotifyIsForeground && SendAppCommand(hWnd, AppCommandMediaPlay))
                        {
                            Notify("Play-команда отправлена окну Spotify.");
                            return;
                        }
                        if (!spotifyIsForeground && SendGlobalMediaPlayPause())
                        {
                            Notify("Отправлена системная команда Play/Pause для фонового Spotify.");
                            return;
                        }
                    }
                }
            }
            catch { }
            Thread.Sleep(1000);
        }
        Notify("Не удалось найти кнопку Play или отправить команду Spotify.");
    }

    private AutomationElement FindSpotifyWindow(bool browser)
    {
        AutomationElementCollection windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition);
        for (int i = 0; i < windows.Count; i++)
        {
            AutomationElement window = windows[i];
            try
            {
                int pid = window.Current.ProcessId;
                string name;
                using (Process process = Process.GetProcessById(pid)) name = process.ProcessName;
                bool target = browser ? IsBrowserProcess(name) : String.Equals(name, "Spotify", StringComparison.OrdinalIgnoreCase);
                if (!target) continue;
                if (browser && window.Current.Name.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) < 0) continue;
                return window;
            }
            catch { }
        }
        return null;
    }

    private static PlaybackResult TryResumePlayback(AutomationElement window)
    {
        AutomationElementCollection buttons = window.FindAll(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        AutomationElement playButton = null;
        for (int i = 0; i < buttons.Count; i++)
        {
            try
            {
                string name = buttons[i].Current.Name ?? "";
                if (!buttons[i].Current.IsEnabled || buttons[i].Current.IsOffscreen) continue;
                if (Regex.IsMatch(name, @"^(pause|пауза)", RegexOptions.IgnoreCase)) return PlaybackResult.AlreadyPlaying;
                if (Regex.IsMatch(name, @"^(play|воспроизвести)", RegexOptions.IgnoreCase))
                {
                    playButton = buttons[i];
                    break;
                }
            }
            catch { }
        }
        if (playButton == null) return PlaybackResult.Unavailable;
        try
        {
            ((InvokePattern)playButton.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            return PlaybackResult.Started;
        }
        catch { return PlaybackResult.Unavailable; }
    }

    private void Notify(string message)
    {
        try
        {
            tray.BalloonTipTitle = "Spotify Skip by Litom";
            tray.BalloonTipText = message;
            tray.ShowBalloonTip(3500);
        }
        catch { }
    }

    private static bool SendAppCommand(IntPtr hWnd, int command)
    {
        if (hWnd == IntPtr.Zero) return false;
        IntPtr result;
        IntPtr sent = SendMessageTimeout(hWnd, WmAppCommand, hWnd, (IntPtr)(command << 16), SmtoAbortIfHung, 1500, out result);
        return sent != IntPtr.Zero;
    }

    private static bool SendGlobalMediaPlayPause()
    {
        keybd_event(VkMediaPlayPause, 0, 0, UIntPtr.Zero);
        keybd_event(VkMediaPlayPause, 0, KeyeventfKeyup, UIntPtr.Zero);
        return true;
    }

    protected override void ExitThreadCore()
    {
        timer.Stop();
        tray.Visible = false;
        tray.Dispose();
        timer.Dispose();
        base.ExitThreadCore();
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SpotifySkipContext());
    }
}
