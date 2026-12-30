using System;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyProduct("Spotify Skip")]
[assembly: System.Reflection.AssemblyCompany("Litom")]
[assembly: System.Reflection.AssemblyVersion("1.2.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.3.0")]
#if RELEASE_BUILD
[assembly: System.Reflection.AssemblyInformationalVersion("1.2.3")]
#else
[assembly: System.Reflection.AssemblyInformationalVersion("1.2.3 Test")]
#endif

internal sealed class TrayMenu : ContextMenuStrip
{
    private string visibleText;
    private Rectangle numberArea;
    internal string ShortCount;
    internal long ExactCount;

    internal bool DrawCount(Graphics g, ToolStripItem item, int left, int right, Color ink)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        const string prefix = "Скипов: ";
        int start = left + TextRenderer.MeasureText(g, prefix, item.Font, Size.Empty, flags).Width;
        int end = left + TextRenderer.MeasureText(g, prefix + ShortCount, item.Font, Size.Empty, flags).Width;
        numberArea = new Rectangle(item.Bounds.X + start, item.Bounds.Y, end - start, item.Height);
        if (visibleText == null || ExactCount < 1000000) return false;

        int split = item.Text.IndexOf("  ·  ", StringComparison.Ordinal);
        if (split < 0) return false;
        string suffix = item.Text.Substring(split);
        visibleText = FullCount();
        string line = prefix + visibleText + suffix;
        if (TextRenderer.MeasureText(g, line, item.Font, Size.Empty, flags).Width > right - left)
        {
            line = visibleText + suffix;
            start = left;
        }
        TextRenderer.DrawText(g, line, item.Font, new Rectangle(left, 0, right-left, item.Height),
            ink, flags | TextFormatFlags.EndEllipsis);
        int width = TextRenderer.MeasureText(g, visibleText, item.Font, Size.Empty, flags).Width;
        numberArea = new Rectangle(item.Bounds.X + start, item.Bounds.Y, width, item.Height);
        return true;
    }

    private string FullCount()
    {
        return ExactCount.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
    }

    private void HideCount()
    {
        if (visibleText == null) return;
        visibleText = null;
        Invalidate(new Rectangle(0, numberArea.Top, Width, numberArea.Height));
    }

    internal void TrackCount(Point point)
    {
        if (!Visible || ExactCount < 1000000 || !numberArea.Contains(point)) { HideCount(); return; }
        if (visibleText != null) return;
        visibleText = FullCount();
        Invalidate(new Rectangle(0, numberArea.Top, Width, numberArea.Height));
    }

    // The read-only status item is disabled, so track the pointer on its parent menu.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x0200 && Visible) TrackCount(new Point(m.LParam.ToInt32()));
        else if (m.Msg == 0x02A3) HideCount();
    }

    protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
    {
        HideCount();
        base.OnClosed(e);
    }

}

internal sealed class TrayRenderer : ToolStripRenderer
{
    internal static readonly Color Surface = Color.FromArgb(31, 32, 35);
    private readonly Icon icon;
    private readonly ToolStripItem title, status, exit;
    private readonly float scale;
    private int Px(int n) { return (int)Math.Round(n * scale); }

    public TrayRenderer(ContextMenuStrip menu, Icon appIcon)
    {
        icon = appIcon;
        title = menu.Items[0];
        status = menu.Items[1];
        exit = menu.Items[menu.Items.Count - 1];
        menu.Font = new Font("Segoe UI", 10f);
        scale = menu.Font.Height / 19f;
        title.Font = new Font(menu.Font, FontStyle.Bold);
        status.Font = new Font(menu.Font.FontFamily, 9f);
        Font mainFont = menu.Font, bold = title.Font, small = status.Font;
        menu.Disposed += delegate { bold.Dispose(); small.Dispose(); mainFont.Dispose(); };
        menu.ShowImageMargin = menu.ShowCheckMargin = false;
        menu.BackColor = Surface;
        // Reserve the widest normal status before the menu opens, so it never jumps during playback.
        int width = Math.Max(Px(340), TextRenderer.MeasureText(
            "Скипов: 999,99 квадрлн  ·  Мониторинг отключён", status.Font).Width + Px(74));
        foreach (ToolStripItem item in menu.Items)
        {
            if (item is ToolStripSeparator) continue;
            int v = Px(item == title || item == status ? 2 : 8);
            item.Padding = new Padding(0, v, Px(90), v);
            width = Math.Max(width, TextRenderer.MeasureText(item.Text, item.Font).Width + Px(((ToolStripMenuItem)item).CheckOnClick ? 85 : 64));
        }
        menu.SizeChanged += delegate {
            if (menu.Width < Px(28) || menu.Height < Px(28)) return;
            using (var path = Shape(new Rectangle(0, 0, menu.Width, menu.Height), Px(14)))
                menu.Region = new Region(path);
        };
        title.Margin = new Padding(0, Px(8), 0, 0);
        exit.Margin = new Padding(0, 0, 0, Px(6));
        menu.MinimumSize = new Size(width, 0);
    }

    internal static GraphicsPath Shape(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.Clear(Surface);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using (var pen = new Pen(Color.FromArgb(63, 64, 69)))
            e.Graphics.DrawLine(pen, Px(14), y, e.Item.Width - Px(14), y);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = (ToolStripMenuItem)e.Item;
        var g = e.Graphics;
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = Math.Min(item.Width, e.ToolStrip.ClientSize.Width), h = item.Height;
        bool header = item == title || item == status;
        bool hot = item.Enabled && item.Selected;
        if (hot)
        {
            using (var path = Shape(new Rectangle(Px(7), 1, w - Px(14), h - 2), Px(7)))
            using (var fill = new SolidBrush(item == exit ? Color.FromArgb(153, 45, 54) : Color.FromArgb(55, 57, 63)))
                g.FillPath(fill, path);
        }
        if (item == title)
            g.DrawIcon(icon, new Rectangle(Px(17), (h - Px(20)) / 2, Px(20), Px(20)));
        if (item.CheckOnClick && item.Checked)
        {
            int x = w - Px(28), y = h / 2;
            using (var pen = new Pen(Color.FromArgb(112, 201, 255), 1.55f * scale))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] { new Point(x - Px(6), y), new Point(x - Px(2), y + Px(4)),
                    new Point(x + Px(6), y - Px(4)) });
            }
        }
        g.Restore(saved);
        int left = Px(header ? 46 : 19);

        Color ink = item == title || hot ? Color.White :
            item == status ? Color.FromArgb(177, 182, 192) :
            !item.Enabled ? Color.FromArgb(140, 144, 154) :
            item == exit ? Color.FromArgb(255, 131, 138) : Color.FromArgb(236, 237, 240);
        if (item == status && ((TrayMenu)e.ToolStrip).DrawCount(g, item, left, w - Px(16), ink)) return;
        TextRenderer.DrawText(g, item.Text, item.Font,
            new Rectangle(left, 0, w - left - Px(item.CheckOnClick ? 59 : 16), h), ink,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}

internal sealed class UpdatePrompt : Form
{
    private readonly Font body = new Font("Segoe UI", 10f);
    private readonly Font heading = new Font("Segoe UI", 14f, FontStyle.Bold);
    private readonly Font brand = new Font("Segoe UI", 10f, FontStyle.Bold);
    private readonly float scale;
    private int Px(int n) { return (int)Math.Round(n * scale); }

