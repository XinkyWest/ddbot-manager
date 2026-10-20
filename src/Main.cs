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
        [STAThread]
        static void Main()
        {
            bool createdNew;
            // 🔴 单实例用命名 Mutex；Global 被拒的环境回退 Local（审查 LOW）
            Mutex m = null;
            try { m = new Mutex(true, "Global\\DDBOTManagerBeta_SingleInstance", out createdNew); }
            catch
            {
                try { m = new Mutex(true, "Local\\DDBOTManagerBeta_SingleInstance", out createdNew); }
                catch (Exception ex) { MessageBox.Show("单实例互斥创建失败: " + ex.Message, "错误"); return; }
            }
            if (!createdNew)
            {
                try { if (!m.WaitOne(500, false)) { MessageBox.Show("DDBOT 管理器已在运行。", "提示"); return; } createdNew = true; }
                catch (AbandonedMutexException) { }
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
            try { Application.Run(new MainForm()); }
            finally { if (createdNew) { try { m.ReleaseMutex(); } catch { } } }
        }
    }

    public class MonitorSnap
    {
        public bool Ready;   // 监控线程首拍落地前为 false——botTimer 不动作，防虚假崩溃邮件/误拉起
        public string DdText = "[..] DDBOT 检测中"; public bool DdRunning; public int DdPid;
        public string NapText = "[..] NapCat 检测中"; public bool NapRunning;
        public string DdsText = "[..] DD_Screen 检测中"; public bool DdsRunning;
        public string ServerText = "";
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
        private static readonly string[] AvatarChoices = { "04-normal", "04-night", "06-normal", "06-night" };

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
            titleAvatar.Image = next; titleAvatar.Tag = choice;
            if (old != null) old.Dispose();
            foreach (ToolStripMenuItem item in avatarMenu.Items) item.Checked = (string)item.Tag == choice;
            return true;
        }

        private void BuildAvatar()
        {
            titleAvatar = new PictureBox { Name = "TitleAvatar", Location = new Point(8, 3), Size = new Size(42, 42),
                BackColor = NavBack, SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand, AccessibleName = "当前形象，点击更换" };
            avatarMenu = new ContextMenuStrip();
            string[] labels = { "04 白发 · 正常", "04 白发 · 睡眠", "06 红发 · 正常", "06 红发 · 睡眠" };
            for (int i = 0; i < AvatarChoices.Length; i++)
            {
                string choice = AvatarChoices[i];
                ToolStripMenuItem item = new ToolStripMenuItem(labels[i]) { Tag = choice };
                item.Click += delegate { if (!ApplyAvatar(choice, true)) MessageBox.Show("形象未更换：请检查配置是否可写，或重新获取完整的 Beta 程序。", "更换形象失败"); };
                avatarMenu.Items.Add(item);
            }
            Button change = new Button { Name = "ChangeAvatar", Text = "更换形象 ▾", Location = new Point(400, 8), Size = new Size(110, 30),
                FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, ContextMenuStrip = avatarMenu, AccessibleName = "更换形象" };
            change.FlatAppearance.BorderSize = 0;
            change.Click += delegate { avatarMenu.Show(change, new Point(0, change.Height)); };
            titleAvatar.Click += delegate { avatarMenu.Show(titleAvatar, new Point(0, titleAvatar.Height)); };
            titleBar.Controls.Add(titleAvatar); titleBar.Controls.Add(change);
            ApplyAvatar(G.CfgGet("AvatarStyle"), false);
            Disposed += delegate
            {
                if (titleAvatar.Image != null) { titleAvatar.Image.Dispose(); titleAvatar.Image = null; }
                avatarMenu.Dispose();
            };
        }
        private const int LogCapacity = 2000;   // 文本框保留的最大行数（超过走全量重建）

        [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public MainForm() : this(false) { }

        // Isolated UI fixtures use the real controls without relay, timers, or component launches.
        internal MainForm(bool uiOnly)
        {
            if (uiOnly) { BuildUi(); return; }
            Util.Init();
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
            MainForm.NapCatWasRunning = Util.GetNapCatLauncherCmds().Count > 0;
            try { if (G.CfgGet("QrPngPath") != null && File.Exists(G.CfgGet("QrPngPath"))) G.LastQrMtime = File.GetLastWriteTime(G.CfgGet("QrPngPath")); } catch { }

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
        }

        // ================= Beta UI：ALAS 式一体深色窗（无边框 + 自绘标题栏 + 侧边导航 + 卡片） =================
        private Panel navPanel, homePanel, cfgPanel, titleBar;
        private Label stateDot = null, stateText = null;
        private ConfigForm cfgForm = null;
        private readonly List<Button> navBtns = new List<Button>();
        private static readonly string[] NavItems = { "主页", "组件路径", "邮件凭据", "备用通道", "机器人订阅", "版本更新" };
        private static readonly string[] NavPages = { "", "组件路径", "邮件凭据", "备用通道与模板", "机器人订阅", "版本更新" };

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
            Text = "DDBOT 管理器 Beta";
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
            stateDot.Location = new Point(230, 20);
            stateDot.BackColor = Color.FromArgb(120, 130, 145);
            titleBar.Controls.Add(stateDot);
            stateText = new Label();
            stateText.Text = "检测组件状态…";
            stateText.Font = new Font("Microsoft YaHei UI", 9);
            stateText.ForeColor = FgDim;
            stateText.BackColor = NavBack;
            stateText.AutoSize = false;
            stateText.Size = new Size(148, 22);
            stateText.Location = new Point(246, 16);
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
            exitTut.Location = new Point(0, navPanel.Height - 88);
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
                if (MessageBox.Show("确定退出？中继和保活都会停止！", "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) SafeExit();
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

            // 卡片 1：组件状态
            Panel c1 = MakeCard(homePanel, 16, 14, 376, 200, "组件状态");
            c1.Name = "ComponentCard";
            statusLabel = new Label();
            statusLabel.Location = new Point(18, 60); statusLabel.Size = new Size(340, 128);
            statusLabel.Font = new Font("Microsoft YaHei UI", 9.75f);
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
            c3.Controls.Add(tailBtn);
            Button testInject = new Button();
            testInject.Text = "测试注入";
            testInject.Font = new Font("Microsoft YaHei UI", 9);
            testInject.Size = new Size(96, 26);
            testInject.Location = new Point(646, 264);
            testInject.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            testInject.FlatStyle = FlatStyle.Flat; testInject.FlatAppearance.BorderSize = 1; testInject.FlatAppearance.BorderColor = Line;
            testInject.BackColor = Card; testInject.ForeColor = Fg;
            testInject.Click += delegate { TestInjectOffline(); };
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
            cfgForm.EmbedMode();   // Beta：隐藏 tabs 头 + 深色化
            // 🔴 主题修正：SetWindowTheme 需要句柄存在——强制先建关键控件句柄再应用，
            // 否则"Shown 后再应用一轮"也依赖时序（实测主页日志滚动条仍白）
            try { var _ = logBox.Handle; } catch { }
            G.ApplyDarkThemeRecursive(this);   // 全窗暗色系统绘制（滚动条/数字箭头）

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
            parent.Controls.Add(p);
            Label t = new Label();
            t.Text = title;
            t.Font = new Font("Microsoft YaHei UI", 10.5f);   // ALAS 卡片标题 normal 字重
            t.ForeColor = Fg;
            t.BackColor = Card;
            t.Location = new Point(16, 14); t.Size = new Size(w - 32, 26);
            t.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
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
            homePanel.Controls.Add(b);
            return b;
        }

        // 无边框窗边缘拉伸：WM_NCHITTEST 把窗缘 8px 判成对应 HT* 
        protected override void WndProc(ref Message m)
        {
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
            for (int i = 1; i < NavPages.Length; i++)
                if (NavPages[i] == pageTitle) { NavSelect(i); return; }
            NavSelect(1);
        }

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
            homePanel.Visible = home;
            cfgPanel.Visible = !home;
            if (!home)
            {
                try { cfgForm.SelectTab(NavPages[i]); } catch { }
            }
        }

        private void BuildTray()
        {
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
            tray.Icon = SystemIcons.Application;
            tray.Text = "DDBOT 管理器";
            tray.ContextMenu = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowStatusWindow(); };
        }

        private void ShowStatusWindow()
        {
            Show(); WindowState = FormWindowState.Normal; Activate();
        }

        private void SafeExit()
        {
            Net.RelayStop();
            Net.StopOfflineWS();
            try { tray.Visible = false; tray.Dispose(); } catch { }
            RefreshTrayArea();
            Application.Exit();
        }

        // ================= 日志渲染（增量追加 + 视口保持，bug 47 全套修复） =================
        private long lastLogVersion = -1;

        private void RenderLog()
        {
            long version;
            string[] arr = G.DrainLog(out version);
            if (arr.Length == 0 && logShown == 0) return;
            if (version == lastLogVersion) return;
            lastLogVersion = version;
            bool atBottom;
            int first = 0;
            const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6, EM_GETLINECOUNT = 0x00BA, WM_SETREDRAW = 0x000B;
            int lineH = (int)Math.Ceiling(logBox.Font.GetHeight()) + 1;
            int visLines = Math.Max(1, logBox.ClientSize.Height / lineH);
            if (logShown > 0 && logShown < arr.Length && arr.Length - logShown < 200)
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
                // deleted 用逻辑条目数（上一帧内容 = logShown 条）：物理行与逻辑行在折行下不相等，
                // 旧写法 oldPhys-arr.Length 会把"折行多出来的物理行"误当裁剪位移 → 视口锚定偏高
                int deleted = Math.Max(0, logShown - arr.Length);
                int target = Math.Max(0, first - deleted);
                SendMessage(logBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                logBox.Lines = arr;
                SendMessage(logBox.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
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
                                s.DdText = "[OK] DDBOT (PID " + p1[0].Id + ")";
                            }
                            else { s.DdRunning = false; s.DdPid = 0; s.DdText = "[..] DDBOT 未运行"; }
                        }
                        catch { s.DdRunning = false; s.DdText = "[..] DDBOT 未运行"; }
                        // 版本并到状态行（用户 2026-10-10 需求）：DDBOT=Go 构建时间·变体；NapCat=Core Version
                        string ddVer = G.DDBotVersionText;
                        s.DdText = ddVer.Length > 0 ? s.DdText + " " + ddVer : s.DdText;
                        try
                        {
                            var cmds = Util.GetNapCatLauncherCmds();
                            if (cmds.Count > 0) { s.NapRunning = true; s.NapText = "[OK] NapCat (窗口 PID " + cmds[0].Id + ")"; }
                            else { s.NapRunning = false; s.NapText = "[--] NapCat 未运行"; }
                        }
                        catch { s.NapRunning = false; s.NapText = "[--] NapCat 未运行"; }
                        string napVer = G.NapCatVersionText;
                        s.NapText = napVer.Length > 0 ? s.NapText + " v" + napVer : s.NapText;
                        try
                        {
                            Process[] p3 = Process.GetProcessesByName("DD_Screen");
                            if (p3.Length > 0) { s.DdsRunning = true; s.DdsText = "[OK] DD_Screen (PID " + p3[0].Id + ")"; }
                            else { s.DdsRunning = false; s.DdsText = "[..] DD_Screen 未运行"; }
                        }
                        catch { s.DdsRunning = false; s.DdsText = "[..] DD_Screen 未运行"; }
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
                        if (df.Stage == "code")
                        {
                            G.Ui(delegate {
                                try { Clipboard.SetText(df.UserCode); } catch { }
                                try { if (df.VerifyUri.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) Process.Start(df.VerifyUri); else G.Log("授权页地址异常（非 github.com），已拒绝打开: " + df.VerifyUri); } catch { }
                                G.Log("GitHub 登录：等待浏览器授权（用户码 " + df.UserCode + "）");
                                MessageBox.Show("浏览器已打开 GitHub 授权页（github.com/login/device）。\n\n在页面输入用户码并点 Authorize：\n\n    " + df.UserCode + "\n\n（用户码已复制到剪贴板；授权成功后 Token 会自动填入并保存）", "浏览器登录 GitHub", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            });
                        }
                        else if (df.Stage == "done")
                        {
                            ConfigForm.SetTokenAndSave(df.Token);
                            G.Log("GitHub Token 已通过浏览器登录获取（已写入 ini，输入框已同步）");
                            G.Ui(delegate { MessageBox.Show("Token 已获取并保存生效（无需再点『保存并同步』）。", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information); });
                        }
                        else
                        {
                            G.Log("GitHub 登录失败: " + df.Msg);
                            if (df.Stage == "badclient")
                            {
                                G.Ui(delegate {
                                    string nc = ConfigForm.ShowClientIdDialog(df.Msg + "请核对 Client ID 是否完整，应用设置页是否已勾选 Enable Device Flow。");
                                    if (nc != null) Net.StartDeviceFlow(nc);
                                });
                            }
                            else G.Ui(delegate { MessageBox.Show(df.Msg, "登录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); });
                        }
                    }
                }
            }
            catch { }
        }

        // ================= 保活定时器（对应 PS botTimer） =================
        private Dictionary<string, bool> warned = new Dictionary<string, bool>();
        // 登录二维码弹窗单例（NapCat 登录码 / DDBOT 微博码；QrPopup 内部轮询文件：变化即刷新、
        // 被程序清理即判定扫码成功并自动关闭、X 可手动关）
        internal QrPopup napQrPop = null, ddbQrPop = null;   // internal：教程 N_Qr 成功时关闭登录码窗口
        private DateTime? LastWeiboQrMtime = null, NapQrPopMtime = null;   // NapQrPopMtime=已弹过窗的码（首次出现/变化/管理器中途启动三场景都弹一次）
        private DateTime? DDBotQrPopMtime = null;   // DDBOT qrcode.png（QQ/B站共用）已弹过窗的码

        /// 二维码弹窗抑制开关：教程引导窗/认主框显示期间置 true。        /// 两者都是 TopMost，叠加后上层窗口会把鼠标点击全部吃掉（实测"按钮点不动"）。
        internal bool QrPopSuppressed = false;

        private Button btnExitTutorial = null;   // 左侧「退出教程」，仅教程进行中可见

        /// 教程开始/结束时切换「退出教程」按钮可见性
        internal void SetTutorialExitVisible(bool visible)
        {
            try { if (btnExitTutorial != null && !btnExitTutorial.IsDisposed) btnExitTutorial.Visible = visible; } catch { }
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

        /// 允许二维码窗重新弹出（清掉"已弹过的码"记录）。
        /// 不清的话，被教程弹窗压住的码要等组件下次重出码（最长约 120s）才会再出现。
        internal void AllowQrRepopup() { NapQrPopMtime = null; DDBotQrPopMtime = null; }

        // 弹出（或聚焦已存在的）登录二维码窗口；检测在 UI 定时器线程，直接操作控件
        private void ShowLoginQrPopup(ref QrPopup slot, string title, string file, string tip)
        {
            try
            {
                if (QrPopSuppressed) return;   // 教程弹窗显示期间不弹码窗，避免 TopMost 叠加吞点击
                if (title.StartsWith("DDBOT -", StringComparison.Ordinal))
                    slot = SubsPage.CreatePlatformQr(Path.GetFileName(file).Equals("weibo_debug.png", StringComparison.OrdinalIgnoreCase) ? "weibo" : "bilibili", file, SubsPage.RefreshAll);
                else if (slot == null || slot.IsDisposed) slot = new QrPopup(title, file, tip, true);
                if (!slot.Visible) slot.Show();
                else slot.Activate();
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
                // ---- DDBOT 保活（安装进行中整段跳过；Hold=更新后等待手动启动） ----
                bool dirOk = !string.IsNullOrEmpty(G.CfgGet("DDBotDir")) && Directory.Exists(G.CfgGet("DDBotDir")) && !string.IsNullOrEmpty(G.DDBotExe);
                if (!G.InstallInProgress)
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
                // ---- DD_Screen 保活（自动拉起可配置，默认关） ----
                string dsDir = G.CfgGet("DDScrDir");
                if (!s.DdsRunning && !string.IsNullOrEmpty(dsDir) && Directory.Exists(dsDir))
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
                // ---- NapCat 监控（进程消失=崩溃通知；人工重启期间静默） ----
                bool muted = G.NapCatMuteUntil != null && DateTime.Now < G.NapCatMuteUntil.Value;
                bool napRunning = s.NapRunning;
                if (NapCatWasRunning && !napRunning)
                {
                    if (muted) G.Log("NapCat 进程已消失（人工重启中，静默）");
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
                string qr = G.CfgGet("QrPngPath");
                if (napRunning && !string.IsNullOrEmpty(qr) && File.Exists(qr))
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
                    bool fresh = napStart != DateTime.MinValue && mt >= napStart.AddSeconds(-2);
                    if (fresh && !NapCatApi.OnlineAny() && (NapQrPopMtime == null || mt > NapQrPopMtime.Value))
                    {
                        ShowLoginQrPopup(ref napQrPop, "NapCat 登录扫码",
                            qr, "手机 QQ 扫码后，请勾选「默认登录」再点授权——之后的快速登录才免确认。");
                        // 必须"弹成功后再记 mtime"：被教程弹窗抑制时这里不会弹，
                        // 提前记会让抑制解除后再也不弹，只能等 NapCat 下次重出码（约 120s）
                        if (napQrPop != null && !napQrPop.IsDisposed && napQrPop.Visible) NapQrPopMtime = mt;
                    }
                    // 直查优先（扫码瞬间 qrLoginAccepted 即为 true，比日志更早），日志兜底
                    if (napQrPop != null && !napQrPop.IsDisposed && napQrPop.Visible && NapCatApi.ScannedAny())
                    {
                        G.Log("已确认 QQ 登录（" + (NapCatApi.Available ? "NapCat 直查 phase=" + NapCatApi.Phase : "DDBOT 日志 Bot online") + "）——关闭二维码窗口");
                        napQrPop.NotifySuccess();
                        NapQrPopMtime = null;
                    }
                    if (G.LastQrMtime != null && mt > G.LastQrMtime.Value)
                    {
                        if (muted) G.Log("检测到二维码变化（人工重启中，静默）");
                        else
                        {
                            G.Log("检测到二维码变化（需扫码登录）");
                            QrScanNotify();
                            // 顺序不能换：先抢占 WS 发 bot_offline，再自动重启（反了会死锁）
                            Net.SendOfflineEventViaWS();
                            NapCatQrRecover();
                        }
                    }
                    G.LastQrMtime = mt;
                }
                else if (!napRunning) NapQrPopMtime = null;   // NapCat 重启后新码必然 mtime 更新，重置防漏弹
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
                        if (File.Exists(dqr))
                        {
                            DateTime dmt = File.GetLastWriteTime(dqr);
                            if (dmt >= dStart.AddSeconds(-2) && (DDBotQrPopMtime == null || dmt > DDBotQrPopMtime.Value))
                            {
                                DDBotQrPopMtime = dmt;
                                ShowLoginQrPopup(ref ddbQrPop, "DDBOT - B 站扫码登录",
                                    dqr, "请用手机 B 站 App 扫描下方二维码登录（为防风险，请使用小号）。");
                            }
                        }
                        else DDBotQrPopMtime = null;
                        // ② 微博登录码
                        string wqr = Path.Combine(ddDir, "weibo_debug.png");
                        if (File.Exists(wqr))
                        {
                            DateTime wmt = File.GetLastWriteTime(wqr);
                            if (wmt >= dStart.AddSeconds(-2) && (LastWeiboQrMtime == null || wmt > LastWeiboQrMtime.Value))
                            {
                                LastWeiboQrMtime = wmt;
                                G.Log("检测到微博登录二维码（DDBOT 生成）");
                                ShowLoginQrPopup(ref ddbQrPop, "DDBOT - 微博扫码登录",
                                    wqr, "请用手机微博 App 扫描下方二维码登录（为防风险，请使用小号）。");
                            }
                        }
                        else LastWeiboQrMtime = null;
                    }
                }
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

        // 登录变更先停止本安装目录的进程，防止旧进程把 Cookie 写回；后台执行不阻塞扫码窗。
        internal bool RestartDDBotForLogin(Func<bool> prepare, Action<bool> completed, bool startIfStopped = true)
        {
            string configuredDir = G.CfgGet("DDBotDir");
            if (string.IsNullOrEmpty(configuredDir) || !Directory.Exists(configuredDir) || !BotConfig.Exists())
            { MessageBox.Show("请先设置有效的 DDBOT 目录和 application.yaml。", "操作未执行"); return false; }
            string expectedDir = Path.GetFullPath(configuredDir);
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
                    if (!G.SuppressProcessLaunch)
                    {
                        foreach (Process process in Process.GetProcesses())
                        using (process)
                        {
                            if (!process.ProcessName.StartsWith("DDBOT", StringComparison.OrdinalIgnoreCase)) continue;
                            string exe;
                            try { exe = process.MainModule.FileName; }
                            catch { throw new IOException("无法确认 DDBOT 进程所属目录，请关闭对应实例后重试"); }
                            if (!string.Equals(Path.GetDirectoryName(exe), dir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) continue;
                            wasRunning = true; process.Kill();
                            if (!process.WaitForExit(5000)) throw new IOException("DDBOT 尚未退出，请稍后重试");
                        }
                    }
                    if (!string.Equals(Path.GetFullPath(G.CfgGet("DDBotDir")), dir, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("DDBOT 目录已改变，未修改登录配置");
                    ok = prepare();
                    if (wasRunning || (ok && startIfStopped))
                    {
                        if (!StartDDBot()) ok = false;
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

        public void RestartDDBotSafe()
        {
            if (Interlocked.CompareExchange(ref DDBotRestartBusy, 1, 0) == 1) { G.Log("DDBOT 重启进行中，忽略本次点击"); return; }
            try
            {
                // 手动重启 = 显式恢复保活接管（解除"等待手动启动"挂起）
                G.DDBotHold = false;
                G.Log("DDBOT 重启中...");
                Util.KillProcessesByName(G.DDBotExeName);
                // exe 名可能刚变过（装完新版），按目录全部 DDBOT* 再清一次
                string dir = G.CfgGet("DDBotDir");
                if (!string.IsNullOrEmpty(dir)) Util.KillDDBotNames(dir);
                Task.Run(delegate
                {
                    try
                    {
                        Thread.Sleep(2000);
                        StartDDBot();
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("DDBOT 重启异常: " + ex.Message); }
                    finally { Interlocked.Exchange(ref DDBotRestartBusy, 0); }
                });
            }
            catch { Interlocked.Exchange(ref DDBotRestartBusy, 0); throw; }
        }

        public void RestartNapCatSafe()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) { G.Log("NapCat 目录未配置，请先在设置中指定"); return; }
            if (Interlocked.CompareExchange(ref NapCatRestartBusy, 1, 0) == 1) { G.Log("NapCat 重启进行中，忽略本次点击"); return; }
            try
            {
                // 人工重启期间静默（进程消失与二维码刷新是预期行为）
                G.NapCatMuteUntil = DateTime.Now.AddSeconds(240);
                G.Log("NapCat 重启中...");
                Net.StopOfflineWS();
                foreach (Process c in Util.GetNapCatLauncherCmds())
                {
                    try { Util.StopConsoleWindow(c); } catch { }
                    try { c.Kill(); } catch { }
                }
                Task.Run(delegate
                {
                    try
                    {
                        Thread.Sleep(3000);
                        // 清孤儿 boot 进程：cmd 窗口被用户手关后 NapCatWinBootMain 可能残留，
                        // 新实例会连已死管道报 connect ENOENT（用户实测）——QQ 不杀（用户可能聊天用）
                        foreach (Process p in Process.GetProcessesByName("NapCatWinBootMain"))
                        {
                            try { G.Log("  清理残留 NapCat 进程 PID " + p.Id); p.Kill(); } catch { }
                        }
                        Thread.Sleep(1000);
                        StartNapCatChecked(dir, "NapCat 重启");
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("NapCat 重启异常: " + ex.Message); }
                    finally { Interlocked.Exchange(ref NapCatRestartBusy, 0); }
                });
            }
            catch { Interlocked.Exchange(ref NapCatRestartBusy, 0); throw; }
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
                if (bat == launcher && napQQ.Length > 0) args = napQQ;   // 直接调 launcher 才传参；quickLogin.bat 已固化
            }
            else
            {
                bat = Util.ResolveNapCatBat(dir, false);
                if (bat == null) { G.Log(prefix + "失败：目录下找不到启动脚本"); return false; }
                // napcat.bat 支持 positional QQ 参数（不识别时忽略，无害）——与 launcher 传参语义一致
                if (napQQ.Length > 0) args = napQQ;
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
                string dirName = Path.GetFileName(dir);
                try
                {
                    foreach (ManagementObject o in new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'").Get())
                    {
                        string cl = o["CommandLine"] as string;
                        if (cl != null && (cl.IndexOf("DD_Screen", StringComparison.OrdinalIgnoreCase) >= 0 || cl.IndexOf(dirName, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                        }
                    }
                }
                catch { }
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

        public void RestartDDScreenSafe()
        {
            string dir = G.CfgGet("DDScrDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { G.Log("DD_Screen 目录未配置，跳过"); return; }
            if (Interlocked.CompareExchange(ref DDScrRestartBusy, 1, 0) == 1) { G.Log("DD_Screen 重启进行中，忽略本次点击"); return; }
            // WMI 查询 + 清理 + 验证全在后台（UI 线程禁长活，同 DDBOT/NapCat 重启）
            Task.Run(delegate
            {
                try
                {
                    G.Log("重启 DD_Screen：清理残留窗口...");
                    string dirName = Path.GetFileName(dir);
                    try
                    {
                        foreach (ManagementObject o in new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'").Get())
                        {
                            string cl = o["CommandLine"] as string;
                            if (cl != null && (cl.IndexOf("DD_Screen", StringComparison.OrdinalIgnoreCase) >= 0 || cl.IndexOf(dirName, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                            }
                        }
                    }
                    catch { }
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
        }

        public void RestartAllSafe()
        {
            G.Log("=== 一键重启开始 ===");
            RestartDDBotSafe();
            RestartDDScreenSafe();
            RestartNapCatSafe();
            RefreshTrayArea();
            G.Log("=== 已提交各组件重启，请查看各组件启动结果 ===");
        }

        // ================= NapCat 自动恢复（退避 10/30/60/120s，上限可配） =================
        private void NapCatAutoRecover()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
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
            Net.StopOfflineWS();
            string d = dir;
            Task.Run(delegate
            {
                try
                {
                    Thread.Sleep(10000);
                    G.Log("  自动恢复：关闭残留窗口...");
                    foreach (Process c in Util.GetNapCatLauncherCmds()) { try { c.Kill(); } catch { } }
                    foreach (Process p in Process.GetProcessesByName("NapCatWinBootMain")) { try { p.Kill(); } catch { } }   // 清孤儿 boot 进程（连已死管道会 ENOENT）
                    Thread.Sleep(2000);
                    // 统一入口：QQ 前置检测 + quickLogin.bat（固化 QQ 号）+ 启动验证
                    if (!StartNapCatChecked(d, "NapCat 自动恢复")) G.NapCatRecoverFail++;
                }
                catch (Exception ex) { G.Log("  自动恢复异常: " + ex.Message); G.NapCatRecoverFail++; }
            });
        }

        // ================= NapCat 扫码恢复（QR 触发：180s 冷却防扫码期反复重启） =================
        private void NapCatQrRecover()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            if (G.CfgGet("NapCatAutoRestart") != "1") return;
            DateTime now = DateTime.Now;
            // 二维码在重启过程中会连续变化多次，这里留足冷却，避免反复重启
            if (G.NapCatQrRecoverAt != null && now < G.NapCatQrRecoverAt.Value) return;
            G.NapCatQrRecoverAt = now.AddSeconds(180);
            G.Log("检测到需扫码，自动重启 NapCat 以弹出登录窗口...");
            Net.StopOfflineWS();   // 重启前先放开 WS，否则 NapCat 起来后连不上 DDBOT
            G.NapCatMuteUntil = now.AddSeconds(180);   // 静默期覆盖整个重启过程
            Task.Run(delegate
            {
                try
                {
                    foreach (Process c in Util.GetNapCatLauncherCmds())
                    {
                        G.Log("  关闭旧启动窗口 PID " + c.Id + "...");
                        try { c.Kill(); } catch { }
                    }
                    Thread.Sleep(4000);
                    // 扫码恢复不带 QQ 号（quickLogin.bat 固化了自动登录 QQ 号，会跳过扫码）——直调官方 launcher 弹二维码
                    string bat = Util.ResolveNapCatBat(dir, false);
                    if (bat == null) { G.Log("  自动重启失败：目录下找不到启动脚本"); return; }
                    G.Log("  重新启动 " + Path.GetFileName(bat) + "，请在弹出的 QQ 窗口扫码");
                    Util.StartBat(bat, "", dir, Util.GetNapCatWindowTitle());
                }
                catch (Exception ex) { G.Log("  自动重启异常: " + ex.Message); }
            });
        }

        // ================= 通知发送 =================
        private void NapCatCrashNotify()
        {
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

        private void QrScanNotify()
        {
            DateTime now = DateTime.Now;
            int cool = 30; int.TryParse(G.CfgGet("QrNotifyCoolMin"), out cool); if (cool <= 0) cool = 30;
            if (G.LastQrNotifyAt != null && (now - G.LastQrNotifyAt.Value).TotalMinutes < cool)
            {
                G.Log("扫码通知冷却中(" + cool + "分钟)，跳过");
                return;
            }
            G.LastQrNotifyAt = now;
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            Net.SendNotifyAsync("【掉线·需扫码】DDBOT 掉线通知",
                "来源：DDBOT 管理器监控\n时间：" + ts + "\n现象：NapCat 弹出了新的登录二维码（QQ 需要重新扫码）\n建议：请用手机 QQ 扫描完成登录；成功后可在管理器里点『重启 NapCat』以外的按钮无需操作");
        }

        // ================= 测试邮件 / SMTP 诊断（后台线程） =================
        private void TestMailAsync()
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
            base.OnFormClosing(e);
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
                f.Font = new Font("Microsoft Sans Serif", 9.5f);
                Label l = new Label();
                l.Text = "是否退出 DDBOT 管理器？\r\n退出会停止邮件中继与保活；最小化到托盘则后台继续运行。";
                l.Location = new Point(16, 14); l.Size = new Size(352, 44);
                f.Controls.Add(l);
                CheckBox mem = new CheckBox();
                mem.Text = "记住当前的选择";
                mem.Location = new Point(16, 66); mem.Size = new Size(200, 22);
                f.Controls.Add(mem);
                Button yes = new Button();
                yes.Text = "是"; yes.Size = new Size(110, 32); yes.Location = new Point(40, 104);
                Button min = new Button();
                min.Text = "最小化到托盘"; min.Size = new Size(140, 32); min.Location = new Point(190, 104);
                yes.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "exit"); } choice = "exit"; f.Close(); };
                min.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "min"); } choice = "min"; f.Close(); };
                FormClosed += (s, ev) => { if (choice == null) choice = null; };
                f.Controls.Add(yes); f.Controls.Add(min);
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
            t.AppendLine("[中继] " + (alive ? ("OK " + G.CfgGet("RelayPort") + " 已发" + G.Sent + "封") : "X 已关闭"));
            TimeSpan ts = DateTime.Now - G.LastRestartTime;
            t.AppendLine(string.Format("拉起: {0}次  距上次: {1}天{2}时{3}分", G.StartCount, ts.Days, ts.Hours, ts.Minutes));
            t.AppendLine("更新: " + DateTime.Now.ToString("HH:mm:ss"));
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
            // 配置不完整提示
            bool incomplete = string.IsNullOrEmpty(G.CfgGet("DDBotDir")) || string.IsNullOrEmpty(G.CfgGet("MailFrom")) ||
                string.IsNullOrEmpty(G.CfgGet("SmtpUser")) || string.IsNullOrEmpty(G.CfgGet("SmtpPass")) || string.IsNullOrEmpty(G.CfgGet("NotifyTo"));
            if (incomplete)
            {
                G.Log("检测到配置不完整（路径或邮件凭据缺失），请在『设置...』中完成配置");
                if (MessageBox.Show("首次使用需要完成配置：\n\n· DDBOT / NapCat 路径（可自动检测或手动指定）\n· 邮箱 SMTP 凭据与收件人\n\n现在打开设置面板吗？",
                    "需要初始配置", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    ConfigForm.ShowConfig();
            }
        }
    }
}
