// Main.cs - 入口（单实例 Mutex）、主窗（托盘+日志+按钮）、监控线程、保活定时器、通知发送
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DDBOTManager
{
    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        internal const string TaskbarAppUserModelId = "DDBOT.Manager";

        internal static void ApplyTaskbarIdentity()
        {
            try { SetCurrentProcessExplicitAppUserModelID(TaskbarAppUserModelId); } catch { }
        }

        internal static void WakeExistingInstance()
        {
            try
            {
                // 先按新标题找；旧名（改名前的窗口）兜底——迁移期两个版本可能短暂共存
                IntPtr target = FindWindow(null, "DDBOT 管理器");
                if (target == IntPtr.Zero) target = FindWindow(null, "DDBOT 管理器 Beta");
                if (target != IntPtr.Zero)
                {
                    PostMessage(target, MainForm.ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
            }
            catch { }
            MessageBox.Show("DDBOT 管理器已在运行。", "提示");
        }

        [STAThread]
        static int Main(string[] args)
        {
            ApplyTaskbarIdentity();
            // 🔴 csc 编译的 exe 不带 TargetFrameworkAttribute 时，.NET 默认安全协议是
            //    Ssl3|Tls（不含 Tls12）——GitHub/镜像 CDN 全部要求 TLS1.2+，必须显式开启
            try
            {
                System.Net.ServicePointManager.SecurityProtocol =
                    System.Net.SecurityProtocolType.Tls12 | System.Net.SecurityProtocolType.Tls11 |
                    System.Net.SecurityProtocolType.Tls;
                System.Net.ServicePointManager.DefaultConnectionLimit = 16;
            }
            catch { }

            bool cliSelfUpdate = false;
            bool cliForce = false;
            bool cliWait = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--self-update", StringComparison.OrdinalIgnoreCase)) cliSelfUpdate = true;
                    else if (string.Equals(a, "--force", StringComparison.OrdinalIgnoreCase)) cliForce = true;
                    else if (string.Equals(a, "--wait", StringComparison.OrdinalIgnoreCase)) cliWait = true;
                }
            }

            bool createdNew;
            // 🔴 单实例用命名 Mutex；Global 被拒的环境回退 Local（审查 LOW）
            Mutex m = null;
            try { m = new Mutex(true, "Global\\DDBOTManagerBeta_SingleInstance", out createdNew); }
            catch
            {
                try { m = new Mutex(true, "Local\\DDBOTManagerBeta_SingleInstance", out createdNew); }
                catch (Exception ex)
                {
                    if (!cliSelfUpdate) MessageBox.Show("单实例互斥创建失败: " + ex.Message, "错误");
                    return 1;
                }
            }
            if (!createdNew)
            {
                try
                {
                    if (!m.WaitOne(500, false))
                    {
                        if (cliSelfUpdate)
                        {
                            Util.Init();
                            Util.ReadIni();
                            return SelfUpdate.TriggerRunningInstance(cliForce, cliWait);
                        }
                        WakeExistingInstance();
                        return 0;
                    }
                    createdNew = true;
                }
                catch (AbandonedMutexException) { createdNew = true; }
            }
            if (cliSelfUpdate)
            {
                try
                {
                    Util.Init();
                    Util.ReadIni();
                    return SelfUpdate.RunAutoUpdateSync(cliForce);
                }
                finally { if (createdNew) { try { m.ReleaseMutex(); } catch { } } }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 🔴 全局异常落盘：任何未处理异常写 crash.log 并继续（winexe 默认弹 WER 后静默退出，
            //    曾导致"点登录获取进程消失"无从定位）
            Application.ThreadException += (sender, e) => {
                try {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"),
                        DateTime.Now.ToString("HH:mm:ss") + " [ThreadException] " + e.Exception + "\r\n");
                } catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => {
                try {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"),
                        DateTime.Now.ToString("HH:mm:ss") + " [Unhandled] " + e.ExceptionObject + "\r\n");
                } catch { }
            };
            try { Application.Run(new MainForm()); }
            finally { if (createdNew) { try { m.ReleaseMutex(); } catch { } } }
            return 0;
        }
    }

    public class MonitorSnap
    {
        public bool Ready;   // 监控线程首拍落地前为 false——botTimer 不动作，防虚假崩溃邮件/误拉起
        public string DdText = "[..] DDBOT 检测中"; public bool DdRunning; public int DdPid;
        public string NapText = "[..] NapCat 检测中"; public bool NapRunning;
        public string DdsText = "[..] DD_Screen 检测中"; public bool DdsRunning;
        public string ServerText = "";

        // DDM-P01：MonitorLoop 每拍整体 new 一个新实例（不就地改字段），
        // 所以对外交付必须走浅拷贝——直接把 snap 引用交出去，读取期间被换掉不会崩，
        // 但字段级撕裂（DdRunning=true 读到、DdPid 还是旧值）会发生。HTTP /api/status 走拷贝。
        public MonitorSnap Copy()
        {
            MonitorSnap c = new MonitorSnap();
            c.Ready = Ready;
            c.DdText = DdText; c.DdRunning = DdRunning; c.DdPid = DdPid;
            c.NapText = NapText; c.NapRunning = NapRunning;
            c.DdsText = DdsText; c.DdsRunning = DdsRunning;
            c.ServerText = ServerText;
            return c;
        }
    }

    public class MainForm : Form
    {
        private Label statusLabel; private Label serverLabel; private TextBox logBox;
        private NotifyIcon tray; private ContextMenu trayMenu;
        private Button relayBtn; private Button topBtn; private Button stopBtn;
        private System.Windows.Forms.Timer statusTimer; private System.Windows.Forms.Timer botTimer;
        private int logShown = 0;
        private PictureBox titleAvatar;
        private ContextMenuStrip avatarMenu;
        private Icon avatarWindowIcon;
        private Icon avatarTrayIcon;
        private static readonly string[] AvatarChoices = { "04-normal", "04-night", "06-normal", "06-night" };

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        internal static readonly int ShowWindowMessage = RegisterWindowMessage("DDBOTManagerBeta_ShowWindow");
        private static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        internal bool TrayVisible { get { return tray != null && tray.Visible; } }
        internal Icon CurrentTrayIcon { get { return tray == null ? null : tray.Icon; } }

        private static Icon CreateAvatarIcon(Bitmap avatar, int size)
        {
            using (Bitmap bitmap = new Bitmap(avatar, size, size))
            {
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon source = Icon.FromHandle(handle)) return (Icon)source.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        private bool ApplyAvatar(string choice, bool save)
        {
            if (!AvatarChoices.Contains(choice)) choice = "04-normal";
            Bitmap next;
            using (Stream stream = typeof(MainForm).Assembly.GetManifestResourceStream("DDBOTManager.Avatars." + choice + ".png"))
            {
                if (stream == null) return false;
                using (Image original = Image.FromStream(stream)) next = new Bitmap(original, new Size(80, 80));
            }
            string previous = G.CfgGet("AvatarStyle");
            if (save)
            {
                G.CfgSet("AvatarStyle", choice);
                if (!Util.SaveCfg()) { G.CfgSet("AvatarStyle", previous ?? ""); next.Dispose(); return false; }
            }
            Image old = titleAvatar.Image;
            Icon oldWindowIcon = avatarWindowIcon;
            Icon oldTrayIcon = avatarTrayIcon;
            Icon nextWindowIcon = null;
            Icon nextTrayIcon = null;
            try
            {
                nextWindowIcon = CreateAvatarIcon(next, 32);
                if (tray != null) nextTrayIcon = CreateAvatarIcon(next, 16);
            }
            catch
            {
                next.Dispose();
                if (nextWindowIcon != null) nextWindowIcon.Dispose();
                if (nextTrayIcon != null) nextTrayIcon.Dispose();
                return false;
            }

            titleAvatar.Image = next; titleAvatar.Tag = choice;
            avatarWindowIcon = nextWindowIcon;
            Icon = nextWindowIcon;
            if (tray != null)
            {
                avatarTrayIcon = nextTrayIcon;
                tray.Icon = nextTrayIcon;
            }
            if (old != null) old.Dispose();
            if (oldWindowIcon != null) oldWindowIcon.Dispose();
            if (oldTrayIcon != null) oldTrayIcon.Dispose();
            foreach (ToolStripMenuItem item in avatarMenu.Items) item.Checked = (string)item.Tag == choice;
            return true;
        }

        private void BuildAvatar()
        {
            titleAvatar = new PictureBox { Name = "TitleAvatar", Location = new Point(8, 3), Size = new Size(42, 42),
                BackColor = NavBack, SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand, AccessibleName = "当前形象，点击更换" };
            avatarMenu = new ContextMenuStrip();
            avatarMenu.Renderer = new G.DarkMenuRenderer();
            avatarMenu.BackColor = Card;
            avatarMenu.ForeColor = Fg;
            string[] labels = { "04 白发 · 正常", "04 白发 · 睡眠", "06 红发 · 正常", "06 红发 · 睡眠" };
            for (int i = 0; i < AvatarChoices.Length; i++)
            {
                string choice = AvatarChoices[i];
                ToolStripMenuItem item = new ToolStripMenuItem(labels[i]) { Tag = choice, ForeColor = Fg, BackColor = Card };
                item.Click += delegate { if (!ApplyAvatar(choice, true)) MessageBox.Show("形象未更换：请检查配置是否可写，或重新获取完整的程序。", "更换形象失败"); };
                avatarMenu.Items.Add(item);
            }
            Button change = new Button { Name = "ChangeAvatar", Text = "更换形象 ▾", Location = new Point(452, 8), Size = new Size(106, 30),
                FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, ContextMenuStrip = avatarMenu, AccessibleName = "更换形象" };
            change.FlatAppearance.BorderSize = 0;
            change.FlatAppearance.MouseOverBackColor = NavHover;
            G.StyleRoundedButton(change, 6);
            change.Click += delegate { avatarMenu.Show(change, new Point(0, change.Height)); };
            titleAvatar.Click += delegate { avatarMenu.Show(titleAvatar, new Point(0, titleAvatar.Height)); };
            titleBar.Controls.Add(titleAvatar); titleBar.Controls.Add(change);
            ApplyAvatar(G.CfgGet("AvatarStyle"), false);
            Disposed += delegate
            {
                if (titleAvatar.Image != null) { titleAvatar.Image.Dispose(); titleAvatar.Image = null; }
                if (avatarWindowIcon != null) { avatarWindowIcon.Dispose(); avatarWindowIcon = null; }
                DisposeTray();
                avatarMenu.Dispose();
            };
        }
        private const int LogCapacity = 2000;   // 文本框保留的最大行数（超过走全量重建）

        [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public MainForm() : this(false) { }

        // Isolated UI fixtures use the real controls without relay, timers, or component launches.
        internal MainForm(bool uiOnly, bool withTray = false)
        {
            uiOnlyMode = uiOnly;
            if (uiOnly) { BuildUi(); if (withTray) BuildTray(); return; }
            Util.Init();
            SelfUpdate.MigrateLegacyName();   // R66.1 改名迁移：同目录旧名 exe 改名保留（不删用户旧程序）
            bool iniExisted = Util.ReadIni();
            if (!iniExisted)
            {
                Util.SaveCfg();
                G.Log("未找到配置文件，已生成含占位符的 ddbot-manager.ini，请在设置中填写");
            }
            if (G.CfgGet("Migrated") == "1")
            {
                G.Log("检测到迁移标记：这是迁移后的首次运行，路径已指向新位置，标记已重置");
                G.CfgSet("Migrated", ""); Util.SaveCfg();
            }
            BuildUi();
            BuildTray();
            G.UiForm = this;
            InstallYamlRepairConfirm();   // R6：生产安装"是否自动修复缩进"询问（测试经 ResetStatics 置 null 拒绝）
            // 🔴 主题修正：DarkMode_Explorer/DarkScrollbar 的 SetWindowTheme 需要句柄已创建——
            // BuildUi 时多数控件句柄未建，滚动条/箭头仍是浅色；Shown（句柄齐）后再应用一轮
            Shown += delegate { try { G.ApplyDarkThemeRecursive(this); } catch { } };
            // 新手教程：首次打开（ini 无 Onboarded 标记）时启动交互引导（Shown 后弹框，窗体已可见）
            Shown += delegate { try { Onboarding.MaybeStart(); } catch { } };
            // 中继先起（端口被占则提示并退出——单实例已由 Mutex 保证，撞端口=其他程序）
            Net.RelayStart(true);
            ResolveAllPathsSilent();
            if (G.CfgGet("AutoStart") == "1")
            {
                try { Util.SetAutoStart(true, true); } catch { }   // 静默补建（存在则不动），启动期不刷日志
            }
            // NapCat 掉线监控基线：首拍不发误报
            // DDM-P01 §1.3：与 MonitorLoop 同口径（boot 在 + QQ/WS），否则首拍就会"假掉线"或"假存活"
            MainForm.NapCatWasRunning = Util.IsNapCatAlive(null);
            try
            {
                string initQr = Util.EffectiveQrPngPath();
                if (!string.IsNullOrEmpty(initQr) && File.Exists(initQr))
                {
                    G.LastQrMtime = File.GetLastWriteTime(initQr);
                    lastObservedQrHash = QrPopup.ComputeFileHash(initQr);
                }
            }
            catch { }

            // 自动拉起 DDBOT（首启）
            bool init = false;
            try { init = Process.GetProcessesByName(G.DDBotExeName).Length > 0; } catch { }
            if (!init)
            {
                if (G.CfgGet("DDBotAutoPull") != "0") { G.Log("DDBOT 未运行，拉起..."); PullDDBot(); }
                else G.Log("DDBOT 未运行：自动拉起已关闭（设置-组件路径可开启），跳过首启拉起");
            }
            else G.Log("DDBOT 运行中");

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 2000;
            statusTimer.Tick += StatusTimerTick;
            statusTimer.Start();
            int botSec; if (!int.TryParse(G.CfgGet("BotCheckSec"), out botSec) || botSec < 3) botSec = 5;
            botTimer = new System.Windows.Forms.Timer();
            botTimer.Interval = botSec * 1000;
            botTimer.Tick += BotTimerTick;
            botTimer.Start();

            // 后台监控线程（WMI 全部离开 UI 线程，UI 只贴现成字符串）
            Thread mon = new Thread(MonitorLoop);
            mon.IsBackground = true;
            mon.Start();

            // DDM-P01 §1.2：HTTP 控制接口最后启动——它一活跃就要能读到上面所有已就绪的状态
            // （图标、路径、首轮监控）。失败只记日志降级，绝不影响管理器本体启动。
            try { Net.CtrlStart(); } catch (Exception ex) { G.Log("控制接口启动异常（已忽略）：" + ex.Message); }

            // R66：启动后延迟自动检查一次管理器更新（用户定版 30–60 秒；离开 UI 线程，失败只写日志）
            // 门禁与「上次检查时间」由 SelfUpdate.DoCheck 自己判断（≥7 天才真正查，手动点击不受门禁限制）
            try
            {
                if (G.CfgGet("ManagerAutoUpdateCheck") != "0")
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { Thread.Sleep(45000); } catch (Exception) { }
                        SelfUpdate.StartCheck(false);
                    });
                }
            }
            catch (Exception ex) { G.Log("自动更新检查启动异常（已忽略）：" + ex.Message); }
        }

        // ================= Beta UI：ALAS 式一体深色窗（无边框 + 自绘标题栏 + 侧边导航 + 卡片） =================
        private Panel navPanel, homePanel, cfgPanel, cmdPanel, pushPanel, consolePanel, titleBar;
        private CommandsPage cmdPage;
        private PushMonitorPage pushPage;
        private ConsoleHostPage consolePage;
        private Label stateDot = null, stateText = null;
        private G.DarkToggleSwitch homeAutoStartSwitch = null;
        private readonly bool uiOnlyMode = false;
        private ConfigForm cfgForm = null;
        private readonly List<Button> navBtns = new List<Button>();
        private static readonly string[] NavItems = { "主页", "组件路径", "邮件与通知", "机器人订阅", "命令定制", "版本更新", "推送监控", "组件终端" };
        private static readonly string[] NavPages = { "", "组件路径", "邮件与通知", "机器人订阅", "", "版本更新", "", "" };

        // ALAS 真值色板（dark-alas.css + 真机截图 2026-10-17 修正：中性灰 + 克制紫，否定旧蓝黑高对比）
        internal static readonly Color Back = Color.FromArgb(54, 57, 63);      // #36393F 主内容
        internal static readonly Color NavBack = Color.FromArgb(32, 34, 37);   // #202225 标题栏/侧栏
        internal static readonly Color NavHover = Color.FromArgb(64, 68, 75);  // #40444B hover/hr
        internal static readonly Color Card = Color.FromArgb(47, 49, 54);      // #2F3136 卡片/菜单
        internal static readonly Color Deep = Color.FromArgb(41, 43, 48);      // #292B30 输入/日志
        internal static readonly Color Line = Color.FromArgb(64, 68, 75);      // #40444B hr 分隔
        internal static readonly Color Border = Color.FromArgb(33, 38, 45);    // #21262D 细边界
        internal static readonly Color Accent = Color.FromArgb(122, 119, 187); // #7A77BB 识别紫
        internal static readonly Color AccentSoft = Color.FromArgb(154, 151, 208); // 浅紫（小字/日期可读）
        internal static readonly Color Fg = Color.FromArgb(201, 209, 217);     // #C9D1D9 正文
        internal static readonly Color FgDim = Color.FromArgb(173, 181, 189);  // #ADB5BD 次级
        internal static readonly Color Danger = Color.FromArgb(214, 100, 90);  // 危险动作红（收敛）
        const int TitleH = 48, NavW = 172;

        private void BuildUi()
        {
            Text = "DDBOT 管理器";
            FormBorderStyle = FormBorderStyle.None;   // 一体窗：无原生标题栏（自绘，见 titleBar）
            ClientSize = new Size(960, 700);
            MinimumSize = new Size(940, 680);
            MaximizedBounds = Screen.FromControl(this).WorkingArea;   // 最大化不盖任务栏
            StartPosition = FormStartPosition.Manual;
            Location = new Point(80, 40);
            Icon = SystemIcons.Application;
            BackColor = Back;

            // ---- 自绘标题栏（48px，Dock Top）----
            titleBar = new Panel();
            titleBar.Location = new Point(0, 0);
            titleBar.Size = new Size(ClientSize.Width, TitleH);
            titleBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            titleBar.BackColor = NavBack;   // ALAS Header #202225（与内容 #36393F 分层）
            Controls.Add(titleBar);
            BuildAvatar();

            Label tbLogo = new Label();
            tbLogo.Text = "DDBOT 管理器";
            tbLogo.Font = new Font("Microsoft YaHei UI", 11, FontStyle.Bold);
            tbLogo.ForeColor = Fg;
            tbLogo.BackColor = NavBack;
            tbLogo.AutoSize = true;
            tbLogo.Location = new Point(58, 13);
            titleBar.Controls.Add(tbLogo);
            stateDot = new Label();
            stateDot.Size = new Size(10, 10);
            stateDot.Location = new Point(196, 20);
            stateDot.BackColor = Color.FromArgb(120, 130, 145);
            titleBar.Controls.Add(stateDot);
            stateText = new Label();
            stateText.Text = "检测组件状态…";
            stateText.Font = new Font("Microsoft YaHei UI", 9);
            stateText.ForeColor = FgDim;
            stateText.BackColor = NavBack;
            stateText.AutoSize = false;
            stateText.Size = new Size(232, 22);
            stateText.Location = new Point(212, 16);
            titleBar.Controls.Add(stateText);

            // 窗口控制按钮（自绘 Label：─ □ ✕）
            AddTitleBtn("─", Width - 120, delegate { WindowState = FormWindowState.Minimized; });
            AddTitleBtn("□", Width - 80, delegate {
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            });
            // 🔴 Close() 编程调用的 CloseReason=None（非 UserClosing）会绕过 OnFormClosing 的
            // 确认分支直接关窗（进程悬挂无主窗）——✕ 必须手动走确认流程
            AddTitleBtn("✕", Width - 40, delegate {
                string choice = AskExitOrTray();
                if (choice == "exit") SafeExit();
                else if (choice == "min") Hide();
                // null（点掉弹窗）= 不关不藏
            }).ForeColor = Danger;
            // 右侧按钮需随窗口缩放贴右——锚点 Right
            foreach (Control c in titleBar.Controls)
                if ((c.Tag as string) == "tbtn") { c.Anchor = AnchorStyles.Top | AnchorStyles.Right; }   // 🔴 C#5 无 `is string s` 模式匹配

            // 顶栏拖动（MouseDown → ReleaseCapture + WM_NCLBUTTONDOWN HTCAPTION）
            titleBar.MouseDown += delegate {
                if (WindowState == FormWindowState.Maximized) return;
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            };
            // 🔴 拖动不得挂到 ─□✕ 控制按钮上：HTCAPTION 会把后续消息变成非客户区，
            // Button 的 Click 全被吞（用户实测点 ✕ 无反应）。只有非按钮的顶栏区域拖动。
            foreach (Control c in titleBar.Controls)
                if ((c.Tag as string) != "tbtn" && !(c is Button) && !(c is PictureBox)) c.MouseDown += delegate {
                    if (WindowState == FormWindowState.Maximized) return;
                    ReleaseCapture();
                    SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                };

            // ---- 左侧导航栏（Dock Left） ----
            // 🔴 多 Dock（Top+Left+Fill）的实际分配顺序与预期相反，content 被导航盖住左 172px
            //（截图实证：状态文字左半被裁）。全部改显式坐标 + Anchor，消除歧义。
            navPanel = new Panel();
            navPanel.Location = new Point(0, TitleH);
            navPanel.Size = new Size(NavW, ClientSize.Height - TitleH);
            navPanel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            navPanel.BackColor = NavBack;
            Controls.Add(navPanel);

            for (int i = 0; i < NavItems.Length; i++)
            {
                Button nb = new Button();
                nb.Text = NavItems[i];
                nb.TextAlign = ContentAlignment.MiddleLeft;
                nb.Padding = new Padding(22, 0, 0, 0);
                nb.Font = new Font("Microsoft YaHei UI", 10);
                nb.Size = new Size(NavW, 44);
                nb.Location = new Point(0, 12 + i * 46);
                nb.FlatStyle = FlatStyle.Flat;
                nb.FlatAppearance.BorderSize = 0;
                nb.BackColor = NavBack;
                nb.ForeColor = FgDim;
                nb.TabStop = true;
                nb.TabIndex = i;
                nb.AccessibleName = NavItems[i];
                int k = i;
                // 🔴 ALAS 导航选中样式（任务2）：**灰底不变**，左侧细紫条 + 紫色系文字——
                // 取消旧"整块亮蓝/紫背景"。Paint 在按钮表面画 3px 条（随选中状态重绘）
                nb.Paint += delegate(object s2, PaintEventArgs e2)
                {
                    if (navBtns.IndexOf(nb) == navSel)
                        using (SolidBrush br = new SolidBrush(Accent))
                            e2.Graphics.FillRectangle(br, 0, 8, 3, nb.Height - 16);
                };
                nb.Click += delegate { NavSelect(k); };
                nb.MouseEnter += delegate { if (navBtns.IndexOf(nb) != navSel) nb.BackColor = NavHover; };
                nb.MouseLeave += delegate { if (navBtns.IndexOf(nb) != navSel) nb.BackColor = NavBack; };
                navBtns.Add(nb);
                navPanel.Controls.Add(nb);
            }

            // 退出教程按钮（用户定版：左侧底部、退出管理器上面）——随时可放弃教程恢复自由操作
            Button exitTut = new Button();
            exitTut.Text = "退出教程";
            exitTut.TextAlign = ContentAlignment.MiddleLeft;
            exitTut.Padding = new Padding(22, 0, 0, 0);
            exitTut.Font = new Font("Microsoft YaHei UI", 10);
            exitTut.Size = new Size(NavW, 44);
            exitTut.Location = new Point(0, navPanel.Height - 132);
            exitTut.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            exitTut.FlatStyle = FlatStyle.Flat;
            exitTut.FlatAppearance.BorderSize = 0;
            exitTut.BackColor = NavBack;
            exitTut.ForeColor = FgDim;
            exitTut.Click += delegate { Onboarding.ExitTutorial(); NavSelect(0); };
            navPanel.Controls.Add(exitTut);
            exitTut.BringToFront();
            // 「退出教程」只在教程进行中显示（教程结束后残留按钮会让用户困惑）
            btnExitTutorial = exitTut;
            btnExitTutorial.Visible = Onboarding.Active;

            // R07：「返回教程」——进度 flag 非 0 才显示；点了按 flag 恢复步骤。
            // 重开程序不会盲目启动组件，只给这个可返回入口。
            Button resumeTut = new Button();
            resumeTut.Text = "返回教程";
            resumeTut.TextAlign = ContentAlignment.MiddleLeft;
            resumeTut.Padding = new Padding(22, 0, 0, 0);
            resumeTut.Font = new Font("Microsoft YaHei UI", 10);
            resumeTut.Size = new Size(NavW, 44);
            resumeTut.Location = new Point(0, navPanel.Height - 176);
            resumeTut.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            resumeTut.FlatStyle = FlatStyle.Flat;
            resumeTut.FlatAppearance.BorderSize = 0;
            resumeTut.BackColor = NavBack;
            resumeTut.ForeColor = FgDim;
            resumeTut.Click += delegate { Onboarding.ResumeTutorial(); };
            resumeTut.Visible = Onboarding.SavedStepFlag() != 0;
            navPanel.Controls.Add(resumeTut);
            resumeTut.BringToFront();
            btnResumeTutorial = resumeTut;

            // R66：「检查更新」——用户定版位置＝「退出管理器」正上方（同列、同宽、同高）
            //   查到新 release → 是/否弹窗；7 天自动检查一次（时间落 ini）；一切失败只写日志不弹窗。
            Button updateNav = new Button();
            updateNav.Text = "检查更新";
            updateNav.Name = "btnCheckUpdate";
            updateNav.AccessibleName = "检查更新";
            updateNav.TextAlign = ContentAlignment.MiddleLeft;
            updateNav.Padding = new Padding(22, 0, 0, 0);
            updateNav.Font = new Font("Microsoft YaHei UI", 10);
            updateNav.Size = new Size(NavW, 44);
            updateNav.Location = new Point(0, navPanel.Height - 88);
            updateNav.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            updateNav.FlatStyle = FlatStyle.Flat;
            updateNav.FlatAppearance.BorderSize = 0;
            updateNav.BackColor = NavBack;
            updateNav.ForeColor = FgDim;
            updateNav.Click += delegate { SelfUpdate.StartCheck(true); };
            navPanel.Controls.Add(updateNav);
            updateNav.BringToFront();
            btnCheckUpdate = updateNav;

            Button exitNav = new Button();
            exitNav.Text = "退出管理器";
            exitNav.TextAlign = ContentAlignment.MiddleLeft;
            exitNav.Padding = new Padding(22, 0, 0, 0);
            exitNav.Font = new Font("Microsoft YaHei UI", 10);
            exitNav.Size = new Size(NavW, 44);
            exitNav.Location = new Point(0, navPanel.Height - 44);
            exitNav.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            exitNav.FlatStyle = FlatStyle.Flat;
            exitNav.FlatAppearance.BorderSize = 0;
            exitNav.BackColor = NavBack;
            exitNav.ForeColor = Danger;
            exitNav.Click += delegate {
                if (MessageBox.Show("确定退出管理器吗？\n退出后保活和邮件通知都会停止；已接入的组件窗口将自动释放回桌面，不会中断运行。", "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) SafeExit();
            };
            navPanel.Controls.Add(exitNav);
            exitNav.BringToFront();

            // ---- 内容区（Dock Fill；navPanel 已占 Left、titleBar 占 Top） ----
            Panel content = new Panel();
            content.Location = new Point(NavW, TitleH);
            content.Size = new Size(ClientSize.Width - NavW, ClientSize.Height - TitleH);
            content.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            content.BackColor = Back;
            Controls.Add(content);

            // ---- 主页：卡片式 ----
            homePanel = new Panel();
            homePanel.Dock = DockStyle.Fill;
            homePanel.BackColor = Back;
            content.Controls.Add(homePanel);

            // 卡片 1：组件状态（右侧置「开机启动」椭圆切换开关，默认关）
            Panel c1 = MakeCard(homePanel, 16, 14, 376, 200, "组件状态");
            c1.Name = "ComponentCard";
            Label autoStartLbl = new Label
            {
                Text = "开机启动",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = FgDim,
                BackColor = Card,
                AutoSize = false,
                Size = new Size(64, 22),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(c1.Width - 180, 15),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            c1.Controls.Add(autoStartLbl);
            autoStartLbl.BringToFront();

            homeAutoStartSwitch = new G.DarkToggleSwitch
            {
                Name = "HomeAutoStartSwitch",
                AccessibleName = "开机启动",
                BackColor = Card,
                Size = new Size(98, 22),
                Location = new Point(c1.Width - 112, 15),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            homeAutoStartSwitch.SetCheckedSilent(G.CfgGet("AutoStart") == "1");
            homeAutoStartSwitch.CheckedChanged += delegate
            {
                bool on = homeAutoStartSwitch.Checked;
                G.CfgSet("AutoStart", on ? "1" : "0");
                if (!uiOnlyMode)
                {
                    Util.SaveCfg();
                    Util.SetAutoStart(on, false);
                    G.Log("开机自动启动已" + (on ? "开启" : "关闭"));
                }
            };
            c1.Controls.Add(homeAutoStartSwitch);
            homeAutoStartSwitch.BringToFront();

            statusLabel = new Label();
            statusLabel.Location = new Point(18, 60); statusLabel.Size = new Size(340, 128);
            statusLabel.Font = new Font("Microsoft YaHei UI", 9.5f);
            statusLabel.ForeColor = Fg;
            statusLabel.BackColor = Card;
            statusLabel.AutoSize = false;   // 🔴 Label 默认 AutoSize=true 忽略 Size 自适应变宽，
                                            // 与右侧卡片重叠（上一版截图实证）——显式固定框
            c1.Controls.Add(statusLabel);

            // 卡片 2：服务器
            Panel c2 = MakeCard(homePanel, 400, 14, 372, 200, "服务器");
            c2.Name = "ServerCard";
            serverLabel = new Label();
            serverLabel.Location = new Point(18, 60); serverLabel.Size = new Size(336, 128);
            serverLabel.Font = new Font("Microsoft YaHei UI", 9.75f);
            serverLabel.ForeColor = Fg;
            serverLabel.BackColor = Card;
            serverLabel.AutoSize = false;
            c2.Controls.Add(serverLabel);

            // 卡片 3：日志
            Panel c3 = MakeCard(homePanel, 16, 226, 756, 300, "运行日志");
            c3.Name = "LogCard";
            var actions = new List<Button>();
            logBox = new TextBox();
            logBox.Location = new Point(14, 60); logBox.Size = new Size(728, 196);
            logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical;
            logBox.Font = new Font("Consolas", 9);
            // 🔴 主题修正：TextBox 句柄重建（Resize/父容器变化触发 RecreateHandle）会**丢失
            // SetWindowTheme 的暗色滚动条**——挂 HandleCreated 每次重建后重新应用（治本，
            // 不赌应用时序）；verLabel 等其余 TextBox 由 SelectTab/Shown 路径覆盖
            logBox.HandleCreated += delegate { try { G.ApplyDarkThemeRecursive(logBox); } catch { } };
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            logBox.WordWrap = true;   // 🔴 与 PS 版一致：长行按框宽自动换行（不裁切不隐藏）；
                                      // 滚动定位全用 EM_ 物理行消息，折行不影响贴底判定/锚定
            logBox.BorderStyle = BorderStyle.None;
            logBox.BackColor = Deep;
            logBox.ForeColor = Fg;
            c3.Controls.Add(logBox);
            G.AttachDarkTextScrollBar(logBox);

            // 操作按钮两排（扁平深色描边）
            string[] row1 = { "重启 DDBOT", "重启 NapCat", "重启 DD_Screen", "一键重启全部" };
            Action[] act1 = {
                delegate { RestartDDBotSafe(); UpdateComponentStatus(); },
                delegate { RestartNapCatSafe(); UpdateComponentStatus(); },
                delegate { RestartDDScreenSafe(); UpdateComponentStatus(); },
                delegate {
                    if (MessageBox.Show("确定重启全部组件？\n(DDBOT + DD_Screen + NapCat)", "一键重启", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    { RestartAllSafe(); UpdateComponentStatus(); }
                }
            };
            for (int i = 0; i < 4; i++)
            {
                Button b = FlatBtn(row1[i], 16 + i * 192, 540, 180);
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                // 🔴 一键重启全部不再紫底（任务3：克制强调——确认弹窗已兜底危险性），与同排一致
                if (i == 3) { b.ForeColor = Fg; }
                int k = i;   // 🔴 闭包捕获循环变量会越界（主版本实测），捕获局部副本
                b.Click += delegate { act1[k](); };
                actions.Add(b);
                homePanel.Controls.Add(b);
            }
            string[] row2 = { "发测试邮件", "SMTP 诊断", "关闭中继", "停止下载" };
            for (int i = 0; i < 4; i++)
            {
                Button b = FlatBtn(row2[i], 16 + i * 192, 584, 180);
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                int idx = i;
                b.Click += delegate
                {
                    if (idx == 0) TestMailAsync();
                    else if (idx == 1) SmtpDiagnoseAsync();
                    else if (idx == 2) ToggleRelay();
                    else
                    {
                        if (G.DlActive <= 0) { G.Log("当前没有进行中的下载"); return; }
                        G.DlCancel = true;
                        G.Log("已请求停止下载，正在等待后台取消并清理临时文件");
                    }
                };
                homePanel.Controls.Add(b);
                actions.Add(b);
                if (idx == 2) relayBtn = b;
                if (idx == 3) stopBtn = b;
            }
            stopBtn.ForeColor = Danger;

            // 小功能排（置顶/教程/刷新/回到底部/测试注入）——顶部标题栏右侧省空间，放日志卡底部行
            Button hideBtn = new Button();
            hideBtn.Text = "新手教程";
            hideBtn.Font = new Font("Microsoft YaHei UI", 9);
            hideBtn.Size = new Size(96, 26);
            hideBtn.Location = new Point(14, 264);
            hideBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            hideBtn.FlatStyle = FlatStyle.Flat; hideBtn.FlatAppearance.BorderSize = 1; hideBtn.FlatAppearance.BorderColor = Line;
            hideBtn.BackColor = Card; hideBtn.ForeColor = Fg;
            hideBtn.Click += delegate { Onboarding.ResumeOrRestart(); };
            G.StyleRoundedButton(hideBtn, 6);
            c3.Controls.Add(hideBtn);
            Button refreshBtn = new Button();
            refreshBtn.Text = "刷新状态";
            refreshBtn.Font = new Font("Microsoft YaHei UI", 9);
            refreshBtn.Size = new Size(96, 26);
            refreshBtn.Location = new Point(118, 264);
            refreshBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            refreshBtn.FlatStyle = FlatStyle.Flat; refreshBtn.FlatAppearance.BorderSize = 1; refreshBtn.FlatAppearance.BorderColor = Line;
            refreshBtn.BackColor = Card; refreshBtn.ForeColor = Fg;
            refreshBtn.Click += delegate { UpdateComponentStatus(); UpdateServerStatsNow(); };
            G.StyleRoundedButton(refreshBtn, 6);
            c3.Controls.Add(refreshBtn);
            Button tailBtn = new Button();
            tailBtn.Text = "回到底部";
            tailBtn.Font = new Font("Microsoft YaHei UI", 9);
            tailBtn.Size = new Size(96, 26);
            tailBtn.Location = new Point(222, 264);
            tailBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            tailBtn.FlatStyle = FlatStyle.Flat; tailBtn.FlatAppearance.BorderSize = 1; tailBtn.FlatAppearance.BorderColor = Line;
            tailBtn.BackColor = Card; tailBtn.ForeColor = Fg;
            tailBtn.Click += delegate { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); };
            G.StyleRoundedButton(tailBtn, 6);
            c3.Controls.Add(tailBtn);
            Button testInject = new Button();
            testInject.Text = "测试掉线通知";
            testInject.Font = new Font("Microsoft YaHei UI", 9);
            testInject.Size = new Size(110, 26);
            testInject.Location = new Point(632, 264);
            testInject.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            testInject.FlatStyle = FlatStyle.Flat; testInject.FlatAppearance.BorderSize = 1; testInject.FlatAppearance.BorderColor = Line;
            testInject.BackColor = Card; testInject.ForeColor = Fg;
            testInject.Click += delegate { TestInjectOffline(); };
            G.StyleRoundedButton(testInject, 6);
            c3.Controls.Add(testInject);
            topBtn = hideBtn;   // 置顶功能并入「新手教程」旁省空间——Beta 保留功能：置顶=顶栏拖动+任务栏，Win10 无边框置顶仍可用
            // 🔴 topBtn 字段被 SetTrayText 等引用？无——仅本窗使用，保留引用防 null（UpdateComponentStatus 不触它）

            // Lay out existing controls together so resizing cannot crop cards or overlap actions.
            Action layoutHome = delegate {
                int width = Math.Max(600, homePanel.ClientSize.Width - 32);
                int half = (width - 12) / 2;
                c1.SetBounds(16, 14, half, 200);
                c2.SetBounds(28 + half, 14, width - half - 12, 200);
                statusLabel.Size = new Size(c1.Width - 36, 128);
                serverLabel.Size = new Size(c2.Width - 36, 128);
                int actionY = homePanel.ClientSize.Height - 104;
                c3.SetBounds(16, 226, width, Math.Max(180, actionY - 238));
                int buttonWidth = (width - 36) / 4;
                for (int index = 0; index < actions.Count; index++)
                    actions[index].SetBounds(16 + (index % 4) * (buttonWidth + 12), actionY + (index / 4) * 44,
                        index % 4 == 3 ? width - 3 * (buttonWidth + 12) : buttonWidth, 36);
            };
            homePanel.SizeChanged += delegate { layoutHome(); };
            layoutHome();

            // ---- 设置页（ConfigForm 整窗嵌入，导航直切各页；tabs 头隐藏） ----
            cfgPanel = new Panel();
            cfgPanel.Dock = DockStyle.Fill;
            cfgPanel.Visible = false;
            cfgPanel.BackColor = Back;
            content.Controls.Add(cfgPanel);
            cfgForm = new ConfigForm();
            cfgForm.TopLevel = false;
            cfgForm.FormBorderStyle = FormBorderStyle.None;
            cfgForm.Dock = DockStyle.Fill;
            cfgPanel.Controls.Add(cfgForm);
            cfgForm.Show();
            cfgForm.EmbedMode();
            // R35：命令定制页（独立嵌入页，不弹旧 ConfigForm）
            cmdPanel = new Panel();
            cmdPanel.Dock = DockStyle.Fill;
            cmdPanel.Visible = false;
            cmdPanel.BackColor = Back;
            content.Controls.Add(cmdPanel);
            // 推送监控页（懒加载：首次进入「推送监控」才构建）
            pushPanel = new Panel();
            pushPanel.Dock = DockStyle.Fill;
            pushPanel.Visible = false;
            pushPanel.BackColor = Back;
            content.Controls.Add(pushPanel);
            // R83：组件终端页（立即挂载以支持后台自动检测接入 DDBOT/NapCat/DD_Screen 窗口）
            consolePanel = new Panel();
            consolePanel.Dock = DockStyle.Fill;
            consolePanel.Visible = false;
            consolePanel.BackColor = Back;
            content.Controls.Add(consolePanel);
            consolePage = new ConsoleHostPage(this, uiOnlyMode);
            consolePanel.Controls.Add(consolePage);
            ConsoleDockManager.EnsureExitHooks();
            // 命令页懒加载：首次进入「命令定制」才构建（低配机启动开销）
               // Beta：隐藏 tabs 头 + 深色化
            // 🔴 主题修正：SetWindowTheme 需要句柄存在——强制先建关键控件句柄再应用，
            // 否则"Shown 后再应用一轮"也依赖时序（实测主页日志滚动条仍白）
            try { var _ = logBox.Handle; } catch { }
            G.ApplyDarkThemeRecursive(this);   // 全窗暗色系统绘制（滚动条/数字箭头）

            // R84：实机启动时按屏幕工作区适度放宽默认窗体，确保 120 列终端日志不折行（测试模式保持 960x700 几何基线）
            if (!uiOnlyMode)
            {
                try
                {
                    Rectangle wa = Screen.FromControl(this).WorkingArea;
                    int defW = Math.Max(960, Math.Min(1140, wa.Width - 60));
                    int defH = Math.Max(700, Math.Min(750, wa.Height - 60));
                    ClientSize = new Size(defW, defH);
                }
                catch { }
            }
            ClientSizeChanged += delegate
            {
                try { if (consolePage != null && !consolePage.IsDisposed) consolePage.OnOwnerSizeChanged(); } catch { }
            };

            NavSelect(0);   // 默认主页
        }

        private Button AddTitleBtn(string glyph, int x, EventHandler click)
        {
            Button b = new Button();
            b.Text = glyph;
            b.Font = new Font("Segoe UI Symbol", 10);
            b.Size = new Size(40, TitleH);
            b.Location = new Point(x, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = NavHover;
            b.BackColor = Back;
            b.ForeColor = Fg;
            b.TabStop = true;
            b.AccessibleName = glyph == "─" ? "最小化" : glyph == "□" ? "最大化或还原" : "关闭窗口";
            b.Tag = "tbtn";
            b.Click += click;
            titleBar.Controls.Add(b);
            return b;
        }

        private Panel MakeCard(Control parent, int x, int y, int w, int h, string title)
        {
            Panel p = new Panel();
            p.Location = new Point(x, y); p.Size = new Size(w, h);
            p.BackColor = Card;
            G.StyleRoundedCard(p, 10, Card, Color.FromArgb(62, 66, 74));
            parent.Controls.Add(p);
            Label t = new Label();
            t.Text = title;
            t.Font = new Font("Microsoft YaHei UI", 10.5f);   // ALAS 卡片标题 normal 字重
            t.ForeColor = Fg;
            t.BackColor = Card;
            t.Location = new Point(16, 14); t.Size = new Size(title == "组件状态" ? 110 : (w - 32), 26);
            if (title != "组件状态") t.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.Add(t);
            Panel line = new Panel();
            line.BackColor = Line;
            line.Location = new Point(16, 48); line.Size = new Size(w - 32, 1);
            line.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.Add(line);
            return p;
        }

        private Button FlatBtn(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.Font = new Font("Microsoft YaHei UI", 9.5f);
            b.Size = new Size(w, 36);
            b.Location = new Point(x, y);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Line;
            b.FlatAppearance.MouseOverBackColor = NavHover;
            b.BackColor = Card;
            b.ForeColor = Fg;
            b.TabStop = true;
            G.StyleRoundedButton(b, 6);
            homePanel.Controls.Add(b);
            return b;
        }

        // 无边框窗边缘拉伸：WM_NCHITTEST 把窗缘 8px 判成对应 HT* 
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == ShowWindowMessage)
            {
                try { BeginInvoke(new MethodInvoker(ShowStatusWindow)); } catch { }
                return;
            }
            if (m.Msg == TaskbarCreatedMessage)
            {
                try { BeginInvoke(new MethodInvoker(RestoreTray)); } catch { }
                return;
            }
            // 🔴 非前台首击直达控件（用户实测"侧栏要连点两下"：从其他窗口切回时第一次点击
            // 只激活窗口不触发按钮 Click）。显式回 MA_ACTIVATE=激活并照常派发本次点击
            if (m.Msg == 0x21)   // WM_MOUSEACTIVATE
            {
                m.Result = (IntPtr)1;   // MA_ACTIVATE
                return;
            }
            if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)   // WM_NCHITTEST
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1)   // HTCLIENT 才改判
                {
                    int lx = (short)((long)m.LParam & 0xFFFF);
                    int ly = (short)(((long)m.LParam >> 16) & 0xFFFF);
                    Point p = PointToClient(new Point(lx, ly));
                    const int E = 8;
                    bool left = p.X <= E, right = p.X >= ClientSize.Width - E;
                    bool top = p.Y <= E, bottom = p.Y >= ClientSize.Height - E;
                    if (top && left) { m.Result = (IntPtr)13; return; }        // HTTOPLEFT
                    if (top && right) { m.Result = (IntPtr)14; return; }       // HTTOPRIGHT
                    if (bottom && left) { m.Result = (IntPtr)16; return; }     // HTBOTTOMLEFT
                    if (bottom && right) { m.Result = (IntPtr)17; return; }    // HTBOTTOMRIGHT
                    if (left) { m.Result = (IntPtr)10; return; }               // HTLEFT
                    if (right) { m.Result = (IntPtr)11; return; }              // HTRIGHT
                    if (top) { m.Result = (IntPtr)12; return; }                // HTTOP
                    if (bottom) { m.Result = (IntPtr)15; return; }             // HTBOTTOM
                }
                return;
            }
            base.WndProc(ref m);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private int navSel = -1;

        // 供 ConfigForm.ShowConfig / Onboarding 调用：显示主窗并切到指定设置页
        public void OpenSettingsPage(string pageTitle)
        {
            try { Show(); Activate(); } catch { }
            // "主页"/空 = 主页（教程 N_Qr 引导去主页重启 NapCat）——旧代码从 i=1 找起，
            // 找不到就回落 NavSelect(1)=组件路径（用户实测"NapCat 装完莫名跳到组件路径"）
            if (pageTitle == "主页" || pageTitle.Length == 0) { NavSelect(0); return; }
            if (pageTitle == "邮件凭据" || pageTitle == "备用通道" || pageTitle == "备用通道与模板") pageTitle = "邮件与通知";
            for (int i = 1; i < NavPages.Length; i++)
                if (NavPages[i] == pageTitle) { NavSelect(i); return; }
            NavSelect(1);
        }

        /// R35：导航到「命令定制」页（真实走侧栏选中逻辑）
        internal void OpenCommandsPage() { NavSelect(4); }
        internal void OpenPushMonitorPage() { NavSelect(6); }
        internal void OpenConsoleHostPage() { NavSelect(7); }
        internal bool CommandsPageVisible { get { return navSel == 4 && cmdPanel != null; } }
        internal bool PushMonitorVisible { get { return navSel == 6 && pushPanel != null && pushPage != null; } }
        internal bool ConsoleHostVisible { get { return navSel == 7 && consolePanel != null && consolePage != null; } }
        internal CommandsPage CommandsPageInstance { get { return cmdPage; } }
        internal ConsoleHostPage ConsoleHostPageInstance { get { return consolePage; } }
        internal static string[] NavItemTitles { get { return NavItems; } }

        private void NavSelect(int i)
        {
            navSel = i;
            for (int j = 0; j < navBtns.Count; j++)
            {
                // 🔴 ALAS 选中样式（任务2）：灰底恒定，选中=左紫条（Paint）+ 浅紫文字
                navBtns[j].BackColor = NavBack;
                navBtns[j].ForeColor = j == i ? AccentSoft : FgDim;
                navBtns[j].Invalidate();   // 触发 Paint 重画紫条
                navBtns[j].AccessibleDescription = j == i ? "当前页面" : "切换到" + NavItems[j];
            }
            bool home = i == 0;
            bool commands = i == 4;
            bool pushMon = i == 6;
            bool consoleHost = i == 7;
            if (home && homeAutoStartSwitch != null) homeAutoStartSwitch.SetCheckedSilent(G.CfgGet("AutoStart") == "1");
            if (commands && cmdPage == null && cmdPanel != null)
            {
                cmdPage = new CommandsPage();
                cmdPanel.Controls.Add(cmdPage);
            }
            if (pushMon && pushPanel != null)
            {
                if (pushPage == null)
                {
                    pushPage = new PushMonitorPage(this);
                    pushPanel.Controls.Add(pushPage);
                }
                pushPage.RefreshAsync();
            }
            homePanel.Visible = home;
            cfgPanel.Visible = !home && !commands && !pushMon && !consoleHost;
            if (cmdPanel != null) cmdPanel.Visible = commands;
            if (pushPanel != null) pushPanel.Visible = pushMon;
            if (consolePanel != null) consolePanel.Visible = consoleHost;
            if (consoleHost && consolePage != null) consolePage.OnPageShown();
            // R04：通知教程当前页，错页收起气泡并提示回正确页
            try { Onboarding.OnNavigate(NavItems[i]); } catch { }
            if (!home && !commands && !pushMon && !consoleHost)
            {
                try { cfgForm.SelectTab(NavPages[i]); } catch { }
                if (NavPages[i] == "机器人订阅")
                {
                    try { SubsPage.RefreshAll(!uiOnlyMode); } catch { }
                }
            }
        }

        private void DisposeTray()
        {
            try { if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; } } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } } catch { }
            try { if (avatarTrayIcon != null) { avatarTrayIcon.Dispose(); avatarTrayIcon = null; } } catch { }
        }

        private void RestoreTray()
        {
            if (tray == null) return;
            string text = tray.Text;
            DisposeTray();
            BuildTray();
            if (tray != null && !string.IsNullOrEmpty(text)) tray.Text = text;
        }

        private void BuildTray()
        {
            DisposeTray();
            trayMenu = new ContextMenu();
            trayMenu.MenuItems.Add("打开主窗口", delegate { ShowStatusWindow(); });
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("重启 DDBOT", delegate { RestartDDBotSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("重启 NapCat", delegate { RestartNapCatSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("一键重启全部", delegate { RestartAllSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("测试邮件", delegate { TestMailAsync(); });
            trayMenu.MenuItems.Add("退出管理器", delegate { SafeExit(); });
            tray = new NotifyIcon();
            if (titleAvatar != null && titleAvatar.Image is Bitmap)
                avatarTrayIcon = CreateAvatarIcon((Bitmap)titleAvatar.Image, 16);
            else
                avatarTrayIcon = (Icon)SystemIcons.Application.Clone();
            tray.Icon = avatarTrayIcon;
            tray.Text = "DDBOT 管理器";
            tray.ContextMenu = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowStatusWindow(); };
        }

        private void ShowStatusWindow()
        {
            try { ShowInTaskbar = true; Show(); WindowState = FormWindowState.Normal; Activate(); } catch { }
        }

        private void SafeExit()
        {
            // R83：退出前第一时间同步释放所有已接入的组件窗口回桌面，确保组件零中断
            try { ConsoleDockManager.DetachAll("安全退出"); } catch { }
            try { CloseDeviceCodeWindow(); } catch { }
            try { Net.CtrlStop(); } catch { }
            try { Net.RelayStop(); }
            catch { }
            Net.StopOfflineWS();
            DisposeTray();
            RefreshTrayArea();
            Application.Exit();
        }

        // ================= 日志渲染（增量追加 + 视口保持，bug 47 全套修复） =================
        private long lastLogVersion = -1;
        private string[] renderedLogSnapshot = new string[0];

        private void RenderLog()
        {
            long version;
            string[] arr = G.DrainLog(out version);
            if (arr.Length == 0 && logShown == 0) return;
            if (version == lastLogVersion) return;
            long appended = lastLogVersion >= 0 && version >= lastLogVersion ? version - lastLogVersion : 0;
            int droppedEntries = (int)Math.Min((long)logShown,
                Math.Max(0L, (long)logShown + appended - arr.Length));
            lastLogVersion = version;
            bool atBottom;
            int first = 0;
            const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6, EM_GETLINECOUNT = 0x00BA, WM_SETREDRAW = 0x000B;
            int lineH = (int)Math.Ceiling(logBox.Font.GetHeight()) + 1;
            int visLines = Math.Max(1, logBox.ClientSize.Height / lineH);
            if (droppedEntries == 0 && logShown > 0 && logShown < arr.Length && arr.Length - logShown < 200)
            {
                // ---- 增量追加：新行必然是尾部切片 ----
                first = (int)SendMessage(logBox.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();
                int totalPhys = (int)SendMessage(logBox.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                atBottom = (first + visLines + 2) >= totalPhys;
                SendMessage(logBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                StringBuilder sb = new StringBuilder();
                for (int i = logShown; i < arr.Length; i++) sb.Append("\r\n").Append(arr[i]);
                logBox.AppendText(sb.ToString());
                SendMessage(logBox.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                // 🔴 跟随/锚定必须在重开重绘【之后】：SETREDRAW(0) 期间滚动条范围不重算，
                //    ScrollToCaret 会被钳在旧的最大位置（= 原地不动），实测贴底不跟随的根因
                if (atBottom)
                {
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)1000000);   // 相对大值 → 钳到真正底部
                    logBox.SelectionStart = logBox.TextLength;
                    logBox.ScrollToCaret();
                }
                else
                {
                    // ⚠ EM_LINESCROLL 是相对滚动：绝对定位 = 回顶(大负数) + 下滚 first 行
                    int fc = logBox.GetFirstCharIndexFromLine(Math.Max(0, first));
                    if (fc >= 0) { logBox.SelectionStart = fc; logBox.SelectionLength = 0; }
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)first);
                }
                logBox.Invalidate();
                if (!atBottom)
                {
                    // 二次兜底（对齐 PS）：重绘后消息循环可能再对齐 caret，重滚一次
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)first);
                }
            }
            else
            {
                // ---- 全量重建：启动 / 队列裁剪（内容位移需校正）/ 计数失真 ----
                int oldPhys = 0;
                try { oldPhys = (int)SendMessage(logBox.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32(); } catch { }
                oldPhys = Math.Max(1, oldPhys);
                first = 0;
                try { first = (int)SendMessage(logBox.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32(); } catch { }
                atBottom = (first + visLines + 2) >= oldPhys;
                // 队列满时长度不变，需按版本差算实际丢弃条目；不能仅比较两帧长度。
                // 用字符锚点映射折行后的物理行，避免把一个多行条目当成一行扣除。
                int firstChar = Math.Max(0, logBox.GetFirstCharIndexFromLine(first));
                string[] previous = renderedLogSnapshot.Length == logShown ? renderedLogSnapshot : logBox.Lines;
                long removedChars = 0;
                for (int i = 0; i < droppedEntries && i < previous.Length; i++)
                    removedChars += previous[i].Length + 2;   // RenderLog 的条目分隔符为 CRLF
                int targetChar = (int)Math.Max(0L, (long)firstChar - removedChars);
                SendMessage(logBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                logBox.Lines = arr;
                SendMessage(logBox.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                int target = logBox.GetLineFromCharIndex(Math.Min(targetChar, logBox.TextLength));
                if (atBottom)
                {
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)1000000);
                    logBox.SelectionStart = logBox.TextLength;
                    logBox.ScrollToCaret();
                }
                else
                {
                    int fc = logBox.GetFirstCharIndexFromLine(target);
                    if (fc >= 0) { logBox.SelectionStart = fc; logBox.SelectionLength = 0; }
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)target);
                }
                logBox.Invalidate();
                if (!atBottom)
                {
                    // 二次兜底（对齐 PS）：重绘后再滚一次
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)target);
                }
            }
            logShown = arr.Length;
            renderedLogSnapshot = arr;
        }

        // ================= 后台监控线程（WMI 全离场，UI 零查询） =================
        private static bool NapCatWasRunning = false;
        private static MonitorSnap snap = new MonitorSnap();
        private static object snapLock = new object();

        private void MonitorLoop()
        {
            while (true)
            {
                try
                {
                    if (!G.MigrationInProgress)
                    {
                        MonitorSnap s = new MonitorSnap();
                        string ddName = G.MonitorDDBotName;
                        try
                        {
                            Process[] p1 = Process.GetProcessesByName(ddName);
                            if (p1.Length > 0)
                            {
                                s.DdRunning = true; s.DdPid = p1[0].Id;
                                s.DdText = "● DDBOT 运行中 (PID " + p1[0].Id + ")";
                            }
                            else { s.DdRunning = false; s.DdPid = 0; s.DdText = "○ DDBOT 未运行"; }
                        }
                        catch { s.DdRunning = false; s.DdText = "○ DDBOT 未运行"; }
                        string ddVer = G.DDBotVersionText;
                        s.DdText = ddVer.Length > 0 ? s.DdText + "  " + ddVer : s.DdText;
                        try
                        {
                            var cmds = Util.GetNapCatLauncherCmds();
                            bool alive = Util.IsNapCatAlive(null);
                            s.NapRunning = alive;
                            if (alive)
                            {
                                Process[] boots = Process.GetProcessesByName("NapCatWinBootMain");
                                int bootPid = boots.Length > 0 ? boots[0].Id : 0;
                                string extra = cmds.Count > 0 ? (" · 引导 " + cmds[0].Id) : "";
                                s.NapText = "● NapCat 运行中 (PID " + bootPid + extra + ")";
                            }
                            else if (cmds.Count > 0)
                            {
                                s.NapText = "▲ NapCat 异常：主进程已退 (残留引导 " + cmds[0].Id + ")";
                            }
                            else { s.NapText = "○ NapCat 未运行"; }
                        }
                        catch { s.NapRunning = false; s.NapText = "○ NapCat 未运行"; }
                        string napVer = G.NapCatVersionText;
                        s.NapText = napVer.Length > 0 ? s.NapText + "  v" + napVer : s.NapText;
                        try
                        {
                            Process[] p3 = Process.GetProcessesByName("DD_Screen");
                            if (p3.Length > 0) { s.DdsRunning = true; s.DdsText = "● DD_Screen 运行中 (PID " + p3[0].Id + ")"; }
                            else { s.DdsRunning = false; s.DdsText = "○ DD_Screen 未运行"; }
                        }
                        catch { s.DdsRunning = false; s.DdsText = "○ DD_Screen 未运行"; }
                        StringBuilder sb = new StringBuilder();
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor").Get())
                            {
                                object lp = o["LoadPercentage"];
                                if (lp != null) { sb.AppendLine("CPU: " + lp + "%"); break; }
                            }
                        }
                        catch { sb.AppendLine("CPU: 获取失败"); }
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem").Get())
                            {
                                ulong tot = Convert.ToUInt64(o["TotalVisibleMemorySize"]);
                                ulong free = Convert.ToUInt64(o["FreePhysicalMemory"]);
                                double used = tot > 0 ? (tot - free) / 1048576.0 : 0;
                                double total = tot / 1048576.0;
                                int pct = tot > 0 ? (int)Math.Round((tot - free) * 100.0 / tot) : 0;
                                sb.AppendLine(string.Format("内存: {0:F1} / {1:F1} GB ({2}%)", used, total, pct));
                                break;
                            }
                        }
                        catch { sb.AppendLine("内存: 获取失败"); }
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT DeviceID, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3").Get())
                            {
                                string id = Net.JsonStr(o["DeviceID"]).TrimEnd(':');   // DeviceID 自带冒号（"C:"），再拼一次会成 "C::"
                                ulong size = o["Size"] as ulong? ?? 0;
                                ulong free = o["FreeSpace"] as ulong? ?? 0;
                                if (size == 0) continue;
                                int pct = (int)Math.Round((size - free) * 100.0 / size);
                                sb.AppendLine(string.Format("磁盘 {0}: {1:F1} / {2:F1} GB ({3}%)", id, (size - free) / 1073741824.0, size / 1073741824.0, pct));
                            }
                        }
                        catch { sb.AppendLine("磁盘: 获取失败"); }
                        s.ServerText = sb.ToString();
                        s.Ready = true;
                        lock (snapLock) { snap = s; }
                    }
                }
                catch { }
                Thread.Sleep(5000);
            }
        }

        // ================= R66：管理器自更新结果落地 =================
        // 用户定版：手动点「检查更新」查到新版 → 是/否弹窗；自动检查只写日志（不弹窗，避免打断用户前台）。
        // 弹窗/退出等 UI 动作走 G.Ui 投递到锁外执行（与 DevFlow 同规矩：持 ResLock 弹模态框会阻塞后台投递）。
        private void HandleSelfUpdateResult(SelfUpdate.Result r)
        {
            if (r == null) return;
            string ver = string.IsNullOrEmpty(r.Tag) ? ("R" + r.RemoteR) : r.Tag;
            G.Ui(delegate
            {
                try
                {
                    if (r.Stage == "offer")
                    {
                        if (!r.Manual)
                        {
                            // 自动检查：静默，只留一条日志（不抢前台、不打断用户）
                            G.Log("自动检查发现新版本 " + ver + "（当前 " + SelfUpdate.LocalDisplay() +
                                  "）；如需更新请点左侧「检查更新」");
                            return;
                        }
                        string body =
                            "发现新版本 " + ver + "（当前 " + SelfUpdate.LocalDisplay() + "）\n" +
                            (string.IsNullOrEmpty(r.ReleaseName) ? "" : ("版本名称：" + r.ReleaseName + "\n")) +
                            "文件大小：约 " + Math.Max(1, r.AssetSize / 1024 / 1024) + " MB\n\n" +
                            "现在下载并更新吗？\n更新会自动退出、替换文件并重新打开管理器。";
                        if (MessageBox.Show(body, "发现新版本", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            G.Log("开始下载管理器新版本 " + ver + "（" + Math.Max(1, r.AssetSize / 1048576) + " MB）");
                            SelfUpdate.StartDownload(r);
                        }
                        else
                        {
                            G.Log("用户选择暂不更新 " + ver + "（未下载任何文件）");
                        }
                    }
                    else if (r.Stage == "ready")
                    {
                        G.Log("新版本已下载并通过校验：" + r.LocalPath +
                              (string.IsNullOrEmpty(r.AssetDigest) ? "（远端未提供 sha256，仅校验大小）" : ""));
                        bool go = true;
                        if (r.Manual && !r.AutoApply)
                        {
                            go = MessageBox.Show("新版本已下载好并校验通过。\n\n现在退出管理器、替换文件并自动重启吗？",
                                "准备更新", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                        }
                        if (!go) { G.Log("用户取消安装新版本，已保留下载文件：" + r.LocalPath); return; }
                        if (SelfUpdate.LaunchUpdater(r.LocalPath))
                        {
                            G.Log(r.AutoApply
                                ? "静默自更新脚本已启动，管理器退出后将自动替换并重启"
                                : "更新脚本已启动，管理器退出后由脚本替换程序并重启");
                            SafeExit();
                        }
                        else
                        {
                            if (r.AutoApply) SelfUpdate.MarkApplyFailed("更新脚本启动失败");
                            G.Log("更新脚本启动失败，已保留新文件（可手动替换）：" + r.LocalPath);
                        }
                    }
                    else
                    {
                        // none / skip / fail：一律只写日志，不弹窗
                        G.Log("自更新：" + (r.Stage == "none" ? ("已是最新版本（" + SelfUpdate.LocalDisplay() + "）")
                                            : r.Stage == "skip" ? ("距上次检查不足 " + SelfUpdate.GetCheckIntervalDays() + " 天，本次跳过")
                                            : "失败") + (string.IsNullOrEmpty(r.Err) ? "" : (" —— " + r.Err)));
                    }
                }
                catch (Exception ex) { G.Log("自更新结果处理异常：" + ex.Message); }
            });
        }

        // ================= UI 2 秒定时器：贴日志/状态/消费后台结果 =================
        private void StatusTimerTick(object sender, EventArgs e)
        {
            try
            {
                RenderLog();
                UpdateComponentStatus();
                MonitorSnap s;
                lock (snapLock) { s = snap; }
                serverLabel.Text = s.ServerText;
                UpdateRelayBtn();

                lock (G.ResLock)
                {
                    // R66：管理器自更新（检查/下载）结果——先取值清空再投递，防模态循环重入
                    if (G.PendingSelfUpdate != null)
                    {
                        SelfUpdate.Result suR = G.PendingSelfUpdate; G.PendingSelfUpdate = null;
                        HandleSelfUpdateResult(suR);
                    }

                    // 检查更新结果：填充三个版本下拉（选中维持，否则最新）
                    if (G.PendingVerLists != null)
                    {
                        VerLists vl = G.PendingVerLists; G.PendingVerLists = null;
                        Versions.DDList = vl.Dd; Versions.NapList = vl.Nap;
                        Versions.QQList = vl.Qq; Versions.QQListAll = vl.QqAll;
                        Versions.SelNapMinQQ = vl.NapMinQQ;
                        string oldDD = Versions.DDBotSel != null ? Versions.DDBotSel.Label : "";
                        string oldNap = Versions.NapCatSel != null ? Versions.NapCatSel.Label : "";
                        ConfigForm.ApplyVerLists(vl, oldDD, oldNap);
                    }
                    if (G.PendingVerLabel != null)
                    {
                        string t = G.PendingVerLabel; G.PendingVerLabel = null;
                        ConfigForm.SetVerLabelText(t);
                    }
                    if (G.PendingMirrorSpeed != null)
                    {
                        Dictionary<string, int> ms = G.PendingMirrorSpeed; G.PendingMirrorSpeed = null;
                        ConfigForm.ApplyMirrorSpeed(ms);
                    }
                    if (G.PendingMirrorPick != null)
                    {
                        string p = G.PendingMirrorPick; G.PendingMirrorPick = null;
                        ConfigForm.ApplyMirrorPick(p);
                    }
                    if (G.CfgUpdate != null)
                    {
                        Dictionary<string, string> cu = G.CfgUpdate; G.CfgUpdate = null;
                        foreach (var kv in cu) G.CfgSet(kv.Key, kv.Value);
                        Util.SaveCfg();
                        G.Log("配置已更新并保存 (" + string.Join(", ", new List<string>(cu.Keys).ToArray()) + ")");
                    }
                    if (G.RefreshPaths)
                    {
                        G.RefreshPaths = false;
                        Util.ResolveAllPaths();
                        G.Log("已刷新组件路径");
                    }
                    // 路径和配置先落位，再解除对应组件的安装挂起。
                    G.ApplyFinishedInstallJobs();
                    // NapCat 版本探针结果：推荐 QQ 插到下拉首位，并按最低 QQ 重过滤
                    if (G.PendingNapProbe != null)
                    {
                        NapProbeResult pr = G.PendingNapProbe; G.PendingNapProbe = null;
                        if (Versions.NapCatSel != null && Versions.NapCatSel.Tag == pr.Tag)
                        {
                            Versions.SelNapMinQQ = pr.MinQQ;
                            var baseList = Versions.QQListAll;
                            if (!string.IsNullOrEmpty(pr.RecVer) && !string.IsNullOrEmpty(pr.RecUrl))
                            {
                                var dup = baseList.FirstOrDefault(ee => ee.Ver == pr.RecVer);
                                var recSrc = new QQChannel { Src = "rec", Url = pr.RecUrl };
                                if (dup != null)
                                {
                                    baseList.Remove(dup);
                                    dup.Urls.Insert(0, recSrc);
                                    dup.Label = dup.Label.Contains("含推荐直链") ? dup.Label : dup.Label.Replace("（历史", "（含推荐直链").Replace("（镜像仓库历史版）", "（含推荐直链）");
                                    baseList.Insert(0, dup);
                                }
                                else
                                {
                                    baseList.Insert(0, new VerEntry
                                    {
                                        Ver = pr.RecVer, Label = "QQ " + pr.RecVer + "（NapCat 推荐直链）",
                                        Urls = new List<QQChannel> { recSrc }, Date = ""
                                    });
                                }
                                Versions.QQListAll = baseList;
                            }
                            bool ignore = ConfigForm.QQIgnoreChecked();
                            string keep = Versions.QQSel != null ? Versions.QQSel.Label : "";
                            var qqUse = Versions.FilterQQList(Versions.SelNapMinQQ, ignore);
                            if (!string.IsNullOrEmpty(pr.RecVer) && qqUse.All(ee => ee.Urls == null || ee.Urls.Count == 0 || ee.Urls[0].Src != "rec"))
                            {
                                var rec = Versions.QQListAll.FirstOrDefault(ee => ee.Urls != null && ee.Urls.Count > 0 && ee.Urls[0].Src == "rec");
                                if (rec != null) qqUse.Insert(0, rec);
                            }
                            Versions.QQList = qqUse;
                            ConfigForm.FillQQCombo(qqUse, keep);
                        }
                    }
                    // GitHub Device Flow 后台结果
                    if (G.PendingDevFlow != null)
                    {
                        DevFlowResult df = G.TakeDeviceFlowResult();
                        // 🔴 弹窗/剪贴板等 UI 动作投递到锁外执行——持 ResLock 弹模态框会阻塞
                        //    后台线程的结果投递（审查 #14）
                        // R15：全部 stage 消费前校验代次+取消（此前只给 done 做了 guard）——
                        // 旧 code/error/badclient 不得弹旧窗/关新窗/弹向导（Codex 独立 2FAIL）
                        if (df.Gen != G.DevFlowGen || G.DevFlowCancel)
                        {
                            G.Log("GitHub 授权结果已过期（会话取消或已开新会话），忽略迟到的 " + df.Stage + " 消息");
                        }
                        else if (df.Stage == "code")
                        {
                            G.Ui(delegate {
                                // R15：排队期间用户可能已取消/换会话——落地时二次校验
                                if (df.Gen != G.DevFlowGen || G.DevFlowCancel)
                                {
                                    G.Log("GitHub 授权已取消或已开启新会话，忽略迟到的用户码消息（不弹窗）");
                                    return;
                                }
                                // R02：授权已结束（先成功后迟到的 code 消息）不得再弹窗
                                if (deviceFlowCompleted)
                                {
                                    G.Log("GitHub 授权已结束，忽略迟到的用户码消息");
                                    return;
                                }
                                try { Clipboard.SetText(df.UserCode); } catch { }
                                try { if (df.VerifyUri.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) Process.Start(df.VerifyUri); else G.Log("授权页地址异常（非 github.com），已拒绝打开: " + df.VerifyUri); } catch { }
                                G.Log("GitHub 登录：等待浏览器授权（用户码 " + df.UserCode + "）");
                                ShowDeviceCodeWindow(df.UserCode);   // R02：非阻塞、可持有引用、成功即自动关
                            });
                        }
                        else if (df.Stage == "done")
                        {
                            // R02：保存结果必须被消费——旧实现无条件记录"已保存"并关窗
                            // R14：消费前核对会话代次与取消——用户取消后迟到的 done 不得落盘
                            G.Ui(delegate {
                                if (df.Gen != G.DevFlowGen || G.DevFlowCancel)
                                {
                                    G.Log("GitHub 授权已取消或已开启新会话，忽略迟到的授权结果（Token 不写入）");
                                    return;
                                }
                                bool saved = ApplyDeviceFlowToken(df.Token);
                                if (!saved)
                                {
                                    // R20：失败提示统一走 G.UiMsg（模态框由 UI 线程投递弹出；
                                    // 无泵测试宿主下 G.Ui 投递不阻塞生产链路，产品行为不变）
                                    G.UiMsg("授权已成功，但配置写入失败，Token 未保存。\r\n\r\n" +
                                        "请确认程序目录可写、配置文件未被占用后，重新点【登录获取】。",
                                        "保存失败");
                                }
                            });
                        }
                        else
                        {
                            deviceFlowCompleted = true;   // R02：失败也算本轮结束，迟到 code 不再弹窗
                            G.Log("GitHub 登录失败: " + df.Msg);
                            if (df.Stage == "badclient")
                            {
                                G.Ui(delegate {
                                    if (df.Gen != G.DevFlowGen || G.DevFlowCancel) return;   // R15：旧 badclient 不弹新向导
                                    string nc = ConfigForm.ShowClientIdDialog(df.Msg + "请核对 Client ID 是否完整，应用设置页是否已勾选 Enable Device Flow。");
                                    if (nc != null) Net.StartDeviceFlow(nc);
                                });
                            }
                            else G.Ui(delegate {
                                if (df.Gen != G.DevFlowGen || G.DevFlowCancel) return;   // R15：旧错误不关新窗
                                CloseDeviceCodeWindow(); MessageBox.Show(df.Msg, "登录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            });
                        }
                    }
                }
                // ---- R87：邮件回复远程指令（IMAP 收件箱轮询，收到用户回复关键词后重发最新二维码） ----
                MailCommand.TickAsync(HandleMailCommand);
                // ---- R90：NTQQ 富媒体通道假死自动自愈（连续多次 rich media transfer failed 时自动重启 NapCat） ----
                TickRichMediaWatchdog();
            }
            catch { }
        }

        // ================= 保活定时器（对应 PS botTimer） =================
        private Dictionary<string, bool> warned = new Dictionary<string, bool>();
        // 登录二维码弹窗单例（NapCat 登录码 / DDBOT 微博码；QrPopup 内部轮询文件：变化即刷新、
        // 被程序清理即判定扫码成功并自动关闭、X 可手动关）
        internal QrPopup napQrPop = null, ddbQrPop = null;   // internal：教程 N_Qr 成功时关闭登录码窗口
        private QrPopup boundNapQrPop = null;
        private DateTime? LastWeiboQrMtime = null, NapQrPopMtime = null;   // NapQrPopMtime=已弹过窗的码（首次出现/变化/管理器中途启动三场景都弹一次）
        private string NapQrPopHash = null, lastObservedQrHash = null;
        private DateTime? DDBotQrPopMtime = null;   // DDBOT qrcode.png（QQ/B站共用）已弹过窗的码
        // R6：平台码窗的"本轮基线"放在 QrPopup 实例上（PlatformOpenedEmptyAt）——
        // 开窗/重开时凭据为空才记录；成功关窗要求：基线存在 + 本轮凭据变有效 + 平台成功事件不早于基线。
        // 旧非空 Cookie 开窗（基线 null）、单字段、旧回调、其他平台事件都不会误关。

        /// 二维码弹窗抑制开关：教程引导窗/认主框显示期间置 true。        /// 两者都是 TopMost，叠加后上层窗口会把鼠标点击全部吃掉（实测"按钮点不动"）。
        internal bool QrPopSuppressed = false;

        // ---- R02：GitHub Device Flow 用户码窗（非阻塞、可持有引用、成功自动关）----
        private Form deviceCodeForm = null;
        private Label deviceCodeLbl = null;
        /// R02：本次授权是否已结束（done/fail）。结束后迟到的 code 消息不得再弹窗。
        private bool deviceFlowCompleted = false;
        /// R66.2：本轮是否真的拿到了 Token —— 成功收尾不得再打「授权作废」这类失败文案。
        private bool deviceFlowSucceeded = false;

        /// 显示（或复用）用户码窗。不再用阻塞 MessageBox：
        /// 阻塞框会让"后台已拿到 Token"无法落 UI，且用户必须先点确定才能继续。
        internal void ShowDeviceCodeWindow(string code)
        {
            try
            {
                if (deviceCodeForm != null && !deviceCodeForm.IsDisposed)
                {
                    if (deviceCodeLbl != null && !deviceCodeLbl.IsDisposed) deviceCodeLbl.Text = code;
                    deviceCodeForm.Activate();
                    return;
                }
                Form f = new Form();
                f.Text = "浏览器登录 GitHub";
                f.ClientSize = new Size(430, 216);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false; f.MaximizeBox = false;
                f.Font = new Font("Microsoft Sans Serif", 9.5f);
                Label l = new Label();
                l.Text = "浏览器已打开 github.com/login/device。\r\n在页面输入下面的用户码，然后点 Authorize：";
                l.Location = new Point(18, 14); l.Size = new Size(394, 42);
                Label codeLbl = new Label();
                codeLbl.Text = code;
                codeLbl.Font = new Font("Consolas", 16f, FontStyle.Bold);
                codeLbl.ForeColor = AccentSoft;
                codeLbl.TextAlign = ContentAlignment.MiddleCenter;
                codeLbl.Location = new Point(18, 62); codeLbl.Size = new Size(394, 36);
                Label hint = new Label();
                hint.Text = "用户码已复制到剪贴板。授权成功后本窗口会自动关闭。";
                hint.ForeColor = FgDim;
                hint.Location = new Point(18, 104); hint.Size = new Size(394, 24);
                Button cancel = new Button();
                cancel.Text = "取消";
                cancel.Size = new Size(104, 30);
                cancel.Location = new Point(163, 152);
                cancel.Click += delegate { f.Close(); };
                f.Controls.Add(l); f.Controls.Add(codeLbl); f.Controls.Add(hint); f.Controls.Add(cancel);
                G.StyleDarkDialog(f);
                int formGen = G.DevFlowGen;   // R16：记录创建代会话——旧窗延迟关闭不污染新会话
                f.FormClosed += delegate
                {
                    if (deviceCodeForm == f) { deviceCodeForm = null; deviceCodeLbl = null; }
                    // R14：窗关闭（用户取消/X/结束）→ 本轮授权作废：代次自增+置取消+释放 Busy。
                    // 成功路径 ApplyDeviceFlowToken 已先落盘再关窗，代次自增只影响后续迟到消息（无害）。
                    // R16：仅当仍是本窗的会话时才作废——新会话已开始（Gen 已变）则零修改。
                    lock (G.ResLock)
                    {
                        if (G.DevFlowGen != formGen) return;
                        G.DevFlowGen++;
                        G.DevFlowCancel = true;
                        G.DevFlowBusy = false;
                    }
                    // R66.2：成功分支只保留 ApplyDeviceFlowToken 里那一行成功日志，这里不再重复也不打失败文案
                    if (!deviceFlowSucceeded)
                        G.Log("GitHub 登录：用户码窗口已关闭（" + (deviceFlowCompleted ? "授权流程结束" : "用户取消") + "）");
                };
                deviceCodeForm = f; deviceCodeLbl = codeLbl;
                f.Show(this);   // 非阻塞
            }
            catch { }
        }

        /// 关闭用户码窗（成功/失败/退出设置时调用）。只关自己持有的那个实例。
        /// 是否仍有用户码窗（测试与退出清理用）
        internal bool HasDeviceCodeWindow { get { return deviceCodeForm != null && !deviceCodeForm.IsDisposed; } }
        internal bool DeviceFlowCompleted { get { return deviceFlowCompleted; } }

        /// R02：新一轮授权开始，清掉上一轮结束标记（否则新一轮的 code 消息会被当成迟到消息丢掉）
        internal static void ResetDeviceFlowSession()
        {
            MainForm mf = G.UiForm as MainForm;
            if (mf != null && !mf.IsDisposed) mf.ResetDeviceFlow();
        }

        internal void ResetDeviceFlow() { deviceFlowCompleted = false; deviceFlowSucceeded = false; }

        /// R02：消费 done 终态——保存 Token 并关闭用户码窗，返回是否真正落盘。
        /// 必须在 UI 线程调用（会操作窗控件）；失败提示由调用方弹，避免测试被模态框卡住。
        internal bool ApplyDeviceFlowToken(string token)
        {
            deviceFlowCompleted = true;
            bool saved = ConfigForm.SetTokenAndSave(token);
            if (saved)
            {
                deviceFlowSucceeded = true;
                G.Log("GitHub Token 已通过浏览器登录获取（已写入 ini，输入框已同步）");
                SelfUpdate.StartCheck(false, true);   // R66.2：拿到 Token 立即用新额度重查一次，避免显示旧的匿名结果
            }
            else G.Log("GitHub Token 已获取但保存失败（配置文件不可写或被占用），未写入磁盘");
            CloseDeviceCodeWindow();   // 成功/失败都关：继续挂着会误导"还在等授权"
            return saved;
        }

        internal void CloseDeviceCodeWindow()
        {
            try
            {
                if (deviceCodeForm != null && !deviceCodeForm.IsDisposed) deviceCodeForm.Close();
            }
            catch { }
            deviceCodeForm = null; deviceCodeLbl = null;
        }

        /// 二维码刷新会话代次：每次发起刷新自增；关窗/退出教程/再次刷新都会让旧任务失效。
        private int qrRefreshGen = 0;
        /// R09：每个在线周期只回填一次——成功落盘后才置位（取号失败不置位，允许退避重试）
        private bool napQqFilled = false;
        /// R09：取号/落盘失败后的退避时间点（15s），到点才允许本在线周期内再试
        private DateTime? napQqRetryAt = null;
        /// R09：在线会话代次——掉线自增，在途回调据此丢弃，避免旧账号结果写进新会话
        private int napQqGen = 0;
        /// 测试用：让回填同步执行（生产恒 false）
        internal static bool NapQqSyncForTest = false;

        /// R09：回填在途标记——防止 tick 每 1s 重复发起取号（接口最长 2s 超时会叠出多个并发）
        private bool napQqPending = false;
        /// R09：在途请求身份。旧请求晚到时必须靠它确认归属，
        /// 否则会把新请求的 pending 清掉，下一 tick 又发一次并发取号（review-r4 00:15）。
        private int napQqReqId = 0;
        private int napQqPendingReq = 0;

        private Button btnExitTutorial = null;   // 左侧「退出教程」，仅教程进行中可见
        private Button btnResumeTutorial = null;  // R07 左侧「返回教程」，进度非 0 才可见
        private Button btnCheckUpdate = null;     // R66 左侧「检查更新」（退出管理器正上方）

        /// 教程开始/结束时切换「退出教程」按钮可见性
        internal void SetTutorialExitVisible(bool visible)
        {
            try { if (btnExitTutorial != null && !btnExitTutorial.IsDisposed) btnExitTutorial.Visible = visible; } catch { }
            // R07：退出/完成教程后 flag 归 0，「返回教程」同步隐藏；意外中断则保留入口
            try
            {
                if (btnResumeTutorial != null && !btnResumeTutorial.IsDisposed)
                    btnResumeTutorial.Visible = Onboarding.SavedStepFlag() != 0;
            }
            catch { }
        }

        private Label toastLbl = null;
        private System.Windows.Forms.Timer toastTimer = null;

        /// 轻量浮层提示：教程拦截点击时给可见反馈（只写日志用户看不到）
        internal void ShowToast(string text)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action(delegate { ShowToast(text); })); } catch { } return; }
            try
            {
                if (toastLbl == null || toastLbl.IsDisposed)
                {
                    toastLbl = new Label();
                    toastLbl.AutoSize = false;
                    toastLbl.TextAlign = ContentAlignment.MiddleCenter;
                    toastLbl.BackColor = Color.FromArgb(58, 60, 68);
                    toastLbl.ForeColor = Color.White;
                    toastLbl.Font = new Font("Microsoft YaHei UI", 9.5f);
                    toastLbl.Visible = false;
                    Controls.Add(toastLbl);
                }
                toastLbl.Text = text;
                int w = Math.Min(560, TextRenderer.MeasureText(text, toastLbl.Font).Width + 44);
                toastLbl.Size = new Size(w, 34);
                toastLbl.Location = new Point((ClientSize.Width - w) / 2, ClientSize.Height - 132);
                toastLbl.Visible = true;
                toastLbl.BringToFront();
                if (toastTimer == null)
                {
                    toastTimer = new System.Windows.Forms.Timer();
                    toastTimer.Interval = 2200;
                    toastTimer.Tick += delegate
                    {
                        toastTimer.Stop();
                        if (toastLbl != null && !toastLbl.IsDisposed) toastLbl.Visible = false;
                    };
                }
                toastTimer.Stop(); toastTimer.Start();
            }
            catch { }
        }

        /// 立即关闭已弹出的二维码窗（教程弹窗出现前调用）。
        /// 必须 Close 而不是 Hide：实测 Hide() 后隐藏窗口仍占着前台，新弹出的模态框拿不到激活，
        /// 用户第一次点击会被"激活窗口"吃掉。
        internal void HideQrPopups()
        {
            qrRefreshGen++;   // 关窗即取消在途刷新，旧任务回来不得重启组件
            try
            {
                if (napQrPop != null && !napQrPop.IsDisposed)
                {
                    bool wasVisible = napQrPop.Visible;
                    napQrPop.Close(); napQrPop = null;
                    if (wasVisible) G.Log("已关闭 NapCat 二维码窗口（避免与教程弹窗叠加遮挡点击）");
                }
                if (ddbQrPop != null && !ddbQrPop.IsDisposed)
                {
                    bool wasVisible = ddbQrPop.Visible;
                    ddbQrPop.Close(); ddbQrPop = null;
                    if (wasVisible) G.Log("已关闭 DDBOT 二维码窗口（避免与教程弹窗叠加遮挡点击）");
                }
            }
            catch { }
        }

        /// 允许二维码窗重新弹出（清掉"已弹过的码"记录）。        /// 不清的话，被教程弹窗压住的码要等组件下次重出码（最长约 120s）才会再出现。
        /// R08：「刷新二维码」——优先 NapCat 官方接口（不重启、不换窗），
        /// 接口失败/不可用才受控重启该安装目录的 NapCat 一次。
        /// 🔴 每次刷新带 generation：关窗/退出教程/再次点击都会让旧任务失效，
        ///    旧任务回来后既不更新 UI 也不触发重启（避免并发重启与复活已关窗口）。
        private bool RefreshNapCatQrAsync()
        {
            int gen = ++qrRefreshGen;
            Task.Run(delegate
            {
                string err;
                try { err = NapCatApi.RefreshQr(); }
                catch (Exception ex) { err = "刷新异常：" + Util.L10N(ex.Message); }
                if (IsDisposed || gen != qrRefreshGen)
                {
                    G.Log("二维码刷新结果已过期（窗口关闭或已发起新刷新），忽略本次结果");
                    return;
                }
                if (err == null)
                {
                    G.Log("已通过 NapCat 官方接口刷新二维码（未重启）");
                    return;
                }
                if (err == NapCatApi.RestartingMsg)
                {
                    // 服务端正在重启：属于正常中间态，等待它自己出新码，绝不再叠加重启
                    G.Log("NapCat 正在重启，等待其自行生成新二维码（不重复重启）");
                    return;
                }
                G.Log("官方刷新未成功（" + err + "），改为受控重启 NapCat 一次");
                try
                {
                    if (!IsDisposed)
                        BeginInvoke(new Action(delegate
                        {
                            if (gen == qrRefreshGen) RestartNapCatSafe();
                        }));
                }
                catch { }
            });
            return true;
        }

        private bool? lastQqOnlineState = null;
        private DateTime? lastQqOnlineNotifyAt = null;
        private DateTime? qqOfflineSince = null;
        private bool qqOfflineConfirmed = false;
        private bool napQqAutoLoginSynced = false;
        internal const int QqOfflineConfirmSec = 30;
        internal const int QqOnlineNotifyCooldownSec = 180;
        internal static Func<DateTime> SessionNowForTest = null;
        private static DateTime SessionNow() { return SessionNowForTest != null ? SessionNowForTest() : DateTime.Now; }

        /// R09：登录成功后回填机器人 QQ 号（后台线程取，UI 线程写）。
        /// 🔴 必须落盘：G.CfgSet 只改内存，不调 SaveCfg 等于没保存；
        ///    保存失败要回滚内存值并提示，不能谎称"已保存"。
        /// R09：会话状态推进——只依赖真实在线状态，不看二维码文件、不看码窗。
        /// 返回 true 表示本 tick 发起了回填（测试据此断言"无码也能触发"）。
        internal bool TickNapCatSession()
        {
            DateTime now = SessionNow();
            if (NapCatApi.OnlineAny())
            {
                bool hadOutage = G.QrOutageSince != null || G.LastQrNotifyAt != null || G.LastNapCatNotify != null;
                bool recoveredFromOffline = (lastQqOnlineState == false && qqOfflineConfirmed) || hadOutage;
                lastQqOnlineState = true;
                qqOfflineSince = null;
                qqOfflineConfirmed = false;

                // 🔴 真实在线=本轮掉线结束：清零扫码告警冷却与掉线计时，
                //    下次真掉线必须立刻发首封（禁止跨故障实例继承冷却）。
                if (G.QrOutageSince != null || G.LastQrNotifyAt != null || G.QrOutageNotified || G.NapCatAutoLoginTried)
                {
                    G.Log("NapCat 已在线，重置掉线通知冷却、单次通知锁与自动登录状态");
                    G.LastQrNotifyAt = null; G.LastNapCatNotify = null; G.QrOutageSince = null;
                    G.QrOutageNotified = false; G.NapCatAutoLoginTried = false; G.QrOutageSilentLogged = false;
                    G.NapCatQrRecoverAt = null; G.NapCatRecoverAt = null; G.NapCatRecoverFail = 0;
                    // R60：登录成功后复位主动取码状态，下次掉线可立即重新取码
                    G.QrProbeMissingSince = null; G.QrProbeAt = null; G.QrProbeFail = 0;
                }
                if (NapCatApi.Available && !napQqAutoLoginSynced)
                {
                    string cfgQq = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
                    if (NapCatApi.IsValidQqNumber(cfgQq))
                    {
                        napQqAutoLoginSynced = true;
                        Task.Run(delegate { NapCatApi.SyncAutoLoginAccount(cfgQq); });
                    }
                }
                if (recoveredFromOffline && G.CfgGet("NativeOnlineNotify") != "0"
                    && (!string.IsNullOrEmpty(G.CfgGet("NotifyTo")) || Net.NotifyCaptureForTest != null))
                {
                    if (DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline == false)
                    {
                        G.Log("DDBOT OneBot WS 尚未就绪，暂缓发送【上线通知】");
                    }
                    else if (lastQqOnlineNotifyAt != null && (now - lastQqOnlineNotifyAt.Value).TotalSeconds < QqOnlineNotifyCooldownSec)
                    {
                        G.Log("上线通知冷却中（" + QqOnlineNotifyCooldownSec + " 秒内不重复发送），已跳过");
                    }
                    else
                    {
                        lastQqOnlineNotifyAt = now;
                        string qq = G.CfgGet("NapCatQQ");
                        string qqPart = string.IsNullOrEmpty(qq) ? "" : ("\n机器人QQ：" + qq);
                        Net.SendNotifyAsync("【上线通知】QQ 机器人已上线",
                            "来源：DDBOT 管理器监控\n时间：" + now.ToString("yyyy-MM-dd HH:mm:ss") + qqPart +
                            "\n现象：NapCat QQ 已登录并连接成功，机器人恢复在线运行。");
                    }
                }
                if (!napQqFilled && !napQqPending && (napQqRetryAt == null || DateTime.Now >= napQqRetryAt.Value))
                {
                    FillNapCatQqAsync();
                    return true;
                }
                return false;
            }
            if (qqOfflineSince == null) qqOfflineSince = now;
            bool hadOutageEv = G.QrOutageSince != null || G.LastQrNotifyAt != null || G.LastNapCatNotify != null;
            bool explicitOffline = NapCatApi.State == 0
                || (DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline == false);
            bool coldStartUnknown = !NapCatApi.Available && !NapCatApi.EverAvailable && NapCatApi.OnlineOverride == null;
            // 明确离线 / 已有掉线事件 / 持续离线满 30 秒 → 确认真掉线；
            // 管理器刚启动且首轮 WebUI 探测尚未返回（ST_UNKNOWN）时不立即置确认态，防止重启管理器误发【上线通知】
            if (explicitOffline || hadOutageEv
                || (!coldStartUnknown && lastQqOnlineState == null)
                || (now - qqOfflineSince.Value).TotalSeconds >= QqOfflineConfirmSec)
            {
                qqOfflineConfirmed = true;
            }
            lastQqOnlineState = false;
            // 掉线/切号：作废在途回填，重置本周期状态
            if (napQqFilled || napQqRetryAt != null || napQqPending) napQqGen++;
            napQqFilled = false; napQqRetryAt = null; napQqPending = false; napQqPendingReq = 0;
            Onboarding.NapIdentityPersisted = false;
            return false;
        }

        /// R09：回填是否已完成（测试与诊断用）
        internal bool NapQqFilled { get { return napQqFilled; } }
        internal DateTime? NapQqRetryAt { get { return napQqRetryAt; } }
        internal int NapQqGen { get { return napQqGen; } }
        internal bool NapQqPending { get { return napQqPending; } }
        internal int NapQqPendingReq { get { return napQqPendingReq; } }
        /// 最近一次发起的请求编号（测试用来构造"旧请求晚到"）
        internal int NapQqReqIdSnapshot { get { return napQqReqId; } }

        private void FillNapCatQqAsync()
        {
            int gen = napQqGen;
            int req = ++napQqReqId;
            napQqPending = true; napQqPendingReq = req;
            if (NapQqSyncForTest)
            {
                // 测试路径：同步走完"取号 → 落地"，无需消息循环也能验证整条链路
                string q0 = null;
                try { q0 = NapCatApi.GetQQNumber(); } catch { q0 = null; }
                ApplyNapCatQq(gen, req, q0);
                return;
            }
            Task.Run(delegate
            {
                string qq = null;
                try { qq = NapCatApi.GetQQNumber(); }
                catch { qq = null; }
                try
                {
                    if (IsDisposed) { ClearPendingIfOwner(req); return; }
                    // 所有状态改写统一回 UI 线程，避免后台线程写 DateTime?/bool 的撕裂
                    BeginInvoke(new Action(delegate { ApplyNapCatQq(gen, req, qq); }));
                }
                catch { ClearPendingIfOwner(req); }
            });
        }

        /// 后台异常/Dispose 分支也不得越权：只清自己那次请求的 pending
        private void ClearPendingIfOwner(int req)
        {
            if (req != napQqPendingReq) return;
            napQqPending = false; napQqPendingReq = 0;
        }

        /// R09：回填落地。仅在会话代次未变时写入；取号失败或落盘失败都退避 15s 再试，
        /// 成功（含值未变化）才置 napQqFilled，保证本在线周期不再重复取号。
        internal void ApplyNapCatQq(int gen, int req, string qq)
        {
            // 🔴 归属确认必须最先做：旧会话/旧请求的回调不得改新会话任何字段（含 pending）。
            //    旧实现先写 napQqPending=false 再判 gen，会把新请求的在途标记清掉。
            // R27-C：过期回调不触碰 pending/retryAt（新会话的在途标记属于新请求）——
            // 唯一例外是掉线置位的退避残留：本回调若因掉线竞态过期且 Online 仍真，
            // 由下一个 tick 重新发起（TickNapCatSession 的 !pending 判断天然允许）。
            if (req == 0 || gen != napQqGen || req != napQqPendingReq)
            {
                G.Log("机器人QQ号回填已过期（期间掉线、切换账号或已发起新请求），丢弃本次结果");
                return;
            }
            napQqPending = false; napQqPendingReq = 0;
            if (string.IsNullOrEmpty(qq))
            {
                napQqRetryAt = DateTime.Now.AddSeconds(15);
                G.Log("未能从 NapCat 取到机器人QQ号，15 秒后重试（保留原值）");
                return;
            }
            string old = G.CfgGet("NapCatQQ");
            if (string.Equals(old, qq, StringComparison.Ordinal))
            {
                napQqFilled = true;
                Onboarding.NapIdentityPersisted = true;
                napQqRetryAt = null;   // 本周期已确认，清掉之前失败留下的退避
                SyncNapCatQqField(qq, old);
                G.Log("机器人QQ号未变化，无需保存");
                return;
            }
            G.CfgSet("NapCatQQ", qq);
            if (!Util.SaveCfg())
            {
                G.CfgSet("NapCatQQ", old ?? "");   // 回滚，避免内存/磁盘不一致
                napQqRetryAt = DateTime.Now.AddSeconds(15);
                G.Log("机器人QQ号保存失败，已恢复原值并 15 秒后重试（请检查配置文件是否可写）");
                return;
            }
            napQqFilled = true;
            Onboarding.NapIdentityPersisted = true;
            napQqRetryAt = null;   // 成功落盘，清掉退避
            SyncNapCatQqField(qq, old);
            G.Log(string.IsNullOrEmpty(old)
                ? "已回填机器人QQ号并保存"
                : "机器人QQ号已更新（检测到账号切换）并保存");
        }

        /// 把 QQ 号同步到配置页可见输入框（存在时）
        private void SyncNapCatQqField(string qq, string previous)
        {
            try
            {
                ConfigForm cf = ConfigForm.Instance;
                if (cf == null || cf.IsDisposed) return;
                cf.SyncNapCatQqFromSession(qq, previous);
            }
            catch { }
        }

        internal void AllowQrRepopup() { NapQrPopMtime = null; NapQrPopHash = null; DDBotQrPopMtime = null; }

        /// 刷新会话代次（测试断言收尾是否作废在途刷新）
        internal int QrRefreshGen { get { return qrRefreshGen; } }

        // 弹出（或聚焦已存在的）登录二维码窗口；检测在 UI 定时器线程，直接操作控件
        /// 2026-10-25 Codex R11 审查：外部看图窗自动关闭分支已整体移除（归属不可证=零触碰，
        /// 安全限制记录于 TickQrPopupCore 调用点注释）。P/Invoke 一并清理。

        /// 2026-10-24 死锁修复：线程模态（ShowDialog/MessageBox）会禁用同线程所有窗，
        /// TopMost 码窗盖在模态上=谁都点不到。模态前降置顶（窗保持打开、各自独立），
        /// 模态关闭后还原置顶。SubsPage 登录窗经 loginWindows 一并处理。
        internal void DemoteQrPopups()
        {
            try
            {
                foreach (QrPopup p in new QrPopup[] { napQrPop, ddbQrPop })
                    if (p != null && !p.IsDisposed) p.TopMost = false;
                SubsPage.DemoteAllLoginWindows(false);
            }
            catch { }
        }

        internal void RestoreQrTopMost()
        {
            try
            {
                foreach (QrPopup p in new QrPopup[] { napQrPop, ddbQrPop })
                    if (p != null && !p.IsDisposed) p.TopMost = false;
                SubsPage.DemoteAllLoginWindows(false);
            }
            catch { }
        }

        // 清理"上轮残留"的过期二维码 png（服务器实锤：qrcode.png 停在 11-17、weibo_debug.png 停在 11-19）。
        // 🔴 只删明确列出的两个二维码 png 文件名，绝不触碰 application.yaml 的 B站/微博凭证、
        //    NapCat cache 里的 device.json/登录态，也不杀进程——换码由既有 RestartDDBot/重启流程负责。
        private static void RemoveStaleQrPng(string path, string label)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string name = Path.GetFileName(path);
                if (!name.Equals("qrcode.png", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("weibo_debug.png", StringComparison.OrdinalIgnoreCase)) return;
                if (!File.Exists(path)) return;
                File.Delete(path);
                G.Log("已清理上轮残留的过期" + label + "二维码图片（仅 png，未触碰登录凭证/登录态）");
            }
            catch { }
        }

        internal void ShowLoginQrPopup(ref QrPopup slot, string title, string file, string tip)
        {
            try
            {
                if (QrPopSuppressed) return;   // 教程弹窗显示期间不弹码窗，避免弹窗叠加吞点击
                if (title.StartsWith("DDBOT -", StringComparison.Ordinal))
                    slot = SubsPage.CreatePlatformQr(Path.GetFileName(file).Equals("weibo_debug.png", StringComparison.OrdinalIgnoreCase) ? "weibo" : "bilibili", file, SubsPage.RefreshAll);
                else if (slot == null || slot.IsDisposed) slot = new QrPopup(title, file, tip, true);
                if (slot == null || slot.IsDisposed) return;
                slot.UpdateQrPath(file);
                slot.TopMost = false;   // 一般前置，允许其他窗口正常覆盖
                // 🔴 换码起点统一先清空旧图（QQ/B站/微博一致）：新码未就绪前绝不让用户扫到上一张已失效的码
                slot.ClearQrImage("旧二维码已失效，正在获取新码…");
                if (slot.WindowState == FormWindowState.Minimized) slot.WindowState = FormWindowState.Normal;
                bool wasVisible = slot.Visible;
                if (!wasVisible) slot.Show();
                else if (File.Exists(file)) slot.RefreshNow();
                slot.BringToFront();
                slot.Activate();
            }
            catch { }
        }

        private void EnsureNapQrPopupHandlers(QrPopup pop)
        {
            if (pop == null || pop.IsDisposed || ReferenceEquals(boundNapQrPop, pop)) return;
            boundNapQrPop = pop;
            pop.ConfigureRefresh(delegate { return RefreshNapCatQrAsync(); });
            // P1：用户点 X 关窗同样要作废在途刷新（否则关窗后仍可能触发重启）
            pop.FormClosed += delegate { qrRefreshGen++; };
        }

        /// R6：生产环境的"是否自动修复缩进"询问。测试通过 ResetStatics 置 null（默认拒绝），
        /// 需要接受的用例自行注入，避免无消息循环时弹模态挂死。
        /// R7：决策阶段可能跑在后台写入线程（文件在决策后被改动时的再校验路径）——
        /// 确认框必须 Invoke 编组到 UI 线程并有所属窗口，不允许无主模态。
        private static void InstallYamlRepairConfirm()
        {
            BotConfig.RepairConfirm = delegate(string detail) { return AskYamlRepair(detail); };
        }
        internal static bool AskYamlRepair(string detail)
        {
            if (G.SuppressProcessLaunch) return false;
            Form ui = G.UiForm;
            if (ui != null && !ui.IsDisposed && ui.IsHandleCreated && ui.InvokeRequired)
            {
                bool result = false;
                try { ui.Invoke((MethodInvoker)delegate { result = AskYamlRepair(detail); }); } catch { }
                return result;
            }
            IWin32Window owner = (ui != null && !ui.IsDisposed && ui.IsHandleCreated) ? ui : null;
            return MessageBox.Show(owner, detail + Environment.NewLine + Environment.NewLine +
                    "是否自动补齐缩进（先备份原文件，其它内容不动）？",
                    "配置缩进异常", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        /// 是否应提示扫码：只有"确知离线"才算需要扫；
        /// 状态未知（WebUI 不可达 / WS 断开）且已记录过机器人QQ号时，视为已登录、不弹旧码，
        /// 否则一次网络抖动就会把已登录用户重新拉回扫码。
        internal bool CanPromptScan()
        {
            // R32：三态 + 会话事实，不再拿"配置里有没有号码"当在线证据。
            if (NapCatApi.OnlineAny()) return false;                       // 已登录（含 DDBOT 日志兜底）
            if (NapCatApi.ScannedAny()) return false;                      // 已扫码待确认（含日志兜底）：不重扫
            if (napQqFilled) return false;                                  // 本次会话已确认登录成功，不因抖动重扫
            return true;   // 真的没登录：新码该显示；同一张旧码由 NapQrPopMtime 基线拦住
        }

        /// R43：二维码弹窗用的"NapCat 是否还活着"判据。
        /// 后台 monitor 的 NapRunning 最多 5s 才刷新一次，新码刚写入时缓存可能仍是"未运行"；
        /// 只认缓存就会走 else 分支重置基线、永不弹窗（线上 2026-11-22 14:29:55 起 NapCat、
        /// 14:30:00 写出新码，manager.log 无任何"检测到二维码变化"记录）。
        /// 所以缓存为假时再看真实进程。ProcessExistsProbe 仅供隔离回归注入进程表，
        /// 生产恒为 null——不伪造进程名，避免掩盖真实的"NapCat 进程已消失"。
        internal static Func<string, bool> ProcessExistsProbe;

        internal static bool NapAliveForQr(bool napRunning)
        {
            if (napRunning) return true;
            try
            {
                Func<string, bool> probe = ProcessExistsProbe;
                if (probe != null) return probe("NapCatWinBootMain");
                return Process.GetProcessesByName("NapCatWinBootMain").Length > 0;
            }
            catch { return napRunning; }
        }

        // R43：二维码变化分支是否成立（进程活着 + 码文件在位）。抽成显式判据只为让隔离回归能直接
        // 断言"进程在 5s 窗口内退出 => 不进弹窗分支"，避免用例直接调 TickQrPopupCore 绕过这道门
        // 而造成假通过/假失败。
        internal static bool QrChangeApplicable(bool napAlive, string qr)
        {
            return napAlive && !string.IsNullOrEmpty(qr) && File.Exists(qr);
        }

        /// R11/R09：二维码窗的三态决策（弹码 / 待确认 / 登录成功关窗）。
        /// 从 BotTimerTick 抽出，输入全部由调用方给出，便于用真实 QrPopup 做闭环回归；
        /// 生产调用点仍是 tick 用真实进程/文件/接口状态计算后传入。
        internal void TickQrPopupCore(string qr, DateTime mt, bool fresh)
        {
                    string curHash = QrPopup.ComputeFileHash(qr);
                    bool changedFromShown = NapQrPopMtime == null || mt > NapQrPopMtime.Value
                        || (!string.IsNullOrEmpty(curHash) && !string.Equals(curHash, NapQrPopHash, StringComparison.Ordinal));
                    if (fresh && CanPromptScan() && changedFromShown)
                    {
                        ShowLoginQrPopup(ref napQrPop, "扫码登录机器人QQ",
                            qr, "用手机QQ扫描下方二维码，登录机器人QQ（建议勾选「默认登录」，之后的快速登录才免确认）。");
                        // R05/R08：码窗提供「刷新二维码」，走 NapCat 官方接口（不重启）；
                        // 只有接口失败才受控重启一次。刷新在后台线程，不冻 UI。
                        EnsureNapQrPopupHandlers(napQrPop);
                        // 必须"弹成功后再记 mtime"：被教程弹窗抑制时这里不会弹，
                        // 提前记会让抑制解除后再也不弹，只能等 NapCat 下次重出码（约 120s）
                        if (napQrPop != null && !napQrPop.IsDisposed && napQrPop.Visible)
                        {
                            NapQrPopMtime = mt;
                            NapQrPopHash = curHash;
                            // R61：把「这张码已展示过」落到 ini（NapCat 日志文件名+出码时刻做签名），
                            // 管理器关掉再开也不会把同一张码重弹一次。
                            NapCatQrLog.MarkShown();
                        }
                    }
                    // 🔴 P1 修复：只有"真实登录成功"才关窗取号。
                    //    扫码接受（qrLoginAccepted / SCANNED）只代表手机已确认，core 还没就绪，
                    //    此时取号必然失败；用它关窗会造成"窗关了、号没回填、也没有下一次机会"。
                    if (napQrPop != null && !napQrPop.IsDisposed && napQrPop.Visible && NapCatApi.OnlineAny())
                    {
                        G.Log("机器人QQ已登录（" + (NapCatApi.Available ? "NapCat 直查 phase=" + NapCatApi.Phase : "DDBOT 日志 Bot online") + "）——关闭二维码窗口");
                        napQrPop.NotifySuccess();
                        // 记住"这张码已被消费"而不是清空：NapCat 登录后不一定立刻删码文件
                        // （真人实测扫码成功时 qrcode.png 仍在），清空会让下一 tick 把同一张旧码再弹出来。
                        NapQrPopMtime = mt;
                        NapQrPopHash = curHash;
                        qrRefreshGen++;   // 取消在途刷新，避免关窗后仍触发重启
                    }
                    else if (napQrPop != null && !napQrPop.IsDisposed && napQrPop.Visible && NapCatApi.ScannedAny())
                    {
                        // 已扫码待确认：保持窗口，只更新提示，不关窗、不当作登录成功
                        napQrPop.ShowPendingConfirm();
                    }
        }

        /// R6：B站/微博码窗的本轮成功关窗（NapCat 走 TickQrPopupCore，平台码窗走这里）。
        /// 三条件缺一不可：
        /// ① 窗口本轮基线存在（QrPopup.PlatformOpenedEmptyAt——创建/重开时凭据为空才记录；
        ///    旧非空 Cookie 开窗基线为 null，永不自动关）；
        /// ② 本轮凭据从空变为有效（B站=SESSDATA+bili_jct 双字段齐备；微博=sub 非空）；
        /// ③ 平台一致的成功事件发生在基线之后（NapCat/对方平台/旧回调/文件消失都不算）。
        /// 即便二维码文件仍在也关（Success 内部 900ms 后 Close）；关窗后旧码因 mtime 已消费不再重弹。
        internal void TickPlatformQrSuccess(QrPopup pop, string section)
        {
            try
            {
                if (pop == null || pop.IsDisposed || !pop.Visible) return;
                if (pop.AdminSessionMode) return;   // 无重启 Admin 会话由 QrPopup 自身轮询 /api/v1/login/qrcode/status 闭环关窗
                DateTime? openedAt = pop.PlatformOpenedEmptyAt;
                bool configured = section == "bilibili" ? BotConfig.BiliConfigured() : BotConfig.WeiboConfigured();
                if (!configured) { G.Log("[" + section + "码窗] 未检测到本轮凭据，继续等待"); return; }
                DateTime? okAt = section == "bilibili" ? DdbotLog.LastBiliScanOkAt : DdbotLog.LastWeiboScanOkAt;
                if (okAt == null) { G.Log("[" + section + "码窗] 凭据已写入但尚未收到 DDBOT 成功日志，继续等待"); return; }
                // 2026-10-24 用户实测：已有凭据时开窗（切换账号）基线为 null 永不自动关——
                // 补快照通道：凭据值相对开窗快照已变化（=换了号）且成功事件晚于开窗 → 同样关窗；
                // 同号重登（值不变）不自动关，避免旧会话误关。
                bool baselineOk;
                if (openedAt != null) baselineOk = okAt.Value >= openedAt.Value;
                else if (pop.PlatformCredSnapshot != null)
                    baselineOk = okAt.Value >= pop.PlatformOpenedAt && BotConfig.CredSnapshot(section) != pop.PlatformCredSnapshot;
                else { G.Log("[" + section + "码窗] 开窗时已有凭据且无快照基线，不自动关窗"); return; }
                if (!baselineOk) { G.Log("[" + section + "码窗] 成功事件早于本轮开窗或凭据未变化，继续等待"); return; }
                G.Log((section == "bilibili" ? "B站" : "微博") + "扫码登录成功（本轮凭据已写入且 DDBOT 已确认）——关闭二维码窗口");
                pop.PlatformOpenedEmptyAt = null;   // 消费即作废，防同轮重复触发
                pop.PlatformCredSnapshot = null;    // 快照同样消费（切换账号通道）
                pop.NotifySuccess();               // QrPopup.Success 幂等（Scanned 防重入），UI 线程直调安全
            }
            catch { }
        }

        private void BotTimerTick(object sender, EventArgs e)
        {
            if (G.MigrationInProgress) return;
            // 看门狗：抑制标志必须跟着"教程模态窗是否真的开着"走，
            // 否则某条路径漏了复位，码窗会被永久压住（用户看不到码、无法登录）。
            if (QrPopSuppressed && !Onboarding.HasModalOpen) QrPopSuppressed = false;
            // 只读消费 DDBOT 日志增量：上线/扫码成功事件由日志驱动，不碰任何文件
            DdbotLog.Pump();
            // 直接问 NapCat（WebUI CheckLoginStatus）——最权威状态源，后台线程、不阻塞界面
            NapCatApi.Kick();
            try
            {
                MonitorSnap s;
                lock (snapLock) { s = snap; }
                if (!s.Ready) return;   // 监控首拍未落地不动作（防虚假"进程消失"邮件）
                // ---- DDBOT 保活（维护/安装/迁移进行中整段跳过；Hold=更新后等待手动启动） ----
                bool dirOk = !string.IsNullOrEmpty(G.CfgGet("DDBotDir")) && Directory.Exists(G.CfgGet("DDBotDir")) && !string.IsNullOrEmpty(G.DDBotExe);
                if (!G.IsAnyMaintenanceActive())
                {
                    if (G.DDBotHold && !s.DdRunning)
                    {
                        SetTrayText("DDBOT 管理器 - DDBOT 已更新，等待手动启动");
                    }
                    else if (!s.DdRunning && dirOk)
                    {
                        if (G.CfgGet("DDBotAutoPull") != "0")
                        {
                            SetTrayText("DDBOT 管理器 - DDBOT 掉线");
                            G.Log("DDBOT 已退出，自动拉起（后台执行）...");
                            G.StartCount++; G.LastRestartTime = DateTime.Now;
                            Task.Run(delegate { PullDDBot(); });
                        }
                        else
                        {
                            SetTrayText("DDBOT 管理器 - DDBOT 掉线");
                            if (!warned.ContainsKey("ddbotpull") || !warned["ddbotpull"])
                            {
                                warned["ddbotpull"] = true;
                                G.Log("DDBOT 未运行：自动拉起已关闭（设置-组件路径可开启），保持不拉起");
                            }
                        }
                    }
                    else if (!s.DdRunning && !dirOk)
                    {
                        if (!warned.ContainsKey("ddbotdir") || !warned["ddbotdir"])
                        {
                            warned["ddbotdir"] = true;
                            G.Log("DDBOT 目录未配置或不存在，不执行自动拉起（配置好路径后自动恢复保活）");
                        }
                        SetTrayText("DDBOT 管理器 - DDBOT 未配置");
                    }
                    else if (s.DdRunning)
                    {
                        G.DDBotHold = false;   // DDBOT 在跑（手动启动也算），保活恢复正常接管
                        SetTrayText("DDBOT 管理器");
                    }
                }
                if (s.DdRunning) TickPushHealthWatchdog();
                else oneBotDownSince = null;
                // ---- DD_Screen 保活（自动拉起可配置，默认关；维护期跳过） ----
                string dsDir = G.CfgGet("DDScrDir");
                if (!G.IsAnyMaintenanceActive() && !s.DdsRunning && !string.IsNullOrEmpty(dsDir) && Directory.Exists(dsDir))
                {
                    if (G.CfgGet("DDScrAutoPull") == "1")
                    {
                        SetTrayText("DDBOT 管理器 - DD_Screen 掉线");
                        G.Log("DD_Screen 已退出，后台清理残留窗口并拉起...");
                        string dsDirKeep = G.CfgGet("DDScrDir");
                        Task.Run(delegate { DdsKeepJob(dsDirKeep); });
                    }
                    else
                    {
                        SetTrayText("DDBOT 管理器 - DD_Screen 掉线");
                        if (!warned.ContainsKey("ddscrpull") || !warned["ddscrpull"])
                        {
                            warned["ddscrpull"] = true;
                            G.Log("DD_Screen 未运行：自动拉起未开启（默认关闭，设置-组件路径可开启）");
                        }
                    }
                }
                // ---- R09：机器人QQ会话状态（与码窗/二维码文件完全解耦）----
                //  真正无码的快速登录也必须能回填；接口临时失败要有界重试。
                TickNapCatSession();

                // ---- NapCat 监控（进程消失=崩溃通知；人工重启/更新安装期间静默） ----
                bool muted = G.NapCatMuteUntil != null && DateTime.Now < G.NapCatMuteUntil.Value;
                bool napRunning = s.NapRunning;
                if (NapCatWasRunning && !napRunning)
                {
                    if (G.IsAnyMaintenanceActive()) G.Log("NapCat 进程已退出（系统维护/安装进行中，已暂关自动拉起）");
                    else if (muted) G.Log("NapCat 进程已消失（人工重启中，静默）");
                    else
                    {
                        G.Log("NapCat 进程已消失");
                        NapCatCrashNotify();
                        NapCatAutoRecover();
                    }
                }
                NapCatWasRunning = napRunning;
                if (napRunning && G.NapCatRecoverFail > 0)
                {
                    G.Log("NapCat 已恢复运行，重置自动重试计数");
                    G.NapCatRecoverFail = 0; G.NapCatRecoverAt = null;
                }
                // ---- 二维码变化 = 需扫码（独立冷却；人工重启期间刷新不算） ----
                string qr = Util.EffectiveQrPngPath();
                // R43：弹窗判据不再只看后台 monitor 的缓存标志（最多 5s 才刷新一次）——新码写入时
                // 若缓存仍是"未运行"，会走下面的 else 重置基线不弹窗；等下拍标志转真，快速登录多半
                // 已经成功（CanPromptScan 为假），扫码窗就永远不出现了（线上 2026-11-22 14:29:55
                // 起 NapCat、14:30:00 写出新码，manager.log 里无任何"检测到二维码变化"记录）。
                bool napAlive = NapAliveForQr(napRunning);
                if (QrChangeApplicable(napAlive, qr))
                {
                    // 只弹"本次启动后生成的新码"：码 mtime 早于 NapCat 进程启动时间 = 上轮残留的
                    // 过期码，弹了也是扫不上的废码（用户实测反馈）；登录成功后 NapCat 会清码文件
                    // = 已登录时文件不存在自然不弹。三个状态全覆盖。
                    DateTime napStart = DateTime.MinValue;
                    try
                    {
                        Process[] nps = Process.GetProcessesByName("NapCatWinBootMain");
                        if (nps.Length > 0) napStart = nps[0].StartTime;
                    }
                    catch { }
                    DateTime mt = File.GetLastWriteTime(qr);
                    // R42：fresh 判据加固——NapCat 进程取不到（刚起/权限/换 PID）时不再直接判"过期"，
                    // 否则刚写出的新码会被当成上轮残留清掉，用户看到的扫码窗是空白
                    // （线上 2026-11-22 14:03:19 / 14:11:39 两次"已清理上轮残留的过期QQ二维码图片"实锤）。
                    bool fresh;
                    if (napStart != DateTime.MinValue) fresh = mt >= napStart.AddSeconds(-2);
                    else fresh = (DateTime.Now - mt).TotalSeconds <= 180;
                    string curQrHash = QrPopup.ComputeFileHash(qr);
                    // R61：日志证据门（NapCat 侧）——「有没有出码 / 这个码是否已被消费 / 是不是同一张码」
                    // 只认 NapCat 日志，本地 qrcode.png 的 mtime 退为交叉校验（NapCatQrLog.ShouldShow）。
                    // 补充实时刷新兜底：运行期间文件 mtime 推进且内容指纹变化（如刷新出新码但日志未再写入/被旧错覆盖），允许放行弹窗。
                    string napWhy;
                    bool napLogOk = NapCatQrLog.ShouldShow(qr, out napWhy);
                    bool mtimeAdvanced = G.LastQrMtime != null && mt > G.LastQrMtime.Value;
                    bool hashChanged = !string.IsNullOrEmpty(curQrHash) && !string.Equals(curQrHash, lastObservedQrHash, StringComparison.Ordinal);
                    bool liveRefreshed = fresh && (DateTime.Now - mt).TotalSeconds <= 180
                        && CanPromptScan()
                        && (mtimeAdvanced || hashChanged)
                        && (string.IsNullOrEmpty(lastObservedQrHash) || hashChanged);
                    if (!napLogOk && liveRefreshed)
                    {
                        G.Log("[QQ码] 检测到二维码实时刷新（文件已更新），放行弹窗");
                    }
                    else if (!napLogOk && NapCatQrLog.ShouldLogSkip(napWhy))
                    {
                        G.Log("[QQ码] 不展示：" + napWhy);
                    }
                    bool showQr = fresh && (napLogOk || liveRefreshed);
                    if (!fresh && (DateTime.Now - mt).TotalSeconds > 180)
                    {
                        // 只有"确实很旧"（超过 3 分钟）才当上轮残留废码清掉；只删这一张 png，
                        // 不碰 cache 里的 device.json/登录态，不误删本次启动的有效码。
                        RemoveStaleQrPng(qr, "QQ");
                        if (napQrPop != null && !napQrPop.IsDisposed) napQrPop.ClearQrImage("旧二维码已失效，等待新码…");
                    }
                    TickQrPopupCore(qr, mt, showQr);
                    if (showQr && CanPromptScan() && G.LastQrMtime != null && mt > G.LastQrMtime.Value)
                    {
                        if (muted)
                        {
                            string cfgQqMuted = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
                            if (Volatile.Read(ref NapCatRestartBusy) == 0 && NapCatApi.Available && !G.NapCatAutoLoginTried && NapCatApi.IsValidQqNumber(cfgQqMuted))
                            {
                                G.Log("检测到二维码变化（人工重启后未自动上号，立即尝试快速登录/密码登录）");
                                StartOneShotAutoLoginAsync(qr, false, true);
                            }
                            else
                            {
                                G.Log("检测到二维码变化（人工重启中，静默）");
                            }
                        }
                        else if (G.QrOutageNotified)
                        {
                            // R82 防风控一次制：本轮掉线已经发送过 1 次离线二维码/验证码通知，
                            // 绝不再随每 2 分钟二维码轮换重复发信或重启 NapCat，静待用户手动登录/重启。
                            if (!G.QrOutageSilentLogged)
                            {
                                G.QrOutageSilentLogged = true;
                                G.Log("本轮掉线已发送过 1 次离线通知，为防 QQ 风控不再重复发送邮件或触发登录，等待手动扫码或重启 NapCat");
                            }
                        }
                        else if (G.NapCatAutoLoginBusy)
                        {
                            G.Log("检测到二维码变化（正在执行本轮单次自动登录尝试，暂不抢发邮件）");
                        }
                        else
                        {
                            G.Log("检测到二维码变化（需扫码登录）");
                            if (G.QrOutageSince == null) G.QrOutageSince = DateTime.Now;
                            int qrCoolMin = 30;
                            int.TryParse(G.CfgGet("QrNotifyCoolMin"), out qrCoolMin);
                            if (qrCoolMin <= 0) qrCoolMin = 30;
                            bool afterRecovery = (G.NapCatQrRecoverAt != null && DateTime.Now >= G.NapCatQrRecoverAt.Value)
                                || (DateTime.Now - G.QrOutageSince.Value).TotalMinutes >= qrCoolMin;

                            string cfgQq = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
                            if (NapCatApi.Available && !G.NapCatAutoLoginTried && NapCatApi.IsValidQqNumber(cfgQq))
                            {
                                StartOneShotAutoLoginAsync(qr, afterRecovery);
                            }
                            else
                            {
                                DateTime? prevAt = G.LastQrNotifyAt;
                                SendQrScanNotify(afterRecovery, qr);
                                if (G.LastQrNotifyAt != prevAt)
                                {
                                    G.QrOutageNotified = true;
                                    G.QrOutageSilentLogged = false;
                                }
                                if (NapCatApi.Available)
                                    G.Log("NapCat WebUI 正常，已发送单次离线二维码（后续静默等待，不再反复刷新或重启）");
                                else
                                    G.Log("已发送单次离线二维码（为防风控不再循环重启 NapCat，请手动扫码或重启 NapCat）");
                            }
                        }
                    }
                    G.LastQrMtime = mt;
                    lastObservedQrHash = curQrHash;
                }
                else if (!napAlive) { NapQrPopMtime = null; NapQrPopHash = null; }   // NapCat 重启后新码必然 mtime 更新，重置防漏弹
                // ---- R60 掉线主动取码（用户 2026-12-05）：
                //  被踢下线/凭证失效时 NapCat 进程仍在，但不会重写 qrcode.png —— 上面只认 mtime 变化的
                //  旧链路既不弹窗也不自动重启。这里按"进程在但未登录"主动取码并弹窗。
                TickQrOutageRecover(napAlive);
                // ---- DDBOT 扫码码（源码全景，2026-10-12 实查 DDBOT-WSa-next-dev）：
                //  ① <DDBotDir>\qrcode.png —— DDBOT 本体 QQ 登录码（token 失效时 bot/bot/login.go）
                //     与 B 站扫码登录码（lsp/bilibili/qrlogin.go）共用同一文件名，登录流程结束即删；
                //  ② <DDBotDir>\weibo_debug.png —— 微博扫码码（lsp/weibo/qrlogin.go，OutputDir="."）。
                //  🔴 微博码文件名是 weibo_debug.png——旧监测盯的 weibo_qrcode.png 在源码里不存在（臆造名，从未生效）。
                //  两文件都只弹"本次 DDBOT 启动后的新码"（残留旧码不弹，同 NapCat 判定）。
                if (s.DdRunning && !string.IsNullOrEmpty(G.CfgGet("DDBotDir")))
                {
                    string ddDir = G.CfgGet("DDBotDir");
                    DateTime dStart = DateTime.MinValue;
                    try
                    {
                        Process[] dps = Process.GetProcessesByName(G.DDBotExeName);
                        if (dps.Length > 0) dStart = dps[0].StartTime;
                    }
                    catch { }
                    if (dStart != DateTime.MinValue)
                    {
                        // ① qrcode.png —— 用户定版（2026-10-12）：DDBOT 的 QQ 登录全由 NapCat 负责，
                        // 此文件**只用于 B 站扫码登录**，标题/文案固定，不做场景判定
                        string dqr = Path.Combine(ddDir, "qrcode.png");
                        QrPopup openBili = SubsPage.GetLoginWindow("bilibili");
                        if (File.Exists(dqr) && (openBili == null || !openBili.AdminSessionMode))
                        {
                            DateTime dmt = File.GetLastWriteTime(dqr);
                            string dhash = QrPopup.ComputeFileHash(dqr);
                            if (dmt < dStart.AddSeconds(-2))
                            {
                                // 上轮残留（服务器实锤：qrcode.png 停留 11-17）：只清这张 png，
                                // 绝不触碰 application.yaml 里 B站/微博的 SESSDATA/bili_jct 等凭证。
                                RemoveStaleQrPng(dqr, "B站");
                                DDBotQrPopMtime = null;
                            }
                            else if (!string.IsNullOrEmpty(dhash) && dhash == DdbotLog.DismissedBiliQrHash)
                            {
                                DDBotQrPopMtime = dmt;   // 用户主动关窗的同一张码，不再重弹
                            }
                            else if (DDBotQrPopMtime == null || dmt > DDBotQrPopMtime.Value)
                            {
                                DDBotQrPopMtime = dmt;
                                ShowLoginQrPopup(ref ddbQrPop, "DDBOT - B 站扫码登录",
                                    dqr, "请用手机 B 站 App 扫描下方二维码登录（为防风险，请使用小号）。");
                            }
                        }
                        else if (!File.Exists(dqr)) DDBotQrPopMtime = null;
                        // R6：码窗存在期间每 tick 消费一次本轮成功事件（二维码文件仍在也关）
                        TickPlatformQrSuccess(SubsPage.GetLoginWindow("bilibili"), "bilibili");
                        // ② 微博登录码（R61/R81：日志证据 + 新鲜度 + 跨重启幂等 + 用户主动关窗拦截；判据见 DdbotLog.WeiboQrShouldShow）
                        string wqr = Path.Combine(ddDir, "weibo_debug.png");
                        QrPopup openWeibo = SubsPage.GetLoginWindow("weibo");
                        if (File.Exists(wqr) && (openWeibo == null || !openWeibo.AdminSessionMode))
                        {
                            DateTime wmt = File.GetLastWriteTime(wqr);
                            string wWhy;
                            if (DdbotLog.WeiboQrShouldShow(wqr, out wWhy))
                            {
                                // R81：消费手动请求标记——同一张 qrid 只展示一次；若窗口已开且文件未更新则不重复调 ClearQrImage 重置倒计时
                                DdbotLog.UserRequestedQrAt = null;
                                bool alreadyShowingSame = openWeibo != null && !openWeibo.IsDisposed && openWeibo.Visible
                                    && LastWeiboQrMtime != null && wmt <= LastWeiboQrMtime.Value;
                                LastWeiboQrMtime = wmt;
                                if (!alreadyShowingSame)
                                {
                                    G.Log("检测到微博登录二维码（qrid=" + (DdbotLog.LastWeiboQrid ?? "手动") +
                                          "，取码时刻 " + (DdbotLog.LastWeiboQrAt != null ? DdbotLog.LastWeiboQrAt.Value.ToString("HH:mm:ss") : "手动触发") + "）");
                                    ShowLoginQrPopup(ref ddbQrPop, "DDBOT - 微博扫码登录",
                                        wqr, "请用手机微博 App 扫描下方二维码登录（为防风险，请使用小号）。");
                                }
                                // 幂等键落盘：管理器重启后同一张码不再弹（除非用户手动「重新获取」）
                                if (!string.IsNullOrEmpty(DdbotLog.LastWeiboQrid))
                                {
                                    G.CfgSet("WeiboQrShownQrid", DdbotLog.LastWeiboQrid);
                                    Util.SaveCfg();
                                }
                            }
                            else
                            {
                                if (wmt < dStart.AddSeconds(-2))
                                {
                                    // 上轮残留（服务器实锤：weibo_debug.png 停留 11-19），只删这张 png
                                    RemoveStaleQrPng(wqr, "微博");
                                    LastWeiboQrMtime = null;
                                }
                                else if (LastWeiboQrMtime == null || wmt > LastWeiboQrMtime.Value)
                                {
                                    LastWeiboQrMtime = wmt;   // 只记观察值，不弹
                                    G.Log("[微博码] 不展示：" + wWhy);
                                }
                            }
                        }
                        else if (!File.Exists(wqr)) LastWeiboQrMtime = null;
                        TickPlatformQrSuccess(SubsPage.GetLoginWindow("weibo"), "weibo");
                    }
                }
                // ---- R87：邮件回复远程指令（IMAP 收件箱轮询，收到用户回复关键词后重发最新二维码） ----
                MailCommand.TickAsync(HandleMailCommand);
                // ---- R90：NTQQ 富媒体通道假死自动自愈（连续多次 rich media transfer failed 时自动重启 NapCat） ----
                TickRichMediaWatchdog();
            }
            catch { }
        }

        // ================= 组件操作 =================
        public bool StartDDBot()
        {
            try
            {
                string dir = G.CfgGet("DDBotDir");
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    if (!warned.ContainsKey("ddbot")) { G.Log("DDBOT 目录未配置或不存在: " + dir); warned["ddbot"] = true; }
                    return false;
                }
                // R10：启动前预检 application.yaml（缩进/歧义）；拒绝修复或存在歧义则不启动
                if (!EnsureYamlReady()) return false;
                string exe = Util.GetDDBotExe(dir);
                if (string.IsNullOrEmpty(exe)) { G.Log("DDBOT 目录下未找到 exe（已按 DDBOT-WSa/DDBOT_windows_amd64/DDBOT.exe 精确 + DDBOT* 模糊在该目录内查找）: " + dir); return false; }
                // 验证用实际 exe 的进程名——G.DDBotExeName 可能因装新版而与本次启动的名字不符
                string pn = Path.GetFileNameWithoutExtension(exe);
                DateTime startAt = DateTime.Now;
                Util.StartProcess(exe, dir, Util.GetDDBotWindowTitle());
                Thread.Sleep(3000);
                var r = Process.GetProcessesByName(pn);
                if (r.Length > 0)
                {
                    G.StartCount++; G.LastRestartTime = DateTime.Now;
                    G.Ui(delegate { SetTrayText("DDBOT 管理器"); });   // 可能从后台重启线程调用，UI 组件必须投递
                    G.Log("DDBOT 已拉起 (PID " + r[0].Id + ")");
                    return true;
                }
                G.Log("DDBOT 启动失败: " + DescribeDDBotExit(dir, startAt)); return false;
            }
            catch (Exception ex) { G.Log("DDBOT 启动异常: " + ex.Message); return false; }
        }

        // 启动后 3 秒进程即消失：读 DDBOT 日志给真实原因（配置错误时通常连日志都不生成）
        private static string DescribeDDBotExit(string dir, DateTime startAt)
        {
            try
            {
                string f = Path.Combine(dir, "logs", DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                // 日志尾部时间戳早于本次启动 → 本次根本没写日志（读旧记录会误导排查方向）
                string[] all = File.Exists(f) ? File.ReadAllLines(f, Encoding.UTF8) : new string[0];
                DateTime lastLog = DateTime.MinValue;
                if (all.Length > 0)
                {
                    try
                    {
                        string t = all[all.Length - 1];
                        int a = t.IndexOf("time=\"");
                        if (a >= 0) lastLog = DateTime.Parse(t.Substring(a + 6, 19), null, System.Globalization.DateTimeStyles.None);
                    }
                    catch { }
                }
                if (lastLog < startAt.AddSeconds(-5))
                {
                    string hint = "";
                    try { hint = "；application.yaml 最近修改于 " + File.GetLastWriteTime(Path.Combine(dir, "application.yaml")).ToString("MM-dd HH:mm"); } catch { }
                    return "本次启动未产生新日志（DDBOT 进程未创建或秒退于写日志前；上次日志停在 " +
                        (lastLog == DateTime.MinValue ? "(读不到)" : lastLog.ToString("HH:mm:ss")) + "）——可重试一次；反复出现检查端口 15630 占用/杀毒拦截" + hint;
                }
                for (int i = all.Length - 1; i >= 0 && i >= all.Length - 8; i--)
                    if (all[i].IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || all[i].IndexOf("fatal", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "进程 3 秒内退出，日志: " + all[i].Trim();
                return "进程 3 秒内退出，日志尾部: " + (all.Length > 0 ? all[all.Length - 1].Trim() : "(空)");
            }
            catch { return "进程 3 秒内退出，原因未知"; }
        }

        // 拉起（后台执行：有 3 秒验证 sleep；防重拉起 bug 49）
        /// R10：启动前检查 YAML。Valid 放行；Repairable 询问后局部补齐；Ambiguous/拒绝 中止启动。
        /// R10 启动闸门判定结果（与 UI 解耦，便于回归直接覆盖）
        internal enum YamlGate { Pass, AskRepair, Abort }

        internal static YamlGate GateOf(BotConfig.YamlState st)
        {
            if (st == BotConfig.YamlState.Valid) return YamlGate.Pass;
            if (st == BotConfig.YamlState.Repairable) return YamlGate.AskRepair;
            return YamlGate.Abort;   // Ambiguous 及任何未知状态一律中止
        }

        /// R10：预检异常必须 Abort——旧实现 catch 后 return true 会放行坏配置。
        internal static YamlGate PreflightGate(out string detail, out List<int> lines)
        {
            try { return GateOf(BotConfig.PreflightYaml(out detail, out lines)); }
            catch (Exception ex)
            {
                detail = "预检异常：" + Util.L10N(ex.Message);
                lines = null;
                return YamlGate.Abort;
            }
        }

        private bool EnsureYamlReady()
        {
            string detail; List<int> lines;
            BotConfig.YamlState st;
            YamlGate gate;
            try { gate = PreflightGate(out detail, out lines); }
            catch (Exception ex)
            {
                // 预检本身异常不能当"没问题"放行——坏配置启动后只会更难排查
                G.Log("YAML 预检异常，已中止启动：" + Util.L10N(ex.Message));
                MessageBox.Show("检查 application.yaml 时出错，已中止本次启动：\r\n\r\n" + Util.L10N(ex.Message),
                    "配置检查失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (gate == YamlGate.Pass) return true;
            if (gate == YamlGate.Abort)
            {
                // 隔离/探针模式：不弹模态（无消息循环会挂死），只记日志并中止启动
                if (G.SuppressProcessLaunch) { G.Log("YAML 预检未通过（隔离模式，不弹窗），已中止启动：" + detail); return false; }
                G.Log("YAML 预检未通过，已中止启动：" + detail);
                MessageBox.Show("application.yaml 存在需要人工确认的格式问题，已中止本次启动：\r\n\r\n" + detail,
                    "配置格式异常", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (MessageBox.Show(detail + "\r\n\r\n是否自动补齐（先备份原文件，其它内容不动）？", "配置缩进异常",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                G.Log("用户拒绝修复 YAML 缩进，已中止本次启动");
                return false;
            }
            string rd;
            if (!BotConfig.RepairYamlIndent(lines, out rd))
            {
                G.Log("YAML 修复失败：" + rd);
                MessageBox.Show("修复失败，已中止本次启动：\r\n\r\n" + rd, "修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            // 修完必须重新解析验证：写进去的东西不能只凭"补了两个空格"就当成功
            string afterDetail; List<int> afterLines;
            BotConfig.YamlState after;
            try { after = BotConfig.PreflightYaml(out afterDetail, out afterLines); }
            catch (Exception ex)
            {
                G.Log("YAML 修复后复检异常，已中止启动：" + Util.L10N(ex.Message));
                MessageBox.Show("修复后复检出错，已中止本次启动：\r\n\r\n" + Util.L10N(ex.Message),
                    "修复复检失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (after != BotConfig.YamlState.Valid)
            {
                G.Log("YAML 修复后复检未通过（" + after + "），已中止启动：" + afterDetail);
                MessageBox.Show("修复后复检仍未通过，已中止本次启动：\r\n\r\n" + afterDetail,
                    "修复未生效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            G.Log("YAML 缩进已修复并复检通过：" + rd);
            return true;
        }

        private void PullDDBot()
        {
            try
            {
                string exe = G.DDBotExe;
                string dir = G.CfgGet("DDBotDir");
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { G.Log("DDBOT 拉起失败：exe 无效"); return; }
                string pn = Path.GetFileNameWithoutExtension(exe);
                var r0 = Process.GetProcessesByName(pn);
                if (r0.Length > 0) { G.Log("DDBOT 已在运行 (PID " + r0[0].Id + ")，跳过本次拉起"); return; }
                G.Log("DDBOT 拉起中...");
                DateTime startAt = DateTime.Now;
                Util.StartProcess(exe, dir, Util.GetDDBotWindowTitle());
                Thread.Sleep(3000);
                var r = Process.GetProcessesByName(pn);
                if (r.Length > 0) G.Log("DDBOT 已拉起 (PID " + r[0].Id + ")");
                else G.Log("DDBOT 启动失败: " + DescribeDDBotExit(dir, startAt));
            }
            catch (Exception ex) { G.Log("DDBOT 拉起异常: " + ex.Message); }
        }

        // 重启防重入标志（1=进行中；按钮点击走 UI 线程，启动+验证在后台跑——
        // 🔴 验证含 3~30s 的 sleep/轮询，放 UI 线程整窗"未响应"（用户实测抓到））
        private static int DDBotRestartBusy = 0, NapCatRestartBusy = 0, DDScrRestartBusy = 0;
        /// R36-FAIL3：DDBOT 重启是否真实在途（供 Onboarding Owner 阶段守卫；
        /// 只在本类内部读写底层 int 字段）
        internal static bool DDBotRestartInFlight { get { return System.Threading.Volatile.Read(ref DDBotRestartBusy) == 1; } }
        // R38→R39：重启请求所有权模型——每次 RestartDDBotSafe 发起都分配唯一递增 ID；
        // 完成时按精确 ID 记录结果到有界字典（R39 修复：旧失败不被新成功覆盖，
        // 查询不匹配的 ID 返回 pending）。字典有界（最多保留 32 条），超出淘汰最旧。
        internal static int DDBotRestartReqId = 0;
        internal static System.Collections.Generic.Dictionary<int, bool> DDBotRestartResults =
            new System.Collections.Generic.Dictionary<int, bool>();
        private static readonly object DDBotRestartResultLock = new object();
        /// 读取指定请求的结果：1=成功，0=失败，-1=该请求尚未完成（或结果已被淘汰）
        internal static int DDBotRestartResultOf(int reqId)
        {
            if (reqId <= 0) return -1;
            lock (DDBotRestartResultLock)
            {
                bool ok;
                if (DDBotRestartResults.TryGetValue(reqId, out ok)) return ok ? 1 : 0;
                return -1;   // 精确 ID 无记录 = 未完成或已淘汰——绝不冒充其他请求的结果
            }
        }
        private static void RecordRestartResult(int reqId, bool ok)
        {
            if (reqId <= 0) return;
            lock (DDBotRestartResultLock)
            {
                DDBotRestartResults[reqId] = ok;
                // 有界淘汰：超过 32 条移除最小 ID（最旧的已完成请求，不会再被查询）
                if (DDBotRestartResults.Count > 32)
                {
                    int min = int.MaxValue;
                    foreach (int k in DDBotRestartResults.Keys) if (k < min) min = k;
                    DDBotRestartResults.Remove(min);
                }
            }
        }

        // 登录变更先停止本安装目录的进程，防止旧进程把 Cookie 写回；后台执行不阻塞扫码窗。
        /// R7 测试钩子（生产恒 null=真实停/启路径）：注入后停/启被替换为可计数桩，
        /// 回归可断言"拒绝/歧义时零停零启"，绝不触碰真实组件。
        internal static Func<string, bool> StopOwnedDDBotHook = null;   // 参数=配置目录，返回 wasRunning
        internal static Func<bool> StartDDBotHook = null;

        /// R7：登录变更的"只读决策"阶段必须先于任何破坏性步骤（停组件/写凭据/删二维码/重启）——
        /// 拒绝修复或歧义配置时零副作用。decide=null 时退回旧时序（仅兼容，产品路径都传）。
        internal bool RestartDDBotForLogin(Func<bool> prepare, Action<bool> completed, bool startIfStopped = true, Func<bool> decide = null)
        {
            string configuredDir = G.CfgGet("DDBotDir");
            if (string.IsNullOrEmpty(configuredDir) || !Directory.Exists(configuredDir) || !BotConfig.Exists())
            { MessageBox.Show("请先设置有效的 DDBOT 目录和 application.yaml。", "操作未执行"); return false; }
            string expectedDir = Path.GetFullPath(configuredDir);
            // R7：决策（读+预检+修复询问）在 UI 线程同步执行——RepairConfirm 模态必须有所属窗口，
            // 且拒绝/歧义在此直接返回 false，后面 Task 根本不入队（停/启计数为 0）。
            if (decide != null)
            {
                bool decision;
                try { decision = decide(); }
                catch (Exception dex) { MessageBox.Show("登录变更检查未完成：" + dex.Message, "操作未执行"); return false; }
                if (!decision) return false;
            }
            if (Interlocked.CompareExchange(ref DDBotRestartBusy, 1, 0) != 0)
            { MessageBox.Show("DDBOT 正在重启，请稍后重试。", "操作未执行"); return false; }
            bool oldHold = G.DDBotHold; G.DDBotHold = true;
            Task.Run(delegate
            {
                bool ok = false, wasRunning = false;
                try
                {
                    string dir = expectedDir;
                    if (G.InstallInProgress || G.MigrationInProgress || !string.Equals(Path.GetFullPath(G.CfgGet("DDBotDir")), dir, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("组件目录或安装状态已改变，请稍后重新操作");
                    if (StopOwnedDDBotHook != null)
                    {
                        wasRunning = StopOwnedDDBotHook(dir);   // 测试桩：可计数/可门控，不碰真实进程
                    }
                    else if (!G.SuppressProcessLaunch)
                    {
                        // R83：停止前先释放嵌入窗口，确保 StopOwnedDDBot 的优雅关窗逻辑能看到顶级窗口
                        try { ConsoleDockManager.Detach("ddbot", false); } catch { }
                        Util.StopReport rep = Util.StopOwnedDDBot(dir);
                        wasRunning = rep.Stopped > 0;
                        if (rep.Failed > 0) throw new IOException("DDBOT 尚未退出，请稍后重试");
                    }
                    if (!string.Equals(Path.GetFullPath(G.CfgGet("DDBotDir")), dir, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("DDBOT 目录已改变，未修改登录配置");
                    // R7：写入前的再校验在 ClearLogin 内部（EnsureYamlReadyForWrite 快路径）——
                    // 决策后文件又被改动时会再次走预检，不会把旧列表写回。
                    ok = prepare();
                    if (wasRunning || (ok && startIfStopped))
                    {
                        bool started = StartDDBotHook != null ? StartDDBotHook() : StartDDBot();
                        if (!started) ok = false;
                    }
                }
                catch (Exception ex) { G.Log("登录变更未完成: " + ex.Message); }
                finally
                {
                    G.DDBotHold = ok && startIfStopped ? false : oldHold;
                    Interlocked.Exchange(ref DDBotRestartBusy, 0);
                    try { if (!IsDisposed) BeginInvoke((MethodInvoker)delegate { completed(ok); }); } catch { }
                }
            });
            return true;
        }

        // DDM-P01 §1.2：重启入口改为返回结果枚举——HTTP 控制面据 Started/BusySkipped/
        // PreconditionFailed 回 202/409/412（busy 不再静默，调用方必须能区分三种结局）。
        public enum RestartOutcome { Started = 0, BusySkipped = 1, PreconditionFailed = 2 }

        public RestartOutcome RestartDDBotSafe()
        {
            int reqId;
            if (Interlocked.CompareExchange(ref DDBotRestartBusy, 1, 0) == 1) { G.Log("DDBOT 重启进行中，忽略本次点击"); return RestartOutcome.BusySkipped; }
            try
            {
                // 手动重启 = 显式恢复保活接管（解除"等待手动启动"挂起）
                G.DDBotHold = false;
                G.Log("DDBOT 重启中...（后台停止本目录确知归属的旧实例，UI 不阻塞）");
                // R38：接受新请求时先建立当前请求身份（递增 ID）——消费者据此绑定
                // 本次请求的真实结果，旧结果不会污染新请求
                lock (DDBotRestartResultLock) { reqId = ++DDBotRestartReqId; }
                string dir = G.CfgGet("DDBotDir");
                Task.Run(delegate
                {
                    // R37-FAIL2：记录本次重启请求的最终结果——busy 清 0 不等于启动成功；
                    // Onboarding Owner phase 推进守卫读取该结果，失败停留在连接阶段允许重试
                    bool restartOk = false;
                    try
                    {
                        // R9：只停止配置安装目录下确知归属的实例（名枚举+目录/exe/命令行/进程身份核验，
                        // 正常关闭优先）。其他安装、无法确认归属的进程一律不碰——旧实现
                        // KillProcessesByName+KillDDBotNames 全局按名杀，两套安装并存时必误杀
                        // （R9 发布阻断，AUTO-R9E-002 复现）。
                        // R10 原生验收（20261024）：停止移入后台——同步执行在慢关窗实例上阻塞
                        // UI ≥3 秒/实例（AUTO-R9S-011 实测 3244ms），核验语义与跳过日志不变。
                        if (!string.IsNullOrEmpty(dir))
                        {
                            try { ConsoleDockManager.Detach("ddbot", false); } catch { }
                            Util.StopReport rep = Util.StopOwnedDDBot(dir);
                            if (rep.Skipped > 0) G.Log("DDBOT 重启：跳过 " + rep.Skipped + " 个无法确认归属的进程（不按名称误杀）");
                        }
                        else G.Log("DDBOT 目录未配置：无法确认进程归属，跳过停止（不按名称全局终止）");
                        Thread.Sleep(2000);
                        restartOk = StartDDBot();
                        if (!restartOk) G.Log("DDBOT 重启：StartDDBot 返回失败（exe 缺失/启动验证失败）——本次重启不视为成功");
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("DDBOT 重启异常: " + ex.Message); }
                    finally
                    {
                        // R39：按精确请求 ID 记录结果到有界字典——旧失败不被新成功覆盖，
                        // 旧成功不被新失败覆盖；查询按精确 ID 匹配
                        RecordRestartResult(reqId, restartOk);
                        Interlocked.Exchange(ref DDBotRestartBusy, 0);
                    }
                });
                return RestartOutcome.Started;
            }
            catch { Interlocked.Exchange(ref DDBotRestartBusy, 0); throw; }
        }

        // r5 的 NapCat 归属判定已合并为 Util.IsOwnedByDir（R9 统一入口：目录规范化 +
        // exe 路径/命令行真实脚本引用 + 进程身份四重核验）。此处不再保留第二套判定，
        // 避免两套语义不一致——旧函数按"命令行包含目录字符串"判归属，会把仅提及路径的
        // 无关 cmd 窗算成我们的（R9 审查要求：不能照搬字符串提及就算归属）。

        public RestartOutcome RestartNapCatSafe()
        {
            // 隔离/测试模式：绝不能按进程名杀用户真实组件（GetProcessesByName 是全局的）。
            // 这条守卫同时挡住回归里误触教程第 5 步把用户 NapCat 杀掉的事故。
            if (G.SuppressProcessLaunch)
            {
                G.Log("（隔离模式：跳过 NapCat 重启与进程清理，不接触真实组件）");
                return RestartOutcome.PreconditionFailed;
            }
            // DDM-P01 §1.2 / 方案B：重启同时清"残留 cmd 壳"。判定口径换成 IsNapCatAlive 后，
            // 壳存在已不等于 NapCat 活着，重启必须先把壳与 boot 一并归位，否则新实例会被旧壳挡住
            // （StopOwnedNapCatLaunchers 走 IsOwnedByDir 归属核验，只清确属本目录的 cmd 壳）。
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) { G.Log("NapCat 目录未配置，请先在设置中指定"); return RestartOutcome.PreconditionFailed; }
            if (Interlocked.CompareExchange(ref NapCatRestartBusy, 1, 0) == 1) { G.Log("NapCat 重启进行中，忽略本次点击"); return RestartOutcome.BusySkipped; }
            try
            {
                // 人工重启期间静默（进程消失与二维码刷新是预期行为）
                G.NapCatMuteUntil = DateTime.Now.AddSeconds(240);
                // R82：用户手动重启 NapCat = 开启全新会话周期，复位本轮单次通知锁与自动登录锁
                G.QrOutageNotified = false;
                G.NapCatAutoLoginTried = false;
                G.QrOutageSilentLogged = false;
                G.QrProbeMissingSince = null;
                G.QrProbeAt = null;
                G.QrProbeFail = 0;
                napQqAutoLoginSynced = false;
                G.Log("NapCat 重启中...（优先保留本机快速登录信息，后台重启不阻塞 UI）");
                NapCatApi.InvalidateForRestart();
                Net.StopOfflineWS();
                Task.Run(delegate
                {
                    try
                    {
                        // R9：统一归属核验后停止启动窗（正常关闭优先、超时且仍属同一实例才强杀）；
                        // 不可确认归属的进程一律不动（不再全局按名杀）。
                        // R10 原生验收（20261024）：与 RestartDDBotSafe 同构——停止移入后台，
                        // 同步执行在慢关窗实例上阻塞 UI ≥3 秒/实例（AUTO-R9S-012 实测单实例成本）。
                        try { ConsoleDockManager.Detach("napcat", false); } catch { }
                        Util.StopReport rep = Util.StopOwnedNapCatLaunchers(dir);
                        if (rep.Skipped > 0) G.Log("NapCat 重启：跳过 " + rep.Skipped + " 个无法确认归属的进程（不按名称误杀）");
                        Thread.Sleep(2000);
                        // 清孤儿 boot 进程：cmd 窗口被用户手关后 NapCatWinBootMain 可能残留，
                        // 新实例会连已死管道报 connect ENOENT（用户实测）。
                        // 同样只清理确认属于本目录的实例（R9 统一归属核验）。
                        Util.StopReport rep2 = Util.StopOwnedNapCatBoot(dir);
                        if (rep2.Skipped > 0) G.Log("NapCat 重启：跳过 " + rep2.Skipped + " 个无法确认归属的进程（不按名称误杀）");
                        Thread.Sleep(1000);
                        // R82：普通重启优先优雅关闭 QQ 让其刷盘保存本地登录态（保留快速登录），仅在超时残留时才强杀。
                        int qqExit = StopQQForNapCatRestart(true);
                        if (qqExit != 0) G.Log("NapCat 重启：QQ 清理返回 " + qqExit + "（QQ 可能未运行；继续启动 NapCat）");
                        StartNapCatChecked(dir, "NapCat 重启");
                        G.QrProbeMissingSince = DateTime.Now;
                        G.QrProbeAt = null;
                        G.QrProbeFail = 0;
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("NapCat 重启异常: " + ex.Message); }
                    finally { Interlocked.Exchange(ref NapCatRestartBusy, 0); }
                });
                return RestartOutcome.Started;
            }
            catch { Interlocked.Exchange(ref NapCatRestartBusy, 0); throw; }
        }

        /// R60：掉线（NapCat 进程在、QQ 未登录）时主动取码并弹窗。
        /// 旧链路只认 qrcode.png 的 mtime 变化；被踢/凭证失效时 NapCat 不重写该文件，
        /// 于是既不弹窗也不走 NapCatQrRecover。这里先调 WebUI 刷新二维码并落盘弹窗，
        /// 刷新失败（接口无响应/正在重启）才按开关考虑重启 NapCat。
        /// 冷却 120s；连续失败 3 次本轮停止自动尝试（避免与用户手动操作打架）。
        internal void TickQrOutageRecover(bool napAlive)
        {
            if (G.IsAnyMaintenanceActive()) return;
            if (G.CfgGet("QrAutoRecover") == "0") return;
            if (Volatile.Read(ref NapCatRestartBusy) == 1) { G.QrProbeMissingSince = null; return; }
            bool muted = G.NapCatMuteUntil != null && DateTime.Now < G.NapCatMuteUntil.Value;
            if (!napAlive) { G.QrProbeMissingSince = null; return; }
            if (!CanPromptScan()) { G.QrProbeMissingSince = null; G.QrProbeFail = 0; return; }
            if (IsQqConfirmedOnline())
            {
                G.QrProbeMissingSince = null; G.QrProbeFail = 0; return;
            }
            // R82 防风控一次制：本轮掉线已发过一次离线二维码/验证码通知，或正在执行单次自动登录，
            // 彻底停止主动 RefreshQr / 重启 / 重发，避免整夜刷屏触发 QQ 风控。
            if (G.QrOutageNotified || G.NapCatAutoLoginBusy) return;
            if (G.QrProbeMissingSince == null) { G.QrProbeMissingSince = DateTime.Now; return; }
            int qrWaitSec = NapCatApi.Available ? 12 : NapCatApi.OnlineUnreachableGraceSec;
            if ((DateTime.Now - G.QrProbeMissingSince.Value).TotalSeconds < qrWaitSec) return;
            if (G.QrProbeFail >= 3) return;
            if (G.QrProbeAt != null && (DateTime.Now - G.QrProbeAt.Value).TotalSeconds < 120) return;

            // R82：WebUI 可用且未试过自动登录时，优先尝试一次「快速登录 → 可选密码登录」，绝不先刷码顶掉登录流程
            string cfgQq = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
            if (NapCatApi.Available && !G.NapCatAutoLoginTried && NapCatApi.IsValidQqNumber(cfgQq))
            {
                G.QrProbeAt = DateTime.Now;
                StartOneShotAutoLoginAsync(null, false, muted);
                return;
            }
            if (muted) return;

            // 若 NapCat 已在 150 秒内生成了有效二维码，绝不主动调 RefreshQr 顶掉用户正在扫的活码
            string existingQr = Util.EffectiveQrPngPath();
            if (!string.IsNullOrEmpty(existingQr) && File.Exists(existingQr))
            {
                try
                {
                    if ((DateTime.Now - File.GetLastWriteTime(existingQr)).TotalSeconds < 150) return;
                }
                catch { }
            }
            G.QrProbeAt = DateTime.Now;

            string err;
            try { err = NapCatApi.RefreshQr(); }
            catch (Exception ex) { err = "刷新接口异常：" + ex.Message; }

            if (err == NapCatApi.RestartingMsg)
            {
                G.Log("掉线取码：NapCat 正在重启，等待新码…");
                return;
            }
            if (err == null)
            {
                string dir = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
                string png = Path.Combine(dir, "qrcode_manager.png");
                string ferr = NapCatApi.FetchQrToFile(png);
                if (ferr == null)
                {
                    G.QrProbeFail = 0;
                    // 同步 cache\qrcode.png 基线，避免 4 秒后 BotTimerTick 把本次主动刷新误判为新一轮掉线重复发信
                    try
                    {
                        string effQr = Util.EffectiveQrPngPath();
                        if (!string.IsNullOrEmpty(effQr) && File.Exists(effQr))
                        {
                            G.LastQrMtime = File.GetLastWriteTime(effQr);
                            lastObservedQrHash = QrPopup.ComputeFileHash(effQr);
                        }
                    }
                    catch { }
                    G.Log("掉线取码：已获取新二维码，弹出扫码窗口并发送单次离线通知");
                    ShowLoginQrPopup(ref napQrPop, "扫码登录机器人QQ", png,
                        "机器人 QQ 已掉线（或登录凭证失效）。\n用手机 QQ 扫描下方二维码重新登录，登录成功后本窗口自动关闭。");
                    EnsureNapQrPopupHandlers(napQrPop);
                    if (G.QrOutageSince == null) G.QrOutageSince = DateTime.Now;
                    int qrCoolMin = 30; int.TryParse(G.CfgGet("QrNotifyCoolMin"), out qrCoolMin); if (qrCoolMin <= 0) qrCoolMin = 30;
                    bool overdue = (DateTime.Now - G.QrOutageSince.Value).TotalMinutes >= qrCoolMin;
                    DateTime? prevAt = G.LastQrNotifyAt;
                    SendQrScanNotify(overdue, png);
                    if (G.LastQrNotifyAt != prevAt)
                    {
                        G.QrOutageNotified = true;
                        G.QrOutageSilentLogged = false;
                    }
                    return;
                }
                err = ferr;
            }

            G.QrProbeFail++;
            G.Log("掉线取码失败（第 " + G.QrProbeFail + "/3 次）：" + err);
            if (G.QrProbeFail >= 3)
                G.Log("掉线取码连续 3 次失败，本轮停止自动尝试；请手动重启 NapCat 或检查 NapCat WebUI 配置");
        }

        /// <summary>R82：后台启动一次性的「本机快速登录 → 可选密码登录 → 单次告警」流程（同一次掉线绝不重复执行）。</summary>
        private void StartOneShotAutoLoginAsync(string qrPngPath, bool afterRecovery, bool suppressQrMailWhenMuted = false)
        {
            if (G.NapCatAutoLoginTried || G.NapCatAutoLoginBusy || G.QrOutageNotified) return;
            G.NapCatAutoLoginTried = true;
            G.NapCatAutoLoginBusy = true;
            Task.Run(delegate
            {
                try { TryOneShotAutoLoginCore(qrPngPath, afterRecovery, true, suppressQrMailWhenMuted); }
                catch (Exception ex) { G.Log("自动登录恢复异常：" + ex.Message); }
                finally { G.NapCatAutoLoginBusy = false; }
            });
        }

        /// <summary>
        /// R82：防风控一次制自动登录核心：
        ///   ① 优先尝试本机已有快速登录信息（TryQuickLogin）；
        ///   ② 不可用且配置了 QQ 密码（NapCatPasswordMd5）时，仅尝试密码登录 1 次；
        ///      若触发验证码或新设备验证，只发 1 封验证通知并锁死本轮不再重试；
        ///   ③ 以上都未恢复在线时，只发 1 封离线二维码通知并锁死本轮不再刷屏/不再刷新。
        /// </summary>
        internal void TryOneShotAutoLoginCore(string qrPngPath, bool afterRecovery, bool waitOnlineCheck, bool suppressQrMailWhenMuted = false)
        {
            string qq = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
            if (G.QrOutageSince == null) G.QrOutageSince = DateTime.Now;

            // 步骤 ①：优先使用本机已有的快速登录信息
            if (NapCatApi.IsValidQqNumber(qq))
            {
                string qerr;
                G.Log("QQ 掉线恢复：优先尝试使用本机已有登录信息快速登录（QQ " + qq + "）…");
                if (NapCatApi.TryQuickLogin(qq, out qerr))
                {
                    G.Log("QQ 掉线恢复：已提交快速登录请求，等待上线确认…");
                    if (waitOnlineCheck)
                    {
                        for (int i = 0; i < 10; i++)
                        {
                            Thread.Sleep(1000);
                            NapCatApi.ProbeNow();
                            if (IsQqConfirmedOnline())
                            {
                                G.Log("QQ 掉线恢复：快速登录成功，机器人已自动重新上线（无需打扰）");
                                return;
                            }
                        }
                    }
                    else
                    {
                        NapCatApi.ProbeNow();
                        if (IsQqConfirmedOnline()) return;
                    }
                    G.Log("QQ 掉线恢复：快速登录提交后暂未上线，继续检查是否配置了备用密码登录");
                }
                else
                {
                    G.Log("QQ 掉线恢复：快速登录未成功（" + qerr + "）");
                }

                // 步骤 ②：若配置了 QQ 密码（MD5），仅尝试 1 次密码登录
                string pwdMd5 = (G.CfgGet("NapCatPasswordMd5") ?? "").Trim();
                if (pwdMd5.Length == 32)
                {
                    G.Log("QQ 掉线恢复：尝试使用已配置的 QQ 密码登录（本轮仅尝试 1 次，遇验证码不重试）…");
                    NapCatApi.PasswordLoginResult pr = NapCatApi.TryPasswordLogin(qq, pwdMd5);
                    if (pr.Ok)
                    {
                        G.Log("QQ 掉线恢复：密码登录请求已受理，等待上线确认…");
                        if (waitOnlineCheck)
                        {
                            for (int i = 0; i < 15; i++)
                            {
                                Thread.Sleep(1000);
                                NapCatApi.ProbeNow();
                                if (IsQqConfirmedOnline())
                                {
                                    G.Log("QQ 掉线恢复：密码登录成功，机器人已自动重新上线");
                                    return;
                                }
                            }
                        }
                        else
                        {
                            NapCatApi.ProbeNow();
                            if (IsQqConfirmedOnline()) return;
                        }
                    }
                    else if (pr.NeedCaptcha || pr.NeedNewDevice)
                    {
                        G.Log("QQ 掉线恢复：密码登录触发" + (pr.NeedCaptcha ? "验证码" : "新设备验证") +
                              "，发送唯一一次通知并停止自动重试（防 QQ 风控）");
                        SendVerificationNotifyOnce(pr, qrPngPath);
                        return;
                    }
                    else
                    {
                        G.Log("QQ 掉线恢复：密码登录未成功（" + pr.Message + "），本轮不再重试，降级发送单次离线二维码通知");
                    }
                }
            }

            // 步骤 ③：仍未恢复在线 → 若处于人工重启静默期则暂不发离线二维码邮件（由静默期结束后兜底），否则只发 1 封并锁死本轮
            if (suppressQrMailWhenMuted)
            {
                G.QrProbeAt = null;
                G.Log("人工重启静默期内：自动登录未上号，暂不发送掉线二维码邮件（若静默期结束后仍未上线将发送 1 次通知）");
                return;
            }
            G.QrOutageNotified = true;
            G.QrOutageSilentLogged = false;
            SendQrScanNotify(afterRecovery, qrPngPath);
        }

        /// <summary>R82：密码登录触发验证码/新设备验证时，发送唯一一次通知邮件并锁死本轮不再重试。</summary>
        private void SendVerificationNotifyOnce(NapCatApi.PasswordLoginResult res, string qrPngPath)
        {
            G.QrOutageNotified = true;
            G.QrOutageSilentLogged = false;
            DateTime now = DateTime.Now;
            G.LastQrNotifyAt = now;
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            string kind = res != null && res.NeedCaptcha ? "安全验证码" : "新设备/异常环境验证";
            string url = res != null ? (!string.IsNullOrEmpty(res.ProofWaterUrl) ? res.ProofWaterUrl : res.JumpUrl) : "";
            string title = "【掉线·需验证】DDBOT QQ 登录触发" + kind;
            string body = "来源：DDBOT 管理器监控\n时间：" + ts +
                "\n现象：机器人 QQ 掉线后自动尝试了 1 次密码登录，触发了 QQ " + kind + "。" +
                (string.IsNullOrEmpty(url) ? "" : ("\n验证链接：" + url)) +
                "\n保护策略：为避免反复触发验证码导致 QQ 风控，本次掉线仅通知这一次，管理器不会再自动重试登录或刷新二维码。" +
                "\n建议：请在有空时登录服务器手动扫码或点击「重启 NapCat」重新登录。";

            byte[] pngBytes = null;
            string caption = null;
            if (G.CfgGet("AttachQrInMail") != "0")
            {
                DateTime qrAt;
                pngBytes = TryReadFreshPngFile(qrPngPath, 180, out qrAt);
                if (pngBytes == null) pngBytes = TryReadFreshPngFile(Util.EffectiveQrPngPath(), 180, out qrAt);
                if (pngBytes != null)
                {
                    string fullBody;
                    BuildQqQrMailContent(body, qrAt, out fullBody, out caption);
                    body = fullBody;
                }
            }
            Net.SendNotifyAsync(title, body, pngBytes, caption);
        }

        // R60：重启 NapCat 前清理 QQ 进程。
        // 🔴 用户 2026-12-05 实测：旧实现只打一行 taskkill，没有计数/复核，
        //    且已编译 exe 里根本没有这段代码（二进制 taskkill 命中 0）——点重启时 QQ 还在，
        //    NapCat 复用旧登录态、不产生新二维码。此处改为「先数 → 杀 → 复核 → 兜底 → 如实上报」。
        // ================= R62：重新登录QQ（清凭据 → 重启 NapCat → 等新码 → 强制弹窗） =================
        // 与自动巡检的分界（派工口径）：
        //   手动路径＝用户明确要换码 ⇒ 绕过二维码新鲜度门与「已展示过」幂等门，拿到新码必弹；
        //   自动巡检仍走四行判据表（DdbotLog.WeiboQrShouldShow / NapCatQrLog.ShouldShow），
        //   不会因为加了本按钮就放开自动弹窗。两条路径日志前缀分别是 [手动重新登录QQ] / [自动巡检]。
        private static int QqReloginBusy = 0;

        /// <summary>
        /// 返回 true＝已开始（后台线程执行）；false＝拒绝（重复点击 / 环境不满足，原因已写日志）。
        /// </summary>
        internal bool RestartQqLogin(string trigger)
        {
            string tag = trigger == "manual" ? "[手动重新登录QQ]" : "[自动巡检]";
            if (Interlocked.CompareExchange(ref QqReloginBusy, 1, 0) != 0)
            {
                G.Log(tag + " 已在进行中，忽略本次请求（防连点）");
                return false;
            }
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                G.Log(tag + " 未执行：NapCat 路径未配置或不存在（" + (string.IsNullOrEmpty(dir) ? "空" : dir) + "）");
                Interlocked.Exchange(ref QqReloginBusy, 0);
                return false;
            }
            G.QrOutageNotified = false;
            G.NapCatAutoLoginTried = false;
            G.QrOutageSilentLogged = false;
            napQqAutoLoginSynced = false;
            G.Log(tag + " 开始：备份并清除本机 QQ 免扫码凭据 → 重启 NapCat → 等待新二维码");
            Task.Run(delegate
            {
                bool ok = false;
                try { ok = RunQqRelogin(dir, tag); }
                catch (Exception ex) { G.Log(tag + " 异常中止：" + ex.Message); }
                finally
                {
                    Interlocked.Exchange(ref QqReloginBusy, 0);
                    G.Log(tag + " 结束：" + (ok ? "成功" : "未完成，原因见上面各步"));
                }
            });
            return true;
        }

        private static void LogLines(List<string> lines)
        {
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++) G.Log(lines[i]);
            lines.Clear();
        }

        /// <summary>五步顺序执行；每步失败都带步号，能直接定位到哪一步。</summary>
        private bool RunQqRelogin(string dir, string tag)
        {
            var lines = new List<string>();
            // 🔴 R62 实测抓到的真 bug：NapCat 的码写在 <NapCatDir>\cache\qrcode.png，
            //    不是 NapCat 根目录（Onboarding.cs:744/952 一直用 cache\ 子目录）。
            //    这里若写成 Path.Combine(dir,"qrcode.png")，第 5 步轮询永远看不到码 → 必超时。
            string png = Path.Combine(Path.Combine(dir, "cache"), "qrcode.png");
            string pngLegacy = Path.Combine(dir, "qrcode.png");   // 兼容早期把码写根目录的版本

            // ---- 第 1 步：备份（失败即中止，绝不删） ----
            G.Log(tag + " [1/5] 备份登录态…");
            // 🔴 真实落点订正（2026-12-07 实测）：活跃凭据在 %APPDATA%\Tencent\QQNTOpenSDK\<acct>\sdk_db\，
            //    我的文档 nt_db 只剩旧版 stub；两处一起清才算清干净（详见 Util.QqLoginState）。
            G.Log(tag + "   目标：活跃账号 " + (QqLoginState.ActiveAcct() ?? "(未找到)") +
                  "，待清 " + QqLoginState.Present() + " 个文件（含我的文档 nt_db 旧位）");
            string backupDir, err;
            if (!QqLoginState.Backup(dir, lines, out backupDir, out err))
            {
                LogLines(lines);
                G.Log(tag + " [1/5] 失败，已中止（未删除任何文件）：" + err);
                return false;
            }
            LogLines(lines);
            G.Log(tag + " [1/5] 备份完成 → " + backupDir);

            // ---- 第 2 步：停进程（QQ 必须停，否则复用旧登录态不出新码） ----
            G.Log(tag + " [2/5] 结束进程…");
            int qqBefore = CountQQProcesses();
            int napBefore;
            try { napBefore = Process.GetProcessesByName("NapCatWinBootMain").Length; } catch { napBefore = -1; }
            G.Log(tag + "   进程数(改前)：QQ=" + qqBefore + " NapCat=" + napBefore);

            if (qqBefore > 0)
            {
                int code = RunTaskkillQQ();
                int qqAfter = CountQQProcesses();
                if (qqAfter > 0) { KillQQByApi(); qqAfter = CountQQProcesses(); }
                G.Log(tag + "   结束 QQ：taskkill exit=" + code + "，剩余 " + (qqAfter < 0 ? "未知" : qqAfter.ToString()) + " 个");
                if (qqAfter != 0)
                {
                    G.Log(tag + " [2/5] 失败：QQ 进程未能全部结束（残留 " + qqAfter + " 个），中止以免复用旧登录态");
                    return false;
                }
            }
            else G.Log(tag + "   QQ 未在运行，无需结束");

            try { ConsoleDockManager.Detach("napcat", false); } catch { }
            Util.StopReport rep = Util.StopOwnedNapCat(dir);
            if (rep.Skipped > 0) G.Log(tag + "   跳过 " + rep.Skipped + " 个无法确认归属的进程（不按名称误杀）");
            bool napGone = false;
            for (int i = 0; i < 16; i++)
            {
                Thread.Sleep(500);
                try { if (Process.GetProcessesByName("NapCatWinBootMain").Length == 0) { napGone = true; break; } } catch { }
            }
            int napAfter;
            try { napAfter = Process.GetProcessesByName("NapCatWinBootMain").Length; } catch { napAfter = -1; }
            G.Log(tag + "   进程数(停后)：NapCat=" + napAfter + (napGone ? "（已退出）" : "（8 秒内未退出，继续）"));

            // ---- 第 3 步：清凭据 + 旧码图 ----
            G.Log(tag + " [3/5] 清除登录态…");
            int cleared = QqLoginState.Clear(lines, out err);
            LogLines(lines);
            if (err != null)
            {
                G.Log(tag + " [3/5] 失败：" + err);
                return false;
            }
            G.Log(tag + " [3/5] 已删除凭据文件 " + cleared + " 个，并复核确已不存在");
            try
            {
                if (File.Exists(png)) { File.Delete(png); G.Log(tag + "   已删除旧码图 " + png); }
                if (File.Exists(pngLegacy)) { File.Delete(pngLegacy); G.Log(tag + "   已删除旧码图 " + pngLegacy); }
            }
            catch (Exception ex) { G.Log(tag + "   删旧码图失败（继续）：" + ex.Message); }

            // ---- 第 4 步：起 NapCat（不带 QQ 号 = 走扫码，不走 quickLogin 自动登录） ----
            // 🔴 quickLogin.bat 把 QQ 号当位置参数固化（needs a prior local login）；
            //    凭据刚被清掉，走它必失败，所以这里必须 allowQuickLogin=false。
            string bat = Util.ResolveNapCatBat(dir, false);
            if (bat == null)
            {
                G.Log(tag + " [4/5] 失败：目录下找不到启动脚本（napcat.bat / launcher*.bat）");
                return false;
            }
            DateTime started = DateTime.Now;
            Net.StopOfflineWS();   // 启动前让位，避免新 NapCat 连不上 DDBOT
            G.Log(tag + " [4/5] 启动 " + Path.GetFileName(bat) + "（不带 QQ 号=走扫码登录）");
            Util.StartBat(bat, "", dir, Util.GetNapCatWindowTitle());

            // ---- 第 5 步：轮询新码（1s 间隔 / 90s 超时） ----
            G.Log(tag + " [5/5] 等待新二维码（每 1 秒检查，最多 90 秒）…");
            DateTime? qrAt = null;
            for (int i = 0; i < 90; i++)
            {
                Thread.Sleep(1000);
                try
                {
                    string probe = File.Exists(png) ? png : (File.Exists(pngLegacy) ? pngLegacy : png);
                    if (File.Exists(probe))
                    {
                        DateTime mt = File.GetLastWriteTime(probe);
                        if (mt >= started.AddSeconds(-2)) { qrAt = mt; png = probe; break; }
                    }
                }
                catch { }
                // 交叉校验：NapCat 日志出现本次启动之后的「二维码已保存到」
                try
                {
                    string lg; DateTime lat; bool consumed; string why;
                    if (NapCatQrLog.TryRead(out lg, out lat, out consumed, out why) && !consumed && lat >= started.AddSeconds(-2))
                    { qrAt = lat; break; }
                }
                catch { }
            }
            if (qrAt == null)
            {
                G.Log(tag + " [5/5] 超时：90 秒内未生成新二维码（NapCat 已启动但没出码，请看 NapCat 目录 logs\\ 最新日志）");
                return false;
            }
            double sec = (DateTime.Now - started).TotalSeconds;
            G.Log(tag + " [5/5] 新码已生成：出码时刻 " + qrAt.Value.ToString("yyyy-MM-dd HH:mm:ss")
                + "，码文件 " + png + "，距点击 " + sec.ToString("F0") + " 秒");

            // ---- 弹窗（手动路径：绕过新鲜度/幂等门） ----
            string pngPath = png;
            DateTime mtForPop = qrAt.Value;
            try { BeginInvoke(new Action(delegate { ShowNapQrForced(pngPath, mtForPop); })); }
            catch (Exception ex) { G.Log(tag + " 弹窗失败：" + ex.Message); return false; }

            if (sec >= 60) { G.Log(tag + " 注意：出码耗时 " + sec.ToString("F0") + " 秒，超过 60 秒硬指标"); return false; }
            return true;
        }

        /// <summary>手动路径专用：跳过新鲜度门与「已展示过」幂等门，直接弹码窗。</summary>
        private void ShowNapQrForced(string png, DateTime mt)
        {
            if (IsDisposed) return;
            ShowLoginQrPopup(ref napQrPop, "扫码登录机器人QQ（手动重新登录）", png,
                "已清除本机免扫码登录凭据并重启 NapCat。\n用手机 QQ 扫描下方二维码登录机器人 QQ，登录成功后本窗口自动关闭。");
            if (napQrPop == null || napQrPop.IsDisposed) return;
            EnsureNapQrPopupHandlers(napQrPop);
            if (napQrPop.Visible)
            {
                NapQrPopMtime = mt;
                NapQrPopHash = QrPopup.ComputeFileHash(png);
                NapCatQrLog.MarkShown();
            }
        }

        private static int StopQQForNapCatRestart(bool gracefulFirst = true)
        {
            if (G.CfgGet("KillQQOnNapCatRestart") == "0")
            {
                G.Log("NapCat 重启：按配置跳过 QQ 进程清理（KillQQOnNapCatRestart=0）");
                return 0;
            }
            int before = CountQQProcesses();
            if (before == 0)
            {
                G.Log("NapCat 重启：QQ 未在运行，无需清理");
                return 0;
            }
            if (gracefulFirst)
            {
                // R82：普通重启优先优雅关闭 QQ，让 NTQQ 正常刷盘保存本地快速登录态（不直接 taskkill /F 破坏会话）
                G.Log("NapCat 重启：正在优雅关闭 QQ 进程 " + before + " 个（保留本机快速登录信息）…");
                TryGracefulCloseQQ(4000);
                int left = CountQQProcesses();
                if (left == 0)
                {
                    G.Log("NapCat 重启：QQ 已优雅退出（快速登录态已保留）");
                    return 0;
                }
                G.Log("NapCat 重启：优雅关闭超时，仍有 " + left + " 个 QQ 进程残留，转为强制清理");
            }
            else
            {
                G.Log("NapCat 重启：正在结束 QQ 进程 " + before + " 个");
            }
            int code = RunTaskkillQQ();
            int after = CountQQProcesses();
            if (after > 0)
            {
                G.Log("NapCat 重启：taskkill 后仍残留 QQ 进程 " + after + " 个（exit=" + code + "），改用进程接口兜底");
                KillQQByApi();
                after = CountQQProcesses();
            }
            if (after != 0)
            {
                G.Log("NapCat 重启：QQ 清理未完成（残留 " + (after < 0 ? "数量未知，枚举失败" : after + " 个") + "）");
                return -1;
            }
            G.Log("NapCat 重启：已结束 QQ 进程 " + before + " 个");
            return 0;
        }

        private static void TryGracefulCloseQQ(int maxWaitMs)
        {
            try
            {
                Process[] ps = Process.GetProcessesByName("QQ");
                for (int i = 0; i < ps.Length; i++)
                {
                    try { if (!ps[i].HasExited) ps[i].CloseMainWindow(); } catch { }
                }
                int waited = 0;
                while (waited < maxWaitMs)
                {
                    Thread.Sleep(500);
                    waited += 500;
                    if (CountQQProcesses() == 0) return;
                }
            }
            catch { }
        }

        private static int CountQQProcesses()
        {
            try { return Process.GetProcessesByName("QQ").Length; }
            catch (Exception ex) { G.Log("NapCat 重启：枚举 QQ 进程失败 " + ex.Message); return -1; }
        }

        private static int RunTaskkillQQ()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", "/F /IM QQ.exe");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { G.Log("NapCat 重启：taskkill 调用异常 " + ex.Message); return -1; }
        }

        private static void KillQQByApi()
        {
            Process[] ps;
            try { ps = Process.GetProcessesByName("QQ"); }
            catch (Exception ex) { G.Log("NapCat 重启：进程接口兜底失败 " + ex.Message); return; }
            for (int i = 0; i < ps.Length; i++)
            {
                try { if (!ps[i].HasExited) ps[i].Kill(); }
                catch (Exception ex) { G.Log("NapCat 重启：结束 QQ 进程 " + ps[i].Id + " 失败 " + ex.Message); }
            }
            try { System.Threading.Thread.Sleep(1500); } catch { }
        }

        // NapCat 启动统一入口（手动重启/自动恢复共用）：
        // QQ 前置检测（launcher 靠注册表找 QQ，缺了必失败——提前给真实原因，不发必败的启动脚本）
        // → 生成/刷新 quickLogin.bat（固化管理器配置的 QQ 号）→ 启动 → 轮询验证 QQ/NapCat 进程真出现
        private static bool StartNapCatChecked(string dir, string prefix)
        {
            string napQQ = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
            string launcher = Path.Combine(dir, "launcher-win10-user.bat");
            if (!File.Exists(launcher))
            {
                string l = Util.ResolveNapCatBat(dir, false);
                if (l != null && Path.GetFileName(l).StartsWith("launcher", StringComparison.OrdinalIgnoreCase)) launcher = l;
                else launcher = null;
            }
            // 🔴 QQ 前置只对 launcher 系脚本生效（计划④）：launcher 靠注册表定位 QQ.exe，缺了必失败；
            // napcat.bat（新版 Shell 官方入口/一键包）自带 QQ 定位逻辑——系统未装 QQ 不构成必败前置，
            // 不应以"系统没装 QQ"拦截所有包（计划验收：内置 QQ 包不被系统注册表拦截）
            if (launcher != null && string.IsNullOrEmpty(Util.FindQQExePath()))
            {
                G.Log(prefix + "失败：QQ 未安装或注册表缺少 QQ 安装信息（launcher 启动脚本靠注册表定位 QQ.exe），请先安装 QQ 再重启 NapCat");
                return false;
            }
            string bat;
            string args = "";
            if (launcher != null)
            {
                bat = Util.EnsureQuickLoginBat(dir, launcher, napQQ) ?? launcher;
                if (bat == launcher && napQQ.Length > 0)
                    args = Util.LauncherExpectsBareQqArg(launcher) ? napQQ : ("-q " + napQQ);   // 直接调 launcher 才传参；quickLogin.bat 已固化
            }
            else
            {
                bat = Util.ResolveNapCatBat(dir, false);
                if (bat == null) { G.Log(prefix + "失败：目录下找不到启动脚本"); return false; }
                // 新版 napcat.bat / launcher 透传 -q <QQ> 以启用本机快速登录
                if (napQQ.Length > 0) args = Util.LauncherExpectsBareQqArg(bat) ? napQQ : ("-q " + napQQ);
            }
            // 记录启动前已存在的 QQ 进程，验证"新出现的进程"（QQ 可能本来就开着）
            // 判定主依据=NapCatWinBootMain 出现：boot 进程每次启动必新建（重启前已确保杀干净），
            // 而 QQ 可能被已有实例复用（QQNT 单实例转发后新进程退出）——按"新 QQ PID"判会误报
            HashSet<int> pre = new HashSet<int>();
            try { foreach (Process p in Process.GetProcessesByName("QQ")) pre.Add(p.Id); } catch { }
            Util.StartBat(bat, args, dir, Util.GetNapCatWindowTitle());
            // 🔴 QQ+NapCat 冷启动实测可达 ~50s（机械盘/杀毒扫描），10s 窗口必误报——30s + 提示可能慢启
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(1000);
                try
                {
                    if (Process.GetProcessesByName("NapCatWinBootMain").Length > 0)
                    { G.Log(prefix + "完成，NapCat 已启动" + (Process.GetProcessesByName("QQ").Length > 0 ? "（QQ 运行中）" : "")); return true; }
                    foreach (Process p in Process.GetProcessesByName("QQ")) if (!pre.Contains(p.Id)) { G.Log(prefix + "完成，QQ 已启动 (PID " + p.Id + ")"); return true; }
                }
                catch { }
                if (i == 14) G.Log("  仍未检测到 NapCat 进程（QQ 冷启动可能需要 30 秒以上，继续等待验证...）");
            }
            G.Log(prefix + "后 30 秒内未检测到 NapCat 进程——启动脚本可能执行失败（常见：QQ 路径无效/被安全软件拦截），请查看 NapCat 目录中弹出的命令行窗口报错；若稍后状态行 NapCat 变 [OK] 则是冷启动偏慢，可忽略本条");
            return false;
        }

        // quickLogin.bat 生成已统一到 Util.EnsureQuickLoginBat（快捷方式/重启/自动恢复共用，单一来源）

        // DD_Screen 保活后台任务（清残留 cmd 窗口 -> bat 优先 -> env 传 URLS/Chrome -> 验证）
        private static void DdsKeepJob(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                G.Log("DD_Screen 保活：清理残留窗口...");
                // R9：只清理命令行引用本 DD_Screen 目录下真实脚本的 cmd 窗（归属核验）。
                // 旧实现按"命令行含 DD_Screen 或目录名"子串杀，会误伤用户自己的 cmd 窗口。
                Util.StopOwnedDdScreenCmds(dir);
                Thread.Sleep(1000);
                string bat = null;
                foreach (string cand in new string[] { "DD_Screen.bat", "start.bat", "run.bat", "启动.bat" })
                {
                    string q = Path.Combine(dir, cand);
                    if (File.Exists(q)) { bat = q; break; }
                }
                try
                {
                    Util.StartDdsProcess(dir, bat);
                    Thread.Sleep(3000);
                    var r = Process.GetProcessesByName("DD_Screen");
                    if (r.Length > 0) G.Log("DD_Screen 已拉起 (PID " + r[0].Id + ")");
                    else G.Log("DD_Screen 拉起失败");
                }
                catch (Exception ex) { G.Log("DD_Screen 保活异常: " + ex.Message); }
            }
            catch { }
        }

        public RestartOutcome RestartDDScreenSafe()
        {
            string dir = G.CfgGet("DDScrDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { G.Log("DD_Screen 目录未配置，跳过"); return RestartOutcome.PreconditionFailed; }
            if (Interlocked.CompareExchange(ref DDScrRestartBusy, 1, 0) == 1) { G.Log("DD_Screen 重启进行中，忽略本次点击"); return RestartOutcome.BusySkipped; }
            // WMI 查询 + 清理 + 验证全在后台（UI 线程禁长活，同 DDBOT/NapCat 重启）
            Task.Run(delegate
            {
                try
                {
                    G.Log("重启 DD_Screen：清理残留窗口...");
                    try { ConsoleDockManager.Detach("ddscr", false); } catch { }
                    // R9：只清理命令行引用本 DD_Screen 目录下真实脚本的 cmd 窗（归属核验）。
                    // 旧实现按"命令行含 DD_Screen 或目录名"子串杀，会误伤用户自己的 cmd 窗口。
                    Util.StopOwnedDdScreenCmds(dir);
                    Thread.Sleep(1000);
                    string bat = null;
                    foreach (string cand in new string[] { "DD_Screen.bat", "start.bat", "run.bat", "启动.bat" })
                    {
                        string q = Path.Combine(dir, cand);
                        if (File.Exists(q)) { bat = q; break; }
                    }
                    Util.StartDdsProcess(dir, bat);
                    Thread.Sleep(3000);
                    var r = Process.GetProcessesByName("DD_Screen");
                    if (r.Length > 0) G.Log("DD_Screen 已拉起 (PID " + r[0].Id + ")");
                    else G.Log("DD_Screen 拉起失败");
                    RefreshTrayArea();
                }
                catch (Exception ex) { G.Log("DD_Screen 拉起异常: " + ex.Message); }
                finally { Interlocked.Exchange(ref DDScrRestartBusy, 0); }
            });
            return RestartOutcome.Started;
        }

        // DDM-P01 §1.2 / 安全 B5：一键重启必须是"全有或全无"——三锁任一被占整体 409，
        // 绝不部分执行（旧实现三连调可部分成功，HTTP 层无法如实回报结果）。
        public RestartOutcome RestartAllSafe()
        {
            if (Interlocked.CompareExchange(ref DDBotRestartBusy, 1, 0) == 1 || Interlocked.CompareExchange(ref DDScrRestartBusy, 1, 0) == 1 || Interlocked.CompareExchange(ref NapCatRestartBusy, 1, 0) == 1)
            {
                // 预检失败：把已占到的锁全部退回，不做任何重启
                if (Interlocked.CompareExchange(ref DDBotRestartBusy, 0, 1) == 0) { }
                if (Interlocked.CompareExchange(ref DDScrRestartBusy, 0, 1) == 0) { }
                if (Interlocked.CompareExchange(ref NapCatRestartBusy, 0, 1) == 0) { }
                G.Log("一键重启：有组件正在重启，本次请求整体跳过（不部分执行）");
                return RestartOutcome.BusySkipped;
            }
            // 三锁已由本方法持有——交给各组件自己的后台任务前先释放，
            // 避免"父持锁 + 子忙判定"互锁（子重入会把本次请求判成 busy 静默丢弃）。
            Interlocked.Exchange(ref DDBotRestartBusy, 0);
            Interlocked.Exchange(ref DDScrRestartBusy, 0);
            Interlocked.Exchange(ref NapCatRestartBusy, 0);
            G.Log("=== 一键重启开始 ===");
            RestartOutcome a = RestartDDBotSafe();
            RestartOutcome b = RestartDDScreenSafe();
            RestartOutcome c = RestartNapCatSafe();
            RefreshTrayArea();
            G.Log("=== 已提交各组件重启，请查看各组件启动结果 ===");
            // 释放后仍可能被别的入口抢先（并发点击）：此时整体按 busy 回报，不谎报成功
            if (a == RestartOutcome.BusySkipped || b == RestartOutcome.BusySkipped || c == RestartOutcome.BusySkipped)
                return RestartOutcome.BusySkipped;
            return RestartOutcome.Started;
        }

        // ================= HTTP 控制接口（DDM-P01）支撑：状态快照 / 时间戳 / 重启 / 自愈 =================
        // 全部 static：控制接口线程不是 UI 线程，也不持有 MainForm 引用。
        // 实例方法经 G.UiForm 取；无窗体（回归进程直接引用产品源、或管理器正在关闭）时给出明确的
        // PreconditionFailed / false，绝不假装成功。

        /// 当前监控快照的整体副本：MonitorLoop 每 5s 用 new MonitorSnap 重建并整体替换，逐字段读会出现
        /// 跨代撕裂（Ready 与各 *Running 来自不同扫描），所以一律走 Copy()。
        public static MonitorSnap SnapCopy()
        {
            lock (snapLock) { return snap == null ? new MonitorSnap() : snap.Copy(); }
        }

        /// DateTime? → long ticks（null 记 0），调用方的匿名委托可能抛（跨线程读静态字段本身不会，
        /// 但 Keep 一致性优先），异常一律按"未知"处理，不让一个时间戳把整个 /api/status 打成 500。
        public static long SafeTicks(Func<DateTime?> f)
        {
            try { DateTime? v = f(); return v == null ? 0L : v.Value.Ticks; }
            catch { return 0L; }
        }

        /// 控制接口的重启入口：本身不做业务判断，只把"谁在调"翻译成对应组件。
        /// 0=DDBOT 1=NapCat 2=DD_Screen 3=全部。真正的 busy 判定与防重入全在 Restart*Safe 内部
        /// （Interlocked），这里不得再加一套计数器——两套锁会出现"202 假成功"。
        public static RestartOutcome RestartFromApi(int which)
        {
            MainForm form = G.UiForm as MainForm;
            if (form == null)
            {
                G.Log("控制接口：管理器窗体未就绪，重启请求被拒绝");
                return RestartOutcome.PreconditionFailed;
            }
            switch (which)
            {
                case 0: return form.RestartDDBotSafe();
                case 1: return form.RestartNapCatSafe();
                case 2: return form.RestartDDScreenSafe();
                case 3: return form.RestartAllSafe();
                default:
                    G.Log("控制接口：未知的重启目标 " + which);
                    return RestartOutcome.PreconditionFailed;
            }
        }

        internal static Action ExitOverrideForTest = null;

        public static int DetachConsolesFromApi()
        {
            int before = ConsoleDockManager.DockedCount;
            ConsoleDockManager.DetachAll("控制接口请求释放");
            return before;
        }

        public static bool ExitFromApi()
        {
            if (ExitOverrideForTest != null)
            {
                ConsoleDockManager.DetachAll("控制接口安全退出(测试)");
                ExitOverrideForTest();
                return true;
            }
            MainForm form = G.UiForm as MainForm;
            if (form == null || form.IsDisposed)
            {
                G.Log("控制接口：管理器窗体未就绪，exit 请求被拒绝");
                return false;
            }
            Task.Run(delegate
            {
                Thread.Sleep(80);
                try
                {
                    if (!form.IsDisposed && form.IsHandleCreated)
                        form.BeginInvoke((Action)delegate { form.SafeExit(); });
                    else
                        ConsoleDockManager.DetachAll("控制接口安全退出");
                }
                catch { try { ConsoleDockManager.DetachAll("控制接口安全退出"); } catch { } }
            });
            return true;
        }

        /// 控制接口触发的 NapCat 自愈：与 botTimer 那条路径共用同一套前置判据，
        /// 避免"界面不自愈、HTTP 却把扫码中的 NapCat 重启掉"（设计 §1.3）。
        public static bool RecoverNapCatFromApi()
        {
            MainForm form = G.UiForm as MainForm;
            if (form == null)
            {
                G.Log("控制接口：管理器窗体未就绪，napcat/recover 被拒绝");
                return false;
            }
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                G.Log("控制接口：NapCat 目录未配置或不存在，napcat/recover 被拒绝");
                return false;
            }
            if (Util.BootAliveOnly())
            {
                G.Log("控制接口：NapCat 启动器仍在（可能是扫码中），按设计 §1.3 不自愈");
                return false;
            }
            if (G.NapCatRecoverAt != null && DateTime.Now < G.NapCatRecoverAt.Value)
            {
                G.Log("控制接口：NapCat 自愈冷却中，本次忽略");
                return false;
            }
            int maxR = 5; int.TryParse(G.CfgGet("NapCatMaxRecover"), out maxR); if (maxR <= 0) maxR = 5;
            if (G.NapCatRecoverFail >= maxR)
            {
                G.Log("控制接口：NapCat 自动恢复已连续失败 " + G.NapCatRecoverFail + " 次，需人工检查");
                return false;
            }
            form.NapCatAutoRecover();
            G.Log("控制接口：已提交 NapCat 自愈请求");
            return true;
        }


        // ================= NapCat 自动恢复（退避 10/30/60/120s，上限可配） =================
        private void NapCatAutoRecover()
        {
            if (G.IsAnyMaintenanceActive()) return;
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            // DDM-P01 §1.3：boot 还在（只是未登录/扫码中）时绝不自愈重启——
            // 重启会打断扫码并把退避计数烧光（设计 §1.3 明确要求）。
            if (Util.BootAliveOnly()) return;
            if (G.CfgGet("NapCatAutoRestart") != "1") return;
            DateTime now = DateTime.Now;
            if (G.NapCatRecoverAt != null && now < G.NapCatRecoverAt.Value) return;
            int maxR = 5; int.TryParse(G.CfgGet("NapCatMaxRecover"), out maxR); if (maxR <= 0) maxR = 5;
            if (G.NapCatRecoverFail >= maxR)
            {
                G.Log("NapCat 自动恢复已连续失败 " + G.NapCatRecoverFail + " 次，暂停自动重试，请手动检查");
                return;
            }
            int[] delays = { 10, 30, 60, 120 };
            int delay = delays[Math.Min(G.NapCatRecoverFail, 3)];
            G.NapCatRecoverAt = now.AddSeconds(delay);
            int attempt = G.NapCatRecoverFail + 1;
            G.Log(string.Format("NapCat 自动恢复启动 (第 {0} 次，等待 {1}s 后执行)...", attempt, delay));
            NapCatApi.InvalidateForRestart();
            Net.StopOfflineWS();
            string d = dir;
            Task.Run(delegate
            {
                try
                {
                    Thread.Sleep(10000);
                    G.Log("  自动恢复：关闭残留窗口...");
                    // R9：只停确认属于本 NapCat 目录的启动窗与 boot 进程（归属核验+正常关闭优先），
                    // 不再全局杀所有启动窗/所有 NapCatWinBootMain（两套安装必误杀）。
                    Util.StopReport rep = Util.StopOwnedNapCat(d);
                    if (rep.Skipped > 0) G.Log("  自动恢复：跳过 " + rep.Skipped + " 个无法确认归属的进程（不按名称误杀）");
                    Thread.Sleep(2000);
                    // 统一入口：QQ 前置检测 + quickLogin.bat（固化 QQ 号）+ 启动验证
                    if (!StartNapCatChecked(d, "NapCat 自动恢复")) G.NapCatRecoverFail++;
                }
                catch (Exception ex) { G.Log("  自动恢复异常: " + ex.Message); G.NapCatRecoverFail++; }
            });
        }

        /// <summary>确认 QQ 当前是否真在线：优先信 NapCat WebUI 实测；WebUI 不可达时排除自身 OfflineWS 抢占后再采信 DDBOT Admin OneBotOnline。</summary>
        internal static bool IsQqConfirmedOnline()
        {
            if (NapCatApi.OnlineOverride != null) return NapCatApi.OnlineOverride();
            if (NapCatApi.Available) return NapCatApi.IsOnline;
            if (Net.OfflineWS != null) return false;
            return DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline == true;
        }

        // ================= NapCat 扫码恢复（QR 触发：180s 冷却防扫码期反复重启） =================
        private void NapCatQrRecover()
        {
            if (G.IsAnyMaintenanceActive()) return;
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            if (G.CfgGet("NapCatAutoRestart") != "1") return;
            DateTime now = DateTime.Now;
            // 二维码在重启过程中会连续变化多次，这里留足冷却，避免反复重启
            if (G.NapCatQrRecoverAt != null && now < G.NapCatQrRecoverAt.Value) return;
            G.NapCatQrRecoverAt = now.AddSeconds(180);
            G.Log("检测到需扫码，自动重启 NapCat 以弹出登录窗口...");
            // 🔴 不要在这里立刻断开注入 WS！SendAsync 只把帧交给本机内核缓冲，DDBOT 的 readLoop
            //    是异步读取：立即 Abort()（TCP RST）会连带丢弃这帧（21:51/21:55 实锤）。
            //    改到后台线程、启动 NapCat 前再断开，现有 sleep 给 DDBOT 消费时间。
            G.NapCatMuteUntil = now.AddSeconds(180);   // 静默期覆盖整个重启过程
            Task.Run(delegate
            {
                try
                {
                    // R42/R80：把扫码窗口留足 150 秒（覆盖二维码 2 分钟有效期），防止用户在打开邮件扫码中途被重启作废。
                    // 这期间一旦自动登录成功就取消本轮重启，什么都不做。
                    for (int i = 0; i < 150; i++)
                    {
                        if (i > 0 && i % 5 == 0) NapCatApi.ProbeNow();
                        if (IsQqConfirmedOnline())
                        {
                            G.Log("  扫码窗口已恢复在线，取消本轮自动重启");
                            Net.StopOfflineWS();
                            return;
                        }
                        Thread.Sleep(1000);
                    }
                    // R78：停止前强制同步探测一次——防止用户在第 58~60 秒刚完成扫码时被过期缓存误杀；
                    // 若刚扫码待手机确认（ScannedAny），再宽限最多 30 秒等登录完成。
                    NapCatApi.ProbeNow();
                    if (NapCatApi.ScannedAny() && !IsQqConfirmedOnline())
                    {
                        G.Log("  检测到已扫码待确认，延后 30 秒等待登录完成...");
                        for (int w = 0; w < 15; w++)
                        {
                            Thread.Sleep(2000);
                            NapCatApi.ProbeNow();
                            if (IsQqConfirmedOnline())
                            {
                                G.Log("  扫码已完成并恢复在线，取消本轮自动重启");
                                Net.StopOfflineWS();
                                return;
                            }
                            if (!NapCatApi.ScannedAny()) break;
                        }
                    }
                    if (IsQqConfirmedOnline())
                    {
                        G.Log("  扫码窗口已恢复在线，取消本轮自动重启");
                        Net.StopOfflineWS();
                        return;
                    }
                    // R78：即将主动停掉 NapCat，立刻清空 WebUI 凭据与 ST_ONLINE 缓存（防止 30s 宽限期残留僵尸在线态误发假【上线通知】）
                    NapCatApi.InvalidateForRestart();
                    // R9：只关闭确认属于本 NapCat 目录的启动窗（归属核验+正常关闭优先），
                    // 不再全局杀所有启动窗（另一套安装/用户自己的 cmd 窗会误伤）。
                    Util.StopReport rep = Util.StopOwnedNapCatLaunchers(dir);
                    if (rep.Skipped > 0) G.Log("  扫码恢复：跳过 " + rep.Skipped + " 个无法确认归属的进程（不按名称误杀）");
                    Thread.Sleep(4000);   // 期间注入 WS 保持打开，DDBOT 可完整消费 bot_offline 帧
                    Net.StopOfflineWS();   // 启动 NapCat 前才让位，避免新 NapCat 连不上 DDBOT
                    Util.StopOwnedNapCatBoot(dir);
                    StopQQForNapCatRestart();
                    // 扫码恢复不带 QQ 号（quickLogin.bat 固化了自动登录 QQ 号，会跳过扫码）——直调官方 launcher 弹二维码
                    string bat = Util.ResolveNapCatBat(dir, false);
                    if (bat == null) { G.Log("  自动重启失败：目录下找不到启动脚本"); return; }
                    G.Log("  重新启动 " + Path.GetFileName(bat) + "，请在弹出的 QQ 窗口扫码");
                    Util.StartBat(bat, "", dir, Util.GetNapCatWindowTitle());
                }
                catch (Exception ex) { G.Log("  自动重启异常: " + ex.Message); }
            });
        }

        private DateTime? oneBotDownSince = null;
        private DateTime? lastOneBotAlertAt = null;
        private DateTime lastCookieCheckAt = DateTime.MinValue;
        private bool? lastBiliLoggedIn = null;
        private bool? lastWeiboLoggedIn = null;
        private DateTime? lastBiliCookieAlertAt = null;
        private DateTime? lastWeiboCookieAlertAt = null;
        private DateTime? handledBiliExpiredAt = null;
        private DateTime? handledWeiboExpiredAt = null;
        private DateTime? biliRecheckAt = null;
        private DateTime? weiboRecheckAt = null;
        private volatile bool cookieCheckBusy = false;

        /// <summary>R81：B站与微博采用对称的 Cookie 巡检范围：未停用且（已配凭据 或 开启 qrlogin 或 曾有巡检基线）。</summary>
        internal static bool ShouldCheckSiteCookie(string site, bool? lastLoggedIn)
        {
            if (string.IsNullOrEmpty(site) || BotConfig.IsSectionDisabled(site)) return false;
            bool configured = string.Equals(site, "bilibili", StringComparison.OrdinalIgnoreCase)
                ? BotConfig.BiliConfigured()
                : BotConfig.WeiboConfigured();
            if (configured) return true;
            if (BotConfig.IsPlatformQrLoginEnabled(site)) return true;
            return lastLoggedIn != null;
        }

        /// <summary>
        /// 新版 DDBOT 健康巡检（OneBot WS 假死检测 + B站/微博 Cookie 失效秒级日志联动与定期巡检）。
        /// 旧版或未启用 Admin API 时 DdbotAdminApi.Available 为 false，零额外开销。
        /// </summary>
        private void TickPushHealthWatchdog()
        {
            DdbotAdminApi.KickProbe(false);
            if (!DdbotAdminApi.Available)
            {
                oneBotDownSince = null;
                return;
            }

            bool? ob = DdbotAdminApi.OneBotOnline;
            if (ob == false && NapCatApi.OnlineAny())
            {
                if (oneBotDownSince == null) oneBotDownSince = DateTime.Now;
                else if ((DateTime.Now - oneBotDownSince.Value).TotalSeconds >= 90 &&
                         (lastOneBotAlertAt == null || (DateTime.Now - lastOneBotAlertAt.Value).TotalMinutes >= 30))
                {
                    lastOneBotAlertAt = DateTime.Now;
                    G.Log("检测到异常：NapCat 在线但 DDBOT OneBot WS 已断开超过 90 秒（疑似假死）");
                    Net.SendNotifyAsync("【掉线·WS 假死告警】DDBOT 推送链路异常",
                        "来源：DDBOT 管理器健康巡检\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        "\n现象：NapCat QQ 在线，但 DDBOT OneBot WS 连接已断开超过 90 秒，直播推送可能无法发出。\n建议：打开管理器检查日志，必要时重启 DDBOT 或 NapCat。");
                }
            }
            else if (ob == true)
            {
                if (oneBotDownSince != null && lastOneBotAlertAt != null && G.CfgGet("NativeOnlineNotify") != "0"
                    && (!string.IsNullOrEmpty(G.CfgGet("NotifyTo")) || Net.NotifyCaptureForTest != null))
                {
                    Net.SendNotifyAsync("【恢复上线】DDBOT OneBot 推送链路已恢复",
                        "来源：DDBOT 管理器健康巡检\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        "\n现象：DDBOT OneBot WS 连接已恢复正常，直播推送链路已就绪。");
                }
                oneBotDownSince = null;
                lastOneBotAlertAt = null;
            }

            DateTime now = DateTime.Now;
            bool biliLogDue = DdbotLog.LastBiliCookieExpiredAt != null
                && (handledBiliExpiredAt == null || DdbotLog.LastBiliCookieExpiredAt.Value > handledBiliExpiredAt.Value);
            bool weiboLogDue = DdbotLog.LastWeiboCookieExpiredAt != null
                && (handledWeiboExpiredAt == null || DdbotLog.LastWeiboCookieExpiredAt.Value > handledWeiboExpiredAt.Value);
            bool biliRecheckDue = biliRecheckAt != null && now >= biliRecheckAt.Value;
            bool weiboRecheckDue = weiboRecheckAt != null && now >= weiboRecheckAt.Value;
            bool periodicDue = (now - lastCookieCheckAt).TotalMinutes >= 10;

            if (!cookieCheckBusy && (periodicDue || biliLogDue || weiboLogDue || biliRecheckDue || weiboRecheckDue))
            {
                if (periodicDue) lastCookieCheckAt = now;
                if (biliLogDue) handledBiliExpiredAt = DdbotLog.LastBiliCookieExpiredAt;
                if (weiboLogDue) handledWeiboExpiredAt = DdbotLog.LastWeiboCookieExpiredAt;
                if (biliRecheckDue) biliRecheckAt = null;
                if (weiboRecheckDue) weiboRecheckAt = null;

                bool checkBili = (periodicDue || biliLogDue || biliRecheckDue)
                    && ShouldCheckSiteCookie("bilibili", lastBiliLoggedIn)
                    && !SubsPage.LoginWindowVisible("bilibili");
                bool checkWeibo = (periodicDue || weiboLogDue || weiboRecheckDue)
                    && ShouldCheckSiteCookie("weibo", lastWeiboLoggedIn)
                    && !SubsPage.LoginWindowVisible("weibo");
                if (!checkBili && !checkWeibo) return;

                cookieCheckBusy = true;
                bool biliFromLog = biliLogDue;
                bool weiboFromLog = weiboLogDue;
                Task.Run(delegate
                {
                    try
                    {
                        if (checkBili)
                        {
                            if (biliFromLog) G.Log("检测到 DDBOT B站登录失效日志，立即触发账号核验与带码邮件告警");
                            CheckSiteCookie("bilibili", "B站", 3, ref lastBiliLoggedIn, ref lastBiliCookieAlertAt);
                            // DDBOT Admin account 接口有 60s 缓存：若日志刚报失效而接口仍返回缓存的在线态，65s 后补验一次
                            if (biliFromLog && lastBiliLoggedIn == true)
                            {
                                biliRecheckAt = DateTime.Now.AddSeconds(65);
                                G.Log("B站日志报失效但管理接口尚在 60 秒缓存期内，将在 65 秒后自动复验");
                            }
                        }
                        if (checkWeibo)
                        {
                            if (weiboFromLog) G.Log("检测到 DDBOT 微博 Cookie/SUB 失效日志，立即触发账号核验与带码邮件告警");
                            CheckSiteCookie("weibo", "微博", 5, ref lastWeiboLoggedIn, ref lastWeiboCookieAlertAt);
                            if (weiboFromLog && lastWeiboLoggedIn == true)
                            {
                                weiboRecheckAt = DateTime.Now.AddSeconds(65);
                                G.Log("微博日志报失效但管理接口尚在 60 秒缓存期内，将在 65 秒后自动复验");
                            }
                        }
                    }
                    finally { cookieCheckBusy = false; }
                });
            }
        }

        internal static void CheckSiteCookie(string site, string label, int qrTtlMin, ref bool? lastLoggedIn, ref DateTime? lastAlert, int confirmDelayMs = 3000)
        {
            bool loggedIn; string name, msg, err;
            if (!DdbotAdminApi.GetPlatformAccount(site, out loggedIn, out name, out msg, out err)) return;
            if (loggedIn)
            {
                if (lastLoggedIn == false && G.CfgGet("NativeOnlineNotify") != "0")
                {
                    lastAlert = null;
                    G.Log(label + "账号登录态已恢复正常");
                    Net.SendNotifyAsync("【恢复上线】DDBOT " + label + "登录态已恢复",
                        "来源：DDBOT 管理器巡检\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        (string.IsNullOrEmpty(name) ? "" : "\n账号：" + name) +
                        "\n现象：" + label + "账号已恢复有效登录态，相关订阅推送已恢复正常。");
                }
                else
                {
                    lastAlert = null;
                }
                lastLoggedIn = true;
                return;
            }

            // 二次复核防瞬时网络抖动误报
            if (confirmDelayMs > 0) Thread.Sleep(confirmDelayMs);
            bool loggedIn2; string name2, msg2, err2;
            if (!DdbotAdminApi.GetPlatformAccount(site, out loggedIn2, out name2, out msg2, out err2)) return;
            if (loggedIn2)
            {
                if (lastLoggedIn == false && G.CfgGet("NativeOnlineNotify") != "0")
                {
                    lastAlert = null;
                    G.Log(label + "账号登录态已恢复正常");
                    Net.SendNotifyAsync("【恢复上线】DDBOT " + label + "登录态已恢复",
                        "来源：DDBOT 管理器巡检\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        (string.IsNullOrEmpty(name2) ? "" : "\n账号：" + name2) +
                        "\n现象：" + label + "账号已恢复有效登录态，相关订阅推送已恢复正常。");
                }
                else
                {
                    lastAlert = null;
                }
                lastLoggedIn = true;
                return;
            }

            lastLoggedIn = false;
            string reason = string.IsNullOrEmpty(msg2) ? (string.IsNullOrEmpty(msg) ? "未知原因" : msg) : msg2;
            G.Log(label + "账号 Cookie 检测失效或未登录（" + reason + "）");

            string autoRenewNote = "";
            if (G.CfgGet("AutoRenewCookie") == "1")
            {
                string renewDetail;
                if (CookieRenew.TryRenewPlatform(site, false, out renewDetail))
                {
                    int dly = confirmDelayMs > 0 ? confirmDelayMs : 1500;
                    if (!G.SuppressProcessLaunch && dly > 0) Thread.Sleep(dly);
                    bool li3; string nm3, msg3, err3;
                    if (DdbotAdminApi.GetPlatformAccount(site, out li3, out nm3, out msg3, out err3) && li3)
                    {
                        lastAlert = null;
                        lastLoggedIn = true;
                        G.Log(label + "账号 Cookie 已通过持久化浏览器自动续期成功");
                        if (G.CfgGet("NativeOnlineNotify") != "0")
                        {
                            Net.SendNotifyAsync("【自动续期成功】DDBOT " + label + "登录态已续期",
                                "来源：DDBOT 管理器自动续期\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                                (string.IsNullOrEmpty(nm3) ? "" : "\n账号：" + nm3) +
                                "\n现象：检测到 " + label + "凭证失效后，已自动从续期浏览器拉取新 Cookie 并热重载生效。");
                        }
                        return;
                    }
                    autoRenewNote = "已写入续期 Cookie，但复验仍未通过" + (string.IsNullOrEmpty(msg3) ? "" : "（" + msg3 + "）");
                    G.Log(label + autoRenewNote + "，回落发送二维码邮件");
                }
                else
                {
                    autoRenewNote = "自动续期未成功（" + (string.IsNullOrEmpty(renewDetail) ? "未知原因" : renewDetail) + "）";
                    G.Log(label + autoRenewNote + "，回落发送二维码邮件");
                }
            }

            DateTime now = DateTime.Now;
            if (lastAlert != null && (now - lastAlert.Value).TotalHours < 6) return;
            lastAlert = now;

            byte[] qrBytes = null;
            string sessId = "", qrErr = "";
            string caption = null;
            bool attachQr = G.CfgGet("AttachQrInMail") != "0";
            if (attachQr)
            {
                if (DdbotAdminApi.RequestLoginQrCode(site, out qrBytes, out sessId, out qrErr) && qrBytes != null)
                {
                    DateTime qrGenAt = DateTime.Now;
                    caption = "生成时间：" + qrGenAt.ToString("yyyy-MM-dd HH:mm:ss") +
                              " ｜ 预计有效至：" + qrGenAt.AddMinutes(qrTtlMin).ToString("HH:mm:ss") +
                              "（约 " + qrTtlMin + " 分钟，如已过期请在管理器或 WebUI 重新扫码）";
                    G.Log(label + "登录态失效：已无重启生成最新二维码并随邮件附带");
                }
                else
                {
                    G.Log(label + "登录态失效：未能附带二维码（" + (string.IsNullOrEmpty(qrErr) ? "无可用接口" : qrErr) + "），改为纯文本告警");
                }
            }

            StringBuilder body = new StringBuilder();
            body.Append("来源：DDBOT 管理器巡检\n时间：").Append(now.ToString("yyyy-MM-dd HH:mm:ss"));
            body.Append("\n现象：").Append(label).Append("账号当前未登录或 Cookie 已失效（").Append(reason).Append("），相关订阅推送可能受影响。");
            if (!string.IsNullOrEmpty(autoRenewNote))
                body.Append("\n自动续期：").Append(autoRenewNote).Append("。");
            if (qrBytes != null)
            {
                body.Append("\n二维码：已生成最新").Append(label).Append("登录二维码并附于本邮件内，请直接用手机客户端扫码续期（无需重启 DDBOT）。");
                body.Append("\n有效期：预计 ").Append(qrTtlMin).Append(" 分钟左右；若打开邮件时已过期，请前往管理器「推送监控」或 DDBOT WebUI 重新取码。");
                if (G.CfgGet("MailCmdEnabled") != "0")
                    body.Append("\n远程重发：若二维码已过期，也可直接回复本邮件「").Append(MailCommand.PrimaryKeyword()).Append("」远程重新获取最新二维码。");
            }
            else if (attachQr)
            {
                body.Append("\n建议：请前往管理器「推送监控 / 机器人订阅」或 DDBOT WebUI 重新扫码续期（附码失败原因：")
                    .Append(string.IsNullOrEmpty(qrErr) ? "未知" : qrErr).Append("）。");
            }
            else
            {
                body.Append("\n建议：在管理器「机器人订阅」或 DDBOT WebUI 重新扫码续期。");
            }

            Net.SendNotifyAsync("【凭证失效】DDBOT " + label + "登录态已失效", body.ToString(), qrBytes, caption);
        }

        // ================= 通知发送 =================
        private void NapCatCrashNotify()
        {
            // DDM-P01 §1.3：NapRunning 口径已扩为"boot 在 +（QQ 在 或 15630 已连）"，
            // 因此"boot 活着但还没扫码登录"也会落进掉线分支。此时进程并没有消失，
            // 发"进程已消失"是假告警，自动重启更会把扫码窗口踢掉——两种都只提示、不动作。
            if (Util.BootAliveOnly())
            {
                G.Log("NapCat 未登录（boot 进程在，QQ 未连/WS 未连）——按掉线处理但不重启进程");
                return;
            }
            DateTime now = DateTime.Now;
            if (G.LastNapCatNotify != null && (now - G.LastNapCatNotify.Value).TotalMinutes < 15)
            {
                G.Log("NapCat崩溃通知冷却中(15分钟)，跳过");
                return;
            }
            G.LastNapCatNotify = now;
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            Net.SendNotifyAsync("【掉线·NapCat崩溃】DDBOT 掉线通知",
                "来源：DDBOT 管理器监控\n时间：" + ts + "\n现象：NapCat 进程已消失（QQ 端掉线或 NapCat 崩溃）\n建议：请检查 NapCat 是否需要重新登录；可在管理器中点『重启 NapCat』");
        }

        /// <summary>
        /// 模板（notify.bot.offline.tmpl v6.1）是否已在「本次掉线事件」里把掉线邮件发出去。
        /// 依据 = &lt;DDBotDir&gt;\offline_notify.log 的最后一行（模板每次执行必 append 一行），形如：
        ///   [2026-12-07 21:32:13] 掉线通知 | 通道1 本地中继: 成功 | 已送达
        /// 判定三条件：行时间在 windowMin 内 + 含"已送达" + 不含【测试】（测试行不算真实通知）。
        /// 新的一次 bot_offline 会 append 新行（新时间戳）→ 窗口自然重新计时。
        /// </summary>
        private bool TemplateOfflineMailDelivered(DateTime now, int windowMin, out string lastLine)
        {
            lastLine = "";
            try
            {
                string logPath = Path.Combine(G.CfgGet("DDBotDir"), "offline_notify.log");
                if (!File.Exists(logPath)) return false;
                string[] all = File.ReadAllLines(logPath, Encoding.UTF8);
                for (int i = all.Length - 1; i >= 0; i--)
                {
                    string s = (all[i] ?? "").Trim();
                    if (s.Length == 0) continue;
                    lastLine = s;
                    break;
                }
                if (lastLine.Length == 0) return false;
                if (lastLine.IndexOf("【测试】", StringComparison.Ordinal) >= 0) return false;  // 测试通知不抑制真实告警
                if (lastLine.IndexOf("已送达", StringComparison.Ordinal) < 0) return false;     // 模板未送达 → 仍需补发
                Match m = Regex.Match(lastLine, @"\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\]");
                if (!m.Success) return false;
                DateTime at;
                if (!DateTime.TryParse(m.Groups[1].Value, out at)) return false;
                double age = (now - at).TotalMinutes;
                if (age < 0) return false;                    // 时钟漂移导致的未来时间戳 → 不抑制
                return age <= windowMin;
            }
            catch { return false; }                            // 任何读取/解析异常都按"未发过"处理，宁可多发不漏发
        }

        private static byte[] TryReadFreshPngFile(string path, int maxAgeSec, out DateTime generatedAt)
        {
            generatedAt = DateTime.MinValue;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                DateTime mt = File.GetLastWriteTime(path);
                double age = (DateTime.Now - mt).TotalSeconds;
                if (age > maxAgeSec || age < -10) return null;
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
                    return null;
                generatedAt = mt;
                return bytes;
            }
            catch { return null; }
        }

        private static void BuildQqQrMailContent(string baseBody, DateTime? qrGenAt, out string fullBody, out string caption)
        {
            if (qrGenAt == null)
            {
                fullBody = baseBody;
                caption = null;
                return;
            }
            DateTime at = qrGenAt.Value;
            caption = "生成时间：" + at.ToString("yyyy-MM-dd HH:mm:ss") +
                      " ｜ 预计有效至：" + at.AddMinutes(2).ToString("HH:mm:ss") +
                      "（约 2 分钟，如已过期请在管理器扫码窗重新获取）";
            fullBody = baseBody + "\n二维码：已附带最新 QQ 登录二维码，请用手机 QQ 扫码登录。" +
                       "\n有效期：预计至 " + at.AddMinutes(2).ToString("HH:mm:ss") + "（约 2 分钟）；若已过期请在管理器中重新触发取码。" +
                       (G.CfgGet("MailCmdEnabled") != "0"
                           ? ("\n远程重发：若二维码已过期，可直接回复本邮件「" + MailCommand.PrimaryKeyword() + "」远程重新获取最新二维码。")
                           : "");
        }

        /// <summary>扫码/持续掉线告警。保留单 bool 签名以兼容既有反射检查。</summary>
        private void QrScanNotify(bool afterRecoveryAttempt)
        {
            SendQrScanNotify(afterRecoveryAttempt, null);
        }

        /// <summary>扫码/持续掉线告警并尽力附带最新 QQ 登录二维码 PNG。</summary>
        private void SendQrScanNotify(bool afterRecoveryAttempt, string qrPngPath)
        {
            DateTime now = DateTime.Now;
            int cool = 30; int.TryParse(G.CfgGet("QrNotifyCoolMin"), out cool); if (cool <= 0) cool = 30;
            // 普通冷却只约束"同一轮重启内的二维码抖动"；自动重启后仍未恢复属于新的关键掉线事件，
            // 必须发出——其发送频率已被 NapCatQrRecover 的 180s 重启冷却天然限流，不会刷屏。
            if (!afterRecoveryAttempt && G.LastQrNotifyAt != null && (now - G.LastQrNotifyAt.Value).TotalMinutes < cool)
            {
                G.Log("扫码通知冷却中(" + cool + "分钟)，跳过");
                return;
            }
            // 同一次掉线事件内去重：模板（bot_offline → offline_notify.log）已经把掉线邮件发出去，
            // 就不再补发【掉线·需扫码】——否则同一次掉线 18 秒内会收到两封（用户 2026-12-07 实拍）。
            // 只拦「需扫码」这一档；afterRecoveryAttempt（【掉线·仍未恢复】）代表自动重启已跑过仍未恢复，
            // 属于新状态，保持原样发出。命中即 return 且**不写** LastQrNotifyAt（不污染扫码冷却）。
            if (!afterRecoveryAttempt)
            {
                int dedupMin = 10; int.TryParse(G.CfgGet("QrDedupMin"), out dedupMin); if (dedupMin <= 0) dedupMin = 10;
                string tplLine;
                if (TemplateOfflineMailDelivered(now, dedupMin, out tplLine))
                {
                    G.Log("同一次掉线内模板已发过掉线邮件(" + dedupMin + "分钟窗口)，跳过【掉线·需扫码】：" + tplLine);
                    return;
                }
            }
            G.LastQrNotifyAt = now;
            if (afterRecoveryAttempt) G.Log("持续掉线（超过冷却时长/自动重启后仍未连上），发送再次告警（不受扫码冷却限制）");
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            string title = afterRecoveryAttempt ? "【掉线·仍未恢复】DDBOT 掉线通知" : "【掉线·需扫码】DDBOT 掉线通知";
            string phenomenon = afterRecoveryAttempt
                ? "NapCat 已自动重启，但 QQ 仍未连上（二维码再次出现）——属于持续掉线"
                : "NapCat 弹出了新的登录二维码（QQ 需要重新扫码）";
            string baseBody = "来源：DDBOT 管理器监控\n时间：" + ts + "\n现象：" + phenomenon +
                              "\n保护策略：为防 QQ 风控，本次掉线仅发送这一次离线二维码通知，不再反复刷新或轰炸邮箱。" +
                              "\n建议：请用手机 QQ 扫描完成登录；若二维码已过期，请在有空时手动点击「重启 NapCat」或重新扫码。";

            if (G.CfgGet("AttachQrInMail") == "0")
            {
                Net.SendNotifyAsync(title, baseBody, null, null);
                return;
            }

            DateTime qrAt;
            byte[] pngBytes = TryReadFreshPngFile(qrPngPath, 180, out qrAt);
            if (pngBytes == null) pngBytes = TryReadFreshPngFile(Util.EffectiveQrPngPath(), 180, out qrAt);
            if (pngBytes != null)
            {
                string fullBody, caption;
                BuildQqQrMailContent(baseBody, qrAt, out fullBody, out caption);
                Net.SendNotifyAsync(title, fullBody, pngBytes, caption);
                return;
            }

            if (Net.NotifyCaptureForTest != null)
            {
                Net.SendNotifyAsync(title, baseBody, null, null);
                return;
            }

            // 本地尚无新鲜 PNG 时在后台向 NapCat 拉取一次新码，失败或超时自动降级纯文本，绝不阻塞发信
            Task.Run(delegate
            {
                byte[] fetched = null;
                DateTime? fetchedAt = null;
                string tmp = Path.Combine(Path.GetTempPath(), "ddm-mail-qr-" + Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    if (NapCatApi.RefreshQr() == null && NapCatApi.FetchQrToFile(tmp) == null)
                    {
                        DateTime at;
                        fetched = TryReadFreshPngFile(tmp, 180, out at);
                        if (fetched != null) fetchedAt = at;
                    }
                }
                catch { }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

                string fullBody, caption;
                BuildQqQrMailContent(baseBody, fetchedAt, out fullBody, out caption);
                Net.SendNotifyAsync(title, fullBody, fetched, caption);
            });
        }

        internal static DateTime? LastRichMediaRecoverAt = null;
        internal const int RichMediaFailThreshold = 3;
        internal const int RichMediaRecoverCoolMin = 30;
        internal static Action RichMediaRestartOverrideForTest = null;

        /// <summary>
        /// R90：检测 DDBOT 连续出现 rich media transfer failed（NTQQ 富媒体上传通道半假死），
        /// 在 15 分钟内累计达到 3 次独立失败且不在冷却期（30 分钟）时自动重启 NapCat 恢复推送并通知。
        /// </summary>
        internal bool TickRichMediaWatchdog()
        {
            if (G.IsAnyMaintenanceActive()) return false;
            if (Volatile.Read(ref NapCatRestartBusy) == 1) return false;
            if (G.NapCatMuteUntil != null && DateTime.Now < G.NapCatMuteUntil.Value) return false;
            if (DdbotLog.RichMediaFailCount < RichMediaFailThreshold || DdbotLog.LastRichMediaFailAt == null) return false;
            if ((DateTime.Now - DdbotLog.LastRichMediaFailAt.Value).TotalMinutes >= 15)
            {
                DdbotLog.ResetRichMediaFail();
                return false;
            }
            if (LastRichMediaRecoverAt != null && (DateTime.Now - LastRichMediaRecoverAt.Value).TotalMinutes < RichMediaRecoverCoolMin)
                return false;

            int fails = DdbotLog.RichMediaFailCount;
            LastRichMediaRecoverAt = DateTime.Now;
            DdbotLog.ResetRichMediaFail();
            G.Log("检测到连续 " + fails + " 次图文推送失败（rich media transfer failed，NTQQ 图片通道假死），自动重启 NapCat 恢复");
            if (RichMediaRestartOverrideForTest != null)
            {
                RichMediaRestartOverrideForTest();
            }
            else
            {
                RestartNapCatSafe();
            }
            Net.SendNotifyAsync("【自动自愈】NapCat 发图通道异常，已自动重启",
                "来源：DDBOT 管理器健康巡检\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                "\n现象：检测到连续 " + fails + " 次群推送触发 rich media transfer failed（NTQQ 富媒体上传通道假死）。" +
                "\n处理：管理器已自动重启 NapCat 以恢复图片推送（30 分钟内最多自动处理 1 次，防止触发风控）；重启后将自动尝试快速登录/密码登录。",
                null, null);
            return true;
        }

        // ================= R87：邮件回复远程重发二维码处理 =================
        internal void HandleMailCommand(MailCommand.ReceivedCommand cmd)
        {
            if (cmd == null) return;
            var targets = new List<string>(cmd.Targets ?? new List<string>());
            if (targets.Count == 0) targets.Add("auto");
            G.Log("【邮件指令】收到来自 " + cmd.FromAddress + " 的重发请求（目标：" + string.Join(",", targets.ToArray()) + "）");

            if (targets.Count == 1 && targets[0] == "auto")
            {
                targets.Clear();
                if (!IsQqConfirmedOnline()) targets.Add("qq");
                try
                {
                    bool ok, li;
                    string nm, mg, er;
                    ok = DdbotAdminApi.GetPlatformAccount("bilibili", out li, out nm, out mg, out er);
                    if (ok && !li) targets.Add("bilibili");
                    ok = DdbotAdminApi.GetPlatformAccount("weibo", out li, out nm, out mg, out er);
                    if (ok && !li) targets.Add("weibo");
                }
                catch { }
                if (targets.Count == 0)
                {
                    G.Log("【邮件指令】未检测到掉线平台，回复状态确认邮件");
                    Net.SendNotifyAsync("【重发结果】当前各平台登录态均正常",
                        "来源：DDBOT 管理器邮件指令\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                        "\n结果：检测当前 QQ / B站 / 微博登录态均正常，无需重新扫码。\n如需强制获取某个平台二维码，请回复「" +
                        MailCommand.PrimaryKeyword() + " QQ」或「" + MailCommand.PrimaryKeyword() + " B站」或「" +
                        MailCommand.PrimaryKeyword() + " 微博」。", null, null);
                    return;
                }
            }

            foreach (string t in targets)
            {
                string target = (t ?? "").Trim().ToLowerInvariant();
                if (target != "qq" && target != "bilibili" && target != "weibo") continue;
                if (!MailCommand.TryConsumePlatformCooldown(target))
                {
                    G.Log("【邮件指令】" + target + " 重发冷却中（" + MailCommand.PlatformCooldownSec + "秒防连击），忽略重复请求");
                    continue;
                }
                if (target == "qq") ResendQqQrByMailCommand();
                else if (target == "bilibili") ResendSiteQrByMailCommand("bilibili", "B站", 3);
                else if (target == "weibo") ResendSiteQrByMailCommand("weibo", "微博", 5);
            }
        }

        private void ResendQqQrByMailCommand()
        {
            string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (IsQqConfirmedOnline())
            {
                G.Log("【邮件指令】QQ 当前已在线，无需重发二维码");
                Net.SendNotifyAsync("【重发结果】QQ 机器人当前已在线",
                    "来源：DDBOT 管理器邮件指令\n时间：" + ts + "\n结果：机器人 QQ 当前处于在线状态，无需重新扫码。", null, null);
                return;
            }

            byte[] fetched = null;
            DateTime? fetchedAt = null;
            string err = "";
            string tmp = Path.Combine(Path.GetTempPath(), "ddm-mailcmd-qq-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                string rerr = NapCatApi.RefreshQr();
                if (rerr == null)
                {
                    string ferr = NapCatApi.FetchQrToFile(tmp);
                    if (ferr == null)
                    {
                        DateTime at;
                        fetched = TryReadFreshPngFile(tmp, 180, out at);
                        if (fetched != null) fetchedAt = at;
                    }
                    else err = ferr;
                }
                else err = rerr;

                if (fetched == null)
                {
                    DateTime at;
                    fetched = TryReadFreshPngFile(Util.EffectiveQrPngPath(), 180, out at);
                    if (fetched != null) fetchedAt = at;
                }
            }
            catch (Exception ex) { err = ex.Message; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }

            if (fetched != null)
            {
                G.Log("【邮件指令】已刷新并重发最新 QQ 登录二维码邮件");
                string baseBody = "来源：DDBOT 管理器邮件指令\n时间：" + ts + "\n说明：已按你的邮件回复指令重新刷新 QQ 登录二维码。";
                string fullBody, caption;
                BuildQqQrMailContent(baseBody, fetchedAt ?? DateTime.Now, out fullBody, out caption);
                Net.SendNotifyAsync("【重发·QQ二维码】DDBOT QQ 登录二维码", fullBody, fetched, caption);
            }
            else
            {
                G.Log("【邮件指令】重发 QQ 二维码失败：" + err);
                Net.SendNotifyAsync("【重发失败】未能获取最新 QQ 二维码",
                    "来源：DDBOT 管理器邮件指令\n时间：" + ts + "\n原因：" + (string.IsNullOrEmpty(err) ? "NapCat WebUI 未就绪或暂未出码" : err) +
                    "\n建议：请稍后再回复「" + MailCommand.PrimaryKeyword() + " QQ」重试，或登录服务器检查 NapCat 状态。", null, null);
            }
        }

        private void ResendSiteQrByMailCommand(string site, string label, int qrTtlMin)
        {
            string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            byte[] qrBytes = null;
            string sessId = "", qrErr = "";
            if (DdbotAdminApi.RequestLoginQrCode(site, out qrBytes, out sessId, out qrErr) && qrBytes != null)
            {
                DateTime qrGenAt = DateTime.Now;
                string caption = "生成时间：" + qrGenAt.ToString("yyyy-MM-dd HH:mm:ss") +
                                 " ｜ 预计有效至：" + qrGenAt.AddMinutes(qrTtlMin).ToString("HH:mm:ss") +
                                 "（约 " + qrTtlMin + " 分钟，如过期可再次回复「" + MailCommand.PrimaryKeyword() + "」）";
                string body = "来源：DDBOT 管理器邮件指令\n时间：" + ts +
                              "\n说明：已按你的邮件回复指令无重启生成最新" + label + "登录二维码，请直接用手机客户端扫码。" +
                              "\n有效期：预计 " + qrTtlMin + " 分钟左右；若再次过期可直接回复本邮件「" + MailCommand.PrimaryKeyword() + "」重新获取。";
                G.Log("【邮件指令】已无重启生成并重发最新" + label + "登录二维码邮件");
                Net.SendNotifyAsync("【重发·" + label + "二维码】DDBOT " + label + "登录二维码", body, qrBytes, caption);
            }
            else
            {
                G.Log("【邮件指令】重发" + label + "二维码失败：" + qrErr);
                Net.SendNotifyAsync("【重发失败】未能获取最新" + label + "二维码",
                    "来源：DDBOT 管理器邮件指令\n时间：" + ts + "\n原因：" + (string.IsNullOrEmpty(qrErr) ? "DDBOT Admin API 不可用" : qrErr) +
                    "\n建议：请确认新版 DDBOT 正在运行且已开启 Admin API，或登录服务器扫码。", null, null);
            }
        }

        // ================= 测试邮件 / SMTP 诊断（后台线程） =================
        internal void TestMailAsync()
        {
            Task.Run(delegate
            {
                G.Log("[测试] 发送中...");
                var sw = Stopwatch.StartNew();
                try
                {
                    string url = "http://127.0.0.1:" + G.CfgGet("RelayPort") + "/send?title=" + Uri.EscapeDataString("【测试】DDBOT 通知测试")
                        + "&text=" + Uri.EscapeDataString("这是一封测试邮件，收到即表示中继与 SMTP 配置正常。");
                    int code;
                    string resp = Net.HttpGet(url, null, 40000, out code);
                    sw.Stop();
                    G.Log("[测试] 结果: " + (resp ?? "无响应") + " (耗时 " + Math.Round(sw.Elapsed.TotalSeconds, 1) + "s)");
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    G.Log("[测试] 失败 (耗时 " + Math.Round(sw.Elapsed.TotalSeconds, 1) + "s): " + ex.Message);
                }
            });
        }

        private void SmtpDiagnoseAsync()
        {
            Task.Run(delegate
            {
                G.Log("[诊断] 开始逐端口测试 SMTP...");
                List<int> ports = new List<int>();
                foreach (string p in G.CfgGet("SmtpPorts").Split(','))
                {
                    int pi; if (int.TryParse(p.Trim(), out pi)) ports.Add(pi);
                }
                if (ports.Count == 0) ports.AddRange(new int[] { 465, 587, 25 });
                string to = G.CfgGet("NotifyTo");
                if (string.IsNullOrEmpty(to)) { G.Log("[诊断] 未配置收件人，无法发送诊断邮件"); return; }
                foreach (int port in ports)
                {
                    try
                    {
                        if (port == 465) Net.SendSmtp465(to, "【诊断】SMTP 诊断测试邮件", "SMTP 诊断：端口 " + port + "（隐式 SSL）发送成功。\n时间：" + DateTime.Now);
                        else Net.SendSmtpStartTls(to, "【诊断】SMTP 诊断测试邮件", "SMTP 诊断：端口 " + port + " 发送成功。\n时间：" + DateTime.Now, port);
                        G.Log("[诊断] 端口 " + port + " : 成功");
                    }
                    catch (Exception ex)
                    {
                        Exception e = ex; while (e.InnerException != null) e = e.InnerException;
                        G.Log("[诊断] 端口 " + port + " : 失败（" + e.Message + "）");
                    }
                }
                G.Log("[诊断] 诊断结束（可用端口首位将作为中继首选）");
            });
        }

        // ================= 测试注入掉线事件（test_mode=1 → WS 注入 → 轮询日志） =================
        private void TestInjectOffline()
        {
            string confPath = Util.GetNotifyConfPath();
            if (confPath == null || !File.Exists(confPath))
            {
                MessageBox.Show("找不到 notify.conf（" + (confPath ?? "null") + "）。\n请先在设置里保存一次配置。", "无法测试");
                return;
            }
            try
            {
                string conf = File.ReadAllText(confPath, Encoding.UTF8);
                if (conf.Contains("test_mode=")) conf = Regex.Replace(conf, @"(?m)^test_mode=.*$", "test_mode=1");
                else conf = conf.TrimEnd() + "\r\ntest_mode=1\r\n";
                File.WriteAllText(confPath, conf, new UTF8Encoding(false));
                G.Log("测试注入：已写入 test_mode=1（本次执行跳过冷却）");
                string logPath = Path.Combine(G.CfgGet("DDBotDir"), "offline_notify.log");
                long before = 0;
                try { if (File.Exists(logPath)) before = File.GetLastWriteTimeUtc(logPath).Ticks; } catch { }
                string saveInject = G.CfgGet("InjectOffline");
                G.CfgSet("InjectOffline", "1");   // 测试按钮必须真正注入（默认配置可能是 0）
                bool ok = Net.SendOfflineEventViaWS();
                G.CfgSet("InjectOffline", saveInject);
                if (!ok)
                {
                    MessageBox.Show("注入失败，请查看日志（DDBOT 是否在跑、WS 地址是否正确）。", "注入测试：未确认执行");
                    Util.WriteNotifyConf();
                    Net.StopOfflineWS();
                    return;
                }
                Task.Run(delegate
                {
                    try
                    {
                        string newline = ""; bool executed = false;
                        DateTime deadline = DateTime.Now.AddSeconds(15);
                        while (DateTime.Now < deadline)
                        {
                            Thread.Sleep(500);
                            if (File.Exists(logPath) && File.GetLastWriteTimeUtc(logPath).Ticks > before)
                            {
                                string[] all = File.ReadAllLines(logPath, Encoding.UTF8);
                                newline = all.Length > 0 ? all[all.Length - 1] : "";
                                executed = true; break;
                            }
                        }
                        if (executed)
                            MessageBox.Show("模板已执行，offline_notify.log 新增：\n\n" + newline + "\n\n（测试行带【测试】前缀；测试不消耗真实冷却）\n\n注意：注入完成后 NapCat 会重连 DDBOT 并触发上线事件——online 模板会把掉线冷却重置为 1s（上线即解锁是模板设计行为）。若真实掉线的冷却还在生效中，本次测试会把它清零。", "注入测试成功");
                        else
                            MessageBox.Show("事件已发出但 15 秒内未见 offline_notify.log 更新。\n\n请检查：DDBOT 是否在跑、WS 地址 " + G.CfgGet("DDBotWsAddr") + " 是否正确、template 目录的 notify.bot.offline.tmpl 是否为 v6.1。", "注入测试：未确认执行");
                    }
                    finally
                    {
                        Util.WriteNotifyConf();
                        Net.StopOfflineWS();
                        G.Log("测试注入：已恢复 notify.conf 并断开注入 WS");
                    }
                });
            }
            catch (Exception ex) { MessageBox.Show("注入测试失败: " + ex.Message, "错误"); }
        }

        // ================= 中继开关 / 托盘 =================
        private bool TestRelayAlive()
        {
            return Net.RelayRunning && Net.RelayListener != null && Net.RelayListener.IsListening;
        }

        private void ToggleRelay()
        {
            if (TestRelayAlive())
            {
                Net.RelayStop();
                G.Log("邮件中继已手动关闭（模板将自动降级到备用通道）");
            }
            else
            {
                if (Net.RelayStart(false)) G.Log("邮件中继已手动开启");
                else G.Log("邮件中继开启失败，详见日志");
            }
            UpdateRelayBtn();
            UpdateComponentStatus();
        }

        private void UpdateRelayBtn()
        {
            if (relayBtn == null) return;
            bool alive = TestRelayAlive();
            relayBtn.Text = alive ? "关闭中继" : "开启中继";
            relayBtn.ForeColor = alive ? Color.Firebrick : Color.Green;
        }

        private void SetTrayText(string t)
        {
            if (tray == null) return;
            try
            {
                if (t.Length > 60) t = t.Substring(0, 60);
                tray.Text = t;
            }
            catch { }
        }

        private void RefreshTrayArea()
        {
            try
            {
                IntPtr shell = FindWindow("Shell_TrayWnd", null);
                if (shell == IntPtr.Zero) return;
                IntPtr trayNotify = FindWindowEx(shell, IntPtr.Zero, "TrayNotifyWnd", null);
                if (trayNotify == IntPtr.Zero) return;
                SendMessage(trayNotify, 0x000F, IntPtr.Zero, IntPtr.Zero);   // WM_PAINT
            }
            catch { }
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                // 用户定版：点 X 询问退出/最小化（ini CloseAction 记住选择后不再问）
                string remembered = G.CfgGet("CloseAction");
                if (remembered == "exit") { e.Cancel = true; SafeExit(); return; }
                if (remembered != "min")
                {
                    string choice = AskExitOrTray();
                    if (choice == null) { e.Cancel = true; return; }   // 取消（X 掉确认框）= 不关
                    if (G.CfgGet("CloseAction") != remembered) Util.SaveCfg();   // 勾选了记住
                    if (choice == "exit") { e.Cancel = true; SafeExit(); return; }
                }
                Hide(); e.Cancel = true; return;   // 最小化到托盘（🔴 必须取消关闭——Hide 只藏窗体，
                                                   // 不 Cancel 则 FormClosing 结束后窗体仍被关闭=程序退出）
            }
            // R83：任何非取消关闭路径（系统关机/任务栏关闭/编程 Close）均必须先释放全部已嵌入窗口
            try { ConsoleDockManager.DetachAll("窗体关闭"); } catch { }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { ConsoleDockManager.DetachAll("窗体已关闭"); } catch { }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            try { ConsoleDockManager.DetachAll("窗体释放"); } catch { }
            base.Dispose(disposing);
        }

        // 退出/最小化确认窗（含「记住当前的选择」）——返回 "exit"/"min"/null(取消)
        private string AskExitOrTray()
        {
            string choice = null;
            using (Form f = new Form())
            {
                f.Text = "退出 DDBOT 管理器";
                f.ClientSize = new Size(380, 158);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false; f.MaximizeBox = false;
                f.Font = new Font("Microsoft YaHei UI", 9f);
                Label l = new Label();
                l.Text = "确定退出 DDBOT 管理器吗？\r\n退出后停止保活与通知（已接入的组件窗口会自动释放回桌面）；最小化到托盘继续运行。";
                l.Location = new Point(16, 14); l.Size = new Size(348, 44);
                f.Controls.Add(l);
                CheckBox mem = new CheckBox();
                mem.Text = "记住这个选择";
                mem.Location = new Point(16, 66); mem.Size = new Size(200, 22);
                f.Controls.Add(mem);
                Button yes = new Button();
                yes.Text = "直接退出"; yes.Size = new Size(116, 32); yes.Location = new Point(40, 104);
                Button min = new Button();
                min.Text = "最小化到托盘"; min.Size = new Size(140, 32); min.Location = new Point(184, 104);
                min.BackColor = Accent; min.ForeColor = Color.White;
                yes.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "exit"); } choice = "exit"; f.Close(); };
                min.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "min"); } choice = "min"; f.Close(); };
                FormClosed += (s, ev) => { if (choice == null) choice = null; };
                f.Controls.Add(yes); f.Controls.Add(min);
                G.StyleDarkDialog(f);
                f.ShowDialog(this);
            }
            return choice;
        }

        // ================= 状态行 =================
        private void UpdateComponentStatus()
        {
            MonitorSnap s;
            lock (snapLock) { s = snap; }
            StringBuilder t = new StringBuilder();
            t.AppendLine(s.DdText);
            t.AppendLine(s.NapText);
            t.AppendLine(s.DdsText);
            bool alive = TestRelayAlive();
            t.AppendLine(alive ? ("● 邮件中继运行中 (" + G.CfgGet("RelayPort") + ") · 已发 " + G.Sent + " 封") : "○ 邮件中继已关闭");
            TimeSpan ts = DateTime.Now - G.LastRestartTime;
            t.AppendLine(string.Format("自动守护已拉起 {0} 次 · 上次 {1}天{2}时{3}分前", G.StartCount, ts.Days, ts.Hours, ts.Minutes));
            t.AppendLine("刷新时间：" + DateTime.Now.ToString("HH:mm:ss"));
            statusLabel.Text = t.ToString();
            // Beta：标题栏状态点/文字随组件状态更新（审计缺口 D1——原来永远显示"未运行"）
            if (stateDot != null && stateText != null)
            {
                bool running = s.DdRunning && s.NapRunning;
                stateDot.BackColor = running ? Color.FromArgb(40, 200, 120) : Color.FromArgb(120, 130, 145);
                stateText.Text = ComponentStateText(s);
                stateText.ForeColor = running ? Color.FromArgb(40, 200, 120) : FgDim;
            }
        }

        internal static string ComponentStateText(MonitorSnap s)
        {
            if (!s.Ready) return "检测组件状态…";
            if (s.DdRunning && s.NapRunning) return "DDBOT / NapCat 进程运行中";
            return s.DdRunning || s.NapRunning ? "部分组件进程未运行" : "组件未运行";
        }

        private void UpdateServerStatsNow()
        {
            // 监控线程 5s 一拍，这里只触发一次立即刷新（异步）
            Task.Run(delegate
            {
                try
                {
                    MonitorSnap s = new MonitorSnap();
                    StringBuilder sb = new StringBuilder();
                    foreach (ManagementObject o in new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor").Get())
                    {
                        object lp = o["LoadPercentage"];
                        if (lp != null) { sb.AppendLine("CPU: " + lp + "%"); break; }
                    }
                    lock (snapLock)
                    {
                        s.ServerText = sb + snap.ServerText.Substring(snap.ServerText.IndexOf("内存", StringComparison.Ordinal) >= 0 ? snap.ServerText.IndexOf("内存", StringComparison.Ordinal) : 0);
                        MonitorSnap merged = new MonitorSnap
                        {
                            DdText = snap.DdText, DdRunning = snap.DdRunning, DdPid = snap.DdPid,
                            NapText = snap.NapText, NapRunning = snap.NapRunning,
                            DdsText = snap.DdsText, DdsRunning = snap.DdsRunning,
                            ServerText = sb.ToString() + (snap.ServerText.Contains("内存") ? snap.ServerText.Substring(snap.ServerText.IndexOf("内存")) : snap.ServerText)
                        };
                        snap = merged;
                    }
                }
                catch { }
            });
        }

        private void ResolveAllPathsSilent()
        {
            try { Util.ResolveAllPaths(); }
            catch (Exception ex) { G.Log("路径检测异常: " + ex.Message); }
            // 🔴 R01：这里只记日志，绝不弹框。
            //    首次使用的引导统一由 Onboarding.MaybeStart 负责，且只有用户在"是否第一次使用"
            //    明确选"否"之后才允许提示手动配置；选是 / 点 X / 恢复教程 / Onboarded=1 都不得弹。
            //    邮件通知是可选能力（R01 明确"SMTP仍可选"），不参与"配置是否完整"的判断。
            if (string.IsNullOrEmpty(G.CfgGet("DDBotDir")) || string.IsNullOrEmpty(G.CfgGet("NapCatDir")))
                G.Log("检测到组件路径未配置：可在『设置...』手动指定，或走新手教程自动检测");
        }
    }
}