    internal UpdatePrompt(Icon appIcon, string current, string latest)
    {
        Font = body;
        scale = body.Height / 18f;
        Text = "Обновление Spotify Skip";
        Icon = appIcon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Px(400), Px(235));
        BackColor = TrayRenderer.Surface;
        ForeColor = Color.White;
        DoubleBuffered = true;
        using (var shape = TrayRenderer.Shape(ClientRectangle, Px(15))) Region = new Region(shape);
        AddText("Spotify Skip", brand, Color.White, 56, 15, 24);
        AddText("Доступно обновление", heading, Color.White, 22, 66, 33);
        AddText("Версия " + current + "   →   " + latest.TrimStart('v'), body, Color.FromArgb(112,201,255), 23, 101, 24);
        AddText("После установки Spotify Skip перезапустится.", body, Color.FromArgb(197,201,211), 23, 132, 28);
        var later = ActionButton("Позже", 144, 96, false);
        ActionButton("Обновить", 250, 128, true);
        CancelButton = later;
        ActiveControl = later;
    }

    private void AddText(string text, Font font, Color color, int x, int y, int h)
    {
        Controls.Add(new Label { Text = text, Font = font, ForeColor = color, UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(Px(x), Px(y), Px(384-x), Px(h)) });
    }

    private Button ActionButton(string text, int x, int w, bool primary)
    {
        var button = new Button {
            Text = text, Font = primary ? brand : body, FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(112,201,255) : Color.FromArgb(55,57,63),
            ForeColor = primary ? Color.FromArgb(16,30,44) : Color.White,
            DialogResult = primary ? DialogResult.Yes : DialogResult.Cancel,
            Bounds = new Rectangle(Px(x), Px(177), Px(w), Px(36))
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(148,216,255) : Color.FromArgb(72,74,82);
        using (var shape = TrayRenderer.Shape(button.ClientRectangle, Px(8))) button.Region = new Region(shape);
        Controls.Add(button);
        return button;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Icon != null) e.Graphics.DrawIcon(Icon, new Rectangle(Px(23), Px(15), Px(24), Px(24)));
        using (var line = new Pen(Color.FromArgb(63,64,69)))
            e.Graphics.DrawLine(line, Px(20), Px(54), Width-Px(20), Px(54));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { heading.Dispose(); brand.Dispose(); body.Dispose(); }
    }
}

internal static class StableUpdate
{
    internal const string Repo = "https://github.com/Litom126/Spotify-Skip";
    private const string Api = "https://api.github.com/repos/Litom126/Spotify-Skip/releases/latest";
    private const string PublicKey = "<RSAKeyValue><Modulus>zZCDG6sLgY/XMjvGbtttBi0a01y9KYI4ojkapLf+De68/opbGijQU/i6lMJIFdkTSB9g1C1BkTXCzLGWotlEpNPI4761NSAIWNIoCr3RBwfWlT1yA6ItW4uoSpJzqOXMA33nOlt/dEw4XtdMnlwrYFYDK5IzlhHxnfv5d4TdljdffHp65fggKpKWGTDPntUZmnAGrr+RBVRH99+TknpNSCyw9hmVhn6q9FjTCULzxu0Ww7m9/lznsci8tmAju4nANMajZPHHGuuATiiQJggT6WRFCBK+CVKD7RkOi5HQonhmfWlEu5hfP+RK7oXXz3TM7OKbmZsmIqTGK6Pw4CUqXvy3Ozmk2m8dJ9weNGZsSJT3R1366nlXLxjxXV6SSoCBTbA4DS+ya6Kyr+xhRmcqWF2WjFrWTLBnZtDX9YCqnwnawToCCjr63+qC5byceai6gp7Z/jS4Z3OnFYbHZqjl1PxawDyzMb1ZS2RSenr7e+WcF0Zxc5CGukMbzK9pzHXp</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
    internal sealed class Asset { public string name {get;set;} public string digest {get;set;} }
    internal sealed class Release
    {
        public string tag_name {get;set;}
        public bool? draft {get;set;}
        public bool? prerelease {get;set;}
        public Asset[] assets {get;set;}
    }

    internal static Version ParseVersion(string tag)
    {
        Version v;
        if (!Regex.IsMatch(tag ?? "", @"\Av?[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") ||
            !Version.TryParse(tag.TrimStart('v'), out v)) throw new InvalidDataException("Некорректная версия.");
        return new Version(v.Major, v.Minor, v.Build, Math.Max(0, v.Revision));
    }

    private static byte[] Get(string url, int limit)
    {
        for (int redirects = 0; redirects < 5; redirects++)
        {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || !uri.IsDefaultPort ||
                !(uri.Host == "api.github.com" || uri.Host == "github.com" ||
                  uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Неожиданный адрес загрузки.");
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(uri);
            req.AllowAutoRedirect = false;
            req.UserAgent = "SpotifySkip/" + Application.ProductVersion.Split(' ')[0];
            req.Timeout = req.ReadWriteTimeout = 15000;
            using (var response = (System.Net.HttpWebResponse)req.GetResponse())
            {
                if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                {
                    url = new Uri(uri, response.Headers["Location"]).AbsoluteUri;
                    continue;
                }
                if ((int)response.StatusCode != 200 || response.ContentLength > limit) throw new InvalidDataException();
                using (var input = response.GetResponseStream())
                using (var data = new MemoryStream())
                {
                    byte[] buffer = new byte[16384];
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (data.Length + n > limit) throw new InvalidDataException();
                        data.Write(buffer, 0, n);
                    }
                    return data.ToArray();
                }
            }
        }
        throw new InvalidDataException();
    }

    internal static Release Latest()
    {
        System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
        var r = new System.Web.Script.Serialization.JavaScriptSerializer()
            .Deserialize<Release>(Encoding.UTF8.GetString(Get(Api, 1024 * 1024)));
        if (r == null || r.draft != false || r.prerelease != false || r.assets == null)
            throw new InvalidDataException("Ожидался стабильный релиз.");
        ParseVersion(r.tag_name);
        return r;
    }

