using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static void RunUiPolish()
        {
            Run("AUTO-UI-001", "主页最小及大窗口布局无裁切且操作控件保持同一实例", ResponsiveHome);
            Run("AUTO-UI-002", "导航和窗口按钮可聚焦且输入框不覆盖浏览按钮", KeyboardAndSettings);
            Run("AUTO-UI-003", "空引号及YAML空值不误报B站已配置", CredentialScalars);
            Run("AUTO-UI-004", "删除二维码和历史成功日志不推进本次教程", DeletedQrIsNotSuccess);
            Run("AUTO-UI-005", "组件状态区分检测中和部分进程运行", HonestComponentStatus);
        }

        internal static IEnumerable<Control> UiTree(Control rootControl)
        {
            yield return rootControl;
            foreach (Control child in rootControl.Controls)
                foreach (Control nested in UiTree(child)) yield return nested;
        }

        private static void PrepareUi(string name)
        {
            Reset(Fixture(name));
            G.SuppressProcessLaunch = true;
            G.UiForm = null;
            Versions.DDList = new List<VerEntry>(); Versions.NapList = new List<VerEntry>();
            Versions.QQList = new List<VerEntry>(); Versions.QQListAll = new List<VerEntry>();
            Type onb = typeof(Onboarding);
            onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null,
                Enum.Parse(onb.GetNestedType("Step", BindingFlags.NonPublic), "Idle"));
        }

        private static void ResponsiveHome()
        {
            PrepareUi("ui-responsive");
            using (var form = new MainForm(true))
            {
                form.Show(); Application.DoEvents();
                Control log = UiTree(form).Single(c => c.Name == "LogCard");
                Control home = log.Parent;
                Control[] buttons = home.Controls.Cast<Control>().Where(c => c is Button).ToArray();
                Assert(buttons.Length == 8, "八个组件/邮件操作必须保留");
                foreach (Size size in new[] { new Size(940, 680), new Size(960, 700), new Size(1280, 820) })
                {
                    form.ClientSize = size; form.PerformLayout(); Application.DoEvents();
                    foreach (Control c in home.Controls)
                        Assert(home.ClientRectangle.Contains(c.Bounds), "主页控件超出边界: " + c.Name + " " + c.Text + " @" + size);
                    Assert(log.Right == home.ClientSize.Width - 16, "日志应随宽度填充并保留右边距");
                    foreach (Control button in buttons)
                    {
                        Assert(home.Controls.Contains(button) && button.Enabled, "原操作控件不得替换或丢失");
                        Assert(!log.Bounds.IntersectsWith(button.Bounds), "日志与操作按钮不能覆盖");
                    }
                    foreach (Control card in home.Controls.Cast<Control>().Where(c => c is Panel))
                        foreach (Control c in card.Controls)
                            Assert(card.ClientRectangle.Contains(c.Bounds), "卡片内控件超出边界: " + c.Text);
                }
            }
            G.UiForm = null;
        }

        private static void KeyboardAndSettings()
        {
            PrepareUi("ui-keyboard");
            using (var form = new MainForm(true))
            {
                form.Show(); Application.DoEvents();
                foreach (string text in new[] { "主页", "组件路径", "邮件与通知", "机器人订阅", "版本更新", "重启 DDBOT" })
                    Assert(UiTree(form).OfType<Button>().Any(b => b.Text == text && b.TabStop), "按钮应可Tab聚焦: " + text);
                foreach (Button b in UiTree(form).OfType<Button>().Where(b => (b.Tag as string) == "tbtn"))
                    Assert(b.TabStop && !string.IsNullOrEmpty(b.AccessibleName), "窗口控制须有可访问名称");
                Button exitTutorial = UiTree(form).OfType<Button>().Single(b => b.Text == "退出教程");
                Button exitManager = UiTree(form).OfType<Button>().Single(b => b.Text == "退出管理器");
                Assert(exitTutorial.Bottom <= exitManager.Top, "退出教程应位于退出管理器上方");
                form.OpenSettingsPage("版本更新"); Application.DoEvents();
                ConfigForm cfg = ConfigForm.Instance;
                TextBox input = (TextBox)typeof(ConfigForm).GetField("upHomeDir", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(cfg);
                Button browse = input.Parent.Controls.OfType<Button>().Single(b => b.Text == "浏览..." && Math.Abs(b.Top - input.Top) <= 2);
                Assert(input.Right + 6 <= browse.Left, "主目录输入框与浏览按钮应留间距");
                foreach (string page in new[] { "组件路径", "邮件与通知", "机器人订阅", "版本更新" })
                {
                    form.OpenSettingsPage(page); Application.DoEvents();
                    Assert(cfg.tabs.SelectedTab.Text == page, "导航仍应到达原设置页");
                }
                form.OpenSettingsPage("备用通道与模板"); Application.DoEvents();
                Assert(cfg.tabs.SelectedTab.Text == "邮件与通知", "旧备用通道别名应兼容跳转至邮件与通知页");
                form.OpenSettingsPage("机器人订阅"); SubsPage.RefreshAll();
                Assert(!UiTree(cfg.tabs.SelectedTab).OfType<Label>().Any(l => l.Text == "已启用"), "可订阅不能冒充已订阅或已启用");
                foreach (Label label in UiTree(cfg.tabs.SelectedTab).OfType<Label>().Where(l => l.Text.StartsWith("状态：")))
                    Assert(label.Width >= 200, "实时状态文本区域宽度应充足不截断");
            }
            G.UiForm = null;
        }

        private static void CredentialScalars()
        {
            foreach (string value in new[] { "", " ", "\"\"", "''", "null", "NULL", "~", "# comment", "\" \" # comment", "'' # comment" })
                Assert(!BotConfig.HasCredentialValue(value), "空值不可作为凭据: " + value);
            foreach (string value in new[] { "synthetic-session", "'synthetic-session' # comment", "\"synthetic-session\" # comment" })
                Assert(BotConfig.HasCredentialValue(value), "应识别非空标量");
            Reset(Fixture("ui-empty-credentials"));
            G.CfgSet("DDBotDir", G.ScriptDir);
            File.WriteAllText(Path.Combine(G.ScriptDir, "application.yaml"), "bilibili:\r\n    SESSDATA: \"\"\r\n    bili_jct: ''\r\n", new UTF8Encoding(false));
            Assert(!BotConfig.BiliConfigured(), "真实配置读取路径应拒绝空引号");
        }

        private static void DeletedQrIsNotSuccess()
        {
            PrepareUi("ui-qr-negative");
            G.CfgSet("DDBotDir", G.ScriptDir);
            File.WriteAllText(Path.Combine(G.ScriptDir, "application.yaml"), "bilibili:\r\n    SESSDATA: \"\"\r\n    bili_jct: ''\r\n");
            string logs = Path.Combine(G.ScriptDir, "logs"); Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, "old.log"), "B站扫码登陆成功");
            Type onb = typeof(Onboarding);
            Action<string, object> set = delegate(string name, object value) { onb.GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, value); };
            set("step", Enum.Parse(onb.GetNestedType("Step", BindingFlags.NonPublic), "Owner"));
            set("ddQrSeen", true); set("ownerBiliOk", false); set("ownerDialogShown", true); set("ownerDismissed", false); set("ownerCheckAt", null);
            onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { null, null });
            Assert(!(bool)onb.GetField("ownerBiliOk", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null), "删码及旧日志不能判成功");
            set("step", Enum.Parse(onb.GetNestedType("Step", BindingFlags.NonPublic), "Idle"));
        }

        private static void HonestComponentStatus()
        {
            Assert(MainForm.ComponentStateText(new MonitorSnap()).Contains("检测"), "首拍前应显示检测中");
            Assert(MainForm.ComponentStateText(new MonitorSnap { Ready = true, NapRunning = true }).Contains("部分"), "只有NapCat不可显示全部正常");
            Assert(MainForm.ComponentStateText(new MonitorSnap { Ready = true, DdRunning = true, NapRunning = true }).Contains("进程"), "进程存在不等同WS已连接");
        }
    }

    internal static class BetaUiReviewFixture
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length != 1 || !Path.IsPathRooted(args[0]) || Directory.Exists(args[0])) return;
            Directory.CreateDirectory(args[0]); G.ScriptDir = args[0]; Util.Init();
            G.SuppressProcessLaunch = true; G.CfgSet("Onboarded", "1");
            G.CfgSet("DDBotAutoPull", "0"); G.CfgSet("NapCatAutoRestart", "0"); G.CfgSet("AutoStart", "0");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new MainForm(true))
            {
                G.UiForm = form; form.Text = "DDBOT Beta - UI review (synthetic data)";
                TextBox log = RegressionTests.UiTree(form).OfType<TextBox>().First(t => t.Parent.Name == "LogCard");
                log.Text = "11:00:00  界面预览：使用合成数据\r\n11:00:01  本窗口未启动中继、保活或真实组件\r\n11:00:02  可切换所有设置页面，查看调整后的布局与键盘焦点";
                Control card = RegressionTests.UiTree(form).Single(c => c.Name == "ComponentCard");
                card.Controls.OfType<Label>().First(l => l.Text.Length == 0).Text = "[DDBOT] 尚未配置\r\n[NapCat] 尚未配置\r\n[DD_Screen] 可选组件\r\n[中继] 未开启";
                Control server = RegressionTests.UiTree(form).Single(c => c.Name == "ServerCard");
                server.Controls.OfType<Label>().First(l => l.Text.Length == 0).Text = "CPU       4%\r\n内存      1.2 / 2.0 GB\r\n磁盘      20 GB 可用\r\n\r\n合成状态，仅供界面检查";
                var timer = new Timer { Interval = 300000 };
                timer.Tick += delegate { timer.Stop(); form.Dispose(); Application.ExitThread(); };
                form.Disposed += delegate { timer.Dispose(); };
                // Project visual QA: capture the actual, visible native controls after layout settles.
                // This fixture never starts monitoring, relay, downloads, or real components.
                var captureTimer = new Timer { Interval = 1200 };
                int shot = 0;
                // 🔴 组件路径页补拍（Codex 审查要求：five shots 缺 components）
                string[] shots = { "home", "components", "versions", "subscriptions", "minimum", "wide" };
                form.TopMost = true;
                captureTimer.Tick += delegate {
                    try
                    {
                        using (var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                        using (var graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.CopyFromScreen(form.PointToScreen(Point.Empty), Point.Empty, form.ClientSize);
                            bitmap.Save(Path.Combine(G.ScriptDir, shots[shot] + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        shot++;
                        if (shot == 1) form.OpenSettingsPage("组件路径");
                        else if (shot == 2) { form.OpenSettingsPage("版本更新"); ConfigForm.SetVerLabelText("DDBOT：请先检查更新，再选择版本安装\r\nNapCat：支持配置连接与扫码登录\r\nQQ：兼容版本按所选 NapCat 过滤（合成示例）"); }
                        else if (shot == 3) form.OpenSettingsPage("机器人订阅");
                        else if (shot == 4) { form.OpenSettingsPage("主页"); form.ClientSize = new Size(940, 680); }
                        else if (shot == 5) form.ClientSize = new Size(1100, 740);
                        else { captureTimer.Stop(); form.Dispose(); Application.ExitThread(); }
                    }
                    catch (Exception ex)
                    {
                        File.WriteAllText(Path.Combine(G.ScriptDir, "capture-error.txt"), ex.GetType().Name + ": " + ex.Message);
                        captureTimer.Stop(); form.Dispose(); Application.ExitThread();
                    }
                };
                form.Shown += delegate { captureTimer.Start(); };
                form.Disposed += delegate { captureTimer.Dispose(); };
                timer.Start(); Application.Run(form);
            }
        }
    }
}
