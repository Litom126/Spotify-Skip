using System;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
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

[assembly: System.Reflection.AssemblyProduct("Spotify Skip")]
[assembly: System.Reflection.AssemblyCompany("Litom")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.1.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.1")]

internal sealed class SpotifySkipContext : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem statusItem;
    private readonly System.Windows.Forms.Timer timer;
    private volatile bool paused;
    private volatile bool restartEnabled;
    private volatile bool autoplay;
    private volatile bool preserveVolume;
    private int scanRunning;
    private int consecutiveAttempts;
    private DateTime nextRestart = DateTime.MinValue;
    private long skippedCount;
    private string counterFile;
    private sealed class Detection
    {
        public string Reason;
        public IntPtr Browser;
    }
    private int uiBusy;
    private bool previousCaption;
    private string lastEvent;

    private void LogState(string value)
    {
        if (lastEvent == value) return;
        try
        {
            string folder = Path.GetDirectoryName(counterFile);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "monitor.log");
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + value + Environment.NewLine;
            if (File.Exists(file) && new FileInfo(file).Length > 65536)
                File.WriteAllText(file, line);
            else File.AppendAllText(file, line);
            lastEvent = value;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Detection ScanInterface()
    {
        // A stalled accessibility provider must not block subsequent media checks.
        if (Interlocked.Exchange(ref uiBusy, 1) != 0) return null;
        var task = System.Threading.Tasks.Task.Factory.StartNew<Detection>(delegate {
            try { return FindAdText(); }
            catch { return null; }
            finally { Interlocked.Exchange(ref uiBusy, 0); }
        });
        return task.Wait(1800) ? task.Result : null;
    }

    private static readonly Regex[] AdMarkerPatterns = new Regex[] {
        new Regex(@"^\s*(?:spotify(?:\s*[-–—|:·•]\s*|\s+))?(?:ad|advertisement|ad break|реклама|объявление|оголошення|рекламное объявление|рекламне оголошення)(?:\s+spotify)?(?:[\s:·•,–—-]+\d{1,2}\s*(?:of|из|із|зі|з|/)\s*\d{1,2})?(?:\s*[-–—|:·•]\s*spotify)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
    };
    private static readonly Regex PlayerPromo = new Regex(
        @"^\s*(?:spotify\s*[-–—|:·•]\s*)?(?:слухайте\s+музику\s+без\s+реклами|слушайте\s+музыку\s+без\s+рекламы|listen\s+to\s+music,?\s+(?:ad[-‑ ]free|without\s+ads))(?:\s+(?:с|з|із|with)\s+(?:spotify\s+)?premium)?[.!]?(?:\s*[-–—|:·•]\s*spotify)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // Only use offer titles in Spotify playback metadata, never for sidebar buttons.
    private static readonly Regex PremiumTitle = new Regex(
        @"^\s*(?:(?:try|get|upgrade to|go|switch to|попробуйте|перейдите на|оформите|подключите|спробуйте|перейдіть на|оформіть|підключіть)\s+(?:spotify\s+)?(?:premium|премиум|преміум)|spotify premium|музика\s+без\s+реклами|музыка\s+без\s+рекламы|ad[-‑ ]free\s+music)[.!]?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ShellExecute(IntPtr owner, string verb, string file, string args, string directory, int show);
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int show);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    private const int ShowMinNoActivate = 7;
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
    private const int VkF5 = 0x74;

    private enum PlaybackResult { Unavailable, AlreadyPlaying, Started }

    public SpotifySkipContext()
    {
        counterFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifySkip", "test-counters.txt");
        LoadCounters();
        LoadMixerState();
        statusItem = new ToolStripMenuItem("Статус: ищу Spotify") { Enabled = false };
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Spotify Skip v" + Application.ProductVersion + " by Litom") { Enabled = false });
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        var autoItem = AddSwitch(menu, "Автоматический пропуск рекламы", "skip-off", delegate(bool on) {
            paused = !on;
            statusItem.Text = on ? "Статус: ищу Spotify" : "Статус: пауза";
            RefreshTooltip();
        });
        AddSwitch(menu, "Перезапуск Spotify", "restart-off", delegate(bool on) { restartEnabled = on; });
        AddSwitch(menu, "Автоматическое воспроизведение", "play-off", delegate(bool on) { autoplay = on; });
        AddSwitch(menu, "Сохранять громкость Spotify (эксперимент)", "volume-on", delegate(bool on) { preserveVolume = on; }, false);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Сохранить диагностику окон", null, delegate { SaveWindowDiagnostics(); });
        menu.Items.Add("Выход", null, delegate { ExitThread(); });

        tray = new NotifyIcon();
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray.Text = BuildTooltip();
        tray.ContextMenuStrip = menu;
        IntPtr menuHandle = menu.Handle;
        tray.Visible = true;
        tray.DoubleClick += delegate { autoItem.PerformClick(); };

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 650;
        timer.Tick += delegate { StartScan(); };
        timer.Start();
    }

    private ToolStripMenuItem AddSwitch(ContextMenuStrip menu, string label, string file, Action<bool> apply, bool defaultOn = true)
    {
        string path = Path.Combine(Path.GetDirectoryName(counterFile), file);
        var item = new ToolStripMenuItem(label) { Checked = File.Exists(path) != defaultOn, CheckOnClick = true };
        apply(item.Checked);
        item.Click += delegate {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (item.Checked == defaultOn) File.Delete(path);
                else File.WriteAllText(path, item.Checked ? "on" : "off");
                apply(item.Checked);
            }
            catch
            {
                item.Checked = !item.Checked;
                Notify("Не удалось сохранить настройку.");
            }
        };
        menu.Items.Add(item);
        return item;
    }

    private DateTime nextFullScan;
    private void StartScan()
    {
        if (paused || Interlocked.Exchange(ref scanRunning, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try
            {
                string mode;
                bool caption = HasAdCaption(out mode);
                // Keep frequent checks limited to the native player caption.
                if (!caption && !previousCaption && DateTime.UtcNow < nextFullScan) return;
                nextFullScan = DateTime.UtcNow.AddSeconds(3);
                if (pendingVolume.HasValue && mode == "foreground" &&
                    SyncVolume(pendingVolume, 2000, false, true).HasValue)
                    RestoreMixer();
                Media media = ReadMedia(false);
                bool captionConfirmed = caption && (media.State == "Playing" ||
                    (media.Source == null && previousCaption));
                previousCaption = caption;
                Detection hit = null;
                if (captionConfirmed || (media.Ad && media.State == "Playing" && HasDesktop()))
                    hit = new Detection { Reason = captionConfirmed ? "реклама (заголовок Spotify)" : "реклама (медиасессия Windows)" };
                else if (!ProtectGame())
                {
                    hit = ScanInterface();
                    if (hit != null && hit.Browser == IntPtr.Zero && media.State == "Playing" &&
                        media.Next && media.HasArtist && !caption && !media.Ad) hit = null;
                }
                LogState(mode + " " + media.State + " next=" + media.Next + " caption=" + caption +
                    " mediaAd=" + media.Ad + " uiBusy=" + uiBusy + " detected=" + (hit == null ? "-" : hit.Reason) +
                    " cooldown=" + (DateTime.UtcNow < nextRestart));
                var menu = tray.ContextMenuStrip;
                if (menu.IsHandleCreated && !menu.IsDisposed) menu.BeginInvoke(new MethodInvoker(delegate {
                    if (!paused) statusItem.Text = "Spotify · " + media.State + (hit != null ? " · метка рекламы" : "");
                }));
                if (paused) return;
                if (hit == null && !caption && media.State == "Playing" && media.Next && uiBusy == 0)
                    consecutiveAttempts = 0;
                if (hit != null && DateTime.UtcNow >= nextRestart)
                {
                    if (!restartEnabled || ProtectGame())
                    {
                        if (hit.Browser != IntPtr.Zero) return;
                        nextRestart = DateTime.UtcNow.AddSeconds(45);
                        if (!restartEnabled || media.Next) HandleGameAd();
                        else RestartSpotify(hit, true);
                        return;
                    }
                    consecutiveAttempts++;
                    nextRestart = DateTime.UtcNow.AddSeconds(consecutiveAttempts == 1 ? 45 : 180);
                    RestartSpotify(hit);
                }
            }
            catch (Exception e) { LogState("scan error " + e.GetType().Name); }
            finally { Interlocked.Exchange(ref scanRunning, 0); }
        });
    }

    private sealed class Media
    {
        public Session Source;
        public string State = "нет сессии Spotify";
        public bool Ad;
        public bool WindowAd;
        public bool HasArtist;
        public bool Next;
        public bool CanPlay;
    }

    private static GlobalSystemMediaTransportControlsSessionManager manager;

    private static Media ReadMedia(bool checkCaption = true)
    {
        try { return QueryMedia(checkCaption); }
        catch (Exception e)
        {
            manager = null;
            return new Media { State = e.GetType().Name };
        }
    }

    private static bool Completed(Windows.Foundation.IAsyncInfo op, int timeout)
    {
        var watch = Stopwatch.StartNew();
        while (op.Status == Windows.Foundation.AsyncStatus.Started && watch.ElapsedMilliseconds < timeout)
            Thread.Sleep(20);
        return op.Status == Windows.Foundation.AsyncStatus.Completed;
    }

    private static Media QueryMedia(bool checkCaption)
    {
        var current = manager;
        if (current == null)
        {
            var request = GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (!Completed(request, 1200)) return new Media { State = "таймаут Windows" };
            manager = current = request.GetResults();
        }
        foreach (Session session in current.GetSessions())
        {
            if (!Regex.IsMatch(session.SourceAppUserModelId, @"^(Spotify(?:\.exe)?|SpotifyAB\.SpotifyMusic_[\w]+!Spotify)$", RegexOptions.IgnoreCase)) continue;
            var info = session.GetPlaybackInfo();
            var result = new Media { Source = session, State = info.PlaybackStatus.ToString(),
                Next = info.Controls.IsNextEnabled, CanPlay = info.Controls.IsPlayEnabled };
            // Read the actual player caption even if Chromium no longer exposes its controls.
            if (checkCaption && result.State == "Playing")
            {
                string mode;
                result.WindowAd = HasAdCaption(out mode);
                result.Ad = result.WindowAd;
                if (result.WindowAd) return result;
            }
            var request = session.TryGetMediaPropertiesAsync();
            var p = Completed(request, 900) ? request.GetResults() : null;
            if (p != null)
            {
                result.HasArtist = !String.IsNullOrWhiteSpace(p.Artist);
                result.Ad |= HasExplicitAdMarker(new List<string> { p.Title ?? "", p.Subtitle ?? "" })
                    && (!result.HasArtist || String.Equals(p.Artist, "Spotify", StringComparison.OrdinalIgnoreCase) || !result.Next);
                if (PlayerPromo.IsMatch(p.Title ?? "") || PlayerPromo.IsMatch(p.Subtitle ?? "")) result.Ad = true;
                if (!result.Next && String.Equals(p.Artist, "Spotify", StringComparison.OrdinalIgnoreCase)
                    && PremiumTitle.IsMatch(p.Title ?? "")) result.Ad = true;
            }
            return result;
        }
        return new Media();
    }

    private static bool HasAdCaption(out string mode)
    {
        string state = "no-window";
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("Spotify"))
            using (process) ids.Add(process.Id);
        bool found = false;
        if (ids.Count == 0) { mode = state; return false; }
        EnumWindows(delegate(IntPtr handle, IntPtr unused) {
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            if (!ids.Contains((int)pid)) return true;
            var buffer = new StringBuilder(512);
            GetClassName(handle, buffer, buffer.Capacity);
            if (buffer.ToString() != "Chrome_WidgetWin_1") return true;
            buffer.Clear();
            GetWindowText(handle, buffer, buffer.Capacity);
            string caption = buffer.ToString();
            if (caption.Length == 0) return true;
            state = IsIconic(handle) ? "minimized" : !IsWindowVisible(handle) ? "hidden" :
                GetForegroundWindow() == handle ? "foreground" : "background";
            found = PlayerPromo.IsMatch(caption) || HasExplicitAdMarker(new List<string> { caption });
            return !found;
        }, IntPtr.Zero);
        mode = state;
        return found;
    }

    private static bool HasDesktop()
    {
        var processes = Process.GetProcessesByName("Spotify");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static bool SpotifyPage(string title)
    {
        return Regex.IsMatch(title, @"^(Spotify(?: Free| Premium| Web Player)?(?:\s+[-–—|:].*)?|.+\s+[-–—|]\s+Spotify(?:\s+[-–—].*)?)$", RegexOptions.IgnoreCase);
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
        string tooltip = "Spotify Skip by Litom | v" + Application.ProductVersion +
            (paused ? " | пауза" : "") + " | скипов: " + skippedCount;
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

    private Detection FindAdText()
    {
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
            if (!isSpotifyProcess && !SpotifyPage(windowName)) continue;

            List<string> labels = new List<string>();
            try
            {
                string title = window.Current.Name;
                if (!String.IsNullOrEmpty(title)) labels.Add(title);
                CacheRequest names = new CacheRequest();
                names.Add(AutomationElement.NameProperty);
                names.AutomationElementMode = AutomationElementMode.None;
                AutomationElementCollection descendants;
                using (names.Activate())
                    descendants = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                for (int j = 0; j < descendants.Count; j++)
                {
                    try
                    {
                        string name = descendants[j].Cached.Name;
                        if (!String.IsNullOrEmpty(name)) labels.Add(name);
                    }
                    catch { }
                }
            }
            catch (COMException) { }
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
            if (isBrowserProcess && window.Current.NativeWindowHandle == 0) continue;
            return new Detection {
                Browser = isBrowserProcess ? new IntPtr(window.Current.NativeWindowHandle) : IntPtr.Zero,
                Reason = premiumOffer ? "реклама Premium" : "реклама"
            };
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
                report.AppendLine("Spotify Skip v" + Application.ProductVersion + " window diagnostics");
                report.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                report.AppendLine("This report lists window titles; inspect it before sharing.");
                report.AppendLine();

                Media media = ReadMedia();
                report.AppendLine("Spotify SMTC: " + media.State + " | ad=" + media.Ad + " | captionAd=" + media.WindowAd + " | artist=" + media.HasArtist + " | next=" + media.Next + " | play=" + media.CanPlay);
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
                    bool spotifyBrowser = IsBrowserProcess(processName) && SpotifyPage(title);
                    if (!spotifyProcess && !spotifyBrowser) return true;

                    StringBuilder classBuffer = new StringBuilder(256);
                    GetClassName(hWnd, classBuffer, classBuffer.Capacity);
                    report.AppendLine("Process: " + processName + " | PID: " + pid);
                    report.AppendLine("Window: 0x" + hWnd.ToInt64().ToString("X") + " | visible=" + IsWindowVisible(hWnd) + " | minimized=" + IsIconic(hWnd));
                    report.AppendLine("Foreground: " + (GetForegroundWindow() == hWnd));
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

    // Chromium may replace its initial window or restore it while loading the player.
    private void WatchStartup(IntPtr previous, CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        long lastAction = -200;
        while (!stop.IsCancellationRequested && !paused && watch.ElapsedMilliseconds < 22000)
        {
            try
            {
                IntPtr active = GetForegroundWindow();
                uint pid;
                GetWindowThreadProcessId(active, out pid);
                bool playerActive = false;
                IntPtr player = IntPtr.Zero;
                foreach (Process process in Process.GetProcessesByName("Spotify"))
                {
                    using (process)
                    {
                        if (process.Id == pid) playerActive = true;
                        IntPtr handle = process.Id == pid ? active : process.MainWindowHandle;
                        if (handle == IntPtr.Zero) continue;
                        var name = new StringBuilder(128);
                        GetClassName(handle, name, name.Capacity);
                        if (name.ToString() == "Chrome_WidgetWin_1" && IsWindowVisible(handle) &&
                            !IsIconic(handle) && (player == IntPtr.Zero || handle == active)) player = handle;
                    }
                }
                if (!playerActive && active != IntPtr.Zero) previous = active;
                if (player != IntPtr.Zero && watch.ElapsedMilliseconds - lastAction >= 150)
                {
                    if (stop.IsCancellationRequested || paused) return;
                    lastAction = watch.ElapsedMilliseconds;
                    bool tookFocus = GetForegroundWindow() == player;
                    if (tookFocus && previous != IntPtr.Zero && previous != player)
                        SetForegroundWindow(previous);
                    ShowWindowAsync(player, ShowMinNoActivate);
                    LogState("startup minimize at " + lastAction + "ms foreground=" + tookFocus);
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            Thread.Sleep(60);
        }
    }

    // Spotify exposes its own 0..1 range even when the player is offscreen.
    private static RangeValuePattern PlayerVolume()
    {
        IntPtr handle = IntPtr.Zero;
        var ids = new HashSet<int>();
        foreach (Process process in Process.GetProcessesByName("Spotify"))
        {
            using (process)
            {
                ids.Add(process.Id);
                if (handle == IntPtr.Zero) handle = process.MainWindowHandle;
            }
        }
        if (handle == IntPtr.Zero && ids.Count != 0)
        {
            EnumWindows(delegate(IntPtr candidate, IntPtr unused) {
                uint pid;
                GetWindowThreadProcessId(candidate, out pid);
                if (!ids.Contains((int)pid)) return true;
                var name = new StringBuilder(128);
                GetClassName(candidate, name, name.Capacity);
                if (name.ToString() != "Chrome_WidgetWin_1") return true;
                handle = candidate;
                return false;
            }, IntPtr.Zero);
        }
        if (handle == IntPtr.Zero) return null;
        var player = AutomationElement.FromHandle(handle);
        var sliders = player.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider));
        foreach (AutomationElement slider in sliders)
        {
            if (!Regex.IsMatch(slider.Current.Name ?? "",
                @"громкост|гучніст|гучност|\bvolume\b", RegexOptions.IgnoreCase)) continue;
            object pattern;
            if (!slider.TryGetCurrentPattern(RangeValuePattern.Pattern, out pattern)) continue;
            var range = (RangeValuePattern)pattern;
            var info = range.Current;
            if (info.Minimum == 0 && info.Maximum == 1 && !info.IsReadOnly) return range;
        }
        return null;
    }

    private double? SyncVolume(double? target, int timeout, bool background = false, bool ceilingOnly = false)
    {
        var clock = Stopwatch.StartNew();
        var task = System.Threading.Tasks.Task.Factory.StartNew<double?>(delegate {
            while (!paused && clock.ElapsedMilliseconds < timeout)
            {
                try
                {
                    var range = PlayerVolume();
                    if (range != null)
                    {
                        double value = range.Current.Value;
                        if (!target.HasValue && value >= 0 && value <= 1) return value;
                        if (target.HasValue && !paused && clock.ElapsedMilliseconds < timeout)
                        {
                            if (ceilingOnly && value >= 0 && value <= target.Value + 0.001) return value;
                            if (background)
                            {
                                string mode;
                                HasAdCaption(out mode);
                                if (mode == "foreground")
                                {
                                    Thread.Sleep(150);
                                    continue;
                                }
                            }
                            if (paused || clock.ElapsedMilliseconds >= timeout) return null;
                            if (Math.Abs(value - target.Value) > 0.001) range.SetValue(target.Value);
                            Thread.Sleep(350);
                            var check = PlayerVolume();
                            if (check != null && Math.Abs(check.Current.Value - target.Value) <= 0.001)
                                return target;
                        }
                    }
                }
                catch (Exception) { /* Player controls are recreated during startup. */ }
                Thread.Sleep(120);
            }
            return null;
        });
        return task.Wait(timeout + 400) ? task.Result : null;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out WindowRect rect);
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }

    private bool ProtectGame()
    {
        IntPtr active = GetForegroundWindow();
        uint pid;
        GetWindowThreadProcessId(active, out pid);
        if (pid == 0) return true;
        try
        {
            using (var app = Process.GetProcessById((int)pid))
            {
                if (app.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) return false;
                if (app.ProcessName.Equals("cs2", StringComparison.OrdinalIgnoreCase)) return true;
                // A game overlay can briefly own the foreground window.
                var games = Process.GetProcessesByName("cs2");
                foreach (var game in games) game.Dispose();
                if (games.Length > 0) return true;
            }
            var bounds = Screen.FromHandle(active).Bounds;
            WindowRect r;
            return !GetWindowRect(active, out r) || (r.Left <= bounds.Left && r.Top <= bounds.Top &&
                r.Right >= bounds.Right && r.Bottom >= bounds.Bottom);
        }
        catch { return true; }
    }

    // No window messages, UI interaction or volume changes while a game is active.
    private void HandleGameAd()
    {
        var current = ReadMedia();
        if (paused || current.Source == null || !current.Ad || current.State != "Playing") return;
        if (!current.Next)
        {
            LogState("game mode: skip unavailable; player untouched");
            return;
        }
        var request = current.Source.TrySkipNextAsync();
        bool accepted = Completed(request, 1200) && request.GetResults();
        LogState("game mode: session next accepted=" + accepted);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Devices { void EnumAudioEndpoints(int flow, int state, out Outputs devices); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Outputs { void GetCount(out int count); void Item(int index, out Output device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Output { void Activate(ref Guid iid, int context, IntPtr args, out Sessions manager); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Sessions { void Control(); void Volume(); void GetSessionEnumerator(out Channels channels); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Channels { void GetCount(out int count); void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ChannelInfo
    {
        void State(out int state); void Name(); void SetName(); void Icon(); void SetIcon();
        void Group(); void SetGroup(); void Register(); void Unregister();
        void Identifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void Instance(); void ProcessId(out int pid);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ChannelVolume { void SetMasterVolume(float level, ref Guid context); void GetMasterVolume(out float level); }

    // Access only Spotify's per-app mixer channels, including non-default headphones.
    private static bool VisitMixer(Func<string, ChannelVolume, float, bool> visit)
    {
        bool found = false;
        var ids = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("Spotify")) using (p) ids.Add(p.Id);
        if (ids.Count == 0) return false;
        var devices = (Devices)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        Outputs outputs;
        devices.EnumAudioEndpoints(0, 1, out outputs);
        int count;
        outputs.GetCount(out count);
        for (int i = 0; i < count; i++)
        {
            try
            {
                Output output;
                outputs.Item(i, out output);
                Guid iid = typeof(Sessions).GUID;
                Sessions manager;
                output.Activate(ref iid, 23, IntPtr.Zero, out manager);
                Channels channels;
                manager.GetSessionEnumerator(out channels);
                int size;
                channels.GetCount(out size);
                for (int j = 0; j < size; j++)
                {
                    object session;
                    channels.GetSession(j, out session);
                    try
                    {
                        var info = (ChannelInfo)session;
                        int pid, state;
                        info.ProcessId(out pid);
                        if (!ids.Contains(pid)) continue;
                        info.State(out state);
                        if (state == 2) continue;
                        string id;
                        info.Identifier(out id);
                        float level;
                        var volume = (ChannelVolume)session;
                        volume.GetMasterVolume(out level);
                        found |= visit(id, volume, level);
                    }
                    finally { Marshal.ReleaseComObject(session); }
                }
            }
            catch (COMException) { }
        }
        return found;
    }

    private readonly Dictionary<string, float> originals = new Dictionary<string, float>();
    private readonly Dictionary<string, float> limits = new Dictionary<string, float>();
    private double? pendingVolume;
    private string MixerFile { get { return Path.Combine(Path.GetDirectoryName(counterFile), "mixer.dat"); } }

    private void LoadMixerState()
    {
        if (!File.Exists(MixerFile)) return;
        try
        {
            using (var input = new BinaryReader(File.OpenRead(MixerFile)))
            {
                double target = input.ReadDouble();
                if (!(target >= 0 && target <= 1)) return;
                while (input.BaseStream.Position < input.BaseStream.Length)
                {
                    string id = input.ReadString();
                    float original = input.ReadSingle(), cap = input.ReadSingle();
                    if (!(original >= cap && cap >= 0 && original <= 1)) throw new InvalidDataException();
                    originals[id] = original;
                    limits[id] = cap;
                }
                pendingVolume = target;
            }
        }
        catch { originals.Clear(); limits.Clear(); }
    }

    private void SaveMixerState()
    {
        if (limits.Count == 0) { File.Delete(MixerFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(counterFile));
        using (var output = new BinaryWriter(File.Create(MixerFile + ".tmp")))
        {
            output.Write(pendingVolume.Value);
            foreach (var pair in limits)
            {
                output.Write(pair.Key);
                output.Write(originals[pair.Key]);
                output.Write(pair.Value);
            }
        }
        if (File.Exists(MixerFile)) File.Replace(MixerFile + ".tmp", MixerFile, null);
        else File.Move(MixerFile + ".tmp", MixerFile);
    }

    private bool LimitSpotify(double target)
    {
        return VisitMixer(delegate(string id, ChannelVolume channel, float level) {
            if (!originals.ContainsKey(id)) originals[id] = level;
            float cap = Math.Min(level, originals[id] * (float)target);
            if (level > cap + 0.0001f)
            {
                Guid context = Guid.Empty;
                limits[id] = cap;
                SaveMixerState();
                channel.SetMasterVolume(cap, ref context);
                channel.GetMasterVolume(out level);
            }
            return level <= cap + 0.001f;
        });
    }

    private void RestoreMixer()
    {
        VisitMixer(delegate(string id, ChannelVolume channel, float level) {
            if (limits.ContainsKey(id) && Math.Abs(level - limits[id]) < 0.001f)
            {
                Guid context = Guid.Empty;
                channel.SetMasterVolume(originals[id], ref context);
            }
            limits.Remove(id);
            return true;
        });
        SaveMixerState();
        if (limits.Count == 0) { originals.Clear(); pendingVolume = null; }
    }

    private void RestartSpotify(Detection hit, bool gaming = false)
    {
        var startup = new CancellationTokenSource();
        try
        {
            double? volume = null;
            bool volumeUnknown = false;
            if (!gaming && ProtectGame()) return;
            if (hit.Browser == IntPtr.Zero && preserveVolume)
            {
                volume = pendingVolume ?? SyncVolume(null, 1800);
                if (paused) return;
                if (!volume.HasValue)
                {
                    volumeUnknown = true;
                    LogState("volume unavailable; continuing without adjustment");
                }
                else if (volume.Value >= 1.0)
                {
                    LogState("volume 100%; adjustment skipped");
                    volume = null;
                }
                else LogState("volume saved " + volume.Value.ToString("P0"));
            }
            if (paused || !restartEnabled || (!gaming && ProtectGame())) return;
            if (gaming && volume.HasValue)
            {
                if (!VisitMixer(delegate(string id, ChannelVolume channel, float level) {
                    if (!originals.ContainsKey(id)) originals[id] = level;
                    return true;
                })) LogState("no previous mixer channel; use player volume if necessary");
            }
            skippedCount++;
            SaveCounters();
            RefreshTooltip();
            LogState("restart requested " + hit.Reason);
            Notify("Обнаружено: " + hit.Reason + ". Обновляю Spotify.");
            if (hit.Browser != IntPtr.Zero)
            {
                ReloadBrowserWindow(hit.Browser);
                WaitForPlayback(true, hit.Browser);
                return;
            }
            uint activePid;
            IntPtr previous = GetForegroundWindow();
            GetWindowThreadProcessId(previous, out activePid);
            bool background = true;
            bool store = false;
            foreach (Process process in Process.GetProcessesByName("Spotify"))
            {
                try { store |= process.MainModule.FileName.IndexOf(@"\WindowsApps\SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase) >= 0; }
                catch { }
                try { if (process.Id == activePid) background = false; process.Kill(); process.WaitForExit(5000); }
                catch { }
                finally { process.Dispose(); }
            }
            Thread.Sleep(1500);
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe");
            string programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Spotify", "Spotify.exe");
            string x86 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Spotify", "Spotify.exe");
            string executable = File.Exists(local) ? local : (File.Exists(programFiles) ? programFiles : (File.Exists(x86) ? x86 : null));
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\Spotify.exe");
            if (background)
            {
                if (store || executable == null) executable = File.Exists(alias) ? alias : null;
                var stop = startup.Token;
                ThreadPool.QueueUserWorkItem(delegate { WatchStartup(previous, stop); });
                long result = executable == null ? 0 :
                    ShellExecute(IntPtr.Zero, "open", executable, "--minimized", null, ShowMinNoActivate).ToInt64();
                if (result <= 32)
                {
                    LogState("background launch via protocol");
                    if (ShellExecute(IntPtr.Zero, "open", "spotify:", null, null, ShowMinNoActivate).ToInt64() <= 32)
                        throw new InvalidOperationException("Spotify launch failed");
                }
                else LogState("background launch requested");
            }
            else
            {
                Process.Start(new ProcessStartInfo(executable ?? "spotify:") { UseShellExecute = true });
                LogState("foreground launch requested");
            }
            if (volumeUnknown && autoplay)
            {
                Notify("Spotify перезапущен. Проверь громкость перед Play.");
                return;
            }
            if (gaming && volume.HasValue)
            {
                pendingVolume = volume;
                var wait = Stopwatch.StartNew();
                bool limited = false;
                while (!paused && wait.ElapsedMilliseconds < 12000)
                {
                    if (LimitSpotify(volume.Value)) { limited = true; break; }
                    // A paused player can have a media session but no mixer channel until Play.
                    if (wait.ElapsedMilliseconds >= 1500 && ReadMedia(false).State == "Paused") break;
                    Thread.Sleep(250);
                }
                if (paused) return;
                if (!limited)
                {
                    LogState("mixer unavailable; checking Spotify slider");
                    var safe = SyncVolume(volume, 9000, true, true);
                    if (!safe.HasValue)
                    {
                        LogState("slider unavailable; Play withheld");
                        if (!paused) Notify("Не удалось проверить громкость Spotify. Проверь уровень перед Play.");
                        return;
                    }
                    LogState("game slider confirmed " + safe.Value.ToString("P0"));
                    if (limits.Count == 0) { pendingVolume = null; originals.Clear(); }
                    WaitForPlayback(false, IntPtr.Zero, safe, true);
                }
                else
                {
                    LogState("game mixer guard " + volume.Value.ToString("P0"));
                    var actual = SyncVolume(null, 1500);
                    if (actual.HasValue && actual.Value <= volume.Value + 0.001) RestoreMixer();
                    WaitForPlayback(false, IntPtr.Zero, null, true, true);
                }
                return;
            }
            if (volume.HasValue)
            {
                if (!SyncVolume(volume, 15000, background).HasValue)
                {
                    LogState("volume restore unconfirmed; Play withheld");
                    if (!paused) Notify("Не удалось вернуть громкость. Проверь ползунок Spotify перед Play.");
                    return;
                }
                LogState("volume restored " + volume.Value.ToString("P0"));
            }
            WaitForPlayback(false, IntPtr.Zero, volume, background);
            if (background) Thread.Sleep(800);
        }
        catch (Exception e)
        {
            LogState("restart error " + e.GetType().Name);
            try { tray.BalloonTipText = "Не удалось перезапустить Spotify. Откройте его вручную."; tray.ShowBalloonTip(3000); }
            catch { }
        }
        finally { startup.Cancel(); startup.Dispose(); }
    }

    private static void ReloadBrowserWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return;
        if (SendAppCommand(hWnd, AppCommandBrowserRefresh)) return;
        // Post refresh keystrokes to this window; do not move the user's cursor or focus.
        PostMessage(hWnd, WmKeyDown, (IntPtr)VkF5, IntPtr.Zero);
        PostMessage(hWnd, WmKeyUp, (IntPtr)VkF5, IntPtr.Zero);
    }

    private void WaitForPlayback(bool browser, IntPtr browserWindow, double? volume = null, bool background = false, bool mixerReady = false)
    {
        if (!autoplay || paused) return;
        DateTime deadline = DateTime.UtcNow.AddSeconds(40);
        bool sent = false;
        bool invoked = false;
        if (!volume.HasValue && !mixerReady) Thread.Sleep(2500);
        while (autoplay && !paused && DateTime.UtcNow < deadline)
        {
            try
            {
                Media media = browser ? new Media() : ReadMedia();
                // Startup can reset the slider after the first successful write.
                // Respect any quieter level selected while the player was loading.
                if (volume.HasValue && !sent && !invoked &&
                    (!background || media.Source != null || DateTime.UtcNow >= deadline.AddSeconds(-35)))
                {
                    var confirmed = SyncVolume(volume, 2200, background, true);
                    if (!confirmed.HasValue)
                    {
                        LogState("volume recheck failed; Play withheld");
                        if (!paused) Notify("Не удалось проверить громкость перед Play.");
                        return;
                    }
                    volume = confirmed;
                    if (paused) return;
                }
                if (!autoplay || paused) return;
                if (media.Source != null)
                {
                    if (media.State == "Playing")
                    {
                        if (!media.Ad)
                        {
                            string mode;
                            HasAdCaption(out mode);
                            LogState("playback confirmed " + mode);
                            Notify("Windows подтверждает воспроизведение в Spotify.");
                            return;
                        }
                        continue;
                    }
                    if (!sent && media.CanPlay && (media.State == "Paused" || media.State == "Stopped"))
                    {
                        var play = media.Source.TryPlayAsync();
                        sent = Completed(play, 1500) && play.GetResults();
                        LogState("Spotify Play accepted=" + sent);
                        if (sent) continue;
                    }
                }
                // Avoid invoking UI controls in the background: the provider can activate its window.
                if (background)
                {
                    if (!sent && media.Source == null && DateTime.UtcNow >= deadline.AddSeconds(-35))
                    {
                        var player = FindSpotifyWindow(false);
                        if (player != null) sent = SendAppCommand(new IntPtr(player.Current.NativeWindowHandle), AppCommandMediaPlay);
                    }
                    continue;
                }
                AutomationElement window = browser ? AutomationElement.FromHandle(browserWindow) : FindSpotifyWindow(false);
                if (window == null || (browser && !SpotifyPage(window.Current.Name))) continue;
                PlaybackResult state = TryResumePlayback(window, !invoked && !sent);
                if (state == PlaybackResult.AlreadyPlaying && media.Source == null)
                {
                    Notify("В плеере появилась кнопка «Пауза».");
                    return;
                }
                if (state == PlaybackResult.Started) invoked = true;
                if (!sent && !invoked && !browser && media.Source == null)
                    sent = SendAppCommand(new IntPtr(window.Current.NativeWindowHandle), AppCommandMediaPlay);
            }
            catch { }
            finally { Thread.Sleep(1000); }
        }
        LogState("playback unconfirmed sent=" + (sent || invoked));
        if (autoplay && !paused) Notify(sent || invoked ? "Play отправлен, воспроизведение не подтверждено." : "Не удалось подтвердить запуск Spotify.");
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
                if (browser && !SpotifyPage(window.Current.Name)) continue;
                return window;
            }
            catch { }
        }
        return null;
    }

    private static PlaybackResult TryResumePlayback(AutomationElement window, bool allowPlay)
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
                if (!buttons[i].Current.IsEnabled) continue;
                if (Regex.IsMatch(name, @"^(pause|пауза)(?:\s*\(.*\))?$", RegexOptions.IgnoreCase)) return PlaybackResult.AlreadyPlaying;
                if (Regex.IsMatch(name, @"^(play|воспроизвести|продолжить)(?:\s*\(.*\))?$", RegexOptions.IgnoreCase))
                {
                    playButton = buttons[i];
                }
            }
            catch { }
        }
        if (!allowPlay || playButton == null) return PlaybackResult.Unavailable;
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