    internal static void Verify(byte[] data, byte[] signature, string digest)
    {
        byte[] hash;
        using (var sha = System.Security.Cryptography.SHA256.Create()) hash = sha.ComputeHash(data);
        if (!String.Equals("sha256:" + BitConverter.ToString(hash).Replace("-", ""), digest,
            StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Не совпала контрольная сумма SHA-256.");
        using (var rsa = new System.Security.Cryptography.RSACryptoServiceProvider())
        {
            rsa.PersistKeyInCsp = false;
            rsa.FromXmlString(PublicKey);
            if (!rsa.VerifyHash(hash, "SHA256", signature)) throw new InvalidDataException("Подпись Litom не подтверждена.");
        }
    }

    internal static byte[] Download(Release r)
    {
        var exe = Array.Find(r.assets, a => a.name == "SpotifySkip.exe");
        if (exe == null || !Array.Exists(r.assets, a => a.name == "SpotifySkip.exe.sig"))
            throw new InvalidDataException("В релизе нет EXE или подписи обновления.");
        string url = Repo + "/releases/download/" + r.tag_name + "/SpotifySkip.exe";
        var data = Get(url, 16 * 1024 * 1024);
        Verify(data, Get(url + ".sig", 4096), exe.digest);
        return data;
    }

    internal static void Install(byte[] data, Version version)
    {
        string target = Application.ExecutablePath;
        if (version <= ParseVersion(Application.ProductVersion)) throw new InvalidDataException("Версия устарела.");
        string prefix = target + "." + Guid.NewGuid().ToString("N");
        string temp = prefix + ".new", backup = prefix + ".bak";
        using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            f.Write(data, 0, data.Length);
        try
        {
            if (ParseVersion(FileVersionInfo.GetVersionInfo(temp).ProductVersion) != version)
                throw new InvalidDataException("Версия файла не совпадает с релизом.");
            File.Move(target, backup);
            try
            {
                File.Move(temp, target);
                try
                {
                    using (var p = Process.Start(new ProcessStartInfo(target) {
                        WorkingDirectory = Path.GetDirectoryName(target), UseShellExecute = false }))
                        if (p == null || p.WaitForExit(1500)) throw new IOException("Не удалось запустить обновление.");
                }
                catch { File.Move(target, temp); throw; }
            }
            catch { File.Move(backup, target); throw; }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal static class AppLinks
{
#if RELEASE_BUILD
    private const string Name = "Spotify Skip";
#else
    private const string Name = "Spotify Skip Test";
#endif

    internal static string Location(Environment.SpecialFolder folder)
    {
        string dir = Environment.GetFolderPath(folder);
        if (String.IsNullOrEmpty(dir)) throw new DirectoryNotFoundException();
        return Path.Combine(dir, Name + ".lnk");
    }

    // Do not repoint or remove a shortcut belonging to another copy.
    internal static bool Matches(string path)
    {
        if (!File.Exists(path)) return false;
        return Access(path, false);
    }

    private static bool Access(string path, bool save)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = null;
        try
        {
            link = shell.CreateShortcut(path);
            if (save)
            {
                link.TargetPath = Application.ExecutablePath;
                link.WorkingDirectory = Application.StartupPath;
                link.Arguments = "";
                link.IconLocation = Application.ExecutablePath + ",0";
                link.Description = Name + " by Litom";
                link.Save();
            }
            return String.Equals((string)link.TargetPath, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                && String.IsNullOrEmpty((string)link.Arguments);
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject((object)link);
            Marshal.FinalReleaseComObject((object)shell);
        }
    }

    internal static void Set(string path, bool enabled)
    {
        if (File.Exists(path) && !Matches(path))
            throw new IOException("Одноимённый ярлык ведёт к другой программе или версии. Он оставлен без изменений.");
        if (enabled)
        {
            Access(path, true);
            if (!Matches(path)) throw new IOException("Не удалось проверить ярлык.");
        }
        else if (File.Exists(path)) File.Delete(path);
    }
}

internal sealed class PersonalAdLabels
{
    internal readonly string FileName;
    private volatile HashSet<string> labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    internal PersonalAdLabels(string folder)
    {
        FileName = Path.Combine(folder, "ad-labels.txt");
        try { labels = Read(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static string Clean(string text)
    {
        if (String.IsNullOrWhiteSpace(text) || text.Length > 512) return "";
        try { return Regex.Replace(text.Normalize(), @"\s+", " ").Trim(); }
        catch (ArgumentException) { return ""; }
    }

    internal static bool Valid(string text)
    {
        return text.Length >= 2 && text.Length <= 180 && Regex.IsMatch(text, @"\p{L}") &&
            !Regex.IsMatch(text, @"^(?:не определено|spotify(?: free| premium)?|premium|unknown|null)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private HashSet<string> Read()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(FileName))
            foreach (string line in File.ReadLines(FileName, Encoding.UTF8))
            {
                string value = Clean(line);
                if (Valid(value)) result.Add(value);
            }
        return result;
    }

    internal bool Add(string text)
    {
        string value = Clean(text);
        if (!Valid(value)) return false;
        lock (this)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            var copy = Read();
            if (!copy.Add(value)) { labels = copy; return false; }
            using (var file = new FileStream(FileName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                bool separate = false;
                if (file.Length > 0)
                {
                    file.Seek(-1, SeekOrigin.End);
                    separate = file.ReadByte() != '\n';
                }
                using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                {
                    if (separate) writer.WriteLine();
                    writer.WriteLine(value);
                }
            }
            labels = copy;
            return true;
        }
    }

    internal static string Pick(string title, string subtitle, string caption, bool hasTrackArtist, bool next)
    {
        if (hasTrackArtist && next) return null;
        foreach (string raw in new[] { title, subtitle, caption })
        {
            string value = Clean(raw);
            if (Valid(value)) return value;
        }
        return null;
    }

    internal bool Matches(string title, string subtitle, string caption, bool hasTrackArtist, bool next)
    {
        var snapshot = labels;
        if (snapshot.Count == 0 || (hasTrackArtist && next)) return false;
        return snapshot.Contains(Clean(title)) || snapshot.Contains(Clean(subtitle)) ||
            snapshot.Contains(Clean(caption));
    }
}

internal sealed class SpotifySkipContext : ApplicationContext
{
    private static readonly PersonalAdLabels personal = new PersonalAdLabels(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpotifySkip"));
    private ToolStripMenuItem updateItem;
    private bool daily, updating;
    private DateTime nextCheck;
    private string CheckFile { get { return Path.Combine(Path.GetDirectoryName(counterFile), "last-release-check"); } }

    private void CheckUpdates(bool automatic)
    {
        if (updating) return;
        updating = true;
        updateItem.Enabled = false;
        updateItem.Text = "Проверяем обновления…";
        nextCheck = DateTime.UtcNow.AddDays(1);
        ScheduleMaintenance();
        var ui = tray.ContextMenuStrip;
        ThreadPool.QueueUserWorkItem(delegate {
            StableUpdate.Release release = null;
            try {
                release = StableUpdate.Latest();
                Directory.CreateDirectory(Path.GetDirectoryName(counterFile));
                File.WriteAllText(CheckFile, "");
            } catch { }
            try { ui.BeginInvoke(new MethodInvoker(delegate {
                if (release == null)
                {
                    FinishUpdate(automatic ? null : "Не удалось проверить обновления. Проверьте соединение с GitHub.");
                    return;
                }
                var version = StableUpdate.ParseVersion(release.tag_name);
                bool newer = version > StableUpdate.ParseVersion(Application.ProductVersion.Split(' ')[0]);
                string summary = "На GitHub — " + release.tag_name + ". Установлена " + Application.ProductVersion + ".";
                if (automatic || !newer)
                {
                    FinishUpdate(automatic && !newer ? null : summary);
                    return;
                }
#if RELEASE_BUILD
                DialogResult choice;
                if (SystemInformation.HighContrast)
                    choice = MessageBox.Show(summary + "\n\nСкачать обновление и перезапустить Spotify Skip?",
                        "Обновление Spotify Skip", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);
                else
                    using (var prompt = new UpdatePrompt(tray.Icon, Application.ProductVersion, release.tag_name))
                        choice = prompt.ShowDialog();
                if (choice != DialogResult.Yes) { FinishUpdate(null); return; }
                updateItem.Text = "Загрузка обновления…";
                ThreadPool.QueueUserWorkItem(delegate {
                    byte[] bytes = null;
                    string error = "Загрузка или проверка обновления не удалась.";
                    try { bytes = StableUpdate.Download(release); }
                    catch (InvalidDataException e) { error = e.Message; }
                    catch { }
                    try { ui.BeginInvoke(new MethodInvoker(delegate {
                        if (bytes == null) { FinishUpdate(error); return; }
                        InstallWhenIdle(bytes, version);
                    })); } catch (InvalidOperationException) { }
                });
#else
                FinishUpdate(summary + " Тестовая сборка обновляется отдельно.");
#endif
            })); } catch (InvalidOperationException) { }
        });
    }

    private void InstallWhenIdle(byte[] bytes, Version version)
    {
        timer.Stop();
        var wait = new System.Windows.Forms.Timer { Interval = 100 };
        int ticks = 0;
        wait.Tick += delegate {
            if (!tray.Visible) { wait.Dispose(); return; }
            if (scanRunning != 0 && ++ticks < 300) return;
            wait.Dispose();
            try {
                if (scanRunning != 0) throw new IOException("Spotify занят. Повторите попытку позже.");
                StableUpdate.Install(bytes, version);
            }
            catch (Exception ex) {
                timer.Enabled = !paused;
                FinishUpdate("Установка не удалась. " + ex.Message);
                return;
            }
            ExitThread();
        };
        wait.Start();
    }

    private void FinishUpdate(string message)
    {
        updating = false;
        ScheduleMaintenance();
        updateItem.Text = "Проверить обновления";
        updateItem.Enabled = true;
        if (message != null) Notify(message);
    }

    private void MarkMissedAd()
    {
        string mode, caption;
        HasAdCaption(out mode, out caption);
        var ui = tray.ContextMenuStrip;
        ThreadPool.QueueUserWorkItem(delegate {
            string note;
            try {
                var media = ReadMedia(false);
                string label = media.State == "Playing" || media.State == "Paused"
                    ? PersonalAdLabels.Pick(media.Title, media.Subtitle, caption, media.HasTrackArtist, media.Next)
                    : null;
                if (label == null) note = "Рекламная метка не найдена. Отметьте рекламу, пока она звучит.";
                else note = (personal.Add(label) ? "Метка сохранена: " : "Метка уже есть: ") + label;
            }
            catch { note = "Не удалось сохранить рекламную метку."; }
            try { ui.BeginInvoke(new MethodInvoker(delegate { Notify(note); })); }
            catch (InvalidOperationException) { }
        });
    }

    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem statusItem;
    private string playerStatus = "Ищу Spotify";

    private static string MenuCount(long count)
    {
        if (count < 1000000) return count.ToString();
        string[] units = { "млн", "млрд", "трлн", "квадрлн", "квинтлн" };
        decimal value = count / 1000000m;
        int index = 0;
        while (value >= 1000m && index < units.Length - 1) { value /= 1000m; index++; }
        return (Math.Truncate(value * 100m) / 100m).ToString("0.##",
            System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " " + units[index];
    }

    private void ShowStatus(string state)
    {
        playerStatus = state;
        var menu = (TrayMenu)statusItem.Owner;
        menu.ExactCount = Interlocked.Read(ref skippedCount);
        menu.ShortCount = MenuCount(menu.ExactCount);
        statusItem.Text = "Скипов: " + menu.ShortCount + "  ·  " + state;
    }
    private readonly System.Windows.Forms.Timer timer;
    private readonly System.Windows.Forms.Timer maintenance = new System.Windows.Forms.Timer();

    // Neither a daily release check nor a test deadline needs the Spotify polling loop.
    private void ScheduleMaintenance()
    {
        maintenance.Stop();
        DateTime due = daily && !updating ? nextCheck : DateTime.MaxValue;
        if (test.Active && test.EndUtc < due) due = test.EndUtc;
        if (due == DateTime.MaxValue) return;
        maintenance.Interval = (int)Math.Max(100, Math.Min(86400000, (due - DateTime.UtcNow).TotalMilliseconds));
        maintenance.Start();
    }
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
    private readonly AdTest test = new AdTest();
    private ToolStripMenuItem testMenu = null, visualMenu = null;
    private volatile VisualRun visual;
    private string reportFolder;

    private void ToggleTest(bool pictures = false, DateTime? until = null)
    {
        if (test.Active) {
            bool replace = pictures && visual == null;
            EndTest(replace ? "switch" : "manual");
            if (!replace) return;
        }
        try
        {
            test.Start(reportFolder, DateTime.UtcNow, until);
            ScheduleMaintenance();
            testMenu.Text = "Остановить тест (до " + test.EndUtc.ToLocalTime().ToString("HH:mm") + ")";
            if (pictures) {
                var run = new VisualRun();
                run.Folder = Path.Combine(reportFolder, Path.GetFileNameWithoutExtension(test.ReportPath));
                visual = run;
                visualMenu.Text = "Остановить визуальный тест";
                test.Event("visual start: Spotify window only");
                ThreadPool.QueueUserWorkItem(delegate { VisualLoop(run); });
            }
            RefreshTooltip();
            Notify((pictures ? "Визуальный тест" : "Текстовый тест") + " до " + test.EndUtc.ToLocalTime().ToString("HH:mm") + ". Данные остаются на компьютере.");
        }
        catch (Exception e) { Notify("Не удалось начать тест: " + e.Message); }
    }

    private void EndTest(string reason)
    {
        var run = visual;
        visual = null;
        if (run != null) {
            run.Stop.Set();
            test.Event("visual end frames=" + run.Frames + " images=" + run.Images);
        }
        visualMenu.Text = "Визуальный тест Spotify на 2 часа";
        test.Stop(reason);
        if (reason != "exit") ScheduleMaintenance();
        testMenu.Text = "Начать тест на 2 часа";
        RefreshTooltip();
        if (reason != "exit" && reason != "switch") Notify(test.Failed ? "Ошибка записи отчёта. Проверьте папку тестов." : "Тест завершён. Отчёт доступен в папке тестов.");
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr handle, IntPtr dc, uint flags);

    private sealed class VisualRun
    {
        public readonly ManualResetEvent Stop = new ManualResetEvent(false);
        public string Folder;
        public int Frames, Images, Mark;
        public long Bytes, SignalTime;
        public volatile string Signal = "none";
    }

    // Never copy the desktop. If Spotify cannot render its own window, skip the frame.
    private static Bitmap PlayerFrame()
    {
        IntPtr chosen = IntPtr.Zero;
        uint pid = 0;
        int width = 0, height = 0;
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            WindowRect rect;
            if (!GetWindowRect(h, out rect)) return true;
            int w = rect.Right - rect.Left, b = rect.Bottom - rect.Top;
            if (w < 320 || b < 180 || (long)w*b > 17000000 || w*b <= width*height) return true;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() != "Chrome_WidgetWin_1") return true;
            uint id;
            GetWindowThreadProcessId(h, out id);
            try {
                using (var proc = Process.GetProcessById((int)id))
                    if (!String.Equals(proc.ProcessName, "Spotify", StringComparison.OrdinalIgnoreCase)) return true;
            } catch { return true; }
            chosen = h; pid = id; width = w; height = b;
            return true;
        }, IntPtr.Zero);
        if (chosen == IntPtr.Zero) return null;
        uint current;
        using (var raw = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
            using (var g = Graphics.FromImage(raw)) {
                IntPtr dc = g.GetHdc();
                try {
                    GetWindowThreadProcessId(chosen, out current);
                    if (current != pid || !PrintWindow(chosen, dc, 2)) return null;
                    GetWindowThreadProcessId(chosen, out current);
                    if (current != pid) return null;
                } finally { g.ReleaseHdc(dc); }
            }
            double scale = Math.Min(1.0, 1600.0 / Math.Max(width, height));
            var frame = new Bitmap((int)(width*scale), (int)(height*scale), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(frame)) g.DrawImage(raw, 0, 0, frame.Width, frame.Height);
            return frame;
        }
    }

    private static string Recognize(Bitmap frame, Windows.Media.Ocr.OcrEngine engine)
    {
        var rect = new Rectangle(0, 0, frame.Width, frame.Height);
        var data = frame.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        byte[] pixels;
        try {
            pixels = new byte[data.Stride * frame.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        } finally { frame.UnlockBits(data); }
        using (var writer = new Windows.Storage.Streams.DataWriter()) {
            writer.WriteBytes(pixels);
            using (var bitmap = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                writer.DetachBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, frame.Width, frame.Height,
                Windows.Graphics.Imaging.BitmapAlphaMode.Ignore)) {
                var op = engine.RecognizeAsync(bitmap);
                if (!Completed(op, 3500)) { op.Cancel(); throw new TimeoutException(); }
                var result = op.GetResults();
                if (result.Lines.Count == 0) return "empty";
                string hint = "none";
                foreach (var line in result.Lines) {
                    string s = line.Text;
                    if (Regex.IsMatch(s, @"\b(реклама|объявление|оголошення|advertisement|ad break|ad\s+\d+\s*(of|/))\b", RegexOptions.IgnoreCase))
                        return "ad-label";
                    if (Regex.IsMatch(s, @"без\s+реклам[ыи]|ad[- ]free|without ads", RegexOptions.IgnoreCase))
                        hint = "ad-free";
                    if (hint == "none" && Regex.IsMatch(s, @"\b(premium|премиум|преміум)\b", RegexOptions.IgnoreCase)
                        && line.Words.Count > 0 && line.Words[0].BoundingRect.Y > frame.Height * 0.12)
                        hint = "premium";
                }
                return hint;
            }
        }
    }

    private bool Running(VisualRun run)
    {
        return visual == run && test.Active && !test.Failed && DateTime.UtcNow < test.EndUtc;
    }

    private void VisualLoop(VisualRun run)
    {
        try {
            var lang = new Windows.Globalization.Language("ru-RU");
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(lang) ??
                Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new InvalidOperationException("OCR unavailable");
            string last = "", saved = "";
            DateTime nextSave = DateTime.MinValue, heartbeat = DateTime.MinValue;
            int missing = 0;
            while (Running(run)) {
                var clock = Stopwatch.StartNew();
                using (var frame = PlayerFrame()) {
                    if (!Running(run)) return;
                    string hint = frame == null ? "unavailable" : Recognize(frame, engine);
                    if (!Running(run)) return;
                    bool readable = hint != "unavailable" && hint != "empty";
                    if (readable) { run.Frames++; missing = 0; }
                    else if (++missing == 6) {
                        tray.ContextMenuStrip.BeginInvoke(new MethodInvoker(delegate {
                            if (Running(run)) Notify("Не видно текста Spotify. Откройте окно плеера. Текстовый тест продолжается.");
                        }));
                    }
                    var now = DateTime.UtcNow;
                    string detector = now.Ticks - Interlocked.Read(ref run.SignalTime) < TimeSpan.FromSeconds(5).Ticks ? run.Signal : "unknown";
                    bool manual = readable && Interlocked.Exchange(ref run.Mark, 0) != 0;
                    string state = "ocr=" + hint + " detector=" + detector;
                    if (state != last || now >= heartbeat) {
                        test.Event(state + " frames=" + run.Frames);
                        last = state; heartbeat = now.AddMinutes(1);
                    }
                    bool suspect = hint != "none" || detector == "detected" || detector == "next-disabled";
                    if (readable && (manual || (suspect && (now >= nextSave || saved != hint))) && run.Images < 120 && run.Bytes < 48*1024*1024) {
                        Directory.CreateDirectory(run.Folder);
                        string file = DateTime.Now.ToString("HHmmss-fff") + "-" + (manual ? "manual" : hint) + ".jpg";
                        using (var stream = new MemoryStream()) {
                            frame.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg);
                            if (!Running(run)) return;
                            File.WriteAllBytes(Path.Combine(run.Folder, file), stream.ToArray());
                            run.Bytes += stream.Length;
                        }
                        run.Images++;
                        test.Event("snapshot=" + file + " " + state);
                        saved = hint; nextSave = now.AddSeconds(hint == "premium" ? 90 : 15);
                        if (run.Images >= 120 || run.Bytes >= 48*1024*1024) test.Event("snapshot limit reached");
                    }
                }
                if (run.Stop.WaitOne(Math.Max(100, 2000 - (int)clock.ElapsedMilliseconds))) break;
            }
        } catch (Exception e) {
            if (!Running(run)) return;
            test.Event("visual error " + e.GetType().Name);
            try { tray.ContextMenuStrip.BeginInvoke(new MethodInvoker(delegate {
                if (visual != run) return;
                visual = null;
                visualMenu.Text = "Визуальный тест Spotify на 2 часа";
                RefreshTooltip();
                Notify("Ошибка распознавания окна Spotify. Продолжается только текстовый тест.");
            })); } catch (InvalidOperationException) { }
        }
    }

    private void LogState(string value)
    {
        if (test.Active && !value.Contains(" detected=")) test.Event(value);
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
        statusItem = new ToolStripMenuItem() { Enabled = false };
        TrayMenu menu = new TrayMenu();
        menu.Items.Add(new ToolStripMenuItem("Spotify Skip v" + Application.ProductVersion + " by Litom") { Enabled = false });
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        var autoItem = AddSwitch(menu, "Автоматический пропуск рекламы", "skip-off", delegate(bool on) {
            paused = !on;
            test.Event(on ? "monitor on" : "monitor paused");
            if (timer != null) timer.Enabled = on;
            ShowStatus(on ? "Ищу Spotify" : "Мониторинг отключён");
            RefreshTooltip();
        });
        AddSwitch(menu, "Перезапуск Spotify", "restart-off", delegate(bool on) { restartEnabled = on; });
        AddSwitch(menu, "Автоматическое воспроизведение", "play-off", delegate(bool on) { autoplay = on; });
        AddSwitch(menu, "Сохранять громкость Spotify", "volume-on", delegate(bool on) { preserveVolume = on; }, false);
        reportFolder = Path.Combine(Path.GetDirectoryName(counterFile), "AdTests");
        menu.Items.Add(new ToolStripSeparator());
#if !RELEASE_BUILD
        testMenu = new ToolStripMenuItem("Начать тест на 2 часа", null, delegate { ToggleTest(); });
        menu.Items.Add(testMenu);
        visualMenu = new ToolStripMenuItem("Визуальный тест Spotify на 2 часа", null, delegate { ToggleTest(true); });
        menu.Items.Add(visualMenu);
#endif
        var markMenu = new ToolStripMenuItem("Отметить пропущенную рекламу", null, delegate {
            if (test.Active)
            {
                var run = visual;
                if (run != null) Interlocked.Exchange(ref run.Mark, 1);
                test.Event("manual mark: possible missed ad");
            }
            MarkMissedAd();
        });
        menu.Items.Add(markMenu);
#if !RELEASE_BUILD
        menu.Items.Add("Открыть папку тестов", null, delegate {
            try { Directory.CreateDirectory(reportFolder); Process.Start("explorer.exe", "\"" + reportFolder + "\""); }
            catch { Notify("Не удалось открыть папку тестов."); }
        });
#endif
        menu.Items.Add("Сохранить диагностику окон", null, delegate { SaveWindowDiagnostics(); });
        menu.Items.Add(new ToolStripSeparator());
        updateItem = new ToolStripMenuItem("Проверить обновления", null, delegate { CheckUpdates(false); });
        menu.Items.Add(updateItem);
        nextCheck = File.GetLastWriteTimeUtc(CheckFile).AddDays(1);
        AddSwitch(menu, "Проверять обновления раз в сутки", "daily-updates", delegate(bool on) {
            daily = on;
            if (timer != null) ScheduleMaintenance();
        }, false);
        menu.Items.Add("Создать ярлык на рабочем столе", null, delegate {
            try {
                AppLinks.Set(AppLinks.Location(Environment.SpecialFolder.DesktopDirectory), true);
                Notify("Ярлык Spotify Skip на рабочем столе готов.");
            }
            catch (Exception ex) { Notify("Не удалось создать ярлык. " + ex.Message); }
        });
        var startup = new ToolStripMenuItem("Запускать при входе в Windows") { CheckOnClick = true };
        menu.Items.Add(startup);
        startup.Click += delegate {
            try {
                AppLinks.Set(AppLinks.Location(Environment.SpecialFolder.Startup), startup.Checked);
            }
            catch (Exception ex) {
                startup.Checked = !startup.Checked;
                Notify("Автозапуск не изменён. " + ex.Message);
            }
        };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, delegate { ExitThread(); });

        bool switchClicked = false;
        menu.Opening += delegate {
            switchClicked = false;
            ShowStatus(playerStatus);
            try { startup.Checked = AppLinks.Matches(AppLinks.Location(Environment.SpecialFolder.Startup)); }
            catch { startup.Checked = false; }
        };
        menu.ItemClicked += delegate(object sender, ToolStripItemClickedEventArgs e) {
            var option = e.ClickedItem as ToolStripMenuItem;
            switchClicked = option != null && option.CheckOnClick;
        };
        menu.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e) {
            if (switchClicked && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                e.Cancel = true;
            switchClicked = false;
        };

        tray = new NotifyIcon();
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        if (!SystemInformation.HighContrast) menu.Renderer = new TrayRenderer(menu, tray.Icon);
        tray.Text = BuildTooltip();
        tray.ContextMenuStrip = menu;
        IntPtr menuHandle = menu.Handle;
        tray.Visible = true;
        tray.DoubleClick += delegate { autoItem.PerformClick(); };

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 650;
        timer.Tick += delegate {
            if (test.Active && test.Failed) EndTest("timeout");
            StartScan();
        };
        timer.Enabled = !paused;
        maintenance.Tick += delegate {
            if (test.Active && (test.Failed || DateTime.UtcNow >= test.EndUtc)) EndTest("timeout");
            if (daily && DateTime.UtcNow >= nextCheck) CheckUpdates(true);
            ScheduleMaintenance();
        };
        ScheduleMaintenance();
#if !RELEASE_BUILD
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "--test") >= 0) ToggleTest();
        foreach (string arg in Environment.GetCommandLineArgs()) {
            long ticks;
            if (!test.Active && arg.StartsWith("--until=") && Int64.TryParse(arg.Substring(8), out ticks)
                && ticks > DateTime.UtcNow.Ticks && ticks <= DateTime.UtcNow.AddHours(2).Ticks)
                ToggleTest(false, new DateTime(ticks, DateTimeKind.Utc));
        }
#endif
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
                string windowTitle;
                bool caption = HasAdCaption(out mode, out windowTitle);
                // Keep frequent checks limited to the native player caption.
                if (!caption && !previousCaption && DateTime.UtcNow < nextFullScan) return;
                nextFullScan = DateTime.UtcNow.AddSeconds(3);

                if (pendingVolume.HasValue && mode == "foreground" && PlayerIsActive())
                {
                    // Finish a pending adjustment only when the user is back in Spotify.
                    if (SyncVolume(pendingVolume, 2000, false, true).HasValue)
                        RestoreMixer();
                }
                Media media = ReadMedia(false, false, windowTitle);
                if (pendingVolume.HasValue && media.State == "Playing" && !media.Ad && !caption)
                    ReleaseVerifiedMixerLimit();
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
                var run = visual;
                if (run != null) {
                    run.Signal = hit != null ? "detected" : media.State == "Playing" && !media.Next ? "next-disabled" : "none";
                    Interlocked.Exchange(ref run.SignalTime, DateTime.UtcNow.Ticks);
                }
                if (test.Active)
                    test.Sample(mode, media.State, media.Next, media.HasArtist, caption, media.Ad,
                        hit == null ? null : hit.Reason, DateTime.UtcNow < nextRestart,
                        windowTitle, media.Title, media.Subtitle);
                LogState(mode + " " + media.State + " next=" + media.Next + " caption=" + caption +
                    " mediaAd=" + media.Ad + " uiBusy=" + uiBusy + " detected=" + (hit == null ? "-" : hit.Reason) +
                    " cooldown=" + (DateTime.UtcNow < nextRestart));
                var menu = tray.ContextMenuStrip;
                if (menu.IsHandleCreated && !menu.IsDisposed) menu.BeginInvoke(new MethodInvoker(delegate {
                    if (!paused) ShowStatus(hit != null ? "Реклама" :
                        media.State == "Playing" ? "Играет" : media.State == "Paused" ? "Плеер на паузе" :
                        media.State == "Stopped" ? "Остановлено" : media.State);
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
        public bool HasArtist, HasTrackArtist;
        public bool Next;
        public bool CanPlay;
        public string Title, Subtitle;
    }

    private static GlobalSystemMediaTransportControlsSessionManager manager;

    // Events only wake the restart worker. Never play, touch UI, or wait inside a callback.
    private sealed class StartupSignal : IDisposable
    {
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private GlobalSystemMediaTransportControlsSessionManager source;
        private Session player;

        private void Wake()
        {
            try { changed.Set(); } catch (ObjectDisposedException) { }
        }
        private void Sessions(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) { Wake(); }
        private void Playback(Session sender, PlaybackInfoChangedEventArgs args) { Wake(); }
        public bool Wait(int ms) { return changed.WaitOne(ms); }
        public void Observe(Session current)
        {
            if (!Object.ReferenceEquals(source, manager))
            {
                try { if (source != null) source.SessionsChanged -= Sessions; } catch { }
                source = manager;
                try { if (source != null) source.SessionsChanged += Sessions; } catch { source = null; }
            }
            if (Object.ReferenceEquals(current, player)) return;
            try { if (player != null) player.PlaybackInfoChanged -= Playback; } catch { }
            player = current;
            try { if (player != null) player.PlaybackInfoChanged += Playback; } catch { player = null; }
        }
        public void Dispose()
        {
            try { if (player != null) player.PlaybackInfoChanged -= Playback; } catch { }
            try { if (source != null) source.SessionsChanged -= Sessions; } catch { }
            changed.Dispose();
        }
    }

    private static Media ReadMedia(bool checkCaption = true, bool startupStatus = false, string caption = null)
    {
        try { return QueryMedia(checkCaption, startupStatus, caption); }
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

    private static Media QueryMedia(bool checkCaption, bool startupStatus, string caption)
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
            // Track metadata can take up to 900 ms. It isn't needed to test readiness.
            if (startupStatus && result.State != "Playing") return result;
            // Read the actual player caption even if Chromium no longer exposes its controls.
            if (checkCaption && result.State == "Playing")
            {
                string mode;
                result.WindowAd = HasAdCaption(out mode, out caption);
                result.Ad = result.WindowAd;
                if (result.WindowAd) return result;
            }
            var request = session.TryGetMediaPropertiesAsync();
            var p = Completed(request, 900) ? request.GetResults() : null;
            if (p != null)
            {
                result.HasArtist = !String.IsNullOrWhiteSpace(p.Artist);
                result.HasTrackArtist = result.HasArtist && !String.Equals(p.Artist, "Spotify", StringComparison.OrdinalIgnoreCase);
                result.Title = p.Title;
                result.Subtitle = p.Subtitle;
                result.Ad |= HasExplicitAdMarker(new List<string> { p.Title ?? "", p.Subtitle ?? "" })
                    && (!result.HasArtist || String.Equals(p.Artist, "Spotify", StringComparison.OrdinalIgnoreCase) || !result.Next);
                if (PlayerPromo.IsMatch(p.Title ?? "") || PlayerPromo.IsMatch(p.Subtitle ?? "")) result.Ad = true;
                if (!result.Next && String.Equals(p.Artist, "Spotify", StringComparison.OrdinalIgnoreCase)
                    && PremiumTitle.IsMatch(p.Title ?? "")) result.Ad = true;
            }
            result.Ad |= personal.Matches(result.Title, result.Subtitle, caption,
                result.HasTrackArtist, result.Next);
            return result;
        }
        return new Media();
    }

    private static bool HasAdCaption(out string mode)
    {
        string ignored;
        return HasAdCaption(out mode, out ignored);
    }

    private static bool HasAdCaption(out string mode, out string title)
    {
        title = null;
        string activeTitle = null;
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
            activeTitle = caption;
            state = IsIconic(handle) ? "minimized" : !IsWindowVisible(handle) ? "hidden" :
                GetForegroundWindow() == handle ? "foreground" : "background";
            found = PlayerPromo.IsMatch(caption) || HasExplicitAdMarker(new List<string> { caption });
            return !found;
        }, IntPtr.Zero);
        mode = state;
        title = activeTitle;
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
        string stats = " | Скипов: " + Interlocked.Read(ref skippedCount);
        string extra = (paused ? " | Мониторинг отключён" : "") + (visual != null ? " | OCR" : test.Active ? " | тест" : "");
        string full = "Spotify Skip by Litom" + stats + " | v" + Application.ProductVersion + extra;
        if (full.Length <= 63) return full;
        string compact = "Spotify Skip" + stats + extra;
        return compact.Length <= 63 ? compact : "Spotify Skip" + stats + (paused ? " | Выкл." : "");
    }

    private void RefreshTooltip()
    {
        if (tray == null) return;
        ContextMenuStrip menu = tray.ContextMenuStrip;
        if (menu != null && menu.InvokeRequired)
        {
            try { menu.BeginInvoke(new MethodInvoker(RefreshTooltip)); }
            catch { }
        }
        else { ShowStatus(playerStatus); tray.Text = BuildTooltip(); }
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
    private void WatchStartup(IntPtr previous, CancellationToken stop, bool avoidFocus)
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
                    if (!avoidFocus && tookFocus && previous != IntPtr.Zero && previous != player)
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
    private static bool PlayerIsActive(IntPtr expected = default(IntPtr))
    {
        IntPtr active = GetForegroundWindow();
        if (active == IntPtr.Zero || (expected != IntPtr.Zero && expected != active) || IsIconic(active)) return false;
        uint id;
        GetWindowThreadProcessId(active, out id);
        try {
            using (var process = Process.GetProcessById((int)id))
                return process.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
    }

    private static RangeValuePattern PlayerVolume(out IntPtr window)
    {
        window = IntPtr.Zero;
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
        window = handle;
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
                    IntPtr owner;
                    var range = PlayerVolume(out owner);
                    if (range != null)
                    {
                        double value = range.Current.Value;
                        if (!target.HasValue && value >= 0 && value <= 1) return value;
                        if (target.HasValue && !paused && clock.ElapsedMilliseconds < timeout)
                        {
                            if (ceilingOnly && value >= 0 && value <= target.Value + 0.001) return value;
                            // Background UIA writes can activate a Chromium window.
                            if (background || (!preserveVolume && !pendingVolume.HasValue)) return null;
                            if (!PlayerIsActive(owner)) { Thread.Sleep(150); continue; }
                            if (paused || clock.ElapsedMilliseconds >= timeout) return null;
                            if (Math.Abs(value - target.Value) > 0.001) range.SetValue(target.Value);
                            Thread.Sleep(350);
                            var check = PlayerVolume(out owner);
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
        bool found = false, verified = true;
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
                        found = true;
                        verified &= visit(id, volume, level);
                    }
                    finally { Marshal.ReleaseComObject(session); }
                }
            }
            catch (COMException) { verified = false; }
        }
        return found && verified;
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

    private static float MixerCeiling(float original, float current, double target)
    {
        return Math.Min(current, original * (float)target);
    }

    private bool LimitSpotify(double target)
    {
        return VisitMixer(delegate(string id, ChannelVolume channel, float level) {
            if (!originals.ContainsKey(id)) originals[id] = level;
            float cap = MixerCeiling(originals[id], level, target);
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

    // A paused Spotify instance may not create its audio channel until after Play.
    // Retry on later scans and never write to the background window's slider.
    private void ReleaseVerifiedMixerLimit()
    {
        if (!pendingVolume.HasValue || limits.Count == 0) return;
        var current = SyncVolume(null, 700);
        if (!current.HasValue || current.Value > pendingVolume.Value + 0.001 || paused) return;
        Thread.Sleep(150);
        var confirmed = SyncVolume(null, 700);
        if (!confirmed.HasValue || confirmed.Value > pendingVolume.Value + 0.001 || paused) return;
        RestoreMixer();
        if (limits.Count == 0) LogState("temporary mixer guard cleared after Play; slider " + confirmed.Value.ToString("P0"));
    }

    private void RestoreMixer()
    {
        int before = limits.Count;
        VisitMixer(delegate(string id, ChannelVolume channel, float level) {
            if (limits.ContainsKey(id) && Math.Abs(level - limits[id]) < 0.001f)
            {
                Guid context = Guid.Empty;
                channel.SetMasterVolume(originals[id], ref context);
                channel.GetMasterVolume(out level);
                if (Math.Abs(level - originals[id]) >= 0.001f) return false;
            }
            limits.Remove(id);
            return true;
        });
        if (limits.Count != before) SaveMixerState();
        if (limits.Count == 0) { originals.Clear(); pendingVolume = null; }
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // Use the original restart delay as a shared budget for all Spotify processes.
    // CloseMainWindow posts WM_CLOSE to Spotify without sending keys to the active app.
    private bool CloseForRestart(IntPtr previous, out bool background, out bool store)
    {
        uint activePid;
        GetWindowThreadProcessId(previous, out activePid);
        background = true;
        store = false;
        var clock = Stopwatch.StartNew();
        int session;
        using (var self = Process.GetCurrentProcess()) session = self.SessionId;
        var all = Process.GetProcessesByName("Spotify");
        var players = new List<Process>();
        var ids = new HashSet<int>();
        try
        {
            Process main = null;
            foreach (var p in all)
            {
                try
                {
                    if (p.SessionId != session || p.HasExited) continue;
                    players.Add(p);
                    ids.Add(p.Id);
                    if (p.Id == activePid) background = false;
                    var handle = p.MainWindowHandle;
                    if (handle != IntPtr.Zero && (main == null || handle == previous)) main = p;
                    store |= p.MainModule.FileName.IndexOf(@"\WindowsApps\SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            if (players.Count == 0 || paused || !restartEnabled) return false;
            bool requested = false, tookFocus = false;
            try { requested = main != null && main.CloseMainWindow(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            while (requested && clock.ElapsedMilliseconds < 1200 && players.Exists(p => !HasExited(p)))
            {
                if (background)
                {
                    uint pid;
                    GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                    if (ids.Contains((int)pid)) tookFocus = true;
                }
                Thread.Sleep(25);
            }
            // Closing to tray is not an exit. Never target a process started after the snapshot.
            bool mainExited = main != null && HasExited(main);
            int forced = 0;
            foreach (var p in players)
            {
                if (HasExited(p)) continue;
                if (paused || !restartEnabled) return false;
                try { p.Kill(); forced++; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            while (clock.ElapsedMilliseconds < 1500 && players.Exists(p => !HasExited(p)))
                Thread.Sleep(20);
            bool exited = !players.Exists(p => !HasExited(p));
            LogState("close requested=" + requested + " mainExited=" + mainExited + " forced=" + forced + " exited=" + exited +
                " elapsedMs=" + clock.ElapsedMilliseconds + " spotifyFocusObserved=" + tookFocus);
            if (!exited) return false;
            int remaining = 1500 - (int)clock.ElapsedMilliseconds;
            if (remaining > 0) Thread.Sleep(forced == 0 ? Math.Min(100, remaining) : remaining);
            return true;
        }
        finally { foreach (var p in all) p.Dispose(); }
    }

    private void RestartSpotify(Detection hit, bool gaming = false)
    {
        var startup = new CancellationTokenSource();
        StartupSignal signal = null;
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
            if (volume.HasValue && (gaming || !PlayerIsActive()))
            {
                // Set the per-app ceiling while the old session still exists.
                pendingVolume = volume;
                LogState("prelaunch Spotify mixer verified=" + LimitSpotify(volume.Value));
            }
            if (skippedCount < Int64.MaxValue) skippedCount++;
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
            IntPtr previous = GetForegroundWindow();
            bool background, store;
            if (!CloseForRestart(previous, out background, out store))
            {
                LogState("close incomplete; no second launch");
                if (!paused) Notify("Spotify ещё не закрылся. Повторный запуск пропущен.");
                return;
            }
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spotify", "Spotify.exe");
            string programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Spotify", "Spotify.exe");
            string x86 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Spotify", "Spotify.exe");
            string executable = File.Exists(local) ? local : (File.Exists(programFiles) ? programFiles : (File.Exists(x86) ? x86 : null));
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\Spotify.exe");
            if ((background || gaming) && volume.HasValue)
            {
                signal = new StartupSignal();
                signal.Observe(null);
            }
            if (background)
            {
                if (store || executable == null) executable = File.Exists(alias) ? alias : null;
                var stop = startup.Token;
                bool avoidFocus = preserveVolume;
                ThreadPool.QueueUserWorkItem(delegate { WatchStartup(previous, stop, avoidFocus); });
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
            if ((background || gaming) && volume.HasValue)
            {
                pendingVolume = volume;
                var wait = Stopwatch.StartNew();
                bool limited = false;
                bool eventWake = false, loggedReady = false, loggedCheck = false;
                while (!paused && wait.ElapsedMilliseconds < 12000)
                {
                    var status = ReadMedia(false, true);
                    signal.Observe(status.Source);
                    if (status.CanPlay && !loggedReady && (status.State == "Paused" || status.State == "Stopped"))
                    {
                        loggedReady = true;
                        LogState("SMTC ready via " + (eventWake ? "event" : "poll") + " launchMs=" + wait.ElapsedMilliseconds);
                    }
                    // A signal can arrive before either the slider or the mixer is usable.
                    // Keep the same ceiling, final recheck and timeout as the previous build.
                    if ((status.State == "Paused" || (status.CanPlay && status.State == "Stopped")) &&
                        (status.CanPlay || wait.ElapsedMilliseconds >= 1500))
                    {
                        var current = SyncVolume(null, 550);
                        if (!loggedCheck)
                        {
                            loggedCheck = true;
                            LogState("first slider check launchMs=" + wait.ElapsedMilliseconds +
                                " level=" + (current.HasValue ? current.Value.ToString("P0") : "unavailable"));
                        }
                        if (current.HasValue && current.Value <= volume.Value + 0.001)
                        {
                            LogState("paused player retained volume " + current.Value.ToString("P0"));
                            break;
                        }
                    }
                    if (LimitSpotify(volume.Value)) { limited = true; break; }
                    eventWake = signal.Wait(250);
                }
                if (paused) return;
                if (!limited)
                {
                    LogState("mixer unavailable; read-only Spotify slider check");
                    var safe = SyncVolume(null, 1800);
                    if (!safe.HasValue || safe.Value > volume.Value + 0.001)
                    {
                        string actual = safe.HasValue ? safe.Value.ToString("P0") : "unavailable";
                        LogState("background slider=" + actual + " target=" + volume.Value.ToString("P0") +
                            " mixer unavailable; Play withheld");
                        if (!paused && autoplay) Notify(safe.HasValue
                            ? "Spotify выставил " + actual + " вместо " + volume.Value.ToString("P0") +
                                ". Автозапуск пропущен. Проверь громкость перед Play."
                            : "Громкость Spotify неизвестна. Проверь уровень перед Play.");
                        return;
                    }
                    LogState("background slider confirmed " + safe.Value.ToString("P0"));
                    RestoreMixer();
                    WaitForPlayback(false, IntPtr.Zero, safe, true, false, signal);
                }
                else
                {
                    LogState("background mixer guard " + volume.Value.ToString("P0"));
                    var actual = SyncVolume(null, 1500);
                    if (actual.HasValue && actual.Value <= volume.Value + 0.001)
                    {
                        RestoreMixer();
                        WaitForPlayback(false, IntPtr.Zero, actual, true, false, signal);
                        return;
                    }
                    WaitForPlayback(false, IntPtr.Zero, null, true, true, signal);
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
        finally { startup.Cancel(); startup.Dispose(); if (signal != null) signal.Dispose(); }
    }

    private static void ReloadBrowserWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return;
        if (SendAppCommand(hWnd, AppCommandBrowserRefresh)) return;
        // Post refresh keystrokes to this window; do not move the user's cursor or focus.
        PostMessage(hWnd, WmKeyDown, (IntPtr)VkF5, IntPtr.Zero);
        PostMessage(hWnd, WmKeyUp, (IntPtr)VkF5, IntPtr.Zero);
    }

    private void WaitForPlayback(bool browser, IntPtr browserWindow, double? volume = null, bool background = false, bool mixerReady = false, StartupSignal signal = null)
    {
        if (!autoplay || paused) return;
        DateTime deadline = DateTime.UtcNow.AddSeconds(40);
        bool sent = false;
        bool invoked = false;
        bool mediaConfirmed = false;
        if (!volume.HasValue && !mixerReady) Thread.Sleep(2500);
        while (autoplay && !paused && DateTime.UtcNow < deadline)
        {
            try
            {
                Media media = browser ? new Media() : ReadMedia(true, signal != null);
                if (signal != null) signal.Observe(media.Source);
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
                if (mixerReady && !sent && media.Source != null && media.State != "Playing" &&
                    (!pendingVolume.HasValue || !LimitSpotify(pendingVolume.Value)))
                {
                    LogState("mixer recheck failed; Play withheld");
                    Notify("Не удалось проверить канал Spotify перед Play.");
                    return;
                }
                if (media.Source != null)
                {
                    if (media.State == "Playing")
                    {
                        if (!media.Ad)
                        {
                            string mode;
                            HasAdCaption(out mode);
                            LogState("playback confirmed " + mode);
                            mediaConfirmed = true;
                            ReleaseVerifiedMixerLimit();
                            Notify("Windows подтверждает воспроизведение в Spotify.");
                            return;
                        }
                        continue;
                    }
                    if (!sent && media.CanPlay && (media.State == "Paused" || media.State == "Stopped"))
                    {
                        LogState("Spotify Play requested"); var play = media.Source.TryPlayAsync();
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
            finally
            {
                if (signal == null) Thread.Sleep(1000);
                else if (mediaConfirmed) Thread.Sleep(1000);
                else signal.Wait(1000);
            }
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
        if (test.Active) EndTest("exit");
        tray.Visible = false;
        tray.ContextMenuStrip.Dispose();
        tray.Dispose();
        timer.Dispose();
        maintenance.Dispose();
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

internal sealed class AdTest
{
    private readonly object gate = new object();
    private string path, lastSample;
    private DateTime heartbeat;
    private int samples, restarts, confirmed, marks;
    public volatile bool Active, Failed;
    public DateTime EndUtc { get; private set; }
    private static readonly Regex Hint = new Regex(
        @"\b(?:premium|ad|advertisement|ads|премиум|преміум|реклам\w*|оголошення|объявление)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string ReportPath { get { return path; } }
    public void Start(string folder, DateTime now, DateTime? until = null)
    {
        lock (gate)
        {
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, "test-" + now.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff") + ".txt");
            EndUtc = until ?? now.AddHours(2);
            lastSample = null;
            samples = restarts = confirmed = marks = 0;
            Failed = false;
            File.WriteAllText(path, "Spotify Skip 1.2.3 Test | " + now.ToLocalTime().ToString("s") +
                " -> " + EndUtc.ToLocalTime().ToString("s") + Environment.NewLine +
                "candidate = возможная реклама, detected = метка детектора. Повторные строки не означают отдельные ролики." + Environment.NewLine,
                Encoding.UTF8);
            Active = true;
        }
    }

    private static string Clean(string s)
    {
        if (String.IsNullOrEmpty(s)) return "";
        return Regex.Replace(s.Substring(0, Math.Min(140, s.Length)), @"[\p{C}\s|]+", " ").Trim();
    }

    public void Sample(string mode, string state, bool next, bool artist, bool caption, bool mediaAd,
        string reason, bool cooldown, string window, string title, string subtitle)
    {
        lock (gate)
        {
            var now = DateTime.UtcNow;
            if (!Active || Failed || now >= EndUtc) return;
            samples++;
            bool candidate = caption || mediaAd || (state == "Playing" && (!next || !artist)) ||
                Hint.IsMatch(window ?? "") || Hint.IsMatch(title ?? "") || Hint.IsMatch(subtitle ?? "");
            bool detected = !String.IsNullOrWhiteSpace(reason);
            string value = (detected ? "detected " + reason : candidate ? "candidate" : "state") +
                " | " + mode + " " + state + " next=" + next + " artist=" + artist +
                " caption=" + caption + " mediaAd=" + mediaAd + " cooldown=" + cooldown;
            if (candidate || detected)
                value += " | window=" + Clean(window) + " | title=" + Clean(title) + " | subtitle=" + Clean(subtitle);
            if (value == lastSample && now < heartbeat) return;
            lastSample = value;
            heartbeat = now.AddMinutes(1);
            Write(value);
        }
    }

    public void Event(string value)
    {
        if (!Active) return;
        lock (gate)
        {
            if (!Active || Failed || DateTime.UtcNow >= EndUtc) return;
            if (value.StartsWith("restart requested")) restarts++;
            if (value.StartsWith("playback confirmed")) confirmed++;
            if (value.StartsWith("manual mark")) marks++;
            Write(value);
        }
    }

    private void Write(string value)
    {
        try { File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + value + Environment.NewLine); }
        catch (IOException) { Failed = true; }
        catch (UnauthorizedAccessException) { Failed = true; }
    }

    public void Stop(string reason)
    {
        lock (gate)
        {
            if (!Active) return;
            Active = false;
            Write("end=" + reason + " samples=" + samples + " restart_requests=" + restarts +
                " playback_confirmations=" + confirmed + " manual_marks=" + marks);
        }
    }
}
