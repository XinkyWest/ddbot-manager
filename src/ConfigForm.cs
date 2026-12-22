// ConfigForm.cs - 设置面板（四页签：组件路径 / 邮件凭据 / 备用通道与模板 / 版本更新）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DDBOTManager
{
    public class ConfigForm : Form
    {
        public static ConfigForm Instance = null;
        public static string BestMirror = null;   // 自动选择缓存；null=尚未测速（与 PS $script:BestMirror=$null 语义一致）
        public static Dictionary<string, int> MirrorLatency = new Dictionary<string, int>();

        internal TabControl tabs;
        private Dictionary<string, TextBox> fields = new Dictionary<string, TextBox>();
        private Dictionary<string, G.DarkToggleSwitch> toggles = new Dictionary<string, G.DarkToggleSwitch>();
        private Dictionary<string, bool> toggleDefaultTrue = new Dictionary<string, bool>();
        private NumericUpDown recoverMaxNud;
        private TextBox napPwdBox;
        private Label napPwdStatusLbl;
        private Button napPwdClearBtn;
        private bool napPwdCleared = false;
        internal Dictionary<string, Control> ctrls = new Dictionary<string, Control>();   // 教程遮罩挖洞用的目标控件（按钮/下拉）
        private BubbleTip overlayTip = null;
        private Control[] overlayHoles = null;
        private string lastBubbleTip = "";
        private TextBox upHomeDir;
        private ComboBox mirrorCombo;
        private Panel verScrollCover;                  // 系统滚动条遮盖层（verLabel 右缘白条）
        private DlPanel dlPanel;                        // 下载进度面板（教程可见进度，多任务翻页）
        private int dlContentTop;
        private bool dlLayoutBusy;
        private Panel[] tabEdgeCovers;                 // TabControl 3D 边框四边遮盖条（系统浅色线）
        private TextBox verLabel;
        private ComboBox ddVerCombo, napVerCombo, qqCombo;
        private CheckBox qqIgnoreChk;
        private CheckBox ddVariantChk;
        private NumericUpDown ddCountNud, napCountNud, qqCountNud;
        private TextBox updateDaysBox;
        private Button btnUpdateDaysDec, btnUpdateDaysInc;
        private ToolTip uiTip;
        private CheckBox autoStartChk;
        private Button tokBtn;

        private class ComboState { public bool Busy; public List<VerEntry> List; public string SelVar; }

        // 15 个预设（镜像时效性变化快，失效是常态——用「测速/自动选择」挑活着的；
        // 条目过多时测速全测约 1-2 分钟，超时 6s/个，死的会快速失败）
        public static readonly string[] MirrorPresets = {
            "https://gh-proxy.com/", "https://ghproxy.net/", "https://gh-proxy.net/",
            "https://ghfast.top/", "https://ghproxy.cn/", "https://ghproxy.link/",
            "https://gitproxy.click/", "https://ghps.cc/", "https://gh.llkk.cc/",
            "https://gh.ddlc.top/", "https://ghproxy.homeboyc.cn/", "https://github.ur1.fun/",
            "https://gh.api.99988866.xyz/", "https://ghproxy.cc/", "https://cf.ghproxy.cc/"
        };

        public static void ShowConfig()
        {
            // Beta 单窗模式：ConfigForm 由 MainForm 构建时嵌入，导航切换页签。
            // 已创建 → 确保主窗可见并切到第一个设置页（组件路径）；未创建 → 兜底创建（不应发生）。
            if (Instance != null && !Instance.IsDisposed)
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf != null) mf.OpenSettingsPage("组件路径");
                Instance.Show(); Instance.Activate();
                return;
            }
            try { new ConfigForm().Show(); }
            catch (Exception ex) { MessageBox.Show("设置面板创建失败: " + ex.Message, "错误"); }
        }

        public ConfigForm()
        {
            Text = "DDBOT 管理器 - 设置";
            ClientSize = new Size(640, 600);
            MinimumSize = new Size(656, 640);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9);

            tabs = new TabControl();
            tabs.Location = new Point(8, 8);
            // 🔴 高度以真实渲染校准：页签头 25px，内容底需在页内（bug 35）
            tabs.Size = new Size(624, 512);
            tabs.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(tabs);

            TabPage tp1 = NewPage("组件路径");
            TabPage tp2 = NewPage("邮件与通知");
            TabPage tp5 = NewPage("机器人订阅");
            TabPage tp4 = NewPage("版本更新");

            // ---- 页1：组件路径（统一 L=16..R=696，W=680，与下方守护卡片和其它设置页同宽） ----
            tp1.AutoScroll = true;
            int y1 = AddFields(tp1, new string[][] {
                new string[]{"DDBotDir", "DDBOT 目录", "dir"},
                new string[]{"NapCatDir", "NapCat 目录", "dir"},
                new string[]{"DDScrDir", "DD_Screen 目录", "dir"},
                new string[]{"QrPngPath", "二维码文件路径", "png"},
                new string[]{"NapCatQQ", "NapCat QQ号", null},
                new string[]{"DDScrUrls", "DD_Screen URLS", null}
            });
            // 统一组件路径页输入行右边界到 696px（对齐下方守护卡片）
            foreach (string pk in new string[] { "DDBotDir", "NapCatDir", "DDScrDir", "QrPngPath" })
            {
                TextBox ptb = fields[pk];
                int oldR = ptb.Right;
                ptb.Size = new Size(446, 24);
                foreach (Control c in tp1.Controls)
                    if (c is Button && Math.Abs(c.Top - ptb.Top) <= 2 && Math.Abs(c.Left - (oldR + 8)) <= 4)
                        c.Left = ptb.Right + 8;
            }
            fields["NapCatQQ"].Size = new Size(518, 24);
            fields["DDScrUrls"].Size = new Size(518, 24);

            // R82：可选 QQ 登录密码行（仅存 32 位小写 MD5；掉线时先试快速登录，失败才试密码登录 1 次，遇验证码仅通知 1 次防风控）
            Label napPwdLbl = new Label
            {
                Location = new Point(16, y1 + 2),
                Size = new Size(156, 22),
                Text = "QQ 登录密码(选填)",
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = MainForm.Card
            };
            tp1.Controls.Add(napPwdLbl);
            napPwdBox = new TextBox
            {
                Name = "NapCatPasswordBox",
                Location = new Point(178, y1),
                Size = new Size(326, 24),
                Font = new Font("Consolas", 9),
                UseSystemPasswordChar = true
            };
            napPwdBox.TextChanged += delegate
            {
                if (napPwdBox.Text.Length > 0) napPwdCleared = false;
                UpdateNapPwdStatus();
            };
            tp1.Controls.Add(napPwdBox);
            napPwdStatusLbl = new Label
            {
                Location = new Point(512, y1 + 3),
                Size = new Size(112, 20),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "未设置"
            };
            tp1.Controls.Add(napPwdStatusLbl);
            napPwdClearBtn = new Button
            {
                Text = "清除",
                Location = new Point(632, y1),
                Size = new Size(64, 24),
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            napPwdClearBtn.Click += delegate
            {
                napPwdBox.Text = "";
                napPwdCleared = true;
                UpdateNapPwdStatus();
            };
            tp1.Controls.Add(napPwdClearBtn);
            Label napPwdHint = new Label
            {
                Location = new Point(178, y1 + 26),
                Size = new Size(518, 18),
                Font = new Font("Microsoft YaHei UI", 8.2f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                Text = "仅存 MD5 摘要；掉线时优先本机快速登录，失败才试密码 1 次，遇验证码仅发 1 封邮件防风控"
            };
            tp1.Controls.Add(napPwdHint);
            y1 += 50;

            Color cardInner = Color.FromArgb(40, 43, 49);
            Panel guardCard = new Panel
            {
                Location = new Point(16, y1 + 4),
                Size = new Size(680, 128),
                BackColor = cardInner,
                Tag = "KeepCard"
            };
            G.StyleRoundedCard(guardCard, 10, cardInner, MainForm.Line);
            tp1.Controls.Add(guardCard);

            Label guardHead = new Label
            {
                Text = "自动守护与通知开关",
                Location = new Point(16, 10),
                Size = new Size(648, 20),
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                ForeColor = MainForm.AccentSoft,
                BackColor = cardInner
            };
            guardCard.Controls.Add(guardHead);

            AddToggleItem(guardCard, "NapCatAutoRestart", "NapCat 掉线自动拉起", false, 16, 38, cardInner);
            AddToggleItem(guardCard, "DDBotAutoPull", "DDBOT 崩溃自动拉起", false, 350, 38, cardInner);
            AddToggleItem(guardCard, "DDScrAutoPull", "DD_Screen 崩溃自动拉起", false, 16, 68, cardInner);
            AddToggleItem(guardCard, "InjectOffline", "掉线时自动触发通知", false, 350, 68, cardInner);

            Label maxRecLbl = new Label
            {
                Text = "连续自动重启上限",
                Location = new Point(16, 99),
                Size = new Size(134, 22),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = cardInner
            };
            guardCard.Controls.Add(maxRecLbl);
            recoverMaxNud = new NumericUpDown
            {
                Location = new Point(158, 97),
                Size = new Size(72, 22),
                Minimum = 1,
                Maximum = 50,
                Value = 5,
                TextAlign = HorizontalAlignment.Center,
                Font = new Font("Consolas", 9)
            };
            guardCard.Controls.Add(recoverMaxNud);
            Label maxRecTip = new Label
            {
                Text = "次（连续失败达到次数后暂停重启，防止死循环）",
                Location = new Point(238, 100),
                Size = new Size(424, 20),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = cardInner
            };
            guardCard.Controls.Add(maxRecTip);

            int btnY1 = guardCard.Bottom + 14;
            Button bDetect = PageButton(tp1, 16, btnY1, 150, 32, "重新检测路径");
            ctrls["DetectBtn"] = bDetect;
            bDetect.Click += delegate { Util.ResolveAllPaths(); FillFields(); Onboarding.NotifyDetect(); };
            // R31：迁移按钮与"重新检测路径"同排，避免最小窗口再增高
            Button bMigrate = PageButton(tp1, 174, btnY1, 150, 32, "迁移到主目录…");
            ctrls["MigrateBtn"] = bMigrate;
            bMigrate.Click += delegate { StartMigration(bMigrate); };
            Label tip1 = PageLabel(tp1, 336, btnY1 - 2, 360, 36, "按「运行中进程 → 常见目录」自动查找。\n点迁移会自动关闭组件、移动文件并重新启动。");
            tip1.Font = new Font("Microsoft YaHei UI", 8.5f);
            tip1.ForeColor = MainForm.FgDim;
            string[] scNames = { "DDBOT", "NapCat", "DD_Screen" };
            for (int i = 0; i < 3; i++)
            {
                string k = scNames[i];
                Button sc = PageButton(tp1, 16 + i * 230, btnY1 + 42, 220, 30, k + " 桌面快捷方式");
                sc.Font = new Font("Microsoft YaHei UI", 8.5f);
                sc.Click += delegate {
                    Util.NewDesktopShortcut(k, fields["DDBotDir"].Text.Trim(), fields["NapCatDir"].Text.Trim(), fields["DDScrDir"].Text.Trim());
                };
            }
            tp1.AutoScrollMinSize = new Size(0, btnY1 + 88);

            // ---- 页2：邮件与通知（合并 SMTP 主邮件 + LuckyCola 备用通道 + 旧版模板工具） ----
            tp2.AutoScroll = true;
            Panel mailCard = new Panel
            {
                Location = new Point(16, 14),
                Size = new Size(680, 392),
                BackColor = cardInner,
                Tag = "KeepCard"
            };
            G.StyleRoundedCard(mailCard, 10, cardInner, MainForm.Line);
            tp2.Controls.Add(mailCard);

            mailCard.Controls.Add(new Label
            {
                Text = "主通知：SMTP 邮件",
                Location = new Point(16, 12),
                Size = new Size(340, 22),
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = MainForm.AccentSoft,
                BackColor = cardInner
            });

            Button quickTestMail = new Button
            {
                Text = "发测试邮件",
                Location = new Point(560, 10),
                Size = new Size(104, 28),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg
            };
            quickTestMail.Click += delegate
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf != null) mf.TestMailAsync();
            };
            mailCard.Controls.Add(quickTestMail);

            int my = AddFieldsToContainer(mailCard, 44, new string[][] {
                new string[]{"MailFrom", "发件邮箱", null},
                new string[]{"MailFromName", "发件人名称", null},
                new string[]{"SmtpHost", "SMTP 服务器", null},
                new string[]{"SmtpUser", "SMTP 账号", null},
                new string[]{"SmtpPass", "SMTP 授权码", null},
                new string[]{"SmtpPorts", "SMTP 端口顺序", null},
                new string[]{"NotifyTo", "通知收件人", null}
            }, cardInner);

            AddToggleItem(mailCard, "AttachQrInMail", "掉线邮件附带二维码", true, 16, my + 4, cardInner);
            AddToggleItem(mailCard, "NativeOnlineNotify", "原生上下线通知", true, 350, my + 4, cardInner);
            AddToggleItem(mailCard, "AutoRenewCookie", "Cookie 过期自动续期", false, 16, my + 34, cardInner);
            AddToggleItem(mailCard, "MailCmdEnabled", "邮件回复重发二维码", true, 350, my + 34, cardInner);

            int my2 = AddFieldsToContainer(mailCard, my + 68, new string[][] {
                new string[]{"MailResendKeyword", "重发触发关键词", null},
                new string[]{"MailCmdAllowFrom", "指令白名单别名(可选)", null},
                new string[]{"ImapHost", "IMAP 服务器(留空自动)", null}
            }, cardInner);

            Label pwdChk = new Label
            {
                Location = new Point(16, my2 + 6),
                Size = new Size(648, 66),
                Font = new Font("Microsoft YaHei UI", 8.4f),
                ForeColor = MainForm.FgDim,
                BackColor = cardInner,
                Text = "提示：授权码会明文存在 ddbot-manager.ini 里，不要发给别人；端口建议把 465 放第一位（例如 465,587,25）。\n开启「邮件回复重发二维码」后，用通知收件人（或上方白名单别名，逗号分隔）直接回复「重发」即可远程获取最新二维码。\nIMAP 服务器留空将自动按 SMTP 地址推导（如 smtp.163.com → imap.163.com:993）。"
            };
            mailCard.Controls.Add(pwdChk);
            mailCard.Height = my2 + 78;

            Panel bakCard = new Panel
            {
                Location = new Point(16, mailCard.Bottom + 14),
                Size = new Size(680, 234),
                BackColor = cardInner,
                Tag = "KeepCard"
            };
            G.StyleRoundedCard(bakCard, 10, cardInner, MainForm.Line);
            tp2.Controls.Add(bakCard);

            bakCard.Controls.Add(new Label
            {
                Text = "备用通知：LuckyCola（主邮件发不出时自动改走这里）",
                Location = new Point(16, 12),
                Size = new Size(440, 22),
                Font = new Font("Microsoft YaHei UI", 9.8f, FontStyle.Bold),
                ForeColor = MainForm.AccentSoft,
                BackColor = cardInner
            });

            Button openColaBtn = new Button
            {
                Text = "打开 LuckyCola 官网 ↗",
                Location = new Point(486, 9),
                Size = new Size(178, 28),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                BackColor = MainForm.Accent,
                ForeColor = Color.White
            };
            openColaBtn.Click += delegate
            {
                try { Process.Start("https://luckycola.com.cn/"); }
                catch (Exception ex) { MessageBox.Show("无法打开浏览器：" + ex.Message, "打开失败"); }
            };
            bakCard.Controls.Add(openColaBtn);

            int by2 = AddFieldsToContainer(bakCard, 46, new string[][] {
                new string[]{"ColaUid", "LuckyCola UID", null},
                new string[]{"ColaAppKey", "LuckyCola AppKey", null},
                new string[]{"OfflineCoolMin", "掉线通知冷却", null}
            }, cardInner);

            Label colaGuide = new Label
            {
                Location = new Point(16, by2 + 2),
                Size = new Size(648, 72),
                Font = new Font("Microsoft YaHei UI", 8.4f),
                ForeColor = MainForm.FgDim,
                BackColor = cardInner,
                Text = "配置步骤：\n1. 点右上角打开官网，注册并登录账号\n2. 在个人中心复制 UID 和 AppKey 填到上面（两项都填才会生效）\n3. 掉线冷却如 15m / 30m / 1h，点底部「保存并同步」后生效"
            };
            bakCard.Controls.Add(colaGuide);
            bakCard.Height = by2 + 82;

            Panel tmplCard = new Panel
            {
                Location = new Point(16, bakCard.Bottom + 14),
                Size = new Size(680, 96),
                BackColor = cardInner,
                Tag = "KeepCard"
            };
            G.StyleRoundedCard(tmplCard, 10, cardInner, MainForm.Line);
            tp2.Controls.Add(tmplCard);

            tmplCard.Controls.Add(new Label
            {
                Text = "旧版模板工具（仅使用旧版 DDBOT 时需要）",
                Location = new Point(16, 10),
                Size = new Size(648, 20),
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = MainForm.FgDim,
                BackColor = cardInner
            });

            Button bInstOff = new Button { Text = "安装 offline 模板", Location = new Point(16, 40), Size = new Size(154, 32), Font = new Font("Microsoft YaHei UI", 8.5f), BackColor = MainForm.Deep, ForeColor = MainForm.Fg };
            bInstOff.Click += delegate { Util.InstallTemplate("notify.bot.offline.tmpl"); };
            tmplCard.Controls.Add(bInstOff);
            Button bInstOn = new Button { Text = "安装 online 模板", Location = new Point(180, 40), Size = new Size(154, 32), Font = new Font("Microsoft YaHei UI", 8.5f), BackColor = MainForm.Deep, ForeColor = MainForm.Fg };
            bInstOn.Click += delegate { Util.InstallTemplate("notify.bot.online.tmpl"); };
            tmplCard.Controls.Add(bInstOn);
            Button bOpenOff = new Button { Text = "打开 offline 模板", Location = new Point(344, 40), Size = new Size(154, 32), Font = new Font("Microsoft YaHei UI", 8.5f), BackColor = MainForm.Deep, ForeColor = MainForm.Fg };
            bOpenOff.Click += delegate { Util.OpenTemplateFile("notify.bot.offline.tmpl"); };
            tmplCard.Controls.Add(bOpenOff);
            Button bOpenOn = new Button { Text = "打开 online 模板", Location = new Point(508, 40), Size = new Size(154, 32), Font = new Font("Microsoft YaHei UI", 8.5f), BackColor = MainForm.Deep, ForeColor = MainForm.Fg };
            bOpenOn.Click += delegate { Util.OpenTemplateFile("notify.bot.online.tmpl"); };
            tmplCard.Controls.Add(bOpenOn);

            tp2.AutoScrollMinSize = new Size(0, tmplCard.Bottom + 20);
            Action layoutTp2 = delegate
            {
                try
                {
                    int cw = Math.Max(660, Math.Min(740, tp2.ClientSize.Width - 32));
                    mailCard.Width = cw;
                    bakCard.Width = cw;
                    tmplCard.Width = cw;
                    quickTestMail.Left = cw - quickTestMail.Width - 16;
                    openColaBtn.Left = cw - openColaBtn.Width - 16;
                    int fieldW = Math.Max(290, cw - 178 - 16);
                    foreach (string mk in new string[] { "MailFrom", "MailFromName", "SmtpHost", "SmtpUser", "SmtpPass", "SmtpPorts", "NotifyTo", "ColaUid", "ColaAppKey", "OfflineCoolMin" })
                        if (fields.ContainsKey(mk)) fields[mk].Width = fieldW;
                    pwdChk.Width = cw - 32;
                    colaGuide.Width = cw - 32;
                    int tbGap = 10;
                    int tbW = (cw - 32 - tbGap * 3) / 4;
                    Button[] tmplBtns = { bInstOff, bInstOn, bOpenOff, bOpenOn };
                    int tx = 16;
                    for (int ti = 0; ti < tmplBtns.Length; ti++)
                    {
                        int w = (ti == tmplBtns.Length - 1) ? (cw - 16 - tx) : tbW;
                        tmplBtns[ti].Left = tx;
                        tmplBtns[ti].Width = w;
                        tx += w + tbGap;
                    }
                }
                catch { }
            };
            tp2.SizeChanged += delegate { layoutTp2(); };
            layoutTp2();

            // ---- 页5：机器人订阅（WS 连接 + 各平台订阅 + 部署教程）----
            SubsPage.Build(tp5, this);

            // ---- 页4：版本更新（全页统一 L=16、输入列 178、右齐 696 / W=680、行距 32px，与组件路径页同宽） ----
            int y4 = AddFields(tp4, new string[][] {
                new string[]{"DDBotRepo", "DDBOT 仓库", null},
                new string[]{"NapCatRepo", "NapCat 仓库", null},
                new string[]{"DDScrRepo", "DD_Screen 仓库", null},
                new string[]{"QQRepo", "QQ 镜像仓库", null},
                new string[]{"GithubToken", "GitHub Token (可选)", null}
            });
            foreach (string rk in new string[] { "DDBotRepo", "NapCatRepo", "DDScrRepo", "QQRepo" })
                fields[rk].Size = new Size(518, 24);
            TextBox tokTb = fields["GithubToken"];
            tokTb.Size = new Size(430, 24);
            tokBtn = new Button();
            tokBtn.Location = new Point(tokTb.Right + 8, tokTb.Top - 1);
            tokBtn.Size = new Size(80, 24);
            tokBtn.Text = "登录获取";
            ctrls["TokenLoginBtn"] = tokBtn;
            tokBtn.Font = new Font("Microsoft YaHei UI", 8.5f);
            tokBtn.Click += delegate { OnTokenLoginClick(); };
            tp4.Controls.Add(tokBtn);

            // 安装主目录
            PageLabel(tp4, 16, y4 + 2, 156, 22, "安装主目录");
            upHomeDir = new TextBox();
            upHomeDir.Location = new Point(178, y4); upHomeDir.Size = new Size(446, 24);
            upHomeDir.Font = new Font("Consolas", 9);
            tp4.Controls.Add(upHomeDir);
            Button ubb = new Button();
            ubb.Location = new Point(632, y4 - 1); ubb.Size = new Size(64, 24);
            ubb.Text = "浏览..."; ubb.Font = new Font("Microsoft YaHei UI", 8.5f);
            ubb.Click += delegate {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "选择或新建一个文件夹，下载的安装包和组件都会放在里面";
                    fbd.ShowNewFolderButton = true;
                    if (upHomeDir.Text.Length > 0 && Directory.Exists(upHomeDir.Text)) fbd.SelectedPath = upHomeDir.Text;
                    if (fbd.ShowDialog(FindForm() ?? (Control)this) == DialogResult.OK) upHomeDir.Text = fbd.SelectedPath;
                }
            };
            tp4.Controls.Add(ubb);
            y4 += 32;

            // GitHub 镜像（OwnerDraw 右侧标延迟）+ 测速 + 自动选择
            PageLabel(tp4, 16, y4 + 2, 156, 22, "GitHub 镜像");
            mirrorCombo = new ComboBox();
            mirrorCombo.Location = new Point(178, y4); mirrorCombo.Size = new Size(358, 24);
            mirrorCombo.DropDownStyle = ComboBoxStyle.DropDown;
            mirrorCombo.Font = new Font("Consolas", 9);
            mirrorCombo.DrawMode = DrawMode.OwnerDrawFixed;
            mirrorCombo.ItemHeight = 20;
            mirrorCombo.DrawItem += MirrorDrawItem;
            mirrorCombo.DropDown += delegate { G.DarkenComboPopup(mirrorCombo.Handle); };
            CoverComboArrow(tp4, mirrorCombo);   // 覆盖系统箭头白块
            mirrorCombo.Items.Add("自动（测速延迟最低）");
            mirrorCombo.Items.Add("直连（不使用镜像）");
            foreach (string m in MirrorPresets) mirrorCombo.Items.Add(m);
            tp4.Controls.Add(mirrorCombo);
            Button msp = new Button();
            msp.Location = new Point(544, y4); msp.Size = new Size(68, 24);
            msp.Text = "测速"; msp.Font = new Font("Microsoft YaHei UI", 8.5f);
            msp.Click += delegate { RunMirrorSpeed(false); };
            tp4.Controls.Add(msp);
            Button mauto = new Button();
            mauto.Location = new Point(620, y4); mauto.Size = new Size(76, 24);
            mauto.Text = "自动选择"; mauto.Font = new Font("Microsoft YaHei UI", 8.5f);
            mauto.Click += delegate { RunMirrorSpeed(true); };
            tp4.Controls.Add(mauto);
            y4 += 32;

            // 管理器自动检查更新间隔（加减按钮 + 可直接输入，即时保存）
            PageLabel(tp4, 16, y4 + 2, 156, 22, "自动检查更新");
            btnUpdateDaysDec = PageButton(tp4, 178, y4, 28, 24, "-");
            btnUpdateDaysDec.Name = "BtnUpdateDaysDec";
            btnUpdateDaysDec.AccessibleName = "减少检查更新天数";
            btnUpdateDaysDec.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            btnUpdateDaysDec.Click += delegate { StepUpdateDays(-1); };

            updateDaysBox = new TextBox();
            updateDaysBox.Name = "UpdateIntervalDaysBox";
            updateDaysBox.AccessibleName = "自动检查更新天数";
            updateDaysBox.Location = new Point(210, y4 + 1);
            updateDaysBox.Size = new Size(48, 22);
            updateDaysBox.Font = new Font("Consolas", 9.5f);
            updateDaysBox.TextAlign = HorizontalAlignment.Center;
            updateDaysBox.MaxLength = 3;
            updateDaysBox.Text = SelfUpdate.GetCheckIntervalDays().ToString();
            updateDaysBox.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            updateDaysBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    ParseAndCommitUpdateDays(true);
                    e.SuppressKeyPress = true;
                }
            };
            updateDaysBox.Leave += delegate { ParseAndCommitUpdateDays(true); };
            tp4.Controls.Add(updateDaysBox);

            btnUpdateDaysInc = PageButton(tp4, 262, y4, 28, 24, "+");
            btnUpdateDaysInc.Name = "BtnUpdateDaysInc";
            btnUpdateDaysInc.AccessibleName = "增加检查更新天数";
            btnUpdateDaysInc.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            btnUpdateDaysInc.Click += delegate { StepUpdateDays(1); };

            Label updateDaysTip = PageLabel(tp4, 298, y4 + 3, 398, 20, "天检查一次（可直接输入，1~90 天）");
            updateDaysTip.Font = new Font("Microsoft YaHei UI", 8.5f);
            updateDaysTip.ForeColor = MainForm.FgDim;
            y4 += 32;

            // 检查更新行
            Button bChk = PageButton(tp4, 16, y4, 156, 28, "检查更新");
            ctrls["CheckUpdateBtn"] = bChk;
            bChk.Click += delegate { Onboarding.NotifyCheckClicked(); Versions.StartUpdateCheck(); };
            Label chkTip = PageLabel(tp4, 178, y4 + 5, 518, 20, "拉取最新版本号，下面三个下拉框支持直接打字筛选");
            chkTip.Font = new Font("Microsoft YaHei UI", 8.5f);
            chkTip.ForeColor = MainForm.FgDim;
            y4 += 36;

            // 检查更新结果（固定与整页同宽 680px，不再在宽屏下单独向右冲出 300px）
            verLabel = new TextBox();
            verLabel.Location = new Point(16, y4); verLabel.Size = new Size(680, 86);
            verLabel.Multiline = true; verLabel.ReadOnly = true;
            verLabel.ScrollBars = ScrollBars.Vertical;
            verLabel.WordWrap = true;
            verLabel.BorderStyle = BorderStyle.FixedSingle;
            verLabel.BackColor = MainForm.Deep;
            verLabel.Font = new Font("Consolas", 9);
            verLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            verLabel.Text = "（点上方「检查更新」获取最新版本）";
            tp4.Controls.Add(verLabel);
            G.AttachDarkTextScrollBar(verLabel);
            y4 += 94;

            // 三个版本下拉（统一左边距 16、输入列 178、条数框 640..696、行距 32）
            PageLabel(tp4, 16, y4 + 2, 156, 22, "DDBOT 版本");
            ddVerCombo = NewVerCombo(tp4, y4, 292, "DDBotSel");
            ctrls["DdVerCombo"] = ddVerCombo;
            ddVariantChk = new CheckBox();
            ddVariantChk.Location = new Point(478, y4 + 1); ddVariantChk.Size = new Size(154, 22);
            ddVariantChk.Font = new Font("Microsoft YaHei UI", 8.5f);
            ddVariantChk.Checked = !G.CfgGet("DDBotVariant").Trim().Equals("cli", StringComparison.OrdinalIgnoreCase);
            UpdateVariantChkText();
            ddVariantChk.CheckedChanged += delegate {
                G.CfgSet("DDBotVariant", ddVariantChk.Checked ? "cgo" : "cli");
                Util.SaveCfg();
                UpdateVariantChkText();
            };
            tp4.Controls.Add(ddVariantChk);
            ctrls["DdVariantChk"] = ddVariantChk;
            ddCountNud = NewCountNud(tp4, 640, y4, "下拉框最多显示的 DDBOT 版本数（默认 5，最少 2）",
                Math.Max(2, 1), G.CfgGet("DDBotShowCount"));
            y4 += 32;

            PageLabel(tp4, 16, y4 + 2, 156, 22, "NapCat 版本");
            napVerCombo = NewVerCombo(tp4, y4, 374, "NapCatSel");
            ctrls["NapVerCombo"] = napVerCombo;
            Button napManBtn = PageButton(tp4, 560, y4, 72, 24, "手动更新");
            napManBtn.Font = new Font("Microsoft YaHei UI", 8.5f);
            napManBtn.Click += delegate
            {
                string src = ShowManualNapCatDialog();
                if (src != null) Versions.StartNapCatManualUpdate(src);
            };
            ctrls["NapManBtn"] = napManBtn;
            napCountNud = NewCountNud(tp4, 640, y4, "下拉框最多显示的 NapCat 版本数（默认 5）",
                1, G.CfgGet("NapCatShowCount"));
            y4 += 32;

            PageLabel(tp4, 16, y4 + 2, 156, 22, "QQ 版本");
            qqCombo = NewVerCombo(tp4, y4, 362, "QQSel");
            qqIgnoreChk = new CheckBox();
            qqIgnoreChk.Location = new Point(548, y4 + 1); qqIgnoreChk.Size = new Size(84, 22);
            qqIgnoreChk.Text = "显示全部";
            qqIgnoreChk.Font = new Font("Microsoft YaHei UI", 8.5f);
            qqCountNud = NewCountNud(tp4, 640, y4, "下拉框最多显示的 QQ 版本数（默认 5）",
                1, G.CfgGet("QQShowCount"));
            qqIgnoreChk.Click += delegate {
                string keep = Versions.QQSel != null ? Versions.QQSel.Label : "";
                var use = Versions.FilterQQList(Versions.SelNapMinQQ, qqIgnoreChk.Checked);
                Versions.QQList = use;
                FillCombo(qqCombo, use, "QQSel", keep);
            };
            tp4.Controls.Add(qqIgnoreChk);
            y4 += 32;

            // 5 个安装按钮（左齐 16、右齐 696、间距统一 8px，总宽 680px）
            string[] upNames = { "安装 DDBOT 更新", "回滚 DDBOT", "安装 NapCat 更新", "回滚 NapCat", "安装 QQ" };
            int[] upWidths = { 142, 114, 148, 114, 130 };
            EventHandler[] upActs = {
                delegate { Versions.StartDDBotInstall(); },
                delegate { Versions.StartDDBotRollback(); },
                delegate { Versions.StartNapCatInstall(); },
                delegate { Versions.StartNapCatRollback(); },
                delegate { Versions.StartQQInstall(); }
            };
            int ubX = 16;
            for (int i = 0; i < 5; i++)
            {
                int bw = upWidths[i];
                Button ub = PageButton(tp4, ubX, y4 + 4, bw, 30, upNames[i]);
                ubX += bw + 8;
                ub.Font = new Font("Microsoft YaHei UI", 8.5f);
                EventHandler act = upActs[i];
                ub.Click += delegate { RunWithButtonBusy(ub, "安装中…", act); };
                if (upNames[i] == "安装 DDBOT 更新") ctrls["InstallDDBotBtn"] = ub;
                if (upNames[i] == "安装 NapCat 更新") ctrls["InstallNapCatBtn"] = ub;
            }
            // 清除下载缓存 + 打开备份文件夹（左齐 16、右齐 696）
            Button clrBtn = PageButton(tp4, 16, y4 + 44, 144, 28, "清除已下载内容");
            clrBtn.Font = new Font("Microsoft YaHei UI", 8.5f);
            clrBtn.Click += delegate { ClearDownloads(); };
            Button bakBtn = PageButton(tp4, 168, y4 + 44, 144, 28, "打开备份文件夹");
            bakBtn.Font = new Font("Microsoft YaHei UI", 8.5f);
            bakBtn.Click += delegate { OpenBackupFolder(); };
            Label tip4 = PageLabel(tp4, 322, y4 + 41, 374, 38,
                "安装包在 主目录\\DDMdownload（可随时清理）\n旧备份在 主目录\\DDMbackup（用于回滚）");
            tip4.Font = new Font("Microsoft YaHei UI", 8.3f);
            tip4.ForeColor = MainForm.FgDim;

            // ---- 下载进度面板（与整页同宽 680px，右齐 696） ----
            dlPanel = new DlPanel();
            dlContentTop = tip4.Bottom + 10;
            dlPanel.Location = new Point(16, dlContentTop);
            dlPanel.Size = new Size(680, 60);
            dlPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            tp4.Controls.Add(dlPanel);
            tp4.AutoScroll = true;
            tp4.ClientSizeChanged += delegate { LayoutDownloadPanel(); };
            dlPanel.BringToFront();

            // ---- 底部：保存并同步（开机启动已移至主页组件状态右上角） ----
            Button saveBtn = new Button();
            saveBtn.Location = new Point(16, 554); saveBtn.Size = new Size(156, 34);
            saveBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            saveBtn.Text = "保存并同步";
            saveBtn.Name = "SaveConfigButton";
            saveBtn.Font = new Font("Microsoft YaHei UI", 9.5f);
            saveBtn.BackColor = MainForm.Accent;
            saveBtn.ForeColor = Color.White;
            saveBtn.Click += delegate { Save(); };
            G.StyleRoundedButton(saveBtn, 6);
            Controls.Add(saveBtn);
            Label hint = new Label();
            hint.Location = new Point(182, 554); hint.Size = new Size(442, 34);
            hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            hint.Font = new Font("Microsoft YaHei UI", 8.5f);
            hint.ForeColor = MainForm.FgDim;
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.Text = "点保存后立刻生效，自动写入配置并同步给 DDBOT。";
            Controls.Add(hint);

            FormClosed += delegate { if (Instance == this) Instance = null; };
            Disposed += delegate {
                if (dlTimer != null) { dlTimer.Stop(); dlTimer.Dispose(); dlTimer = null; }
                if (Instance == this) Instance = null;
            };
            Shown += delegate {
                // verLabel 保持与整页右对齐 696（宽 680）
                try { verLabel.Width = 680; } catch { }
                SyncCovers();
                // 重开时回填版本快照（下拉恢复不丢，bug 36 前身）
                if (Versions.DDList.Count > 0)
                    ApplyVerLists(MakeSnapshot(), Versions.DDBotSel != null ? Versions.DDBotSel.Label : "", Versions.NapCatSel != null ? Versions.NapCatSel.Label : "");
                // 新手教程进行中：重开设置窗恢复当前步骤遮罩
                Onboarding.Reapply();
                // 🔴 首次显示时布局刚落定——按稳定坐标重建分层遮罩的洞（用户实测"首次进教程
                // 点检查更新无效、退出再进就正常"= 首帧洞坐标不对把目标盖住）
                try { BeginInvoke(new Action(delegate { SyncCovers(); LayoutBubble(); Onboarding.UpdateShroud(); })); } catch { }
            };
            Resize += delegate {
                try { verLabel.Width = 680; } catch { }
                SyncCovers();
                // 🔴 Form.Resize 触发时 Anchor 子控件布局可能尚未完成——直接读坐标是旧值
                //（用户实测：尾巴拉伸后错位、过一会才自己适应）。延迟一拍等布局落定再重算。
                try { BeginInvoke(new Action(delegate {
                    if (overlayTip != null && overlayTip.Visible) LayoutBubble();
                    Onboarding.UpdateShroud();   // 分层遮罩同步（位置/大小/挖洞）
                })); } catch { }
            };
            LocationChanged += delegate { try { Onboarding.UpdateShroud(); } catch { } };   // 拖动标题栏时遮罩跟随
            // TabControl 的 3D 边框四边是系统浅色线（用户实测圈出）→ 四条深色盖条（Resize 同步）
            tabEdgeCovers = new Panel[4];
            for (int i = 0; i < 4; i++)
            {
                tabEdgeCovers[i] = new Panel();
                tabEdgeCovers[i].BackColor = MainForm.Card;
                Controls.Add(tabEdgeCovers[i]);
                tabEdgeCovers[i].BringToFront();
            }
            Instance = this;
            FillFields();
        }

        // 遮盖层位置同步（verLabel 宽度/tabs 高度随窗口变化）
        private void SyncCovers()
        {
            try
            {
                LayoutDownloadPanel();
                // verLabel 与版本更新页所有行保持同宽 680px（L=16..R=696），不出现宽屏单独探出
                try { verLabel.Width = 680; } catch { }
                if (verScrollCover != null && verLabel != null)
                { verScrollCover.Location = new Point(verLabel.Right - 17, verLabel.Top); verScrollCover.Size = new Size(17, verLabel.Height); }
                if (tabEdgeCovers != null && tabs != null)
                {
                    int cx = tabs.Left, cy = tabs.Top, cw = tabs.Width, chh = tabs.Height;
                    tabEdgeCovers[0].Bounds = new Rectangle(cx - 1, cy - 1, cw + 2, 6);            // 上
                    tabEdgeCovers[1].Bounds = new Rectangle(cx - 1, cy + chh - 5, cw + 2, 6);      // 下
                    tabEdgeCovers[2].Bounds = new Rectangle(cx - 1, cy - 1, 6, chh + 2);           // 左
                    tabEdgeCovers[3].Bounds = new Rectangle(cx + cw - 5, cy - 1, 6, chh + 2);      // 右
                }
            }
            catch { }
        }

        private void LayoutDownloadPanel()
        {
            if (dlLayoutBusy || dlPanel == null || dlPanel.IsDisposed) return;
            ScrollableControl page = dlPanel.Parent as ScrollableControl;
            if (page == null) return;
            dlLayoutBusy = true;
            try
            {
                page.AutoScrollMinSize = new Size(0, dlContentTop + dlPanel.Height + 12);
                dlPanel.SetBounds(16, dlContentTop + page.AutoScrollPosition.Y, 680, dlPanel.Height);
            }
            finally { dlLayoutBusy = false; }
        }

        // ================= Beta 嵌入模式（ALAS 深色一体化） =================
        // 由 BetaMain 构建时调用：① 隐藏 TabControl 头（导航完全接管页切换）；
        // ② 整窗递归深色化（ALAS token）。自绘控件（版本/镜像下拉、气泡）单独适配。
        public void EmbedMode()
        {
            try
            {
                MinimumSize = Size.Empty;   // 🔴 嵌入后由宿主定尺寸——原 (656,640) 会撑爆 cfgPanel（612 高），裁掉底部保存按钮
                // 🔴 tabs 头彻底隐藏三件套：Normal 外观下 ItemSize(0,1) 仍渲染 1px 残迹条（UIA 实测 5 个
                // TabItem 退化成重叠乱码）——FlatButtons+Fixed 才完全不可见
                tabs.Appearance = TabAppearance.FlatButtons;
                tabs.SizeMode = TabSizeMode.Fixed;
                tabs.ItemSize = new Size(0, 1);
                Darkify(this);
                SubsPage.RefreshAll();
                // 系统暗色主题（滚动条/复选框/数字框箭头等系统绘制元素跟随暗色——调研标准解法）
                G.ApplyDarkWindow(Handle);
                G.ApplyDarkThemeRecursive(this);
                SyncCovers();   // 构造末端布局已定：verLabel 拉宽 + 遮盖件定位一次到位（修"文本被遮挡"根因）
                // 下载进度面板刷新循环（500ms；教程期间看不到主页日志，只能靠它给下载反馈）
                dlTimer = new Timer();
                dlTimer.Interval = 500;
                dlTimer.Tick += delegate { if (dlPanel != null && !dlPanel.IsDisposed) dlPanel.Refresh2(); };
                dlTimer.Start();
            }
            catch (Exception ex) { G.Log("Beta 深色化异常: " + ex.Message); }
        }

        private Timer dlTimer;

        // 递归深色化：ALAS token。控件类型分色：
        //   容器（TabPage/Panel/GroupBox/Form）→ 卡片色；Label → 透明底+浅灰字；
        //   TextBox（只读结果框除外——同为深底浅字）→ 深底浅字；Button → 卡片底+描边+浅灰字；
        //   ComboBox/CheckBox/NumericUpDown → 深底浅字。
        private static void Darkify(Control root)
        {
            Color back = MainForm.Card;    // 卡片 #2F3136（ALAS dark）
            Color deep = MainForm.Deep;    // 输入框 #292B30（接近卡片的深灰，任务1）
            Color fg = MainForm.Fg;   // 正文 #C9D1D9
            Color dim = MainForm.FgDim;  // 次级 #ADB5BD
            Action<Control> walk = null;
            walk = delegate (Control c)
            {
                if (c is GroupBox) { c.BackColor = back; c.ForeColor = fg; G.StyleDarkGroupBox((GroupBox)c); }
                else if (c is TabPage || c is Form) { c.BackColor = back; c.ForeColor = fg; }
                else if (c is Panel)
                {
                    bool keep = ((c.Tag as string) == "KeepCard") || (c.Name ?? "").StartsWith("PlatformIndicator_", StringComparison.Ordinal);
                    if (!keep) { c.BackColor = back; c.ForeColor = fg; }
                }
                else if (c is TextBox)
                {
                    TextBox tb = (TextBox)c;
                    tb.BackColor = deep;
                    tb.ForeColor = fg;
                    // 全部输入与只读框统一 FixedSingle + 暗色描边，消除 BorderStyle.None 导致单行输入框塌缩成 15px 与按钮错位
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    G.StyleDarkTextBox(tb);
                }
                else if (c is Button)
                {
                    Button b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat;
                    if (b.Name == "SaveConfigButton" || b.BackColor == MainForm.Accent)
                    {
                        b.BackColor = MainForm.Accent; b.ForeColor = Color.White;
                    }
                    else if (b.BackColor == MainForm.Danger)
                    {
                        b.ForeColor = Color.White;
                    }
                    else
                    {
                        if (b.BackColor == SystemColors.Control || b.BackColor == Color.Empty || b.BackColor == Color.Transparent)
                            b.BackColor = back;
                        if (b.ForeColor == SystemColors.ControlText || b.ForeColor == Color.Black)
                            b.ForeColor = fg;
                    }
                    G.StyleRoundedButton(b, 6);
                }
                else if (c is ComboBox)
                {
                    // 🔴 下拉箭头按钮区是系统主题绘制（不随 BackColor，白块很突兀——用户实测）；
                    // FlatStyle.Flat 后箭头改简单绘制并跟随控件底色
                    ComboBox cb = (ComboBox)c;
                    cb.BackColor = deep; cb.ForeColor = fg;
                    cb.FlatStyle = FlatStyle.Flat;
                }
                else if (c is CheckBox) { c.BackColor = back; c.ForeColor = fg; G.StyleDarkCheckBox((CheckBox)c); }
                else if (c is NumericUpDown)
                {
                    G.StyleDarkNumericUpDown((NumericUpDown)c);
                }
                else if (c is Label)
                {
                    // Tip 类黄字/红字保持语义色，自定义卡片内继承卡片底色
                    Color parentBg = (c.Parent != null && !c.Parent.BackColor.IsEmpty && c.Parent.BackColor != SystemColors.Control) ? c.Parent.BackColor : back;
                    c.BackColor = parentBg;
                    if (c.ForeColor == SystemColors.ControlText || c.ForeColor == Color.Black) c.ForeColor = fg;
                }
                foreach (Control ch in c.Controls) walk(ch);
            };
            walk(root);
            // 嵌入为整页：窗体自身也是卡片色
            root.BackColor = back;
            root.ForeColor = fg;
        }

        // ================= 新手教程遮罩（半透明覆盖 + Region 挖洞露出目标控件） =================
        internal void SelectTab(string title)
        {
            if (title == "邮件凭据" || title == "备用通道" || title == "备用通道与模板") title = "邮件与通知";
            foreach (TabPage c in tabs.TabPages)
                if (c.Text == title) { tabs.SelectedTab = c; break; }
            SyncToggleWidgetsFromCfg();
            // 🔴 主题修正：页签切换时新显示的控件句柄可能刚创建（EmbedMode 初次 Darkify/暗色应用
            // 只覆盖当时已建句柄）——滚动条/数字箭头会保持浅色；对当前页重应用一次
            try { G.ApplyDarkThemeRecursive(tabs.SelectedTab); } catch { }
            try { if (mirrorCombo != null && !mirrorCombo.Focused) { mirrorCombo.SelectionStart = 0; mirrorCombo.SelectionLength = 0; } } catch { }
        }

        internal bool DdComboReady() { return ddVerCombo != null && ddVerCombo.Items.Count > 0; }

        /// R27-B：当前选中页名（StepTip 当前页确认用）；无 tabs 返回空串
        internal string CurrentPageName
        {
            get { try { return tabs != null && tabs.SelectedTab != null ? tabs.SelectedTab.Text : ""; } catch { return ""; } }
        }

        /// R31：迁移入口。主目录未配置时让用户选择（可取消）；组件在跑就中止，不代杀。
        /// 读界面输入框当前值（没有该字段时回落到配置）
        internal string FieldText(string key)
        {
            try
            {
                if (fields.ContainsKey(key) && fields[key] != null && !fields[key].IsDisposed)
                    return (fields[key].Text ?? "").Trim();
            }
            catch { }
            return (G.CfgGet(key) ?? "").Trim();
        }

        internal void StartMigration(Button self)
        {
            // R32：以界面当前输入为准（用户可能刚改过还没保存），不是旧配置值
            string home = FieldText("ManagerHome");
            string curDd = FieldText("DDBotDir"), curNap = FieldText("NapCatDir");
            if (string.IsNullOrEmpty(home) || !Directory.Exists(home))
            {
                if (G.SuppressProcessLaunch) { G.Log("迁移：未配置主目录（隔离模式不弹选择框）"); return; }
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择主目录（DDBOT 与 NapCat 会复制到它下面）";
                    if (dlg.ShowDialog(this) != DialogResult.OK) { G.Log("迁移：用户取消选择主目录"); return; }
                    home = dlg.SelectedPath;
                }
                // 选择后只填到输入框，确认迁移成功才落盘（取消/失败都不改 ini）
                if (fields.ContainsKey("ManagerHome")) fields["ManagerHome"].Text = home;
            }

            Migration.Plan plan = Migration.BuildPlan(home, curDd, curNap);
            if (!plan.Ok) { MessageBox.Show(plan.Error, "无法迁移", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (plan.SkipDd && plan.SkipNap) { MessageBox.Show("DDBOT 与 NapCat 已经在主目录下，无需迁移。", "迁移", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

            bool ddWasRunning = Util.GetDDBotExe(plan.SrcDd) != null && Util.IsRunningFromDir(plan.SrcDd);
            bool napWasRunning = Util.IsNapCatRunningFrom(plan.SrcNap);
            bool autoStop = false;

            if (ddWasRunning || napWasRunning)
            {
                if (G.SuppressProcessLaunch)
                {
                    G.Log("迁移：检测到组件在运行，隔离模式下不弹停止询问");
                    return;
                }
                var runningNames = new List<string>();
                if (ddWasRunning) runningNames.Add("DDBOT");
                if (napWasRunning) runningNames.Add("NapCat");
                string ask = "检测到以下组件正在运行：" + string.Join("、", runningNames.ToArray()) + Environment.NewLine + Environment.NewLine +
                    "是否由管理器自动执行完整迁移流程？" + Environment.NewLine +
                    "  ① 自动暂停崩溃/掉线守护（不会误报或误拉起）" + Environment.NewLine +
                    "  ② 安全退出上述正在运行的组件" + Environment.NewLine +
                    "  ③ 将组件、配置与数据复制到：" + home + "（原目录保留）" + Environment.NewLine +
                    "  ④ 迁移后自动重新启动组件并恢复守护" + Environment.NewLine + Environment.NewLine +
                    "点击「是」开始全自动迁移，点击「否」取消操作。";
                if (MessageBox.Show(ask, "自动关闭组件并迁移", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    G.Log("迁移：用户取消自动关闭与迁移");
                    return;
                }
                autoStop = true;
            }
            else
            {
                string preview =
                    "将复制以下组件到主目录（原目录保留，可回退）：" + Environment.NewLine + Environment.NewLine +
                    "DDBOT：" + plan.SrcDd + Environment.NewLine + "   → " + plan.DstDd + Environment.NewLine +
                    "NapCat：" + plan.SrcNap + Environment.NewLine + "   → " + plan.DstNap + Environment.NewLine + Environment.NewLine +
                    "只搬这两个组件；QQ号、登录凭据、配置与数据库都会一起带过去。" + Environment.NewLine +
                    "迁移期间会自动暂停守护拉起，是否继续？";
                if (MessageBox.Show(preview, "迁移到主目录", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }

            self.Enabled = false;
            G.MaintenanceInProgress = true;
            G.MigrationInProgress = true;
            G.Log("迁移：已暂停自动拉起守护，开始迁移到主目录 " + home);
            Task.Run(delegate
            {
                string detail;
                bool ok = false;
                try
                {
                    if (autoStop)
                    {
                        if (ddWasRunning)
                        {
                            G.Log("迁移：正在安全退出 DDBOT...");
                            Util.StopOwnedDDBot(plan.SrcDd);
                            for (int i = 0; i < 12; i++)
                            {
                                if (!Util.IsRunningFromDir(plan.SrcDd)) break;
                                System.Threading.Thread.Sleep(500);
                            }
                            if (Util.IsRunningFromDir(plan.SrcDd))
                            {
                                detail = "无法自动关闭 DDBOT（进程仍在运行，请手动退出后重试）。";
                                goto doneWork;
                            }
                        }
                        if (napWasRunning)
                        {
                            G.Log("迁移：正在安全退出 NapCat...");
                            Util.StopOwnedNapCat(plan.SrcNap);
                            for (int i = 0; i < 12; i++)
                            {
                                if (!Util.IsNapCatRunningFrom(plan.SrcNap)) break;
                                System.Threading.Thread.Sleep(500);
                            }
                            if (Util.IsNapCatRunningFrom(plan.SrcNap))
                            {
                                detail = "无法自动关闭 NapCat（进程仍在运行，请手动退出后重试）。";
                                goto doneWork;
                            }
                        }
                    }
                    ok = Migration.Execute(plan, delegate(string m) { G.Log("迁移：" + m); }, out detail);
                }
                catch (Exception ex) { detail = "迁移异常：" + ex.Message; }
            doneWork:
                try
                {
                    if (IsDisposed)
                    {
                        G.MigrationInProgress = false;
                        G.MaintenanceInProgress = false;
                        return;
                    }
                    BeginInvoke(new Action(delegate
                    {
                        self.Enabled = true;
                        FillFields();
                        if (ok)
                        {
                            G.CfgSet("ManagerHome", home);
                            Util.SaveCfg();
                            G.Log("迁移：成功。" + detail);
                            bool restartedAny = false;
                            MainForm mf = G.UiForm as MainForm;
                            if (mf != null && autoStop)
                            {
                                if (ddWasRunning) { mf.RestartDDBotSafe(); restartedAny = true; }
                                if (napWasRunning) { mf.RestartNapCatSafe(); restartedAny = true; }
                            }
                            G.MigrationInProgress = false;
                            if (restartedAny)
                            {
                                G.Log("迁移：正在在新目录自动拉起原运行组件，稍后恢复自动守护...");
                                Task.Run(delegate
                                {
                                    try { System.Threading.Thread.Sleep(4000); } catch { }
                                    G.MaintenanceInProgress = false;
                                    G.Log("迁移：自动拉起守护已恢复");
                                });
                            }
                            else
                            {
                                G.MaintenanceInProgress = false;
                            }
                            MessageBox.Show(detail + Environment.NewLine + Environment.NewLine +
                                (restartedAny ? "管理器正在新目录为您重新启动原组件，自动守护将在启动就绪后自动恢复。" : "组件当前未运行，可随时在主页手动启动。"),
                                "迁移完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            G.MigrationInProgress = false;
                            G.MaintenanceInProgress = false;
                            G.Log("迁移：失败。" + detail);
                            MessageBox.Show(detail, "迁移失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }));
                }
                catch
                {
                    G.MigrationInProgress = false;
                    G.MaintenanceInProgress = false;
                }
            });
        }

        internal void ShowOverlay(string holeKey, string tip) { ShowOverlay(new string[] { holeKey }, tip); }

        internal void ShowOverlay(string[] holeKeys, string tip) { ShowOverlay(holeKeys, tip, false); }

        // below=true：气泡放所有挖洞区域之下（尾巴朝上指 anchor）——目标上方被其他行占据时用
        //（如第 4 步 NapCat 行上方就是 DDBOT 行，气泡盖过去会让用户觉得"没放在 napcat 的地方"）
        internal void ShowOverlay(string[] holeKeys, string tip, bool below)
        {
            var holes = new List<Control>();
            foreach (string k in holeKeys)
                if (ctrls.ContainsKey(k) && ctrls[k] != null && !ctrls[k].IsDisposed) holes.Add(ctrls[k]);
            if (holes.Count == 0) return;
            overlayHoles = holes.ToArray();
            bubbleBelow = below;
            EnsureBubble();
            lastBubbleTip = tip;
            LayoutBubble();
            overlayTip.Visible = true;
            bubbleShown = true;
            overlayTip.BringToFront();
            // 🔴 分层遮罩立即同步 + 延迟一拍再同步（用户实测"首次进教程点检查更新无效、退出再进
            // 就正常"= 遮罩洞的时序问题）：首次 ShowOverlay 时页面可能刚切换、布局未落定，
            // 洞按旧坐标开 → 盖住目标；延后一拍用稳定坐标重开洞。
            Onboarding.UpdateShroud();
            try { BeginInvoke(new Action(delegate { LayoutBubble(); Onboarding.UpdateShroud(); })); } catch { }
        }

        /// 气泡是否处于"已要求显示"状态。不能用 overlayTip.Visible 判断：
        /// WinForms 里父窗体未 Show 时子控件的 Visible 恒为 false（回归不显示窗口）。
        internal bool BubbleShowing { get { return bubbleShown && overlayTip != null && !overlayTip.IsDisposed; } }
        /// 当前气泡文案（测试断言指向是否正确；不能叫 BubbleTip，会遮蔽同名控件类）
        internal string BubbleTipText { get { return lastBubbleTip; } }

        internal void HideOverlay()
        {
            bubbleShown = false;
            overlayHoles = null;
            if (overlayTip != null) overlayTip.Visible = false;
            Onboarding.UpdateShroud();   // 立即收起遮罩（不再误盖页面）
        }

        private void EnsureBubble()
        {
            if (overlayTip != null && !overlayTip.IsDisposed) return;
            overlayTip = new BubbleTip();
            // 🔴 气泡跳步按钮（用户需求：测试时前进/后退跳过步骤）——事件由 Onboarding 订阅
            overlayTip.PrevClicked += delegate { Onboarding.StepSkip(-1); };
            overlayTip.NextClicked += delegate { Onboarding.StepSkip(1); };
            overlayTip.Visible = false;
            Controls.Add(overlayTip);
        }

        // 气泡定位：默认优先目标上方（尾巴朝下指向目标）；bubbleBelow=true 强制放所有洞之下
        // （尾巴朝上指 anchor）。横向对准 anchor 中心并夹在窗内。窗口 Resize 时延迟重算。
        private bool bubbleBelow = false;
        private bool bubbleShown = false;   // 气泡是否已要求显示（与窗口可见性解耦，便于回归断言）

        private void LayoutBubble()
        {
            if (overlayTip == null || overlayHoles == null || overlayHoles.Length == 0) return;
            Control anchor = overlayHoles[0];
            if (anchor == null || anchor.IsDisposed) return;
            Rectangle tRect = RectangleToClient(anchor.RectangleToScreen(anchor.ClientRectangle));
            Size bs = BubbleTip.Measure(lastBubbleTip, 520);
            int maxBottom = 0;
            foreach (Control h in overlayHoles)
                if (h != null && !h.IsDisposed)
                {
                    Rectangle hr = RectangleToClient(h.RectangleToScreen(h.ClientRectangle));
                    if (hr.Bottom > maxBottom) maxBottom = hr.Bottom;
                }
            bool above;
            int by;
            if (bubbleBelow && maxBottom + bs.Height + 14 <= ClientSize.Height - 4)
            {
                above = false; by = maxBottom + 12;   // 所有洞之下，尾巴朝上
            }
            else
            {
                above = tRect.Top - bs.Height - 18 >= 4;
                by = above ? tRect.Top - 16 - bs.Height : tRect.Bottom + 16;
                if (!above && by + bs.Height > ClientSize.Height - 6) by = Math.Max(4, tRect.Top - 16 - bs.Height);
            }
            int bx = tRect.Left + tRect.Width / 2 - bs.Width / 2;
            if (bx < 6) bx = 6;
            if (bx + bs.Width > ClientSize.Width - 6) bx = Math.Max(6, ClientSize.Width - bs.Width - 6);
            overlayTip.TailDown = above;
            overlayTip.TargetClient = tRect;
            overlayTip.Text = lastBubbleTip;
            overlayTip.SetBounds(bx, by, bs.Width, bs.Height);
            overlayTip.UpdateRegion();
        }

        // 教程点击拦截（IMessageFilter）用的判定：当前步骤的目标控件集合
        internal Control[] CurrentHoles() { return overlayHoles; }
        internal bool BubbleContains(Control c) { return overlayTip != null && (c == overlayTip || overlayTip.Contains(c)); }
        internal Rectangle BubbleScreenRect()
        {
            return overlayTip != null && overlayTip.Visible
                ? overlayTip.RectangleToScreen(overlayTip.ClientRectangle)
                : Rectangle.Empty;
        }

        private TabPage NewPage(string title)
        {
            TabPage tp = new TabPage(title);
            tp.Padding = new Padding(8);
            tabs.TabPages.Add(tp);
            return tp;
        }

        private Label PageLabel(TabPage tp, int x, int y, int w, int h, string text)
        {
            Label l = new Label();
            l.Location = new Point(x, y); l.Size = new Size(w, h); l.Text = text;
            l.Font = new Font("Microsoft YaHei UI", 9);
            tp.Controls.Add(l);
            return l;
        }

        private Button PageButton(TabPage tp, int x, int y, int w, int h, string text)
        {
            Button b = new Button();
            b.Location = new Point(x, y); b.Size = new Size(w, h); b.Text = text;
            b.Font = new Font("Microsoft YaHei UI", 9);
            tp.Controls.Add(b);
            return b;
        }

        private void AddToggleItem(Control parent, string cfgKey, string label, bool defaultTrue, int x, int y, Color bgCol)
        {
            Label lbl = new Label
            {
                Text = label,
                Location = new Point(x, y + 2),
                Size = new Size(192, 22),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = MainForm.Fg,
                BackColor = bgCol
            };
            parent.Controls.Add(lbl);

            G.DarkToggleSwitch sw = new G.DarkToggleSwitch
            {
                Name = "Toggle_" + cfgKey,
                AccessibleName = label,
                Location = new Point(x + 196, y),
                Size = new Size(106, 24),
                BackColor = bgCol
            };
            parent.Controls.Add(sw);
            toggles[cfgKey] = sw;
            toggleDefaultTrue[cfgKey] = defaultTrue;
        }

        private int AddFields(TabPage page, string[][] defs)
        {
            return AddFieldsToContainer(page, 20, defs, MainForm.Card);
        }

        private int AddFieldsToContainer(Control parent, int startY, string[][] defs, Color labelBg)
        {
            int y = startY;
            foreach (string[] def in defs)
            {
                Label l = new Label
                {
                    Location = new Point(16, y + 2),
                    Size = new Size(156, 22),
                    Text = def[1],
                    Font = new Font("Microsoft YaHei UI", 9f),
                    ForeColor = MainForm.Fg,
                    BackColor = labelBg
                };
                parent.Controls.Add(l);
                TextBox tb = new TextBox();
                tb.Location = new Point(178, y);
                tb.Size = new Size(290, 24);
                if (def[0] == "DDBotDir" || def[0] == "NapCatDir" || def[0] == "DDScrDir" || def[0] == "DDScrUrls" || def[0] == "QrPngPath")
                    tb.Size = new Size(364, 24);
                tb.Font = new Font("Consolas", 9);
                parent.Controls.Add(tb);
                fields[def[0]] = tb;
                if (def[2] != null)
                {
                    string kind = def[2];
                    TextBox tbRef = tb;
                    Button bb = new Button();
                    bb.Location = new Point(tbRef.Right + 8, y); bb.Size = new Size(64, 24);
                    bb.Text = "浏览..."; bb.Font = new Font("Microsoft YaHei UI", 8.5f);
                    bb.Click += delegate {
                        if (kind == "dir")
                        {
                            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                            {
                                fbd.Description = "选择目录";
                                if (tbRef.Text.Length > 0 && Directory.Exists(tbRef.Text)) fbd.SelectedPath = tbRef.Text;
                                if (fbd.ShowDialog(FindForm() ?? (Control)this) == DialogResult.OK) tbRef.Text = fbd.SelectedPath;
                            }
                        }
                        else
                        {
                            using (OpenFileDialog ofd = new OpenFileDialog())
                            {
                                if (kind == "png") ofd.Filter = "PNG 图片|*.png|所有文件|*.*";
                                else ofd.Filter = "所有文件|*.*";
                                if (ofd.ShowDialog(FindForm() ?? (Control)this) == DialogResult.OK) tbRef.Text = ofd.FileName;
                            }
                        }
                    };
                    parent.Controls.Add(bb);
                }
                y += 32;
            }
            return y;
        }

        private void SyncToggleWidgetsFromCfg()
        {
            foreach (var kv in toggles)
            {
                bool defOn = toggleDefaultTrue.ContainsKey(kv.Key) && toggleDefaultTrue[kv.Key];
                string val = (G.CfgGet(kv.Key) ?? "").Trim();
                bool on = defOn ? (val != "0") : (val == "1");
                kv.Value.SetCheckedSilent(on);
            }
            if (recoverMaxNud != null)
            {
                int rm = 5;
                if (!int.TryParse((G.CfgGet("NapCatMaxRecover") ?? "").Trim(), out rm) || rm < 1 || rm > 50) rm = 5;
                recoverMaxNud.Value = rm;
            }
        }

        // Session completion already runs on the UI thread. General text fields live
        // in fields; ctrls contains tutorial targets, not the NapCatQQ textbox.
        internal void SyncNapCatQqFromSession(string qq, string previous)
        {
            TextBox box;
            if (!fields.TryGetValue("NapCatQQ", out box) || box == null || box.IsDisposed) return;
            // A user may be typing the next account while the HTTP result arrives.
            // Only replace a field that still represents the previous saved value.
            if (string.Equals(box.Text.Trim(), (previous ?? "").Trim(), StringComparison.Ordinal))
                box.Text = qq;
        }

        private void StepUpdateDays(int delta)
        {
            int cur = SelfUpdate.GetCheckIntervalDays();
            if (updateDaysBox != null)
            {
                int typed;
                if (int.TryParse((updateDaysBox.Text ?? "").Trim(), out typed)) cur = typed;
            }
            CommitUpdateDays(cur + delta, true);
        }

        private void ParseAndCommitUpdateDays(bool saveIni)
        {
            int val = SelfUpdate.CheckIntervalDays;
            if (updateDaysBox != null)
            {
                int parsed;
                if (int.TryParse((updateDaysBox.Text ?? "").Trim(), out parsed)) val = parsed;
            }
            CommitUpdateDays(val, saveIni);
        }

        private void CommitUpdateDays(int val, bool saveIni)
        {
            if (val < SelfUpdate.MinCheckIntervalDays) val = SelfUpdate.MinCheckIntervalDays;
            if (val > SelfUpdate.MaxCheckIntervalDays) val = SelfUpdate.MaxCheckIntervalDays;
            if (updateDaysBox != null && !updateDaysBox.IsDisposed)
            {
                string s = val.ToString();
                if (updateDaysBox.Text != s) updateDaysBox.Text = s;
            }
            G.CfgSet("ManagerUpdateIntervalDays", val.ToString());
            if (saveIni) Util.SaveCfg();
        }

        private void UpdateNapPwdStatus()
        {
            if (napPwdStatusLbl == null || napPwdStatusLbl.IsDisposed) return;
            bool hasInput = napPwdBox != null && !napPwdBox.IsDisposed && napPwdBox.Text.Length > 0;
            bool hasSaved = (G.CfgGet("NapCatPasswordMd5") ?? "").Trim().Length == 32;
            if (hasInput)
            {
                napPwdStatusLbl.Text = "待保存(MD5)";
                napPwdStatusLbl.ForeColor = MainForm.AccentSoft;
            }
            else if (napPwdCleared)
            {
                napPwdStatusLbl.Text = "已清除(待保存)";
                napPwdStatusLbl.ForeColor = Color.FromArgb(240, 173, 78);
            }
            else if (hasSaved)
            {
                napPwdStatusLbl.Text = "已保存(MD5)";
                napPwdStatusLbl.ForeColor = Color.FromArgb(97, 211, 156);
            }
            else
            {
                napPwdStatusLbl.Text = "未设置";
                napPwdStatusLbl.ForeColor = MainForm.FgDim;
            }
        }

        private void FillFields()
        {
            foreach (var kv in fields) kv.Value.Text = G.CfgGet(kv.Key);
            napPwdCleared = false;
            if (napPwdBox != null && !napPwdBox.IsDisposed) napPwdBox.Text = "";
            UpdateNapPwdStatus();
            upHomeDir.Text = G.CfgGet("ManagerHome");
            if (autoStartChk != null) autoStartChk.Checked = G.CfgGet("AutoStart") == "1";
            if (updateDaysBox != null) updateDaysBox.Text = SelfUpdate.GetCheckIntervalDays().ToString();
            SyncToggleWidgetsFromCfg();
            string m = G.CfgGet("GithubMirror");
            if (m == "auto") mirrorCombo.Text = "自动（测速延迟最低）";
            else if (m == "") mirrorCombo.Text = "直连（不使用镜像）";
            else mirrorCombo.Text = m;
            int mi = mirrorCombo.Items.IndexOf(mirrorCombo.Text);   // 匹配到预设项时同步选中态
            if (mi >= 0) mirrorCombo.SelectedIndex = mi;
            // 显示条数回填（bug95）
            Action<NumericUpDown, string, int> fillNud = delegate(NumericUpDown nud, string key, int min) {
                int cur;
                if (!int.TryParse(G.CfgGet(key).Trim(), out cur) || cur < min || cur > 100) cur = 5;
                if (cur < nud.Minimum) cur = (int)nud.Minimum;
                if (cur > nud.Maximum) cur = (int)nud.Maximum;
                nud.Value = cur;
            };
            if (ddCountNud != null) fillNud(ddCountNud, "DDBotShowCount", 2);
            if (napCountNud != null) fillNud(napCountNud, "NapCatShowCount", 1);
            if (qqCountNud != null) fillNud(qqCountNud, "QQShowCount", 1);
            try { if (mirrorCombo != null && !mirrorCombo.Focused) { mirrorCombo.SelectionStart = 0; mirrorCombo.SelectionLength = 0; } } catch { }
        }

        internal static bool ConfirmAndApplyFields(Dictionary<string, string> candidate, Func<string, bool> confirm)
        {
            var required = new Dictionary<string, string> {
                { "MailFrom", "发件邮箱" }, { "SmtpUser", "SMTP 账号" },
                { "SmtpPass", "SMTP 授权码" }, { "NotifyTo", "通知收件人" }
            };
            var missing = new List<string>();
            foreach (var kv in required)
            {
                string value;
                if (!candidate.TryGetValue(kv.Key, out value) || string.IsNullOrWhiteSpace(value)) missing.Add(kv.Value);
            }
            if (missing.Count > 0 && !confirm("以下项未填写，邮件将无法发送：\n" + string.Join("、", missing.ToArray()) + "\n\n仍要保存吗？")) return false;
            foreach (var kv in candidate) G.CfgSet(kv.Key, kv.Value);
            return true;
        }

        private void Save()
        {
            var candidate = fields.ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim());
            foreach (var kv in toggles) candidate[kv.Key] = kv.Value.Checked ? "1" : "0";
            if (recoverMaxNud != null) candidate["NapCatMaxRecover"] = ((int)recoverMaxNud.Value).ToString();
            bool napPwdUpdated = false, napPwdWasCleared = false;
            if (napPwdBox != null && !napPwdBox.IsDisposed)
            {
                if (napPwdBox.Text.Length > 0)
                {
                    candidate["NapCatPasswordMd5"] = Util.Md5Hex(napPwdBox.Text);
                    napPwdUpdated = true;
                }
                else if (napPwdCleared)
                {
                    candidate["NapCatPasswordMd5"] = "";
                    napPwdWasCleared = true;
                }
            }
            if (!ConfirmAndApplyFields(candidate, delegate(string prompt)
            {
                return MessageBox.Show(prompt, "配置不完整", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
            })) return;
            if (napPwdUpdated)
            {
                if (napPwdBox != null && !napPwdBox.IsDisposed) napPwdBox.Text = "";
                napPwdCleared = false;
                UpdateNapPwdStatus();
                G.Log("已更新 NapCat QQ 密码摘要（仅保存 MD5，不存明文）");
            }
            else if (napPwdWasCleared)
            {
                napPwdCleared = false;
                UpdateNapPwdStatus();
                G.Log("已清除 NapCat QQ 登录密码配置");
            }
            if (autoStartChk != null) G.CfgSet("AutoStart", autoStartChk.Checked ? "1" : "0");
            // 镜像下拉保存：🔴 必须按文本匹配而非 SelectedItem——FillFields 用 .Text 回填时
            // SelectedItem=null，「直连」会被误判成 auto（轮1-A 白盒抓到）
            string mt = mirrorCombo.Text.Trim();
            if (mt == "自动（测速延迟最低）" || mt.Length == 0) G.CfgSet("GithubMirror", "auto");
            else if (mt == "直连（不使用镜像）") G.CfgSet("GithubMirror", "");
            else if (mt.StartsWith("http://") || mt.StartsWith("https://")) G.CfgSet("GithubMirror", mt.TrimEnd('/') + "/");
            else if (mt.Contains(".") && !mt.Contains(" ")) G.CfgSet("GithubMirror", "https://" + mt.TrimEnd('/') + "/");   // 域名形态补全 https 前缀
            else G.Log("镜像配置未识别（" + mt + "），保留原值 " + G.CfgGet("GithubMirror"));   // 🔴 不再静默改 auto 丢掉用户输入
            G.CfgSet("ManagerHome", upHomeDir.Text.Trim());
            ParseAndCommitUpdateDays(false);
            bool iniChanged;
            if (!Util.SaveCfgWithStatus(out iniChanged)) return;
            G.Log(iniChanged ? "配置已保存到 " + G.IniPath : "配置内容相同，未改动 " + G.IniPath);
            bool notifyChanged;
            if (Util.WriteNotifyConfWithStatus(out notifyChanged))
            {
                string cp = Util.GetNotifyConfPath();
                G.Log(notifyChanged ? "已同步配置到 " + cp : "通知配置内容相同，未改动 " + cp);
            }
            else G.Log("notify.conf 同步失败（请确认 DDBOT 目录已配置）");
            Util.ResolveAllPaths();
            if (autoStartChk != null) Util.SetAutoStart(autoStartChk.Checked);
            // 中继原本运行中才重建，保持用户手动关闭状态
            if (Net.RelayRunning && Net.RelayListener != null && Net.RelayListener.IsListening)
            {
                Net.RelayStart(false);
            }
            G.Log("保存并同步完成");
        }

        // ================= 镜像测速（语义定版：测速=无条件全测，bug 43） =================
        private void RunMirrorSpeed(bool pick)
        {
            // 测速 = 直连 + 全部预设，与当前下拉选择无关；只有「自动选择」才帮忙挑最低
            List<string> targets = new List<string> { "" };
            targets.AddRange(MirrorPresets);
            G.Log(string.Format("镜像测速中（后台执行 {0} 个目标，结果标注在下拉条目右侧）...", targets.Count));
            Net.MirrorSpeedTest(targets, pick);
        }

        // 下拉列表深色重绘用的共享画刷（系统 popup 白底改不掉，OwnerDraw 逐条自绘深色）
        static readonly SolidBrush PopupBack = new SolidBrush(MainForm.Card);
        static readonly SolidBrush PopupSel = new SolidBrush(MainForm.Accent);
        static readonly SolidBrush PopupFg = new SolidBrush(MainForm.Fg);
        static readonly SolidBrush PopupFgSel = new SolidBrush(Color.White);

        private void MirrorDrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            string text = mirrorCombo.Items[e.Index].ToString();
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            e.Graphics.FillRectangle(sel ? PopupSel : PopupBack, e.Bounds);   // 深色列表（系统白底不可接受）
            e.Graphics.DrawString(text, mirrorCombo.Font, sel ? PopupFgSel : PopupFg, e.Bounds.X, e.Bounds.Y);
            int lat;
            string key = text.TrimEnd('/');
            if (text.StartsWith("直连")) { MirrorLatency.TryGetValue("", out lat); bool has = MirrorLatency.ContainsKey(""); if (has) DrawLatency(e, lat); }
            else
            {
                foreach (var kv in MirrorLatency)
                {
                    if (kv.Key.Length > 0 && key.EndsWith(kv.Key.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                    { DrawLatency(e, kv.Value); break; }
                }
            }
            if (sel) e.DrawFocusRectangle();
        }

        private void DrawLatency(DrawItemEventArgs e, int lat)
        {
            string label = lat < 0 ? "失败" : lat + "ms";
            Color col = lat >= 0 && lat < 800 ? Color.Green : lat >= 0 && lat < 2500 ? Color.Goldenrod : Color.Red;
            using (SolidBrush b2 = new SolidBrush(col))
            using (Font f2 = new Font("Consolas", 8))
            {
                SizeF sz = e.Graphics.MeasureString(label, f2);
                e.Graphics.DrawString(label, f2, b2, e.Bounds.Right - sz.Width - 6, e.Bounds.Y);
            }
        }

        /// 版本下拉显示条数输入框（bug95 用户定版：默认 5，可自定义 1~50）。
        /// 值变更即时落盘（与 ddVariantChk 同语义），下次「检查更新」生效。
        private NumericUpDown NewCountNud(TabPage tp, int x, int y, string tip, int min, string iniVal)
        {
            var nud = new NumericUpDown();
            nud.Location = new Point(x, y + 1); nud.Size = new Size(56, 22);
            nud.Minimum = min; nud.Maximum = 100; nud.Increment = 1;
            nud.TextAlign = HorizontalAlignment.Center;
            nud.Font = new Font("Consolas", 9);
            int cur;
            if (!int.TryParse((iniVal ?? "").Trim(), out cur) || cur < min || cur > 100) cur = 5;
            nud.Value = cur;
            if (uiTip == null) uiTip = new ToolTip();
            uiTip.SetToolTip(nud, tip);
            nud.ValueChanged += delegate {
                string key = null;
                if (nud == ddCountNud) key = "DDBotShowCount";
                else if (nud == napCountNud) key = "NapCatShowCount";
                else if (nud == qqCountNud) key = "QQShowCount";
                if (key != null) { G.CfgSet(key, nud.Value.ToString()); Util.SaveCfg(); }
            };
            tp.Controls.Add(nud);
            return nud;
        }

        // ================= 版本下拉（模糊检索 + OwnerDraw 日期） =================
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        // 🔴 ComboBox 下拉箭头按钮区是系统主题绘制（亮色主题下永久白块，BackColor/FlatStyle 都改不掉
        // ——用户实测）；用同父容器的深色小 Panel 精确覆盖箭头区 + 自绘三角，点击展开/收起下拉。
        private static void CoverComboArrow(Control parent, ComboBox c)
        {
            // 四边 1px 深色"擦除线"：盖住 ComboBox 的系统浅色边框（FlatStyle 也改不掉边框色）
            Color page = MainForm.Card;
            Action<int, int, int, int> line = delegate(int x, int y, int w, int h)
            {
                Panel l = new Panel();
                l.BackColor = page;
                l.Location = new Point(x, y); l.Size = new Size(w, h);
                l.Tag = c;   // 🔴 附属覆盖物标记归属 combo——教程点击拦截据此随目标控件放行
                parent.Controls.Add(l); l.BringToFront();
            };
            // 🔴 边框线画在 combo 客户区边缘内侧——外部线盖不住（实测），必须盖内部 1px
            line(c.Left, c.Top, c.Width, 1);                      // 内上
            line(c.Left, c.Top + c.Height - 1, c.Width, 1);       // 内下
            line(c.Left, c.Top, 1, c.Height);                     // 内左
            line(c.Left + c.Width - 1, c.Top, 1, c.Height);       // 内右
            line(c.Left - 1, c.Top - 1, c.Width + 2, 1);          // 外上
            line(c.Left - 1, c.Top + c.Height, c.Width + 2, 1);   // 外下
            line(c.Left - 1, c.Top - 1, 1, c.Height + 2);         // 外左
            line(c.Left + c.Width, c.Top - 1, 1, c.Height + 2);   // 外右
            Panel p = new Panel();
            p.Tag = c;   // 🔴 同上（否则教程期间点箭头被拦截——"教程里下拉无法点击"根因）
            p.Size = new Size(20, c.Height - 2);
            p.Location = new Point(c.Left + c.Width - 20, c.Top + 1);
            p.BackColor = MainForm.Deep;
            p.Cursor = Cursors.Hand;
            p.Paint += delegate(object s2, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(MainForm.Fg))
                    e.Graphics.FillPolygon(b, new Point[] { new Point(6, 8), new Point(14, 8), new Point(10, 14) });
            };
            p.MouseEnter += delegate { p.BackColor = MainForm.NavHover; };
            p.MouseLeave += delegate { p.BackColor = MainForm.Deep; };
            p.Click += delegate
            {
                // 🔴 展开必须走命令式消息 CB_SHOWDROPDOWN（原生箭头按钮即此命令，无焦点要求）：
                // 直接设 DroppedDown 属性在未聚焦时"展开即折叠"（失活规则），Focus 方案也不稳
                try
                {
                    G.Log("[探针] 箭头覆盖块被点击，调用 CB_SHOWDROPDOWN=" + (c.DroppedDown ? 0 : 1));
                    SendMessage(c.Handle, 0x014F /*CB_SHOWDROPDOWN*/, (IntPtr)(c.DroppedDown ? 0 : 1), IntPtr.Zero);
                    G.Log("[探针] CB_SHOWDROPDOWN 已发送，DroppedDown=" + c.DroppedDown);
                }
                catch (Exception ex) { G.Log("[探针] 箭头点击异常: " + ex.Message); }
            };
            parent.Controls.Add(p);
            p.BringToFront();
        }

        private ComboBox NewVerCombo(TabPage tp, int y, int w, string selVar)
        {
            ComboBox c = new ComboBox();
            c.Location = new Point(178, y); c.Size = new Size(w, 24);
            c.DropDownStyle = ComboBoxStyle.DropDown;
            c.Font = new Font("Consolas", 9);
            // 🔴 OwnerDrawVariable + MeasureItem：描述过长时折行；并为右侧日期预留宽度（用户要求不遮挡日期）
            c.DrawMode = DrawMode.OwnerDrawVariable;
            c.ItemHeight = 20;
            c.DropDownWidth = 540;   // 下拉面板比控件宽，给长版本描述留出空间
            // 🔴 变高条目必须关掉 IntegralHeight：否则下拉总高按固定行高取整，底部条目被裁
            c.IntegralHeight = false;
            c.DropDownHeight = 300;   // 🔴 不能写死：条目越多内容越高，写死会裁掉最后几条（见 FillVerDropDown 自适应）
            ComboState st = new ComboState { Busy = false, List = null, SelVar = selVar };
            c.Tag = st;
            c.DropDown += delegate { G.DarkenComboPopup(c.Handle); };   // 弹出列表滚动条暗色
            c.TextChanged += delegate
            {
                if (st.Busy) return;
                st.Busy = true;
                try
                {
                    string q = c.Text;
                    // 🔴 过滤基准必须是主列表（PS 版 $sync[listVar] 语义）——用 st.List 自身会在
                    //    第一次收窄后永久丢失全量，且清空输入框无法恢复
                    List<VerEntry> list;
                    if (st.SelVar == "DDBotSel") list = Versions.DDList;
                    else if (st.SelVar == "NapCatSel") list = Versions.NapList;
                    else list = Versions.QQList;
                    VerEntry hit = null;
                    if (list != null && list.Count > 0)
                    {
                        // 文本与某个条目**完全一致** = 用户在下拉里选中了它，而不是在检索。
                        // 此时必须恢复完整列表：否则整条 label 会被当成检索词，列表收窄成只剩
                        // 这一条，用户再次展开下拉就看不到其他版本（实测弹窗只剩 1 行）。
                        VerEntry exact = list.FirstOrDefault(e => e.Label == q);
                        if (exact != null)
                        {
                            int keep = list.IndexOf(exact);
                            c.Items.Clear();
                            foreach (var e in list) c.Items.Add(e.Label);
                            st.List = list;
                            c.Text = q;
                            if (keep >= 0) { try { c.SelectedIndex = keep; } catch { } }
                            SetGlobalSel(st.SelVar, exact);
                            if (st.SelVar == "NapCatSel") Versions.StartNapQQProbe(exact.Tag);
                            return;
                        }
                        List<VerEntry> matched = q.Length == 0 ? list :
                            list.Where(e => e.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                        hit = list.FirstOrDefault(e => e.Label == q);
                        int pos = c.SelectionStart;
                        c.Items.Clear();
                        foreach (var m in matched) c.Items.Add(m.Label);
                        // DrawItem 按 index 从 Tag.list 取日期——重建 Items 后必须同步，否则日期错位
                        st.List = matched;
                        c.Text = q;
                        try { c.SelectionStart = pos; c.SelectionLength = 0; } catch { }
                        if (q.Length > 0 && matched.Count > 0) { try { c.DroppedDown = true; } catch { } }
                    }
                    SetGlobalSel(st.SelVar, hit);
                    if (st.SelVar == "NapCatSel" && hit != null)
                        Versions.StartNapQQProbe(hit.Tag);
                }
                finally { st.Busy = false; }
            };
            c.DrawItem += VerDrawItem;
            c.MeasureItem += VerMeasureItem;
            // 🔴 每次展开前按**当前内容真实高度**重设面板高度（OwnerDrawVariable 的高度是惰性填充的，
            //    列表变化后不重算就会按旧高度裁掉最后几条——用户三次反馈"没解决"的根因）
            c.DropDown += delegate { FitVerDropDown(c); };
            tp.Controls.Add(c);
            CoverComboArrow(tp, c);   // 覆盖系统箭头白块
            return c;
        }

        // 右侧日期列宽——🔴 用固定样本测量，**绝不读 st.List**：
        //    Windows 在 Items.Add 过程中就会发 WM_MEASUREITEM，而 FillCombo 是"先填 Items 后赋 st.List"，
        //    此刻 st.List 仍为 null → 预留算成 0 → 按全宽测出「1 行」，实际绘制「2 行」→
        //    多出的那行溢出到下一行条目被盖住（用户实测：换行文字被下一行遮挡大半）。bug 71
        private static int _verReserveW = 0;
        private static int VerReserveWidth()
        {
            if (_verReserveW == 0)
            {
                using (Font f2 = new Font("Consolas", 8))
                    _verReserveW = TextRenderer.MeasureText("0000-00-00", f2, new Size(int.MaxValue, int.MaxValue),
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 16;
            }
            return _verReserveW;
        }

        /// 文本可用的换行宽度——🔴 测量与绘制共用这一个宽度（且与 st.List 无关、与条目下标无关），
        /// 保证「测出的行数」==「实际画出的行数」，高度足够包住全部文字
        private static int VerWrapWidth(ComboBox c)
        {
            // 扣掉垂直滚动条宽度：条目多时下拉出现滚动条会占宽度，按全宽测量会少算一行
            int w = c.DropDownWidth - SystemInformation.VerticalScrollBarWidth - VerReserveWidth() - 10;
            return w < 60 ? 60 : w;
        }

        /// 每条描述最多展示的行数（用户定版）——超出部分折成第 3 行并以 … 结尾，绝不无限向下生长
        private const int VerMaxLines = 3;

        /// 🔴 bug90（2026-10-11 用户实测"给了三行高度却 1 行就省略号"）：
        ///   "3 行放不放得下"的判定**绝不能用 单行高×N 乘法推算**——GDI WordBreak 多行实测高度
        ///   每行带行距，比 SingleLine×N 高 1~2px/行，3 行文本永远被误判"放不下"，一路截成 1~2 行。
        ///   正确做法（项目教训 bug75 的延伸）：**用真实换行符构造 N 行样本，实测 N 行高度 H3 作基准**；
        ///   全文与截短候选都跟 H3 比，完全消除乘法/除法推算。测量与绘制仍共用本函数 + 同一 Font。
        internal static string VerClipText(string text, int wrapW, Font font)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int maxH = VerNLineHeight(font, VerMaxLines);
            Size full = TextRenderer.MeasureText(text, font, new Size(wrapW, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            if (full.Height <= maxH) return text;      // 3 行内放得下——原样显示（用户要求：显示完全则不管）
            for (int cut = 1; cut < text.Length; cut++)
            {
                string cand = text.Substring(0, text.Length - cut).TrimEnd() + "…";
                Size sz = TextRenderer.MeasureText(cand, font, new Size(wrapW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                if (sz.Height <= maxH) return cand;    // 三行都放不下才截到 ≤3 行
            }
            return "…";
        }

        /// 实测 N 行文本的真实高度（含行距）：用真实换行符强制 N 行的窄样本，宽度约束同下拉。
        internal static int VerNLineHeight(Font font, int lines)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < lines; i++) { if (i > 0) sb.Append('\n'); sb.Append("国"); }
            Size sz = TextRenderer.MeasureText(sb.ToString(), font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            return sz.Height > 0 ? sz.Height : lines * 15;
        }

        /// 裁剪后文本的**实测**高度（含上下余量）——高度一律用实测值，不用「行数 × 字高」推算，
        /// 裁剪后文本的实测高度（保留给可能的按行高度需求；当前条目统一 3 行高，见 VerFixedItemHeight）
        internal static int VerTextHeight(string text, int wrapW, Font font)
        {
            Size sz = TextRenderer.MeasureText(text, font, new Size(wrapW, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            int h = sz.Height + 12;    // 上下各留 6px，末行绝不会贴边
            return h < 22 ? 22 : h;
        }

        /// 🔴 用户定版 2026-10-10：所有条目**统一 3 行高**（此前按文本实际行数 1~3 行浮动，
        ///   观感不齐且 2 行条目文字贴边）。高度 = **实测 3 行真实高度**（VerNLineHeight，含行距）
        ///   + 12px 上下余量——同样不做乘法推算（bug90 同源）；短文本 VerticalCenter 居中。
        internal static int VerFixedItemHeight(Font font)
        {
            int h = VerNLineHeight(font, VerMaxLines) + 12;
            return h < 22 ? 22 : h;
        }

        private void VerMeasureItem(object sender, MeasureItemEventArgs e)
        {
            ComboBox c = sender as ComboBox;
            if (c == null || e.Index < 0 || e.Index >= c.Items.Count) { e.ItemHeight = 22; return; }
            string shown = VerClipText(c.Items[e.Index].ToString(), VerWrapWidth(c), c.Font);
            e.ItemHeight = VerTextHeight(shown, VerWrapWidth(c), c.Font);   // 🔴 bug96：按文字实际行数可变（1~3 行）
        }

        private void VerDrawItem(object sender, DrawItemEventArgs e)
        {
            ComboBox c = sender as ComboBox;
            if (c == null || e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            e.Graphics.FillRectangle(sel ? PopupSel : PopupBack, e.Bounds);   // 深色列表（系统白底不可接受）
            Color fore = sel ? Color.White : MainForm.Fg;
            int reserve = VerReserveWidth();
            int w = VerWrapWidth(c);
            // 描述：与 MeasureItem **同一个裁剪函数 + 同一个 Font**（最多 3 行，超出以 … 结尾）
            string text = VerClipText(c.Items[e.Index].ToString(), w, c.Font);
            TextRenderer.DrawText(e.Graphics, text, c.Font,
                new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 5, w, e.Bounds.Height - 10), fore,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top
                | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            // 日期：右对齐、垂直居中（独立区域）；🔴 选中时用浅色（深蓝底上 Gray 看不清）
            ComboState st = c.Tag as ComboState;
            if (st != null && st.List != null && e.Index < st.List.Count && !string.IsNullOrEmpty(st.List[e.Index].Date))
            {
                Color dc = sel ? Color.FromArgb(216, 213, 242) : MainForm.AccentSoft;   // 日期紫系（主题统一，替代旧蓝）
                using (Font f2 = new Font("Consolas", 8.5f))
                    TextRenderer.DrawText(e.Graphics, st.List[e.Index].Date, f2,
                        new Rectangle(e.Bounds.Right - reserve, e.Bounds.Y, reserve - 4, e.Bounds.Height),
                        dc,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (sel) e.DrawFocusRectangle();
        }

        private static void SetGlobalSel(string selVar, VerEntry hit)
        {
            if (selVar == "DDBotSel") Versions.DDBotSel = hit;
            else if (selVar == "NapCatSel") Versions.NapCatSel = hit;
            else if (selVar == "QQSel") Versions.QQSel = hit;
        }

        private void FillCombo(ComboBox c, List<VerEntry> list, string selVar, string keepLabel)
        {
            ComboState st = c.Tag as ComboState;
            if (st != null) st.Busy = true;   // 🔴 填充期间挂起过滤器（bug 40）
            try
            {
                c.Items.Clear();
                if (list != null && list.Count > 0)
                {
                    // 🔴 先赋 st.List 再填 Items：Windows 会在 Items.Add 期间就发 WM_MEASUREITEM，
                    //    此时清单还没对上号会让日期列/测量拿不到数据（bug 71 的成因之一）
                    if (st != null) st.List = list;
                    foreach (var e in list) c.Items.Add(e.Label);
                    FitVerDropDown(c);
                    VerEntry pick = list[0]; string pickLabel = list[0].Label;
                    if (!string.IsNullOrEmpty(keepLabel))
                    {
                        var hit = list.FirstOrDefault(e => e.Label == keepLabel);
                        if (hit != null) { pick = hit; pickLabel = keepLabel; }
                    }
                    c.Text = pickLabel;
                    try { c.SelectionStart = c.Text.Length; c.SelectionLength = 0; } catch { }
                    SetGlobalSel(selVar, pick);
                    if (selVar == "NapCatSel" && pick != null) Versions.StartNapQQProbe(pick.Tag);
                }
                else
                {
                    c.Text = "";
                    SetGlobalSel(selVar, null);
                }
            }
            finally { if (st != null) st.Busy = false; }
        }

        /// 按**实际内容总高**设置下拉面板高度。
        /// 🔴 实测（bug 76）：`DrawMode=OwnerDrawVariable` 时 WinForms **会忽略 DropDownHeight 上限**，
        ///    弹出高度由内部固定行高逻辑决定（设 128 实测只有 80；IntegralHeight true/false 都一样）。
        ///    所以**不要指望 DropDownHeight 能装下全部条目**——正确做法是：
        ///    ① 把请求高度设成内容总高（能放下时尽量全放）；② 放不下的由**滚动条**承接，
        ///    保证最后一条可滚到、且每条内部不裁切（这才是用户真正要的"看得全"）。
        private static void FitVerDropDown(ComboBox c)
        {
            try
            {
                int total = 0;
                for (int i = 0; i < c.Items.Count; i++)
                {
                    int h = c.GetItemHeight(i);
                    if (h <= 0) h = 22;
                    total += h;
                }
                if (total <= 0) return;
                Screen sc = Screen.FromControl(c);
                int maxH = sc.WorkingArea.Height - 120;
                if (maxH < 160) maxH = 160;
                c.DropDownHeight = Math.Min(total + 8, maxH);
            }
            catch { }
        }

        // ================= 静态入口（供主窗定时器/版本模块调用） =================
        private static VerLists MakeSnapshot()
        {
            return new VerLists { Dd = Versions.DDList, Nap = Versions.NapList, Qq = Versions.QQList, QqAll = Versions.QQListAll, NapMinQQ = Versions.SelNapMinQQ };
        }

        public static void ApplyVerLists(VerLists vl, string oldDD, string oldNap)
        {
            if (Instance == null || Instance.IsDisposed) return;
            Instance.FillCombo(Instance.ddVerCombo, vl.Dd, "DDBotSel", oldDD);
            Instance.FillCombo(Instance.napVerCombo, vl.Nap, "NapCatSel", oldNap);
            bool ignore = Instance.qqIgnoreChk.Checked;
            var qqUse = Versions.FilterQQList(vl.NapMinQQ, ignore);
            Versions.QQList = qqUse;
            Instance.FillCombo(Instance.qqCombo, qqUse, "QQSel", "");
        }

        public static void FillQQCombo(List<VerEntry> list, string keep)
        {
            if (Instance == null || Instance.IsDisposed) return;
            Instance.FillCombo(Instance.qqCombo, list, "QQSel", keep);
        }

        public static void SetVerLabelText(string t)
        {
            if (Instance == null || Instance.IsDisposed) return;
            Instance.verLabel.Text = t;
        }

        public static void ApplyMirrorSpeed(Dictionary<string, int> ms)
        {
            MirrorLatency = ms;
            if (Instance != null && !Instance.IsDisposed) Instance.mirrorCombo.Invalidate();
        }

        public static void ApplyMirrorPick(string p)
        {
            bool isDirect = string.IsNullOrEmpty(p) || p == "直连（不使用镜像）";
            BestMirror = isDirect ? "" : p;
            if (Instance != null && !Instance.IsDisposed)
            {
                string disp = isDirect ? "直连（不使用镜像）" : p;
                Instance.mirrorCombo.Text = disp;
                int idx = Instance.mirrorCombo.Items.IndexOf(disp);
                if (idx >= 0) Instance.mirrorCombo.SelectedIndex = idx;
            }
        }

        /// 切到「机器人订阅」页（教程对话框的『去订阅页』按钮用）
        public static void SelectSubPage()
        {
            if (Instance == null || Instance.IsDisposed) return;
            foreach (TabPage c in Instance.tabs.TabPages)
                if (c.Text == "机器人订阅") { Instance.tabs.SelectedTab = c; break; }
        }

        public static bool QQIgnoreChecked()
        {
            return Instance != null && !Instance.IsDisposed && Instance.qqIgnoreChk.Checked;
        }

        private void UpdateVariantChkText()
        {
            ddVariantChk.Text = ddVariantChk.Checked ? "CGO 版(内置FFmpeg)" : "CLI 版(需自备ffmpeg)";   // Beta 缩短（原文案被数字框挤截）
        }

        /// 当前选择的安装变体是否为 CGO（复选框偏好；默认 cgo）
        public static bool DDBotUseCgo()
        {
            return !G.CfgGet("DDBotVariant").Trim().Equals("cli", StringComparison.OrdinalIgnoreCase);
        }

        /// 由程序设置变体复选框（ffmpeg 检查要切到 CGO 重装时用）
        public static void SetDDBotVariant(bool cgo)
        {
            G.CfgSet("DDBotVariant", cgo ? "cgo" : "cli");
            Util.SaveCfg();
            if (Instance != null && !Instance.IsDisposed && Instance.ddVariantChk != null)
            {
                Instance.ddVariantChk.Checked = cgo;
                Instance.UpdateVariantChkText();
            }
        }

        /// 切到「版本更新」页
        public static void SelectVerPage()
        {
            if (Instance == null || Instance.IsDisposed) return;
            foreach (TabPage c in Instance.tabs.TabPages)
                if (c.Text == "版本更新") { Instance.tabs.SelectedTab = c; break; }
        }

        public string DDVerComboText() { return ddVerCombo.Text; }
        public string NapVerComboText() { return napVerCombo.Text; }
        public string QQVerComboText() { return qqCombo.Text; }

        // 🔴 同步的是 tp1 的组件目录字段（PS 版语义）——写成主目录框会让 ManagerHome 被组件子目录腐蚀
        public static void SyncInstallTargetBox(string key, string dir)
        {
            if (Instance == null || Instance.IsDisposed) return;
            TextBox tb;
            if (Instance.fields.TryGetValue(key, out tb)) tb.Text = dir;
        }

        // 主目录强引导（用户原则：未设置时必须引导指定，取消=中止安装）
        public static bool EnsureManagerHome()
        {
            string home = G.CfgGet("ManagerHome");
            bool homeOk = !string.IsNullOrEmpty(home) && Directory.Exists(home);
            if (!homeOk && Instance != null && !Instance.IsDisposed)
            {
                string t = Instance.upHomeDir.Text.Trim();
                if (t.Length > 0 && Directory.Exists(t))
                {
                    G.CfgSet("ManagerHome", t);
                    Util.SaveCfg();
                    G.Log("已从设置页输入框读取主目录: " + t);
                    homeOk = true;
                }
            }
            if (homeOk) return true;
            MessageBox.Show("尚未设置安装主目录，此项必填（下载的安装包/压缩包统一存放在 主目录\\DDMdownload）。\n\n请在接下来弹出的对话框中选择一个文件夹作为主目录；\n也可以在对话框中【新建文件夹】（例如新建 DDBOTManager）。",
                "需要选择主目录", MessageBoxButtons.OK, MessageBoxIcon.Information);
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择或新建主目录文件夹（组件与配置将统一放在这里）";
                fbd.ShowNewFolderButton = true;
                Form owner = (Instance != null && !Instance.IsDisposed) ? Instance.FindForm() : Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;   // 🔴 嵌入模式 owner 须顶层主窗
                if (fbd.ShowDialog(owner) != DialogResult.OK) return false;
                string h = fbd.SelectedPath;
                if (string.IsNullOrEmpty(h)) return false;
                G.CfgSet("ManagerHome", h);
                Util.SaveCfg();
                if (Instance != null && !Instance.IsDisposed) Instance.upHomeDir.Text = h;
                G.Log("已设置安装主目录: " + h);
                return true;
            }
        }

        // 镜像解析：自动→缓存最优（无缓存=直连并提示）；直连→""；URL→原样
        public static string ResolveMirror()
        {
            string m = G.CfgGet("GithubMirror");
            if (m == "auto")
            {
                if (BestMirror != null && BestMirror.Length > 0) return BestMirror;
                G.Log("镜像为「自动」但尚未测速，本次直连下载（可点『测速/自动选择』后重试）");
                return "";
            }
            if (m == "") return "";
            return m;
        }

        /// 「自动」镜像的实测选源：
        /// 1）先强制实时检查并处理系统代理（残留死代理先绕过、活代理先确认可用）；
        /// 2）代理处理完毕后，再把「直连 + 全部预设镜像」并发测延迟，选最快源写回配置并同步下拉。
        public static void EnsureAutoMirrorPicked()
        {
            if (!string.Equals((G.CfgGet("GithubMirror") ?? "").Trim(), "auto", StringComparison.OrdinalIgnoreCase)) return;

            string pKey;
            bool pDead;
            bool pActive = Util.ProbeSystemProxyNow(out pKey, out pDead);
            if (pDead)
                G.Log("自动选源：检测到残留代理 " + pKey + " 不可用，已自动绕过，开始测速选最快镜像…");
            else if (pActive)
                G.Log("自动选源：检测到系统代理 " + pKey + " 正常，开始对比直连与各镜像延迟…");
            else
                G.Log("自动选源：未开启系统代理，开始对比直连与各镜像延迟…");

            List<string> targets = new List<string> { "" };
            targets.AddRange(MirrorPresets);
            var res = Net.MirrorSpeedTestSync(targets, true);
            foreach (var kv in res) MirrorLatency[kv.Key] = kv.Value;
            string best = null; int bestMs = int.MaxValue;
            foreach (var kv in res)
                if (kv.Value >= 0 && kv.Value < bestMs) { bestMs = kv.Value; best = kv.Key; }
            if (best == null)
            {
                G.Log("  所有下载源测速失败，暂时保持「自动」（下载时会自动逐个源重试）");
                return;
            }
            G.CfgSet("GithubMirror", best);
            Util.SaveCfg();
            BestMirror = best;
            G.Log("  最快下载源：" + (best.Length == 0 ? "直连" : best) + "（" + bestMs + "ms），已自动保存并应用");
            ConfigForm f = Instance;
            if (f != null && !f.IsDisposed) f.SyncMirrorComboText();
        }

        // 下拉显示与 ini 同步（EnsureAutoMirrorPicked 从后台线程写回后刷新 UI）
        internal void SyncMirrorComboText()
        {
            try
            {
                G.Ui(delegate
                {
                    string m = (G.CfgGet("GithubMirror") ?? "").Trim();
                    string target = m.Length == 0 ? "直连（不使用镜像）"
                        : (m.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "自动（测速延迟最低）" : m);
                    bool matched = false;
                    foreach (object it in mirrorCombo.Items)
                    {
                        if (it.ToString().TrimEnd('/') == target.TrimEnd('/'))
                        {
                            mirrorCombo.SelectedItem = it;
                            matched = true;
                            break;
                        }
                    }
                    if (!matched) mirrorCombo.Text = target;
                });
            }
            catch { }
        }

        // ================= GitHub 登录获取（Device Flow） =================
        private void OnTokenLoginClick()
        {
            if (G.DevFlowBusy)
            {
                if (MessageBox.Show("正在等待浏览器授权中。取消当前流程并重新开始？", "GitHub 登录",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    G.DevFlowCancel = true;
                    G.Log("GitHub 登录：已请求取消本次授权");
                }
                return;
            }
            string cid = Util.GetGithubClientId();
            if (cid.Length == 0)
            {
                cid = ShowClientIdDialog("");
                if (cid == null) return;
            }
            Net.StartDeviceFlow(cid);
        }

        // GitHub 授权向导（措辞按真实流程：先登录 GitHub 再创建应用）
        /// R63（#4888-2 ③）：手动更新输入框——返回用户填的 URL 或本地 zip 路径，取消返回 null
        public static string ShowManualNapCatDialog()
        {
            Form owner = (Instance != null && !Instance.IsDisposed) ? Instance.FindForm() : Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
            string result = null;
            using (Form dlg = new Form())
            {
                dlg.Text = "NapCat 手动更新";
                dlg.ClientSize = new Size(560, 236);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false; dlg.MinimizeBox = false; dlg.ShowInTaskbar = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.Font = new Font("Microsoft YaHei UI", 9f);
                Label tip = new Label();
                tip.Location = new Point(16, 14); tip.Size = new Size(528, 102);
                tip.Font = new Font("Microsoft YaHei UI", 8.8f);
                tip.Text = "如果「检查更新」拉不到 NapCat，可以手动提供 zip 安装包：\n\n"
                    + "1. 粘贴下载链接（http / https 结尾的 .zip），软件自动下载\n"
                    + "2. 点右侧「选本地包...」选电脑里下好的 zip，直接安装不联网\n\n"
                    + "安装会自动备份旧版并保留你的 config 配置。";
                dlg.Controls.Add(tip);
                TextBox tb = new TextBox();
                tb.Location = new Point(16, 128); tb.Size = new Size(424, 24);
                tb.Font = new Font("Consolas", 9);
                dlg.Controls.Add(tb);
                Button browse = new Button();
                browse.Location = new Point(448, 127); browse.Size = new Size(96, 26);
                browse.Text = "选本地包...";
                browse.Font = new Font("Microsoft YaHei UI", 8.5f);
                browse.Click += delegate
                {
                    OpenFileDialog ofd = new OpenFileDialog();
                    ofd.Title = "选择 NapCat 安装包（zip）";
                    ofd.Filter = "NapCat 安装包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                    if (ofd.ShowDialog(dlg) == DialogResult.OK) tb.Text = ofd.FileName;
                };
                dlg.Controls.Add(browse);
                Button ok = new Button();
                ok.Location = new Point(16, 174); ok.Size = new Size(136, 32);
                ok.Text = "开始更新";
                ok.BackColor = MainForm.Accent; ok.ForeColor = Color.White;
                ok.Click += delegate
                {
                    if (tb.Text.Trim().Length == 0) { MessageBox.Show("请先填下载链接，或点「选本地包...」选一个 zip 文件。", "提示"); return; }
                    dlg.Tag = tb.Text.Trim();
                    dlg.Close();
                };
                dlg.Controls.Add(ok);
                Button cancel = new Button();
                cancel.Location = new Point(162, 174); cancel.Size = new Size(84, 32);
                cancel.Text = "取消";
                cancel.DialogResult = DialogResult.Cancel;
                dlg.Controls.Add(cancel);
                dlg.AcceptButton = ok; dlg.CancelButton = cancel;
                G.StyleDarkDialog(dlg);
                if (owner != null) dlg.ShowDialog(owner); else dlg.ShowDialog();
                if (dlg.Tag is string) result = (string)dlg.Tag;
            }
            return result;
        }

        public static string ShowClientIdDialog(string errMsg)
        {
            Form owner = (Instance != null && !Instance.IsDisposed) ? Instance.FindForm() : Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;   // 🔴 嵌入模式 owner 须顶层主窗
            string result = null;
            using (Form dlg = new Form())
            {
                dlg.Text = "GitHub 授权设置";
                dlg.ClientSize = new Size(500, 316);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false; dlg.MinimizeBox = false; dlg.ShowInTaskbar = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.Font = new Font("Microsoft YaHei UI", 9f);
                Label tip = new Label();
                tip.Location = new Point(16, 14); tip.Size = new Size(468, 152);
                tip.Font = new Font("Microsoft YaHei UI", 8.6f);
                tip.Text = "首次登录 GitHub 需要填一次 Client ID（免费，填完以后不用再设）：\n\n"
                    + "1. 点下方「打开 GitHub」，登录你的 GitHub 账号\n"
                    + "2. 新建应用：名称随便填，Homepage 填 https://github.com，\n"
                    + "   Callback 填 https://github.com/login/device，然后点创建\n"
                    + "3. 在应用页勾上「Enable Device Flow」并保存\n"
                    + "4. 复制页面顶部的 Client ID 粘贴到下方输入框";
                dlg.Controls.Add(tip);
                int yv = 176;
                if (errMsg != null && errMsg.Length > 0)
                {
                    Label err = new Label();
                    err.Location = new Point(16, yv); err.Size = new Size(468, 34);
                    err.ForeColor = MainForm.Danger;
                    err.Font = new Font("Microsoft YaHei UI", 8.5f);
                    err.Text = errMsg;
                    dlg.Controls.Add(err);
                    yv += 40;
                    dlg.ClientSize = new Size(500, 356);
                }
                TextBox tb = new TextBox();
                tb.Location = new Point(16, yv); tb.Size = new Size(344, 24);
                tb.Font = new Font("Consolas", 9);
                tb.Text = G.CfgGet("GithubClientId").Length > 0 ? G.CfgGet("GithubClientId") : Util.GetGithubClientId();
                dlg.Controls.Add(tb);
                Button reg = new Button();
                reg.Location = new Point(368, yv - 1); reg.Size = new Size(116, 26);
                reg.Text = "打开 GitHub";
                reg.Font = new Font("Microsoft YaHei UI", 8.5f);
                reg.Click += delegate { try { Process.Start("https://github.com/settings/applications/new"); } catch { } };
                dlg.Controls.Add(reg);
                Button ok = new Button();
                ok.Location = new Point(16, yv + 40); ok.Size = new Size(136, 32);
                ok.Text = "确定";
                ok.BackColor = MainForm.Accent; ok.ForeColor = Color.White;
                ok.Click += delegate
                {
                    if (tb.Text.Trim().Length == 0) { MessageBox.Show("请先粘贴 Client ID。", "提示"); return; }
                    dlg.Tag = tb.Text.Trim();
                    dlg.Close();
                };
                dlg.Controls.Add(ok);
                Button cancel = new Button();
                cancel.Location = new Point(162, yv + 40); cancel.Size = new Size(84, 32);
                cancel.Text = "取消";
                cancel.DialogResult = DialogResult.Cancel;
                dlg.Controls.Add(cancel);
                dlg.AcceptButton = ok; dlg.CancelButton = cancel;
                G.StyleDarkDialog(dlg);
                if (owner != null) dlg.ShowDialog(owner); else dlg.ShowDialog();
                if (dlg.Tag is string) result = (string)dlg.Tag;
            }
            if (result != null)
            {
                G.CfgSet("GithubClientId", result);
                Util.SaveCfg();
                G.Log("GitHub Client ID 已保存到 ini（后续「登录获取」直接可用）");
            }
            return result;
        }

        /// 写入 GitHub Token 并落盘。返回 false 表示落盘失败（内存已回滚）。
        /// 调用方必须消费返回值——旧实现返回 void，落盘失败也照样记录"已保存"。
        public static bool SetTokenAndSave(string token)
        {
            string old = G.CfgGet("GithubToken");
            G.CfgSet("GithubToken", token);
            if (!Util.SaveCfg())
            {
                G.CfgSet("GithubToken", old ?? "");   // 回滚，避免内存与磁盘不一致
                G.Log("GitHub Token 保存失败，已恢复原值（请检查配置文件是否可写）");
                return false;
            }
            if (Instance != null && !Instance.IsDisposed) Instance.fields["GithubToken"].Text = token;
            return true;
        }

        // ================= 清除下载缓存 =================
        /// D-05：安装/回滚期间按钮置灰并改文案，结束后自动恢复。
        /// 用 G.InstallInProgress 作为完成信号，另设 15 分钟兜底，避免异常时按钮永久禁用。
        private void RunWithButtonBusy(Button b, string busyText, EventHandler act)
        {
            string oldText = b.Text;
            try { b.Enabled = false; b.Text = busyText; } catch { }
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 800;
            DateTime start = DateTime.Now;
            t.Tick += delegate
            {
                bool stillBusy = G.InstallInProgress && (DateTime.Now - start).TotalMinutes < 15;
                if (stillBusy) return;
                t.Stop(); t.Dispose();
                try { if (b != null && !b.IsDisposed) { b.Enabled = true; b.Text = oldText; } } catch { }
            };
            try { if (act != null) act(b, EventArgs.Empty); } catch (Exception ex) { G.Log("安装启动失败：" + Util.L10N(ex.Message)); }
            t.Start();
        }

        private void ClearDownloads()
        {
            if (!EnsureManagerHome()) return;
            string dd = Versions.GetDownloadDir();
            var items = Directory.GetFileSystemEntries(dd);
            if (items.Length == 0) { MessageBox.Show("下载缓存目录为空：\n" + dd, "提示"); return; }
            long size = 0;
            foreach (string f in items) { try { size += new FileInfo(f).Length; } catch { } }
            if (MessageBox.Show("删除下载缓存目录中的 " + items.Length + " 项（共 " + Math.Round(size / 1048576.0, 1) + " MB）？\n\n" + dd + "\n\n这些是已使用过的安装包/压缩包，删除不影响已安装的组件。",
                "清除已下载内容", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int n = 0;
            foreach (string f in items)
            {
                try { if (Directory.Exists(f)) Directory.Delete(f, true); else File.Delete(f); n++; } catch { }
            }
            G.Log("已清除下载缓存 " + n + " 项（" + dd + "）");
            MessageBox.Show("已删除 " + n + " 项。", "完成");
        }

        /// 打开备份文件夹（回滚用的旧程序都在这里，避免小白不知道去哪找）
        private void OpenBackupFolder()
        {
            string root = Util.GetBackupRoot();
            string shown = root;
            try
            {
                if (!Directory.Exists(root)) Directory.CreateDirectory(root);
                // 优先打开组件子目录（有备份时更有用），没有则打开根
                string sub = Path.Combine(root, "DDBOT");
                shown = Directory.Exists(sub) && Directory.GetFileSystemEntries(sub).Length > 0 ? sub : root;
                Process.Start("explorer.exe", "\"" + shown + "\"");
                int ddCount = Util.CountBackups("DDBOT");
                int napCount = Util.CountBackups("NapCat");
                G.Log("已打开备份文件夹 " + shown + "（DDBOT " + ddCount + " 份 / NapCat " + napCount + " 份）");
            }
            catch (Exception ex) { MessageBox.Show("打开失败: " + ex.Message + "\n\n路径：" + shown, "错误"); }
        }
    }

    // ================= 教程气泡提示（白底圆角 + 指向目标的小尾巴，漫画对话框式） =================
    // 经典 onboarding 设计：白底、蓝色描边、深灰文字、尾巴从气泡边指向目标控件；
    // Region 按路径裁剪 → 圆角外与尾巴两侧透明。尾巴朝向由气泡相对目标的位置决定。
        // ================= 下载进度面板（用户需求：可见进度条 + 并发任务翻页） =================
    // 自绘：每页一个任务 = 一行「标签 + 进度条 + 百分比/已传/速度/剩余」；多任务左右翻页
    // （点两侧箭头或按 [ ]）。无任务时画灰色提示行。数据源 = G.DlSnapshot（后台线程写入）。
    public class DlPanel : Control
    {
        private long lastVer = -1;
        private int page = 0;
        private Font fTag = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        private Font fTxt = new Font("Consolas", 8);
        private readonly Color back = MainForm.Card;
        private readonly Color barBg = Color.FromArgb(41, 43, 48);   // #292B30
        private readonly Color accent = MainForm.Accent;
        private readonly Color fg = MainForm.Fg;
        private readonly Color dim = Color.FromArgb(130, 140, 155);

        public DlPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = back;
        }

        public void Refresh2()
        {
            long ver;
            G.DlItem[] items = G.DlSnapshot(out ver);
            if (ver == lastVer) { Invalidate(); return; }
            lastVer = ver;
            if (page >= items.Length) page = Math.Max(0, items.Length - 1);
            Invalidate();
        }

        private static string Size(long b) { return b >= 1048576 ? (b / 1048576.0).ToString("0.0") + " MB" : (b / 1024.0).ToString("0") + " KB"; }
        private static string Eta(int s) { return s < 0 ? "" : (s >= 60 ? (s / 60) + " 分 " + (s % 60) + " 秒" : s + " 秒"); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            long ver;
            int n = G.DlSnapshot(out ver).Length;
            if (n <= 1) return;
            if (e.X < 26) page = Math.Max(0, page - 1);
            else if (e.X > Width - 26) page = Math.Min(n - 1, page + 1);
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            long ver;
            int n = G.DlSnapshot(out ver).Length;
            if (n > 1 && keyData == Keys.Left) { page = Math.Max(0, page - 1); Invalidate(); return true; }
            if (n > 1 && keyData == Keys.Right) { page = Math.Min(n - 1, page + 1); Invalidate(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            long ver;
            G.DlItem[] items = G.DlSnapshot(out ver);
            if (items.Length == 0)
            {
                TextRenderer.DrawText(e.Graphics, "下载进度：暂无进行中的下载（安装/回滚时这里会显示实时进度）",
                    fTxt, new Rectangle(10, 4, Width - 20, 22), dim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }
            int n = items.Length;
            if (page >= n) page = n - 1;
            G.DlItem it = items[page];
            // 翻页箭头（多任务时）
            if (n > 1)
            {
                DrawArrow(e.Graphics, 8, Height / 2 - 5, false, page > 0 ? fg : dim);
                DrawArrow(e.Graphics, Width - 12, Height / 2 - 5, true, page < n - 1 ? fg : dim);
                TextRenderer.DrawText(e.Graphics, (page + 1) + "/" + n, fTxt,
                    new Rectangle(Width / 2 - 20, 2, 40, 16), dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
            int left = 26, right = Width - 26;
            // 第一行：标签 + 阶段 + 百分比
            int pct = it.Total > 0 ? (int)Math.Min(100, it.Read * 100 / it.Total) : 0;
            TextRenderer.DrawText(e.Graphics, "[" + it.Tag + "]", fTag, new Rectangle(left, 2, 120, 18), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, it.Phase ?? "", fTxt,
                new Rectangle(left + 110, 2, 130, 18), dim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, pct + "%", fTag,
                new Rectangle(right - 60, 2, 60, 18), accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            // 第二行：进度条
            int barY = 24, barH = 12;
            using (var bgb = new SolidBrush(barBg))
                e.Graphics.FillRectangle(bgb, left, barY, right - left, barH);
            int fillW = it.Total > 0 ? (int)((right - left) * Math.Min(100.0, it.Read * 100.0 / it.Total)) : 0;
            if (fillW > 0)
                using (var ab = new SolidBrush(accent))
                    e.Graphics.FillRectangle(ab, left, barY, fillW, barH);
            // 第三行：已传/总量 · 速度 · 剩余
            string info = (it.Total > 0 ? Size(it.Read) + " / " + Size(it.Total) : Size(it.Read))
                + (it.Speed > 0.01 ? "  ·  " + it.Speed.ToString("0.00") + " MB/s" : "")
                + (Eta(it.EtaSec).Length > 0 ? "  ·  剩余 " + Eta(it.EtaSec) : "");
            TextRenderer.DrawText(e.Graphics, info, fTxt, new Rectangle(left, barY + barH + 2, right - left, 18), dim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private void DrawArrow(Graphics g, int x, int y, bool right, Color c)
        {
            using (SolidBrush b = new SolidBrush(c))
            {
                PointF[] p = right
                    ? new PointF[] { new PointF(x - 4, y), new PointF(x + 4, y + 5), new PointF(x - 4, y + 10) }
                    : new PointF[] { new PointF(x + 4, y), new PointF(x - 4, y + 5), new PointF(x + 4, y + 10) };
                g.FillPolygon(b, p);
            }
        }
    }

    public class BubbleTip : Control
    {
        private const int TailH = 14, Radius = 12, PadX = 14, PadY = 10;

        public Rectangle TargetClient = Rectangle.Empty;   // 目标控件（父窗客户区坐标）
        public bool TailDown = true;                       // true=尾巴在气泡底部朝下（气泡在目标上方）

        public BubbleTip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = new Font("Microsoft Sans Serif", 9.75f, FontStyle.Bold);
        }

        // 🔴 连续闭合轮廓：尾巴与框体是一体路径（底边在尾巴处断开并入尾巴两边），无内部横线。
        // 之前 AddArc 闭合矩形 + AddPolygon 三角是两个子路径，DrawPath 会把框底边整条画出
        // （尾巴根处横线可见）且 Region 裁剪错位——拉伸后"叠了一层"的根因。
        private System.Drawing.Drawing2D.GraphicsPath BuildPath()
        {
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            int w = Width - 1, h = Height - 1;
            int d = Radius * 2;
            int half = 11;
            int cx = TargetClient.Left + TargetClient.Width / 2 - Left;
            if (cx < Radius + half + 6) cx = Radius + half + 6;
            if (cx > w - Radius - half - 6) cx = w - Radius - half - 6;
            if (TailDown)
            {
                // 气泡在目标上方：主体 (0,0,w,bodyBottom)，尾巴从底边伸到 h
                int bb = h - TailH;
                p.AddArc(0, 0, d, d, 180, 90);                       // 左上角
                p.AddArc(w - d, 0, d, d, 270, 90);                   // 右上角
                p.AddArc(w - d, bb - d, d, d, 0, 90);                // 右下角
                p.AddLine(w - Radius, bb, cx + half, bb);            // 底边右段 → 尾巴右根
                p.AddLine(cx + half, bb, cx, h);                     // 尾巴右边
                p.AddLine(cx, h, cx - half, bb);                     // 尾巴左边
                p.AddLine(cx - half, bb, Radius, bb);                // 底边左段
                p.AddArc(0, bb - d, d, d, 90, 90);                   // 左下角
                p.CloseFigure();
            }
            else
            {
                // 气泡在目标下方：主体 (0,TailH,w,h)，尾巴从顶边伸到 0
                int bt = TailH;
                p.AddArc(0, bt, d, d, 180, 90);                      // 左上角（主体顶）
                p.AddLine(Radius, bt, cx - half, bt);                // 顶边左段
                p.AddLine(cx - half, bt, cx, 0);                     // 尾巴左边
                p.AddLine(cx, 0, cx + half, bt);                     // 尾巴右边
                p.AddLine(cx + half, bt, w - Radius, bt);            // 顶边右段
                p.AddArc(w - d, bt, d, d, 270, 90);                  // 右上角
                p.AddArc(w - d, h - d, d, d, 0, 90);                 // 右下角
                p.AddArc(0, h - d, d, d, 90, 90);                    // 左下角
                p.CloseFigure();
            }
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var p = BuildPath())
            {
                e.Graphics.FillPath(Brushes.White, p);
                using (Pen pen = new Pen(MainForm.Accent, 2))
                    e.Graphics.DrawPath(pen, p);
            }
            // 🔴 跳步按钮行（用户需求：测试时可前进/后退跳过步骤）：文本区让出底部 22px，
            // 按钮绘制在右下角；命中区在 MouseClick 检测
            Rectangle body = TailDown
                ? new Rectangle(PadX, PadY, Width - PadX * 2, Height - TailH - PadY * 2 - BtnRowH)
                : new Rectangle(PadX, TailH + PadY, Width - PadX * 2, Height - TailH - PadY * 2 - BtnRowH);
            TextRenderer.DrawText(e.Graphics, Text, Font, body, Color.FromArgb(45, 45, 45),
                TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter);

            using (Font bf = new Font("Microsoft Sans Serif", 8.25f))
            {
                int by = TailDown ? Height - TailH - 20 : Height - 20;
                Size ps = TextRenderer.MeasureText(PrevText, bf);
                Size ns = TextRenderer.MeasureText(NextText, bf);
                prevRect = new Rectangle(Width - PadX - ns.Width - ps.Width - 18, by, ps.Width, 18);
                nextRect = new Rectangle(Width - PadX - ns.Width - 4, by, ns.Width, 18);
                Color dim = Color.FromArgb(120, 120, 120);
                Color hot = MainForm.Accent;
                TextRenderer.DrawText(e.Graphics, PrevText, bf, prevRect, prevHover ? hot : dim);
                TextRenderer.DrawText(e.Graphics, NextText, bf, nextRect, nextHover ? hot : dim);
                // R27-A（用户指定文案）：跳步小字提示——按钮行左侧，不与主文案/按钮重叠
                Size hintSz = TextRenderer.MeasureText(SkipHintText, hintFont);
                var hintRect = new Rectangle(PadX, by + (18 - hintSz.Height) / 2, hintSz.Width, hintSz.Height);
                TextRenderer.DrawText(e.Graphics, SkipHintText, hintFont, hintRect, Color.FromArgb(150, 150, 150));
            }
        }

        // 跳步按钮（命中区随 Paint 更新；点击经 OnMouseClick 触发事件——教程 Onboarding 订阅）
        internal const string PrevText = "< 上一步";
        internal const string NextText = "下一步 >";
        // R27-A：用户指定文案的跳步小字（清晰但不抢主文案）
        internal const string SkipHintText = "需要跳过再点击这里，正常不需要点击右边的按钮";
        internal static readonly Font hintFont = new Font("Microsoft Sans Serif", 8f);
        internal const int BtnRowH = 22;
        private Rectangle prevRect = Rectangle.Empty, nextRect = Rectangle.Empty;
        private bool prevHover, nextHover;
        public event Action PrevClicked;
        public event Action NextClicked;

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (prevRect.Contains(e.Location) && PrevClicked != null) PrevClicked();
            else if (nextRect.Contains(e.Location) && NextClicked != null) NextClicked();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool ph = prevRect.Contains(e.Location), nh = nextRect.Contains(e.Location);
            if (ph != prevHover || nh != nextHover)
            {
                prevHover = ph; nextHover = nh;
                Cursor = (ph || nh) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (prevHover || nextHover) { prevHover = nextHover = false; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateRegion(); }

        public void UpdateRegion()
        {
            using (var p = BuildPath()) Region = new Region(p);
        }

        public static Size Measure(string text, int maxW)
        {
            using (Font f = new Font("Microsoft Sans Serif", 9.75f, FontStyle.Bold))
            using (Font bf = new Font("Microsoft Sans Serif", 8.25f))
            {
                Size t = TextRenderer.MeasureText(text, f, new Size(maxW - PadX * 2, 0), TextFormatFlags.WordBreak);
                int footerWidth = PadX * 2 + TextRenderer.MeasureText(SkipHintText, hintFont).Width
                    + TextRenderer.MeasureText(PrevText, bf).Width + TextRenderer.MeasureText(NextText, bf).Width + 26;
                return new Size(Math.Min(maxW, Math.Max(footerWidth, t.Width + PadX * 2 + 2)),
                    t.Height + PadY * 2 + TailH + 2 + BtnRowH);
            }
        }
    }
}
