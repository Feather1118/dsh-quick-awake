// Quick Awake native companion. Owns one global hotkey and one small always-on-top input window.
// The companion holds no session logic: it talks to the Host plugin over an authenticated loopback socket.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace QuickAwakeHelper
{
    internal static class Native
    {
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("imm32.dll")]
        public static extern IntPtr ImmGetContext(IntPtr hWnd);
        [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
        public static extern int ImmGetCompositionString(IntPtr hIMC, int dwIndex, IntPtr lpBuf, int dwBufLen);
        [DllImport("imm32.dll")]
        public static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);
        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
    }

    internal sealed class Bridge
    {
        public delegate void StateHandler(Dictionary<string, object> state);
        public delegate void HostRequestHandler(string method, Dictionary<string, object> parameters, Action<Dictionary<string, object>, string, string> respond);

        private readonly string hostName;
        private readonly int port;
        private readonly string token;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private readonly object writeLock = new object();
        private readonly object pendingLock = new object();
        private readonly Dictionary<string, Action<Dictionary<string, object>>> pending = new Dictionary<string, Action<Dictionary<string, object>>>();
        private TcpClient client;
        private StreamReader reader;
        private StreamWriter writer;
        private int sequence;
        private bool disconnectedRaised;

        public event StateHandler StateReceived;
        public event HostRequestHandler RequestReceived;
        public event Action Disconnected;

        public Bridge(string hostName, int port, string token)
        {
            this.hostName = hostName;
            this.port = port;
            this.token = token;
            this.serializer.MaxJsonLength = 4000000;
            this.serializer.RecursionLimit = 32;
        }

        public void Connect()
        {
            client = new TcpClient();
            client.NoDelay = true;
            client.SendTimeout = 3000;
            client.Connect(hostName, port);
            NetworkStream stream = client.GetStream();
            reader = new StreamReader(stream, new UTF8Encoding(false), false, 65536);
            writer = new StreamWriter(stream, new UTF8Encoding(false), 65536);
            writer.NewLine = "\n";
            writer.AutoFlush = true;
            Dictionary<string, object> hello = new Dictionary<string, object>();
            hello["type"] = "hello";
            hello["token"] = token;
            hello["version"] = 1;
            Send(hello);
            Thread thread = new Thread(ReadLoop);
            thread.IsBackground = true;
            thread.Name = "quick-awake-bridge";
            thread.Start();
        }

        private void ReadLoop()
        {
            try
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length > 4000000) continue;
                    if (line.Length == 0) continue;
                    Dictionary<string, object> message;
                    try { message = serializer.Deserialize<Dictionary<string, object>>(line); }
                    catch { continue; }
                    if (message != null) HandleMessage(message);
                }
            }
            catch { }
            finally
            {
                if (!disconnectedRaised)
                {
                    disconnectedRaised = true;
                    Action handler = Disconnected;
                    if (handler != null) { try { handler(); } catch { } }
                }
            }
        }

        private void HandleMessage(Dictionary<string, object> message)
        {
            string type = GetString(message, "type");
            if (type == "state" || type == "completion")
            {
                StateHandler handler = StateReceived;
                if (handler != null) { try { handler(message); } catch { } }
                return;
            }
            if (type == "response")
            {
                string id = GetString(message, "id");
                Action<Dictionary<string, object>> callback = null;
                if (id != null)
                {
                    lock (pendingLock)
                    {
                        if (pending.ContainsKey(id)) { callback = pending[id]; pending.Remove(id); }
                    }
                }
                if (callback != null) { try { callback(message); } catch { } }
                return;
            }
            if (type == "request")
            {
                string id = GetString(message, "id");
                string method = GetString(message, "method");
                object rawParams;
                Dictionary<string, object> parameters = null;
                if (message.TryGetValue("params", out rawParams)) parameters = rawParams as Dictionary<string, object>;
                if (parameters == null) parameters = new Dictionary<string, object>();
                Action<Dictionary<string, object>, string, string> respond = delegate(Dictionary<string, object> payload, string errorCode, string errorMessage)
                {
                    Dictionary<string, object> reply = new Dictionary<string, object>();
                    reply["type"] = "response";
                    reply["id"] = id;
                    reply["ok"] = errorCode == null;
                    if (payload != null) reply["value"] = payload;
                    if (errorCode != null)
                    {
                        Dictionary<string, object> error = new Dictionary<string, object>();
                        error["code"] = errorCode;
                        error["message"] = errorMessage == null ? errorCode : errorMessage;
                        reply["error"] = error;
                    }
                    Send(reply);
                };
                HostRequestHandler handler = RequestReceived;
                if (handler == null) { respond(null, "unavailable", "No handler is registered."); return; }
                try { handler(method, parameters, respond); }
                catch (Exception ex) { respond(null, "internal", ex.Message); }
            }
        }

        public void Request(string method, Dictionary<string, object> parameters, Action<Dictionary<string, object>> callback)
        {
            string id = "c" + Interlocked.Increment(ref sequence).ToString(CultureInfo.InvariantCulture);
            if (callback != null)
            {
                lock (pendingLock)
                {
                    var timeout = new System.Threading.Timer(delegate
                    {
                        Action<Dictionary<string, object>> cb;
                        lock (pendingLock)
                        {
                            if (!pending.TryGetValue(id, out cb)) return;
                            pending.Remove(id);
                        }
                        var error = new Dictionary<string, object>();
                        error["code"] = "quick-awake/unknown";
                        error["message"] = "请求超时，结果未知，请先在 DSH 核对。";
                        try { cb(new Dictionary<string, object> { { "ok", false }, { "error", error } }); } catch { }
                    }, null, 25000, System.Threading.Timeout.Infinite);
                    pending[id] = delegate(Dictionary<string, object> result)
                    {
                        timeout.Dispose();
                        callback(result);
                    };
                }
            }
            Dictionary<string, object> message = new Dictionary<string, object>();
            message["type"] = "request";
            message["id"] = id;
            message["method"] = method;
            message["params"] = parameters == null ? new Dictionary<string, object>() : parameters;
            try { Send(message); }
            catch
            {
                Action<Dictionary<string, object>> cb = null;
                if (callback != null)
                {
                    lock (pendingLock)
                    {
                        if (pending.ContainsKey(id)) { cb = pending[id]; pending.Remove(id); }
                    }
                }
                if (cb != null)
                {
                    Dictionary<string, object> failure = new Dictionary<string, object>();
                    failure["ok"] = false;
                    Dictionary<string, object> error = new Dictionary<string, object>();
                    error["code"] = "quick-awake/transport";
                    error["message"] = "The Host connection closed.";
                    failure["error"] = error;
                    try { cb(failure); } catch { }
                }
            }
        }

        private void Send(Dictionary<string, object> message)
        {
            string line = serializer.Serialize(message);
            lock (writeLock)
            {
                if (writer == null) throw new InvalidOperationException("Bridge is not connected.");
                writer.WriteLine(line);
            }
        }

        public static string GetString(Dictionary<string, object> dictionary, string key)
        {
            object value;
            if (dictionary != null && dictionary.TryGetValue(key, out value) && value is string) return (string)value;
            return null;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> dictionary, string key)
        {
            object value;
            if (dictionary != null && dictionary.TryGetValue(key, out value)) return value as Dictionary<string, object>;
            return null;
        }

    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string portText = null;
            string token = null;
            string pidText = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--port" && i + 1 < args.Length) portText = args[++i];
                else if (args[i] == "--token" && i + 1 < args.Length) token = args[++i];
                else if (args[i] == "--pid" && i + 1 < args.Length) pidText = args[++i];
            }
            int port;
            if (portText == null || token == null || !int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port)) return;
            uint dshPid = 0;
            if (pidText != null) uint.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out dshPid);

            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Bridge bridge;
            try { bridge = new Bridge("127.0.0.1", port, token); }
            catch { return; }
            QuickForm form = new QuickForm(bridge, dshPid);

            bridge.StateReceived += delegate(Dictionary<string, object> state)
            {
                try
                {
                    if (!form.IsDisposed) form.BeginInvoke(new Action(delegate { form.ApplyState(state); }));
                }
                catch { }
            };
            bridge.RequestReceived += delegate(string method, Dictionary<string, object> parameters, Action<Dictionary<string, object>, string, string> respond)
            {
                if (method != "setShortcut") { respond(null, "unsupported", "Unsupported method."); return; }
                try
                {
                    if (!form.IsDisposed) form.BeginInvoke(new Action(delegate { form.HandleSetShortcut(parameters, respond); }));
                    else respond(null, "unavailable", "The window is unavailable.");
                }
                catch { respond(null, "unavailable", "The window is unavailable."); }
            };
            bridge.Disconnected += delegate
            {
                try
                {
                    if (!form.IsDisposed) form.BeginInvoke(new Action(delegate { Application.ExitThread(); }));
                    else Application.ExitThread();
                }
                catch { }
            };
            try { bridge.Connect(); }
            catch { return; }
            try { form.BeginInvoke(new Action(delegate { if (!form.IsDisposed) form.ShowInitial(); })); }
            catch { }
            try { Application.Run(); }
            finally { form.FlushDraft(); form.Dispose(); }
        }
    }

    internal sealed partial class QuickForm : Form
    {
        private enum Mode { Input, Sending, Sent }

        private const int HotkeyId = 1;
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint ModWin = 0x0008;
        private const uint ModNoRepeat = 0x4000;

        private readonly Bridge bridge;
        private readonly uint dshPid;
        private readonly PlaceholderTextBox input;
        private readonly Font bodyFont;
        private readonly Font hintFont;
        private readonly Font kbdFont;
        private readonly Font sentFont;
        private readonly Font errorFont;
        private readonly Font replyFont;
        private readonly Font rowFont;
        private readonly Timer sentTimer;

        private Mode mode = Mode.Input;
        private bool available = true;
        private string activeSessionId = null;
        private string activeTitle = null;
        private string errorMessage = null;
        private bool errorRetry = false;
        private bool errorNoSession = false;
        private bool linkFocused = false;
        private bool registered = false;
        private string currentShortcut = null;
        private string sentTitle = null;
        private Rectangle linkRect = Rectangle.Empty;
        private Rectangle retryRect = Rectangle.Empty;
        private string png;
        private Rectangle imageRect, footerRect, usageRect, shortcutsRect;
        private readonly PlaceholderTextBox search = new PlaceholderTextBox();
        private readonly List<Dictionary<string, object>> allSessions = new List<Dictionary<string, object>>();
        private string answerMode = "brief", lastMode, lastSession;
        private Rectangle modeRect, copyRect, expandRect, openRect;
        private bool expanded, copied;
        private readonly TextBox readerBox = new TextBox();
        private Rectangle replyRect = Rectangle.Empty;
        private Rectangle targetRect = Rectangle.Empty;
        private Rectangle newRect = Rectangle.Empty;
        private Rectangle pickerRect = Rectangle.Empty;
        private Rectangle sendRect = Rectangle.Empty;
        private Rectangle closeRect = Rectangle.Empty;
        private long usageTokens = -1;
        private bool dragging = false, movedDuringDrag;
        private Point dragStartScreen = Point.Empty;
        private Point dragStartLocation = Point.Empty;
        private bool userPositioned = false;
        private bool followMouse, autoHide, toggleKey, remember = true;
        private readonly string preferences = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DSH", "QuickAwake", "window.ini");

        private void SaveWindow()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(preferences));
                File.WriteAllLines(preferences, new string[] {
                    remember.ToString(), followMouse.ToString(), autoHide.ToString(), toggleKey.ToString(),
                    (remember && userPositioned).ToString(), Left.ToString(), Top.ToString(), answerMode,
                    dockEnabled.ToString(), (remember ? dockSide : 0).ToString(),
                    saveDrafts.ToString(), saveReplies.ToString(), hideSent.ToString(), notify.ToString()
                });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void ConfigureWindow()
        {
            try
            {
                string[] settings = File.ReadAllLines(preferences);
                if (settings.Length >= 8)
                {
                    remember = settings[0] == "True";
                    followMouse = settings[1] == "True";
                    autoHide = settings[2] == "True";
                    toggleKey = settings[3] == "True";
                    int x, y;
                    if (remember && settings[4] == "True" && int.TryParse(settings[5], out x) && int.TryParse(settings[6], out y))
                    {
                        Location = new Point(x, y);
                        userPositioned = true;
                    }
                    if (settings.Length >= 10)
                    {
                        dockEnabled = settings[8] != "False";
                        if (dockEnabled && userPositioned)
                            dockSide = settings[9] == "-1" ? -1 : settings[9] == "1" ? 1 : 0;
                    }
                    if (settings.Length >= 14)
                    {
                        saveDrafts = settings[10] != "False";
                        saveReplies = settings[11] == "True";
                        hideSent = settings[12] == "True";
                        notify = settings[13] == "True";
                    }
                    if (settings[7] == "normal" || settings[7] == "detail") answerMode = settings[7];
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("记住拖动位置", null, delegate { remember = !remember; SaveWindow(); }) { Checked = remember, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("在鼠标所在屏幕唤醒", null, delegate { followMouse = !followMouse; SaveWindow(); }) { Checked = followMouse, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("失焦时隐藏", null, delegate { autoHide = !autoHide; SaveWindow(); }) { Checked = autoHide, CheckOnClick = true });
            menu.Items.Add(new ToolStripMenuItem("再次按快捷键隐藏", null, delegate { toggleKey = !toggleKey; SaveWindow(); }) { Checked = toggleKey, CheckOnClick = true });
            menu.Items.Add("重置位置", null, delegate { Undock(); userPositioned = false; ShowQuick(); SaveWindow(); });
            ContextMenuStrip = menu;
            SetupDock(menu);
            SetupMemory(menu);
            Deactivate += delegate {
                if (menu.Visible || !Visible || tab.Visible || dragging) return;
                if (dockSide != 0) Fold();
                else if (autoHide) HideQuick();
            };
        }
        private readonly List<Rectangle> pickerRowRects = new List<Rectangle>();
        private readonly List<Dictionary<string, object>> sessions = new List<Dictionary<string, object>>();
        private string viewingSessionId = null;
        private string replyStatus = null;
        private string replyText = "";
        private bool pickerOpen = false;
        private int pickerIndex = 0;
        private int pickerScroll = 0;
        private bool creatingSession = false;
        private bool refreshingSessions = false;
        private const int PickerVisibleRows = 7;

        private Color colorBg = Color.FromArgb(32, 32, 36);
        private Color colorBorder = Color.FromArgb(58, 58, 65);
        private Color colorBorderStrong = Color.FromArgb(82, 82, 90);
        private Color colorText = Color.FromArgb(244, 244, 245);
        private Color colorMuted = Color.FromArgb(157, 157, 168);
        private Color colorBrand = Color.FromArgb(110, 168, 255);
        private Color colorError = Color.FromArgb(255, 139, 139);
        private Color colorSuccess = Color.FromArgb(123, 216, 143);

        private int sequenceOfShows = 0;

        public QuickForm(Bridge bridge, uint dshPid) : this(bridge, dshPid, null) { }

        private readonly int systemDpi;
        public QuickForm(Bridge bridge, uint dshPid, string testDirectory)
        {
            if (testDirectory != null) preferences = Path.Combine(testDirectory, "window.ini");
            using (Graphics display = Graphics.FromHwnd(IntPtr.Zero)) systemDpi = (int)Math.Round(display.DpiX);
            this.bridge = bridge;
            this.dshPid = dshPid;
            bodyFont = MakeFont(11.5f, FontStyle.Regular);
            hintFont = MakeFont(9f, FontStyle.Regular);
            kbdFont = MakeFont(8f, FontStyle.Regular);
            sentFont = MakeFont(9.75f, FontStyle.Regular);
            errorFont = MakeFont(9f, FontStyle.Regular);
            replyFont = MakeFont(10.5f, FontStyle.Regular);
            rowFont = MakeFont(9.5f, FontStyle.Regular);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            BackColor = colorBg;
            Text = "快捷唤醒";
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            input = new PlaceholderTextBox();
            input.Placeholder = "问 DSH 任何事…";
            input.PlaceholderColor = colorMuted;
            input.Multiline = true;
            input.AcceptsReturn = true;
            input.AcceptsTab = false;
            input.BorderStyle = BorderStyle.None;
            input.WordWrap = true;
            input.ScrollBars = ScrollBars.None;
            input.MaxLength = 50000;
            input.ShortcutsEnabled = true;
            input.Font = bodyFont;
            input.BackColor = colorBg;
            input.ForeColor = colorText;
            input.ImeMode = ImeMode.NoControl;
            input.KeyDown += InputKeyDown;
            input.TextChanged += InputTextChanged;
            input.GotFocus += delegate { Invalidate(); };
            input.LostFocus += delegate { Invalidate(); };
            input.MouseWheel += PickerMouseWheel;
            Controls.Add(input);
            readerBox.Multiline = true;
            readerBox.ReadOnly = true;
            readerBox.BorderStyle = BorderStyle.None;
            readerBox.ScrollBars = ScrollBars.Vertical;
            readerBox.Font = replyFont;
            readerBox.Visible = false;
            Controls.Add(readerBox);
            search.Placeholder = "搜索最近会话…";
            search.BorderStyle = BorderStyle.None;
            search.Font = bodyFont;
            search.Visible = false;
            search.TextChanged += delegate { FilterSessions(); SyncPickerToTarget(); Relayout(); Invalidate(); };
            Controls.Add(search);
            search.BringToFront();
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs args) {
                if (mode == Mode.Input && !pickerOpen && args.Data.GetDataPresent(DataFormats.FileDrop))
                    args.Effect = DragDropEffects.Copy;
            };
            DragDrop += DropFile;

            sentTimer = new Timer();
            sentTimer.Interval = 1200;
            sentTimer.Tick += SentTimerTick;

            FormClosing += FormClosingHandler;
            MouseMove += FormMouseMove;
            MouseDown += FormMouseDown;
            MouseUp += FormMouseUp;
            MouseCaptureChanged += delegate {
                if (!dragging) return;
                dragging = false;
                candidateSide = 0;
                if (Location != dragStartLocation) Undock();
                Invalidate();
            };
            MouseWheel += PickerMouseWheel;
            KeyDown += FormKeyDown;
            Resize += delegate { ApplyRegion(); };

            CreateControl();
            IntPtr handle = Handle;
            ConfigureWindow();
            Relayout();
        }

        private static Font MakeFont(float size, FontStyle style)
        {
            string[] families = new string[] { "Microsoft YaHei UI", "Segoe UI", "Tahoma" };
            for (int i = 0; i < families.Length; i++)
            {
                try
                {
                    Font font = new Font(families[i], size, style, GraphicsUnit.Point);
                    if (font.Name == families[i]) return font;
                    font.Dispose();
                }
                catch { }
            }
            return new Font(SystemFonts.MessageBoxFont.FontFamily, size, style, GraphicsUnit.Point);
        }

        private float S
        {
            get
            {
                int dpi = systemDpi;
                if (dpi <= 0) dpi = 96;
                return dpi / 96f;
            }
        }

        private int Px(float value)
        {
            return (int)Math.Round(value * S);
        }

        private bool HasActive()
        {
            return !string.IsNullOrEmpty(activeSessionId);
        }

        private static GraphicsPath Rounded(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(1, radius * 2);
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            if (d <= 1) { path.AddRectangle(rect); return path; }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void ApplyRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            try
            {
                using (GraphicsPath path = Rounded(new Rectangle(0, 0, Width, Height), Px(16f)))
                {
                    Region old = Region;
                    Region next = new Region(path);
                    if (dockSide != 0 && openFraction < 1) next.Intersect(DockClip());
                    Region = next;
                    if (old != null) old.Dispose();
                }
            }
            catch { }
        }

        private static int LineHeight(Font font)
        {
            return TextRenderer.MeasureText("国Ag", font).Height;
        }

        private static int MeasureHeight(string text, Font font, int width)
        {
            int line = LineHeight(font);
            if (string.IsNullOrEmpty(text)) return line;
            Size measured = TextRenderer.MeasureText(text + " ", font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            return Math.Max(line, measured.Height);
        }

        private bool HasReply()
        {
            return !string.IsNullOrEmpty(replyStatus);
        }

        private string ReplyBody()
        {
            if (replyStatus == "thinking") return "正在思考…";
            if (!string.IsNullOrEmpty(replyText)) return replyText;
            if (replyStatus == "error") return "获取回复失败。";
            if (replyStatus == "done") return "（空回复）";
            return "…";
        }

        private void Relayout()
        {
            int width = Px(460f);
            int pad = Px(16f);
            int top = Px(14f);
            int bottom = Px(11f);
            int buttonSize = Px(27f);
            int buttonGap = Px(6f);
            int buttonInputGap = Px(8f);
            // The send / close buttons sit to the right of the composer.
            int inputWidth = width - pad * 2 - (buttonSize * 2 + buttonGap + buttonInputGap);

            // The window is docked to the top of the screen. The reply card is
            // drawn above the composer; the window keeps its top edge and grows
            // downward from it, so the composer moves down while a reply is shown.
            int labelH = LineHeight(hintFont);
            int replyLineH = LineHeight(replyFont);
            if (HasReply())
            {
                int replyW = width - Px(24f);
                int innerPad = Px(14f);
                int textW = Math.Max(Px(80f), replyW - innerPad * 2);
                string sample = ReplyBody();
                int measuredReply = MeasureHeight(sample.Length > 1000 ? sample.Substring(0, 1000) : sample, replyFont, textW);
                int lines = Math.Max(1, (int)Math.Round((double)measuredReply / replyLineH));
                int shownLines = expanded ? Math.Max(4, Math.Min(15, (Screen.FromControl(this).WorkingArea.Height - Px(pickerOpen ? 530f : 300f)) / replyLineH)) : Math.Min(4, lines);
                int textH = shownLines * replyLineH;
                int panelH = Px(10f) + labelH + Px(4f) + textH + Px(11f);
                replyRect = new Rectangle(Px(12f), Px(12f), replyW, panelH);
            }
            else
            {
                replyRect = Rectangle.Empty;
            }
            readerBox.Visible = expanded && HasReply();
            if (expanded && HasReply())
            {
                readerBox.Bounds = new Rectangle(replyRect.Left + Px(14f), replyRect.Top + Px(14f) + labelH,
                    replyRect.Width - Px(28f), replyRect.Height - Px(25f) - labelH);
                readerBox.BackColor = Blend(Color.FromArgb(16, colorText), colorBg);
                readerBox.ForeColor = colorText;
                string body = ReplyBody().Replace("\r\n", "\n").Replace("\n", "\r\n");
                if (readerBox.Text != body)
                {
                    readerBox.Text = body;
                    if (replyStatus == "streaming") { readerBox.SelectionStart = body.Length; readerBox.ScrollToCaret(); }
                }
            }
            else if (readerBox.TextLength > 0) readerBox.Clear();
            int baseTop = HasReply() ? replyRect.Bottom + Px(12f) : 0;

            input.Left = pad;
            input.Top = baseTop + top;
            input.Width = inputWidth;
            input.ReadOnly = mode == Mode.Sending;
            input.Visible = !pickerOpen;

            int line = LineHeight(bodyFont);
            int measuredInput = MeasureHeight(input.Text, bodyFont, inputWidth);
            int inputLines = Math.Max(1, (int)Math.Round((double)measuredInput / line));
            int shownInput = Math.Min(6, inputLines);
            int inputHeight = Math.Max(line, shownInput * line) + Px(2f);
            input.Height = inputHeight;

            int composerH = Math.Max(inputHeight, buttonSize);
            input.Top += (composerH - inputHeight) / 2;
            int btnTop = baseTop + top + composerH - buttonSize;
            sendRect = new Rectangle(width - pad - buttonSize * 2 - buttonGap, btnTop, buttonSize, buttonSize);
            closeRect = new Rectangle(width - pad - buttonSize, btnTop, buttonSize, buttonSize);

            int targetTop = baseTop + top + composerH + Px(12f);
            int targetH = Math.Max(Px(30f), LineHeight(rowFont) + Px(8f));
            int gap = Px(8f);
            modeRect = new Rectangle(width - pad - Px(70f), targetTop, Px(70f), targetH);
            newRect = new Rectangle(modeRect.Left - gap - Px(72f), targetTop, Px(72f), targetH);
            targetRect = new Rectangle(pad, targetTop, newRect.Left - gap - pad, targetH);
            footerRect = new Rectangle(pad, targetRect.Bottom + Px(10f), width - pad * 2,
                Math.Max(Px(20f), LineHeight(hintFont) + Px(2f)));
            imageRect = png == null ? Rectangle.Empty :
                new Rectangle(pad, footerRect.Top, Px(64f), footerRect.Height);
            int cursorY = footerRect.Bottom;
            if (errorMessage != null) cursorY += Px(6f) + Px(18f);

            if (pickerOpen)
            {
                int rowH = Px(30f);
                int visible = Math.Min(PickerVisibleRows, Math.Max(1, sessions.Count));
                int listH = Px(8f) + visible * rowH + Px(8f);
                pickerRect = new Rectangle(targetRect.Left, cursorY + Px(8f), footerRect.Width, listH);
                cursorY = pickerRect.Bottom;
            }
            else
            {
                pickerRect = Rectangle.Empty;
            }
            int total = cursorY + bottom;

            SuspendLayout();
            ClientSize = new Size(width, total);
            ResumeLayout(false);
            ApplyRegion();

            search.Bounds = input.Bounds;
            search.BackColor = colorBg;
            search.ForeColor = colorText;
            search.PlaceholderColor = colorMuted;
            search.Visible = pickerOpen;
            if (Visible && !dragging) ClampToScreen();
            RefreshSignal();
        }

        private void ClampToScreen()
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int x = Left;
            int y = Top;
            if (x + Width > area.Right) x = area.Right - Width;
            if (y + Height > area.Bottom) y = area.Bottom - Height;
            if (x < area.Left) x = area.Left;
            if (y < area.Top) y = area.Top;
            if (x != Left || y != Top) Location = new Point(x, y);
        }

        private void SendHostRequest(string method, Dictionary<string, object> parameters, Action<Dictionary<string, object>> onResponse)
        {
            bridge.Request(method, parameters == null ? new Dictionary<string, object>() : parameters, delegate(Dictionary<string, object> response)
            {
                try
                {
                    if (!IsDisposed) BeginInvoke(new Action(delegate { if (!IsDisposed) onResponse(response); }));
                }
                catch { }
            });
        }

        private static bool ResponseOk(Dictionary<string, object> response)
        {
            object raw;
            return response != null && response.TryGetValue("ok", out raw) && raw is bool && (bool)raw;
        }

        private static string ResponseError(Dictionary<string, object> response)
        {
            Dictionary<string, object> error = Bridge.GetObject(response, "error");
            string message = error == null ? null : Bridge.GetString(error, "message");
            return string.IsNullOrEmpty(message) ? "" : message;
        }

        private void EnsurePickerVisible()
        {
            if (pickerIndex < 0) pickerIndex = 0;
            if (pickerIndex >= sessions.Count) pickerIndex = Math.Max(0, sessions.Count - 1);
            int maxScroll = Math.Max(0, sessions.Count - PickerVisibleRows);
            if (pickerIndex < pickerScroll) pickerScroll = pickerIndex;
            if (pickerIndex >= pickerScroll + PickerVisibleRows) pickerScroll = pickerIndex - PickerVisibleRows + 1;
            if (pickerScroll > maxScroll) pickerScroll = maxScroll;
            if (pickerScroll < 0) pickerScroll = 0;
        }

        private void SyncPickerToTarget()
        {
            pickerIndex = 0;
            for (int i = 0; i < sessions.Count; i++)
            {
                string id = Bridge.GetString(sessions[i], "sessionId");
                if (HasActive() && id == activeSessionId) { pickerIndex = i; break; }
            }
            pickerScroll = 0;
            EnsurePickerVisible();
        }

        private void OpenPicker()
        {
            if (!available || mode != Mode.Input) return;
            if (pickerOpen) { ClosePicker(); return; }
            search.Clear();
            pickerOpen = true;
            errorMessage = null;
            errorRetry = false;
            errorNoSession = false;
            SyncPickerToTarget();
            Relayout();
            Invalidate();
            search.Focus();
            RequestRefreshSessions();
        }

        private void ClosePicker()
        {
            if (!pickerOpen) return;
            pickerOpen = false;
            Relayout();
            Invalidate();
            if (mode == Mode.Input) input.Focus();
        }

        private void RequestRefreshSessions()
        {
            if (refreshingSessions) return;
            refreshingSessions = true;
            SendHostRequest("refreshSessions", null, delegate(Dictionary<string, object> response)
            {
                refreshingSessions = false;
                if (ResponseOk(response))
                {
                    Dictionary<string, object> value = Bridge.GetObject(response, "value");
                    if (value != null) ApplyState(value);
                }
                if (pickerOpen) Invalidate();
            });
        }

        private void MovePicker(int delta)
        {
            if (sessions.Count == 0) return;
            pickerIndex = Math.Max(0, Math.Min(sessions.Count - 1, pickerIndex + delta));
            EnsurePickerVisible();
            Invalidate();
        }

        private void ScrollPicker(int delta)
        {
            if (sessions.Count == 0) return;
            int maxScroll = Math.Max(0, sessions.Count - PickerVisibleRows);
            int next = Math.Max(0, Math.Min(maxScroll, pickerScroll + delta));
            if (next == pickerScroll) return;
            pickerScroll = next;
            Invalidate();
        }

        private void PickerMouseWheel(object sender, MouseEventArgs e)
        {
            if (!pickerOpen) return;
            ScrollPicker(e.Delta > 0 ? -3 : 3);
        }

        private int PickerRowAt(Point point)
        {
            for (int i = 0; i < pickerRowRects.Count; i++)
            {
                if (pickerRowRects[i].Contains(point)) return i;
            }
            return -1;
        }

        private void ChooseSession(int index)
        {
            if (index < 0 || index >= sessions.Count) return;
            string id = Bridge.GetString(sessions[index], "sessionId");
            if (string.IsNullOrEmpty(id)) return;
            pickerOpen = false;
            errorMessage = null;
            errorRetry = false;
            errorNoSession = false;
            Relayout();
            Invalidate();
            Dictionary<string, object> parameters = new Dictionary<string, object>();
            parameters["sessionId"] = id;
            SendHostRequest("selectSession", parameters, delegate(Dictionary<string, object> response)
            {
                if (ResponseOk(response))
                {
                    Dictionary<string, object> value = Bridge.GetObject(response, "value");
                    if (value != null) ApplyState(value);
                }
                else
                {
                    errorMessage = "切换会话失败：" + ResponseError(response);
                    Relayout();
                    Invalidate();
                }
                if (mode == Mode.Input) input.Focus();
            });
        }

        private void NewSession()
        {
            if (!available || mode != Mode.Input || creatingSession) return;
            creatingSession = true;
            pickerOpen = false;
            errorMessage = null;
            errorRetry = false;
            errorNoSession = false;
            Relayout();
            Invalidate();
            SendHostRequest("newSession", null, delegate(Dictionary<string, object> response)
            {
                creatingSession = false;
                if (ResponseOk(response))
                {
                    Dictionary<string, object> value = Bridge.GetObject(response, "value");
                    if (value != null) ApplyState(value);
                }
                else
                {
                    errorMessage = "新建会话失败：" + ResponseError(response);
                }
                Relayout();
                Invalidate();
                if (mode == Mode.Input) input.Focus();
            });
        }

        private bool IsComposing()
        {
            IntPtr owner = pickerOpen ? search.Handle : input.Handle;
            IntPtr context = Native.ImmGetContext(owner);
            if (context == IntPtr.Zero) return false;
            try
            {
                int length = Native.ImmGetCompositionString(context, 0x0008, IntPtr.Zero, 0);
                return length > 0;
            }
            finally
            {
                Native.ImmReleaseContext(owner, context);
            }
        }

        private void AttachImage(Image image)
        {
            if (image == null || (long)image.Width * image.Height > 20000000) throw new Exception("图片过大。");
            using (var stream = new MemoryStream())
            {
                image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                if (stream.Length > 2097152) throw new Exception("PNG 超过 2 MiB，请裁剪后再试。");
                png = Convert.ToBase64String(stream.ToArray());
            }
            errorMessage = null;
            errorRetry = false;
            Relayout(); Invalidate();
        }

        private void DropFile(object sender, DragEventArgs e)
        {
            if (mode != Mode.Input || pickerOpen) return;
            try
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files == null || files.Length != 1) throw new Exception("请一次拖入一个文件。");
                string file = files[0];
                string ext = Path.GetExtension(file).ToLowerInvariant();
                long size = new FileInfo(file).Length;
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                {
                    if (size > 8388608) throw new Exception("图片文件超过 8 MiB。");
                    using (Image img = Image.FromFile(file)) AttachImage(img);
                }
                else if (ext == ".txt" || ext == ".md" || ext == ".json" || ext == ".csv")
                {
                    if (size > 200000) throw new Exception("文件过大。");
                    string text = File.ReadAllText(file, new UTF8Encoding(false, true));
                    if (text.IndexOf('\0') >= 0 || input.TextLength + text.Length > input.MaxLength)
                        throw new Exception("内容无效或超过输入上限。");
                    input.SelectedText = text;
                }
                else throw new Exception("支持 PNG、JPEG、TXT、MD、CSV 和 JSON。");
            }
            catch (Exception ex) { errorMessage = ex.Message; errorRetry = false; Relayout(); Invalidate(); }
        }

        private void FilterSessions()
        {
            string query = search.Text.Trim();
            sessions.Clear();
            foreach (var row in allSessions)
                if (query.Length == 0 || (Bridge.GetString(row, "title") ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    sessions.Add(row);
            EnsurePickerVisible();
        }

        private void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (pickerOpen) return;
            if (mode == Mode.Input && e.Control && e.KeyCode == Keys.V)
            {
                try
                {
                    if (Clipboard.ContainsImage() && !Clipboard.ContainsText())
                    {
                        e.SuppressKeyPress = true;
                        using (Image image = Clipboard.GetImage()) AttachImage(image);
                        return;
                    }
                }
                catch (Exception ex) { errorMessage = ex.Message; Relayout(); Invalidate(); return; }
            }
            if (e.KeyCode != Keys.Enter) return;
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift) return;
            if (IsComposing()) return;
            e.SuppressKeyPress = true;
            e.Handled = true;
            HandleEnter(e.Control);
        }

        private void HandleEnter(bool normal)
        {
            if (mode != Mode.Input) return;
            if (pickerOpen) { ChooseSession(pickerIndex); return; }
            if (!available) return;
            if (!HasActive()) { OpenPicker(); return; }
            Submit(normal);
        }

        private bool SendButtonActive()
        {
            return mode == Mode.Input && !pickerOpen && !creatingSession && available && (input.Text.Trim().Length > 0 || png != null);
        }

        private void OnSendButton()
        {
            if (!SendButtonActive()) return;
            if (!HasActive()) { OpenPicker(); return; }
            Submit();
        }

        private void InputTextChanged(object sender, EventArgs e)
        {
            if (restoring || mode == Mode.Sent || mode == Mode.Sending) return;
            QueueDraft();
            if (errorMessage != null)
            {
                errorMessage = null;
                errorRetry = false;
                errorNoSession = false;
            }
            if (linkFocused) linkFocused = false;
            Relayout();
            Invalidate();
        }

        private void FormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                if (IsComposing()) return;
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (pickerOpen) ClosePicker(); else HideQuick();
                return;
            }
            if (!pickerOpen) return;
            if (IsComposing()) return;
            if (e.KeyCode == Keys.Down) { e.Handled = true; e.SuppressKeyPress = true; MovePicker(1); return; }
            if (e.KeyCode == Keys.Up) { e.Handled = true; e.SuppressKeyPress = true; MovePicker(-1); return; }
            if (e.KeyCode == Keys.PageDown) { e.Handled = true; e.SuppressKeyPress = true; MovePicker(PickerVisibleRows); return; }
            if (e.KeyCode == Keys.PageUp) { e.Handled = true; e.SuppressKeyPress = true; MovePicker(-PickerVisibleRows); return; }
            if (e.KeyCode == Keys.Enter)
            {
                if (IsComposing()) return;
                e.Handled = true;
                e.SuppressKeyPress = true;
                ChooseSession(pickerIndex);
            }
        }

        private void FormClosingHandler(object sender, FormClosingEventArgs e)
        {
            e.Cancel = true;
            HideQuick();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId)
            {
                if (tab.Visible && (!followMouse || Screen.FromControl(tab).DeviceName == Screen.FromPoint(Cursor.Position).DeviceName))
                    Reveal(true);
                else if (toggleKey && Visible && !previewOnly && transition == 0) HideQuick();
                else ShowQuick();
                return;
            }
            base.WndProc(ref m);
            if ((m.Msg == 0x007E || m.Msg == 0x001A) && dockSide != 0 && !IsDisposed && !dragging)
            {
                AlignDock(Screen.FromControl(this).WorkingArea);
                if (tab.Visible) SetTabBounds();
            }
        }

        /// <summary>Shows the resident window at startup without stealing focus from DSH.</summary>
        public void ShowInitial()
        {
            if (IsDisposed) return;
            if (dockSide != 0) { AlignDock(Screen.FromControl(this).WorkingArea); FinishFold(); }
            else ShowQuick(false);
        }

        private void ShowQuick(bool activate = true)
        {
            StopDockMotion();
            sentTimer.Stop();
            if (mode == Mode.Sent) mode = Mode.Input;
            if (mode == Mode.Input)
            {
                errorMessage = null;
                errorRetry = false;
                errorNoSession = false;
            }
            linkFocused = false;
            pickerOpen = false;
            Relayout();

            // Resident at the top edge of the primary screen until the user drags it;
            // a dragged location is kept for the rest of this run, across hide/show.
            if (dockSide != 0)
            {
                AlignDock((followMouse ? Screen.FromPoint(Cursor.Position) : Screen.FromControl(this)).WorkingArea);
            }
            else if (userPositioned && (!followMouse || Screen.FromControl(this).DeviceName == Screen.FromPoint(Cursor.Position).DeviceName))
            {
                ClampToScreen();
            }
            else
            {
                Rectangle area = (followMouse ? Screen.FromPoint(Cursor.Position) : Screen.PrimaryScreen).WorkingArea;
                int x = area.Left + Math.Max(0, (area.Width - Width) / 2);
                int y = area.Top;
                Location = new Point(x, y);
                ClampToScreen();
            }
            sequenceOfShows++;

            if (!Visible) Show();
            TopMost = true;
            if (activate)
            {
                Activate();
                BringToFront();
                if (mode != Mode.Sent) input.Focus();
            }
            Invalidate();
            if (available) RequestRefreshSessions();
        }

        private void HideQuick()
        {
            StopDockMotion();
            sentTimer.Stop();
            if (mode == Mode.Sent) mode = Mode.Input;
            pickerOpen = false;
            Hide();
        }

        private void SentTimerTick(object sender, EventArgs e)
        {
            sentTimer.Stop();
            if (mode == Mode.Sent) HideQuick();
        }

        public void ApplyState(Dictionary<string, object> state)
        {
            if (state == null) return;
            if (Bridge.GetString(state, "type") == "completion") { Completion(Bridge.GetObject(state, "reply")); return; }
            object raw;
            if (state.TryGetValue("available", out raw) && raw is bool) available = (bool)raw;
            activeSessionId = null;
            activeTitle = null;
            Dictionary<string, object> active = Bridge.GetObject(state, "active");
            if (active != null)
            {
                activeSessionId = Bridge.GetString(active, "sessionId");
                activeTitle = Bridge.GetString(active, "title");
            }
            if (string.IsNullOrEmpty(activeSessionId)) { activeSessionId = null; activeTitle = null; }
            SwitchDraft(activeSessionId);
            viewingSessionId = Bridge.GetString(state, "viewingSessionId");

            sessions.Clear();
            object rawSessions;
            if (state.TryGetValue("sessions", out rawSessions) && rawSessions is System.Collections.IEnumerable && !(rawSessions is string))
            {
                // JavaScriptSerializer hands JSON arrays back as ArrayList in this exe.
                foreach (object item in (System.Collections.IEnumerable)rawSessions)
                {
                    Dictionary<string, object> row = item as Dictionary<string, object>;
                    if (row != null) sessions.Add(row);
                }
            }
            // The target can be older than the most recent page of history; keep it
            // visible in the picker even when the Host list did not include it.
            if (activeSessionId != null)
            {
                bool inList = false;
                for (int i = 0; i < sessions.Count; i++)
                {
                    if (Bridge.GetString(sessions[i], "sessionId") == activeSessionId) { inList = true; break; }
                }
                if (!inList)
                {
                    Dictionary<string, object> pinnedRow = new Dictionary<string, object>();
                    pinnedRow["sessionId"] = activeSessionId;
                    pinnedRow["title"] = string.IsNullOrEmpty(activeTitle) ? "当前会话" : activeTitle;
                    pinnedRow["running"] = false;
                    sessions.Insert(0, pinnedRow);
                }
            }
            allSessions.Clear();
            allSessions.AddRange(sessions);
            FilterSessions();

            Dictionary<string, object> reply = Bridge.GetObject(state, "reply");
            if (reply == null || Bridge.GetString(reply, "sessionId") != activeSessionId)
            {
                if (replyStatus != "saved" || !saveReplies) expanded = copied = false;
                string previous;
                bool hasSaved = saveReplies && lastReplies.TryGetValue(draftKey, out previous) && !String.IsNullOrEmpty(previous);
                replyStatus = hasSaved ? "saved" : null;
                replyText = hasSaved ? lastReplies[draftKey] : "";
            }
            else
            {
                string status = Bridge.GetString(reply, "status");
                string text = Bridge.GetString(reply, "text");
                replyStatus = string.IsNullOrEmpty(status) ? null : status;
                if (text != replyText) copied = false;
                if (status == "thinking") { expanded = false; unread = false; }
                string request = Bridge.GetString(reply, "requestId");
                if (status == "done" && request != null && seenRequest != request)
                {
                    seenRequest = request;
                    unread = !Visible || !ContainsFocus;
                    StoreReply(activeSessionId, replyText);
                }
                replyText = text == null ? "" : text;
            }

            long nextUsageTokens = -1;
            Dictionary<string, object> usage = Bridge.GetObject(state, "usage");
            if (usage != null)
            {
                object rawTokens;
                if (usage.TryGetValue("tokens", out rawTokens) && rawTokens != null)
                {
                    try { nextUsageTokens = Convert.ToInt64(rawTokens, CultureInfo.InvariantCulture); }
                    catch { nextUsageTokens = -1; }
                }
            }
            usageTokens = nextUsageTokens;

            if (HasActive() || !available)
            {
                linkFocused = false;
                if (errorNoSession) { errorMessage = null; errorNoSession = false; errorRetry = false; }
            }
            Dictionary<string, object> tokens = Bridge.GetObject(state, "tokens");
            if (tokens != null) ApplyTokens(tokens);
            Relayout();
            Invalidate();
        }

        private static int ParseChannel(string text)
        {
            string t = text.Trim();
            if (t.EndsWith("%", StringComparison.Ordinal)) return (int)Math.Round(double.Parse(t.Substring(0, t.Length - 1), CultureInfo.InvariantCulture) * 2.55);
            return (int)Math.Round(double.Parse(t, CultureInfo.InvariantCulture));
        }

        private static bool TryParseColor(string value, out Color color)
        {
            color = Color.Empty;
            if (string.IsNullOrEmpty(value)) return false;
            string t = value.Trim();
            try
            {
                if (t.StartsWith("#", StringComparison.Ordinal))
                {
                    string h = t.Substring(1);
                    if (h.Length == 3 || h.Length == 4)
                    {
                        StringBuilder expanded = new StringBuilder();
                        for (int i = 0; i < h.Length; i++) { expanded.Append(h[i]); expanded.Append(h[i]); }
                        h = expanded.ToString();
                    }
                    if (h.Length == 6)
                    {
                        color = Color.FromArgb(255,
                            int.Parse(h.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            int.Parse(h.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            int.Parse(h.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        return true;
                    }
                    if (h.Length == 8)
                    {
                        color = Color.FromArgb(
                            int.Parse(h.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            int.Parse(h.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            int.Parse(h.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                            int.Parse(h.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        return true;
                    }
                    return false;
                }
                if (t.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
                {
                    int left = t.IndexOf('(');
                    int right = t.IndexOf(')');
                    if (left < 0 || right < left) return false;
                    string[] parts = t.Substring(left + 1, right - left - 1).Split(',');
                    if (parts.Length < 3) return false;
                    int r = Math.Max(0, Math.Min(255, ParseChannel(parts[0])));
                    int g = Math.Max(0, Math.Min(255, ParseChannel(parts[1])));
                    int b = Math.Max(0, Math.Min(255, ParseChannel(parts[2])));
                    int a = 255;
                    if (parts.Length >= 4) a = Math.Max(0, Math.Min(255, (int)Math.Round(double.Parse(parts[3].Trim(), CultureInfo.InvariantCulture) * 255)));
                    color = Color.FromArgb(a, r, g, b);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static Color Blend(Color foreground, Color background)
        {
            if (foreground.A >= 255) return Color.FromArgb(255, foreground.R, foreground.G, foreground.B);
            double alpha = foreground.A / 255.0;
            return Color.FromArgb(255,
                (int)Math.Round(foreground.R * alpha + background.R * (1 - alpha)),
                (int)Math.Round(foreground.G * alpha + background.G * (1 - alpha)),
                (int)Math.Round(foreground.B * alpha + background.B * (1 - alpha)));
        }

        private void ApplyTokens(Dictionary<string, object> tokens)
        {
            Color parsed;
            string raw = Bridge.GetString(tokens, "--dsw-alias-bg-overlay");
            if (raw != null && TryParseColor(raw, out parsed) && parsed.A >= 250)
            {
                colorBg = Color.FromArgb(255, parsed.R, parsed.G, parsed.B);
            }
            raw = Bridge.GetString(tokens, "--dsw-alias-border-l1");
            if (raw != null && TryParseColor(raw, out parsed)) colorBorder = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-border-l2");
            if (raw != null && TryParseColor(raw, out parsed)) colorBorderStrong = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-brand-primary");
            if (raw != null && TryParseColor(raw, out parsed)) colorBrand = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-label-primary");
            if (raw != null && TryParseColor(raw, out parsed)) colorText = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-label-secondary");
            if (raw != null && TryParseColor(raw, out parsed)) colorMuted = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-state-error-primary");
            if (raw != null && TryParseColor(raw, out parsed)) colorError = Blend(parsed, colorBg);
            raw = Bridge.GetString(tokens, "--dsw-alias-state-success-primary");
            if (raw != null && TryParseColor(raw, out parsed)) colorSuccess = Blend(parsed, colorBg);

            BackColor = colorBg;
            input.BackColor = colorBg;
            input.ForeColor = colorText;
            input.PlaceholderColor = colorMuted;
            input.Invalidate();
        }

        private void Submit(bool normal = false)
        {
            if (mode != Mode.Input) return;
            if (creatingSession || !available || !HasActive()) return;
            string text = input.Text;
            if (text.Trim().Length == 0 && png == null) return;
            errorMessage = null;
            errorRetry = false;
            errorNoSession = false;
            FlushDraft();
            mode = Mode.Sending;
            string titleAtSend = activeTitle == null ? "" : activeTitle;
            Relayout();
            Invalidate();

            Dictionary<string, object> parameters = new Dictionary<string, object>();
            parameters["text"] = text;
            if (png != null) parameters["png"] = png;
            parameters["sessionId"] = activeSessionId;
            lastMode = normal ? "normal" : answerMode;
            lastSession = activeSessionId;
            parameters["mode"] = lastMode;
            parameters["background"] = notify || hideSent;
            bridge.Request("submit", parameters, delegate(Dictionary<string, object> response)
            {
                try
                {
                    if (!IsDisposed)
                    {
                        BeginInvoke(new Action(delegate { HandleSubmitResponse(response, titleAtSend); }));
                    }
                }
                catch { }
            });
        }

        private void HandleSubmitResponse(Dictionary<string, object> response, string titleAtSend)
        {
            if (mode != Mode.Sending) return;
            bool ok = false;
            if (response != null)
            {
                object raw;
                if (response.TryGetValue("ok", out raw) && raw is bool) ok = (bool)raw;
            }
            Dictionary<string, object> value = response == null ? null : Bridge.GetObject(response, "value");
            Dictionary<string, object> error = response == null ? null : Bridge.GetObject(response, "error");
            if (ok)
            {
                string title = titleAtSend;
                if (value != null)
                {
                    string fromResponse = Bridge.GetString(value, "title");
                    if (!string.IsNullOrEmpty(fromResponse)) title = fromResponse;
                }
                mode = Mode.Input;
                input.ReadOnly = false;
                sentTitle = title;
                errorMessage = null;
                errorRetry = false;
                errorNoSession = false;
                AcceptedDraft(lastSession);
                Relayout();
                Invalidate();
                if (Visible && lastSession == activeSessionId)
                {
                    if (hideSent) { if (dockSide != 0) Fold(); else HideQuick(); }
                    else input.Focus();
                }
                return;
            }

            if (lastSession != activeSessionId) { mode = Mode.Input; input.ReadOnly = false; Relayout(); Invalidate(); return; }
            string code = error == null ? "" : Bridge.GetString(error, "code");
            string message = error == null ? "" : Bridge.GetString(error, "message");
            mode = Mode.Input;
            input.ReadOnly = false;
            if (code == "quick-awake/unknown" || code == "quick-awake/changed" || code == "quick-awake/transport")
            {
                errorMessage = code == "quick-awake/transport" ? "连接中断，请先到 DSH 核对发送结果。" : message;
                errorRetry = false;
            }
            else if (code == "quick-awake/no-session")
            {
                activeSessionId = null;
                activeTitle = null;
                errorMessage = "会话不可用，请重新选择或新建会话。";
                errorRetry = false;
                errorNoSession = true;
            }
            else if (code == "quick-awake/empty")
            {
                errorMessage = null;
            }
            else if (code == "quick-awake/too-long")
            {
                errorMessage = "内容太长，请分几次发送。";
                errorRetry = false;
            }
            else
            {
                errorMessage = string.IsNullOrEmpty(message) ? "发送失败，请重试。" : "发送失败：" + message;
                errorRetry = true;
            }
            Relayout();
            Invalidate();
        }

        private void Retry()
        {
            if (mode != Mode.Input) return;
            errorMessage = null;
            errorRetry = false;
            errorNoSession = false;
            Relayout();
            Invalidate();
            input.Focus();
            if (lastSession != activeSessionId) { errorMessage = "目标已变更，请确认后重新发送。"; Relayout(); Invalidate(); return; }
            string saved = answerMode;
            answerMode = lastMode;
            Submit();
            answerMode = saved;
        }

        public void HandleSetShortcut(Dictionary<string, object> parameters, Action<Dictionary<string, object>, string, string> respond)
        {
            bool enable = true;
            object raw;
            if (parameters != null && parameters.TryGetValue("enabled", out raw) && raw is bool) enable = (bool)raw;
            string shortcut = parameters == null ? null : Bridge.GetString(parameters, "shortcut");
            Dictionary<string, object> result = new Dictionary<string, object>();
            if (!enable)
            {
                if (registered) { Native.UnregisterHotKey(Handle, HotkeyId); registered = false; }
                currentShortcut = null;
                result["registered"] = false;
                respond(result, null, null);
                return;
            }
            uint mods;
            uint vk;
            if (shortcut == null || !TryParseShortcut(shortcut, out mods, out vk))
            {
                result["registered"] = registered;
                respond(result, "invalid-shortcut", "Invalid shortcut.");
                return;
            }
            bool hadPrevious = registered;
            string previous = currentShortcut;
            if (registered) { Native.UnregisterHotKey(Handle, HotkeyId); registered = false; }
            bool ok = Native.RegisterHotKey(Handle, HotkeyId, mods | ModNoRepeat, vk);
            if (!ok)
            {
                int errorCode = Marshal.GetLastWin32Error();
                bool restored = false;
                if (hadPrevious && !string.IsNullOrEmpty(previous))
                {
                    uint previousMods;
                    uint previousVk;
                    if (TryParseShortcut(previous, out previousMods, out previousVk))
                    {
                        restored = Native.RegisterHotKey(Handle, HotkeyId, previousMods | ModNoRepeat, previousVk);
                    }
                }
                registered = restored;
                result["registered"] = registered;
                result["restored"] = restored;
                respond(result, "shortcut-conflict", "RegisterHotKey failed with Win32 error " + errorCode.ToString(CultureInfo.InvariantCulture));
                return;
            }
            registered = true;
            currentShortcut = shortcut;
            result["registered"] = true;
            result["shortcut"] = shortcut;
            respond(result, null, null);
        }

        private static bool TryParseShortcut(string shortcut, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            if (string.IsNullOrEmpty(shortcut)) return false;
            string[] parts = shortcut.Split('+');
            string main = null;
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                string low = part.ToLowerInvariant();
                if (low == "win" || low == "super") mods |= ModWin;
                else if (low == "ctrl" || low == "control") mods |= ModControl;
                else if (low == "alt") mods |= ModAlt;
                else if (low == "shift") mods |= ModShift;
                else
                {
                    if (main != null) return false;
                    main = part;
                }
            }
            if (main == null) return false;
            if (main.Length == 1)
            {
                char c = char.ToUpperInvariant(main[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) { vk = (uint)c; return true; }
                return false;
            }
            string upper = main.ToUpperInvariant();
            if (upper.Length >= 2 && upper[0] == 'F')
            {
                int number;
                if (int.TryParse(upper.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 1 && number <= 24)
                {
                    vk = (uint)(0x70 + number - 1);
                    return true;
                }
            }
            switch (upper)
            {
                case "SPACE": vk = 0x20; return true;
                case "ENTER": vk = 0x0D; return true;
                case "TAB": vk = 0x09; return true;
                case "BACKSPACE": vk = 0x08; return true;
                case "DELETE": vk = 0x2E; return true;
                case "INSERT": vk = 0x2D; return true;
                case "HOME": vk = 0x24; return true;
                case "END": vk = 0x23; return true;
                case "PAGEUP": vk = 0x21; return true;
                case "PAGEDOWN": vk = 0x22; return true;
                case "UP": vk = 0x26; return true;
                case "DOWN": vk = 0x28; return true;
                case "LEFT": vk = 0x25; return true;
                case "RIGHT": vk = 0x27; return true;
                case "ESC": vk = 0x1B; return true;
            }
            return false;
        }

        private IntPtr FindDshWindow()
        {
            IntPtr best = IntPtr.Zero;
            long bestScore = 0;
            IntPtr other = IntPtr.Zero;
            long otherScore = 0;
            Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                StringBuilder cls = new StringBuilder(80);
                Native.GetClassName(hWnd, cls, cls.Capacity);
                if (cls.ToString().IndexOf("Chrome_WidgetWin", StringComparison.Ordinal) < 0) return true;
                uint pid;
                Native.GetWindowThreadProcessId(hWnd, out pid);
                bool iconic = Native.IsIconic(hWnd);
                Native.RECT rect;
                if (!Native.GetWindowRect(hWnd, out rect)) return true;
                long width = rect.Right - rect.Left;
                long height = rect.Bottom - rect.Top;
                if (!iconic && (width < 400 || height < 300)) return true;
                long score = iconic ? 100000000L : width * height;
                bool visible = Native.IsWindowVisible(hWnd);
                if (!visible && !iconic) score -= 1000;
                if (dshPid != 0 && pid == dshPid)
                {
                    if (score > bestScore) { bestScore = score; best = hWnd; }
                }
                else
                {
                    StringBuilder title = new StringBuilder(256);
                    Native.GetWindowText(hWnd, title, title.Capacity);
                    string t = title.ToString();
                    if (t.IndexOf("DeepSeek", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("DSH", StringComparison.Ordinal) >= 0)
                    {
                        if (score > otherScore) { otherScore = score; other = hWnd; }
                    }
                }
                return true;
            }, IntPtr.Zero);
            if (best != IntPtr.Zero) return best;
            if (other != IntPtr.Zero) return other;
            try
            {
                System.Diagnostics.Process[] processes = System.Diagnostics.Process.GetProcessesByName("DeepSeek Harness");
                for (int i = 0; i < processes.Length; i++)
                {
                    if (processes[i].MainWindowHandle != IntPtr.Zero) return processes[i].MainWindowHandle;
                }
            }
            catch { }
            return IntPtr.Zero;
        }

        private void OpenMain()
        {
            IntPtr target = FindDshWindow();
            if (target != IntPtr.Zero)
            {
                if (Native.IsIconic(target)) Native.ShowWindow(target, 9);
                else Native.ShowWindow(target, 5);
                Native.BringWindowToTop(target);
                Native.SetForegroundWindow(target);
            }
            HideQuick();
        }

        private void FormMouseMove(object sender, MouseEventArgs e)
        {
            if (dragging)
            {
                Point screen = PointToScreen(e.Location);
                int nx = dragStartLocation.X + (screen.X - dragStartScreen.X);
                int ny = dragStartLocation.Y + (screen.Y - dragStartScreen.Y);
                if (nx != Left || ny != Top)
                {
                    movedDuringDrag = true;
                    Rectangle area = Screen.FromPoint(screen).WorkingArea;
                    nx = Math.Max(area.Left, Math.Min(nx, area.Right - Width));
                    ny = Math.Max(area.Top, Math.Min(ny, area.Bottom - Height));
                    Location = new Point(nx, ny);
                    userPositioned = true;
                    int side = NearestEdge(Bounds, area);
                    if (side != candidateSide) { candidateSide = side; Invalidate(); }
                }
                return;
            }
            if (pickerOpen)
            {
                int over = PickerRowAt(e.Location);
                if (over >= 0)
                {
                    int idx = pickerScroll + over;
                    if (idx != pickerIndex) { pickerIndex = idx; Invalidate(); }
                }
            }
            bool clickable = (png != null && imageRect.Contains(e.Location)) || modeRect.Contains(e.Location)
                || (HasReply() && (copyRect.Contains(e.Location) || expandRect.Contains(e.Location) || openRect.Contains(e.Location)))
                || (available && !targetRect.IsEmpty && targetRect.Contains(e.Location))
                || (!newRect.IsEmpty && newRect.Contains(e.Location) && !creatingSession)
                || (!sendRect.IsEmpty && sendRect.Contains(e.Location) && SendButtonActive())
                || (!closeRect.IsEmpty && closeRect.Contains(e.Location))
                || (!retryRect.IsEmpty && retryRect.Contains(e.Location) && errorRetry)
                || (pickerOpen && PickerRowAt(e.Location) >= 0);
            Cursor desired = clickable ? Cursors.Hand : (pickerOpen ? Cursors.Default : Cursors.SizeAll);
            if (Cursor != desired) Cursor = desired;
        }

        private void FormMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (png != null && imageRect.Contains(e.Location) && mode == Mode.Input)
            {
                png = null; Relayout(); Invalidate(); return;
            }
            if (modeRect.Contains(e.Location))
            {
                answerMode = answerMode == "brief" ? "normal" : answerMode == "normal" ? "detail" : "brief";
                SaveWindow();
                Invalidate(); return;
            }
            if (HasReply() && copyRect.Contains(e.Location))
            {
                try { if (replyText.Length > 0) { Clipboard.SetText(replyText); copied = true; } }
                catch (ExternalException) { errorMessage = "剪贴板正忙，请再试一次。"; Relayout(); }
                Invalidate(); return;
            }
            if (HasReply() && expandRect.Contains(e.Location))
            {
                expanded = !expanded;
                Relayout(); Invalidate();
                if (expanded) readerBox.Focus(); else input.Focus();
                return;
            }
            if (HasReply() && openRect.Contains(e.Location))
            {
                SendHostRequest("openMain", new Dictionary<string, object> { { "sessionId", activeSessionId } },
                    delegate(Dictionary<string, object> result) {
                        if (ResponseOk(result)) OpenMain();
                        else { errorMessage = ResponseError(result); Relayout(); Invalidate(); }
                    });
                return;
            }
            if (pickerOpen)
            {
                int row = PickerRowAt(e.Location);
                if (row >= 0) { ChooseSession(pickerScroll + row); return; }
            }
            if (available && !targetRect.IsEmpty && targetRect.Contains(e.Location)) { OpenPicker(); return; }
            if (!newRect.IsEmpty && newRect.Contains(e.Location)) { NewSession(); return; }
            if (!sendRect.IsEmpty && sendRect.Contains(e.Location)) { OnSendButton(); return; }
            if (!closeRect.IsEmpty && closeRect.Contains(e.Location)) { HideQuick(); return; }
            if (!retryRect.IsEmpty && retryRect.Contains(e.Location) && errorRetry)
            {
                Retry();
                return;
            }
            if (pickerOpen) { ClosePicker(); return; }
            // Any remaining Form background is a drag handle: the hint row and its
            // six-dot grip, the reply card, error text and the window padding.
            if (transition != 0) StopDockMotion();
            movedDuringDrag = false;
            dragging = true;
            dragStartScreen = PointToScreen(e.Location);
            dragStartLocation = Location;
            Capture = true;
            Cursor = Cursors.SizeAll;
        }

        private void FormMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && dragging)
            {
                dragging = false;
                Capture = false;
                Rectangle area = Screen.FromControl(this).WorkingArea;
                candidateSide = 0;
                Invalidate();
                if (!movedDuringDrag) return;
                dockSide = NearestEdge(Bounds, area);
                if (dockSide != 0) AlignDock(area);
                else Undock();
                if (Math.Abs(Top - area.Top) < Px(12f)) Top = area.Top;
                if (Math.Abs(Bottom - area.Bottom) < Px(12f)) Top = area.Bottom - Height;
                SaveWindow();
                if (dockSide != 0) Fold();
            }
        }

        private int KeycapWidth(Graphics g, string text)
        {
            Size size = TextRenderer.MeasureText(g, text, kbdFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return size.Width + Px(8f);
        }

        private void DrawKeycap(Graphics g, string text, int left, int top, int height)
        {
            int width = KeycapWidth(g, text);
            int keyHeight = Math.Max(Px(18f), LineHeight(kbdFont) + Px(2f));
            Rectangle rect = new Rectangle(left, top + (height - keyHeight) / 2, width, keyHeight);
            using (GraphicsPath path = Rounded(rect, Px(4f)))
            using (Pen pen = new Pen(colorBorder, 1f))
            {
                g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, text, kbdFont, rect, colorMuted, TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        private void DrawInputButtons(Graphics g)
        {
            if (sendRect.IsEmpty || closeRect.IsEmpty) return;
            bool active = SendButtonActive();
            int brightness = (colorBrand.R * 299 + colorBrand.G * 587 + colorBrand.B * 114) / 1000;
            Color sendGlyph = active
                ? (brightness > 165 ? Color.FromArgb(28, 30, 36) : Color.White)
                : colorMuted;
            Color sendFill = active ? colorBrand : Blend(Color.FromArgb(20, colorMuted), colorBg);
            using (GraphicsPath path = Rounded(sendRect, Px(13.5f)))
            {
                using (SolidBrush fill = new SolidBrush(sendFill)) g.FillPath(fill, path);
                if (!active)
                {
                    using (Pen pen = new Pen(Blend(Color.FromArgb(46, colorMuted), colorBg), 1f)) g.DrawPath(pen, path);
                }
            }
            float cx = sendRect.Left + sendRect.Width / 2f;
            float cy = sendRect.Top + sendRect.Height / 2f;
            float arm = Px(5f);
            using (Pen arrow = new Pen(sendGlyph, Px(1.7f)))
            {
                arrow.StartCap = LineCap.Round;
                arrow.EndCap = LineCap.Round;
                arrow.LineJoin = LineJoin.Round;
                g.DrawLine(arrow, cx, cy + arm, cx, cy - arm);
                g.DrawLine(arrow, cx - arm, cy - arm + Px(4.6f), cx, cy - arm);
                g.DrawLine(arrow, cx + arm, cy - arm + Px(4.6f), cx, cy - arm);
            }

            using (GraphicsPath path = Rounded(closeRect, Px(13.5f)))
            {
                using (SolidBrush fill = new SolidBrush(Blend(Color.FromArgb(14, colorMuted), colorBg))) g.FillPath(fill, path);
                using (Pen pen = new Pen(Blend(Color.FromArgb(54, colorMuted), colorBg), 1f)) g.DrawPath(pen, path);
            }
            float xcx = closeRect.Left + closeRect.Width / 2f;
            float xcy = closeRect.Top + closeRect.Height / 2f;
            float xr = Px(4.2f);
            using (Pen cross = new Pen(colorMuted, Px(1.6f)))
            {
                cross.StartCap = LineCap.Round;
                cross.EndCap = LineCap.Round;
                g.DrawLine(cross, xcx - xr, xcy - xr, xcx + xr, xcy + xr);
                g.DrawLine(cross, xcx - xr, xcy + xr, xcx + xr, xcy - xr);
            }
        }

        private void DrawReplyPanel(Graphics g)
        {
            if (!HasReply() || replyRect.IsEmpty) return;
            using (GraphicsPath path = Rounded(replyRect, Px(11f)))
            {
                using (SolidBrush fill = new SolidBrush(Blend(Color.FromArgb(16, colorText), colorBg))) g.FillPath(fill, path);
                using (Pen pen = new Pen(colorBorder, 1f)) g.DrawPath(pen, path);
            }
            int padX = Px(14f);
            int y = replyRect.Top + Px(10f);
            int labelH = LineHeight(hintFont);
            TextRenderer.DrawText(g, replyStatus == "saved" ? "上次回复" : replyStatus == "streaming" ? "DSH 正在回复…" : "DSH 回复", hintFont, new Rectangle(replyRect.Left + padX, y, replyRect.Width - padX * 2, labelH), colorMuted, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            openRect = new Rectangle(replyRect.Right - padX - Px(44f), y, Px(44f), labelH);
            expandRect = new Rectangle(openRect.Left - Px(48f), y, Px(48f), labelH);
            copyRect = new Rectangle(expandRect.Left - Px(52f), y, Px(52f), labelH);
            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, "打开", hintFont, openRect, colorBrand, flags);
            TextRenderer.DrawText(g, expanded ? "收起" : "展开", hintFont, expandRect, colorBrand, flags);
            TextRenderer.DrawText(g, copied ? "已复制" : "复制", hintFont, copyRect, replyText.Length > 0 ? colorBrand : colorMuted, flags);
            if (expanded) return;
            y += labelH + Px(4f);
            int bodyH = replyRect.Bottom - Px(11f) - y;
            Color bodyColor = replyStatus == "error" ? colorError : (replyStatus == "done" ? colorText : colorMuted);
            TextRenderer.DrawText(g, ReplyBody(), replyFont, new Rectangle(replyRect.Left + padX, y, replyRect.Width - padX * 2, Math.Max(1, bodyH)), bodyColor, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl);
        }

        private const TextFormatFlags RowFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

        private int LabelWidth(Graphics g, string text)
        {
            return TextRenderer.MeasureText(g, text, hintFont, new Size(int.MaxValue, int.MaxValue), RowFlags).Width;
        }

        private void PaintChip(Graphics g, Rectangle box, bool accent, bool selected)
        {
            bool hover = box.Contains(PointToClient(Cursor.Position));
            Color ink = accent || selected ? colorBrand : colorText;
            int alpha = (accent ? 24 : 10) + (hover || selected ? 14 : 0);
            using (var path = Rounded(box, Px(8f)))
            using (var fill = new SolidBrush(Blend(Color.FromArgb(alpha, ink), colorBg)))
            using (var border = new Pen(selected ? colorBrand : Blend(Color.FromArgb(accent ? 48 : 23, ink), colorBg)))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }

        private void DrawControlsRow(Graphics g)
        {
            PaintChip(g, targetRect, false, pickerOpen);
            PaintChip(g, newRect, false, false);
            PaintChip(g, modeRect, true, false);
            int cy = targetRect.Top + targetRect.Height / 2;
            int x = targetRect.Left + Px(11f);
            // Reserve separate space for the chat icon and chevron even with a very long title.
            using (var pen = new Pen(colorMuted, Math.Max(1f, S * 1.3f)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                using (var bubble = Rounded(new Rectangle(x, cy - Px(6f), Px(14f), Px(10f)), Px(3f)))
                    g.DrawPath(pen, bubble);
                g.DrawLine(pen, x + Px(6f), cy + Px(4f), x + Px(3f), cy + Px(7f));
                int right = targetRect.Right - Px(15f);
                int dy = pickerOpen ? -Px(2f) : Px(2f);
                g.DrawLines(pen, new Point[] { new Point(right - Px(4f), cy - dy), new Point(right, cy + dy), new Point(right + Px(4f), cy - dy) });
            }
            string title = !available ? "当前不可用" : !HasActive() ? "选择会话" :
                string.IsNullOrEmpty(activeTitle) ? "当前会话" : activeTitle;
            Rectangle titleArea = new Rectangle(targetRect.Left + Px(33f), targetRect.Top,
                targetRect.Width - Px(62f), targetRect.Height);
            TextRenderer.DrawText(g, title, rowFont, titleArea, available ? colorText : colorMuted, RowFlags | TextFormatFlags.EndEllipsis);
            Color action = available && !creatingSession ? colorText : colorMuted;
            if (creatingSession)
                TextRenderer.DrawText(g, "创建中", hintFont, newRect, action, RowFlags | TextFormatFlags.HorizontalCenter);
            else
            {
                int plus = newRect.Left + Px(18f);
                using (var pen = new Pen(action, 1.4f * S))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, plus - Px(5f), cy, plus + Px(5f), cy);
                    g.DrawLine(pen, plus, cy - Px(5f), plus, cy + Px(5f));
                }
                TextRenderer.DrawText(g, "新建", rowFont, new Rectangle(newRect.Left + Px(31f), newRect.Top, newRect.Width - Px(32f), newRect.Height), action, RowFlags);
            }
            string label = answerMode == "brief" ? "速答" : answerMode == "normal" ? "普通" : "详细";
            Color accent = colorBrand;
            if (Math.Abs(colorBrand.GetBrightness() - colorBg.GetBrightness()) < .30f)
                accent = Blend(Color.FromArgb(145, colorText), colorBrand);
            int bx = modeRect.Left + Px(17f);
            using (var pen = new Pen(accent, S * 1.4f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                for (int i = -1; i <= 1; i++)
                    g.DrawLine(pen, bx + i * Px(4f), cy - Px(i == 0 ? 6f : 3f), bx + i * Px(4f), cy + Px(i == 0 ? 6f : 3f));
            }
            TextRenderer.DrawText(g, label, rowFont, new Rectangle(modeRect.Left + Px(30f), modeRect.Top,
                modeRect.Width - Px(31f), modeRect.Height), accent, RowFlags);
            DrawFooter(g);
        }

        private void DrawFooter(Graphics g)
        {
            int left = footerRect.Left;
            int y = footerRect.Top, h = footerRect.Height;
            int grip = footerRect.Right - Px(13f);
            DrawDragGrip(g, grip, y, h);
            int right = grip - Px(10f);
            usageRect = shortcutsRect = Rectangle.Empty;
            if (usageTokens >= 0)
            {
                string count = usageTokens.ToString("N0", CultureInfo.InvariantCulture);
                string usage = "上轮  " + count + " tokens";
                if (LabelWidth(g, usage) > footerRect.Width - Px(172f)) usage = count + " tokens";
                int w = LabelWidth(g, usage) + Px(2f);
                usageRect = new Rectangle(right - w, y, w, h);
                TextRenderer.DrawText(g, usage, hintFont, usageRect, colorMuted, RowFlags | TextFormatFlags.Right);
                right = usageRect.Left - Px(14f);
            }
            if (!imageRect.IsEmpty)
            {
                TextRenderer.DrawText(g, "图片  ×", hintFont, imageRect, colorText, RowFlags);
                left = imageRect.Right;
            }
            int remaining = right - left;
            string status = mode == Mode.Sending ? "正在发送…" : !available ? "" :
                pickerOpen ? "↑ ↓ 选择     Enter 确认" : !HasActive() ? "Enter 选择会话" : null;
            if (status != null)
            {
                if (LabelWidth(g, status) <= remaining)
                    TextRenderer.DrawText(g, status, hintFont, new Rectangle(left, y, remaining, h), colorMuted, RowFlags);
                return;
            }
            int origin = left;
            string[] keys = { "Enter", "Shift+Enter" };
            string[] actions = { "发送", "换行" };
            for (int i = 0; i < keys.Length; i++)
            {
                int keyW = KeycapWidth(g, keys[i]);
                int textW = LabelWidth(g, actions[i]) + Px(2f);
                int end = left + keyW + Px(6f) + textW;
                if (end > right) break;
                DrawKeycap(g, keys[i], left, y, h);
                TextRenderer.DrawText(g, actions[i], hintFont, new Rectangle(end - textW, y, textW, h), colorMuted, RowFlags);
                shortcutsRect = new Rectangle(origin, y, end - origin, h);
                left = end + Px(14f);
            }
        }

        private void DrawDragGrip(Graphics g, int left, int top, int height)
        {
            // Six dots (2 columns x 3 rows) hint that the surrounding surface can be dragged.
            int dot = Px(2.6f);
            int gapX = Px(5.6f);
            int gapY = Px(5.4f);
            float y0 = top + (height - gapY * 2) / 2f - dot / 2f;
            float x0 = left + Px(2f);
            using (SolidBrush brush = new SolidBrush(Blend(Color.FromArgb(135, colorMuted), colorBg)))
            {
                for (int row = 0; row < 3; row++)
                {
                    for (int col = 0; col < 2; col++)
                    {
                        g.FillEllipse(brush, x0 + col * gapX, y0 + row * gapY, dot, dot);
                    }
                }
            }
        }

        private void DrawErrorLine(Graphics g)
        {
            if (errorMessage == null) return;
            int width = ClientSize.Width;
            int pad = Px(16f);
            int y = footerRect.Bottom + Px(6f);
            int rowH = Px(18f);
            int right = width - pad;
            int textRight = right;
            retryRect = Rectangle.Empty;
            if (errorRetry)
            {
                string retryText = "重试";
                Size retrySize = TextRenderer.MeasureText(g, retryText, errorFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                int retryLeft = right - retrySize.Width;
                Rectangle area = new Rectangle(retryLeft - Px(4f), y, retrySize.Width + Px(8f), rowH);
                retryRect = area;
                TextRenderer.DrawText(g, retryText, errorFont, new Rectangle(retryLeft, y, retrySize.Width + 2, rowH), colorError, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                using (Pen underline = new Pen(colorError, 1f))
                {
                    int lineY = y + rowH - Px(3f);
                    g.DrawLine(underline, retryLeft, lineY, retryLeft + retrySize.Width, lineY);
                }
                textRight = retryLeft - Px(12f);
            }
            int textWidth = Math.Max(Px(40f), textRight - pad);
            TextRenderer.DrawText(g, errorMessage, errorFont, new Rectangle(pad, y, textWidth, rowH), colorError, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawPickerPanel(Graphics g)
        {
            if (!pickerOpen || pickerRect.IsEmpty) return;
            using (GraphicsPath path = Rounded(pickerRect, Px(10f)))
            {
                using (SolidBrush fill = new SolidBrush(Blend(Color.FromArgb(20, colorText), colorBg))) g.FillPath(fill, path);
                using (Pen pen = new Pen(colorBorder, 1f)) g.DrawPath(pen, path);
            }
            int padY = Px(8f);
            int rowH = Px(30f);
            int rowX = pickerRect.Left + Px(6f);
            int rowW = pickerRect.Width - Px(12f);
            if (sessions.Count == 0)
            {
                string emptyText = refreshingSessions ? "正在加载会话…" : "暂无可用会话";
                TextRenderer.DrawText(g, emptyText, hintFont, new Rectangle(pickerRect.Left + Px(14f), pickerRect.Top + padY, pickerRect.Width - Px(28f), rowH), colorMuted, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }
            int visible = Math.Min(PickerVisibleRows, sessions.Count);
            int maxScroll = Math.Max(0, sessions.Count - PickerVisibleRows);
            if (pickerScroll > maxScroll) pickerScroll = maxScroll;
            if (pickerScroll < 0) pickerScroll = 0;
            for (int r = 0; r < visible; r++)
            {
                int idx = pickerScroll + r;
                if (idx >= sessions.Count) break;
                Dictionary<string, object> row = sessions[idx];
                string id = Bridge.GetString(row, "sessionId");
                if (id == null) id = "";
                string title = Bridge.GetString(row, "title");
                if (string.IsNullOrEmpty(title)) title = "未命名会话";
                object runningRaw;
                bool running = row.TryGetValue("running", out runningRaw) && runningRaw is bool && (bool)runningRaw;
                Rectangle rect = new Rectangle(rowX, pickerRect.Top + padY + r * rowH, rowW, rowH);
                pickerRowRects.Add(rect);
                bool highlighted = idx == pickerIndex;
                bool isTarget = HasActive() && id == activeSessionId;
                bool isViewing = !string.IsNullOrEmpty(viewingSessionId) && id == viewingSessionId;
                if (highlighted || isTarget)
                {
                    using (GraphicsPath rowPath = Rounded(rect, Px(6f)))
                    using (SolidBrush fill = new SolidBrush(Blend(Color.FromArgb(highlighted ? 36 : 16, colorBrand), colorBg)))
                    {
                        g.FillPath(fill, rowPath);
                    }
                }
                int textLeft = rect.Left + Px(10f);
                if (running)
                {
                    int dot = Px(6f);
                    using (SolidBrush dotBrush = new SolidBrush(colorBrand))
                    {
                        g.FillEllipse(dotBrush, textLeft, rect.Top + (rect.Height - dot) / 2, dot, dot);
                    }
                    textLeft += dot + Px(6f);
                }
                string tags = "";
                if (isTarget) tags = "已选";
                if (isViewing) tags = tags.Length > 0 ? tags + " · 当前" : "当前";
                int tagW = 0;
                if (tags.Length > 0)
                {
                    Size tagSize = TextRenderer.MeasureText(g, tags, hintFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    tagW = tagSize.Width + Px(10f);
                    TextRenderer.DrawText(g, tags, hintFont, new Rectangle(rect.Right - tagW - Px(4f), rect.Top, tagW, rect.Height), colorMuted, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                int titleW = Math.Max(Px(40f), rect.Right - textLeft - tagW - Px(6f));
                TextRenderer.DrawText(g, title, rowFont, new Rectangle(textLeft, rect.Top, titleW, rect.Height), highlighted ? colorBrand : colorText, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            linkRect = Rectangle.Empty;
            retryRect = Rectangle.Empty;
            pickerRowRects.Clear();
            if (HasReply()) DrawReplyPanel(g);
            DrawControlsRow(g);
            DrawErrorLine(g);
            if (pickerOpen) DrawPickerPanel(g);
            DrawInputButtons(g);
            Color borderColor = input.Focused ? colorBorderStrong : colorBorder;
            using (GraphicsPath path = Rounded(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), Px(16f)))
            using (Pen pen = new Pen(borderColor, 1f))
            {
                g.DrawPath(pen, path);
            }
            if (dragging && candidateSide != 0)
            {
                int x = candidateSide < 0 ? Px(5f) : Width - Px(5f);
                using (Pen guide = new Pen(colorBrand, Px(4f)))
                {
                    guide.StartCap = guide.EndCap = LineCap.Round;
                    g.DrawLine(guide, x, Px(26f), x, Height - Px(26f));
                }
            }
        }
    }

    /// <summary>A borderless multiline edit that draws its cue text itself (EM_SETCUEBANNER is single-line only).</summary>
    internal sealed class PlaceholderTextBox : TextBox
    {
        public string Placeholder = "";
        public Color PlaceholderColor = Color.Gray;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            bool printing = (m.Msg == 0x0317 || m.Msg == 0x0318) && m.WParam != IntPtr.Zero;
            if ((m.Msg == 0x000F || printing) && TextLength == 0 && Placeholder.Length > 0 && ClientSize.Width > 4 && ClientSize.Height > 4)
            {
                try
                {
                    using (Graphics g = printing ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(Handle))
                    {
                        TextRenderer.DrawText(
                            g,
                            Placeholder,
                            Font,
                            new Rectangle(1, 0, ClientSize.Width - 2, ClientSize.Height),
                            PlaceholderColor,
                            TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
                catch { }
            }
        }
    }
}
