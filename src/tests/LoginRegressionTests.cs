using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static void RunLoginControls()
        {
            Run("AUTO-LOGIN-001", "停用注释配置且保留其他平台，恢复不丢凭据", CommentPlatform);
            Run("AUTO-LOGIN-002", "清除登录只清目标凭据并关闭自动扫码", ClearPlatformLogin);
            Run("AUTO-LOGIN-003", "无码窗口可刷新，失败不误报且移除旧图", RefreshLoginQr);
            Run("AUTO-LOGIN-004", "设置配置页有清除登录且扫码窗无清除", LoginSettingsControls);
            Run("AUTO-LOGIN-005", "停用后清登录保持停用，重新扫码才恢复", DisabledLogin);
            Run("AUTO-LOGIN-006", "实际设置页状态灯随配置绿红恢复", PlatformLights);
            Run("AUTO-LOGIN-007", "登录变更后台执行且保活挂起正确恢复", LoginRestartPreparation);
        }
        private static string LoginYaml(string name)
        {
            Reset(Fixture(name));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd); G.CfgSet("DDBotDir", dd);
            string p = Path.Combine(dd, "application.yaml");
            File.WriteAllText(p, "bot:\r\n  account: 123\r\n# platform comment\r\nbilibili:\r\n  SESSDATA: sample\r\n  bili_jct: sample\r\n  interval: 25s\r\n  nested:\r\n    value: keep\r\nweibo:\r\n  sub: sample\r\n  qrlogin: true\r\n  interval: 60s\r\ntwitter:\r\n  interval: 30s\r\n");
            return p;
        }
        private static object CallConfig(string name, params object[] args)
        {
            MethodInfo m = typeof(BotConfig).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert(m != null, name + " 尚未实现"); return m.Invoke(null, args);
        }
        private static void CommentPlatform()
        {
            string p = LoginYaml("login-comment");
            Assert((bool)CallConfig("SetSectionEnabled", "bilibili", false), "停用应成功");
            Assert(!BotConfig.HasSection("bilibili") && !BotConfig.BiliConfigured(), "停用后不得仍显示已配置");
            string text = File.ReadAllText(p);
            Assert(text.Contains("# bilibili:") && text.Contains("SESSDATA: sample"), "应注释保留原配置");
            Assert(text.Contains("weibo:\r\n  sub: sample") && text.Contains("twitter:"), "不得影响相邻段");
            Assert((bool)CallConfig("SetSectionEnabled", "bilibili", true), "恢复应成功");
            Assert(BotConfig.BiliConfigured() && File.ReadAllText(p).Contains("    value: keep"), "恢复保留凭据和嵌套键");
            using (File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert(!(bool)CallConfig("SetSectionEnabled", "bilibili", false), "写入失败必须返回失败");
            Assert(BotConfig.SetSectionEnabled("weibo", false) && BotConfig.SetSectionEnabled("bilibili", false), "相邻平台可分别停用");
            Assert(BotConfig.IsSectionDisabled("weibo") && BotConfig.IsSectionDisabled("bilibili"), "不得把另一平台的停用块再次注释");
            Assert(BotConfig.SetSectionEnabled("weibo", true) && BotConfig.WeiboConfigured() && BotConfig.IsSectionDisabled("bilibili"), "可独立恢复相邻平台");
        }
        private static void ClearPlatformLogin()
        {
            string p = LoginYaml("login-clear");
            Assert((bool)CallConfig("ClearLogin", "bilibili", false), "清 B站应成功");
            Assert(!BotConfig.BiliConfigured() && BotConfig.GetSection("bilibili")["qrlogin"] == "false", "清除凭据并关闭扫码");
            Assert(BotConfig.GetSection("bilibili")["interval"] == "25s" && BotConfig.GetSection("weibo")["sub"] == "sample", "保留非登录配置和另一平台");
            Assert((bool)CallConfig("ClearLogin", "weibo", true), "刷新微博登录应成功");
            Assert(!BotConfig.HasCredentialValue(BotConfig.GetSection("weibo")["sub"]) && BotConfig.GetSection("weibo")["qrlogin"] == "true", "清 SUB 并开启扫码");
            string before = File.ReadAllText(p);
            Assert(!(bool)CallConfig("ClearLogin", "bot", true) && File.ReadAllText(p) == before, "拒绝非登录平台");
        }
        private static void RefreshLoginQr()
        {
            string dir = Fixture("login-qr"); string qr = Path.Combine(dir, "missing.png");
            using (var bitmap = new System.Drawing.Bitmap(20, 20)) bitmap.Save(qr, System.Drawing.Imaging.ImageFormat.Png);
            using (var pop = new QrPopup("test", qr, "tip", false))
            {
                MethodInfo configure = typeof(QrPopup).GetMethod("ConfigureRefresh");
                Assert(configure != null, "缺少刷新与清除操作");
                int calls = 0;
                configure.Invoke(pop, new object[] { new Func<bool>(() => { calls++; return true; }) });
                pop.Show(); Application.DoEvents();
                Button refresh = UiTree(pop).OfType<Button>().Single(b => b.Name == "RefreshQr");
                Assert(UiTree(pop).OfType<PictureBox>().Single().Image != null, "初始图应加载");
                refresh.PerformClick(); Application.DoEvents();
                typeof(QrPopup).GetMethod("PollQr", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(pop, null);
                Assert(UiTree(pop).OfType<PictureBox>().Single().Image == null, "刷新等待期间不能重新显示旧码");
                Assert(calls == 1 && !pop.Scanned && !refresh.Enabled, "无码仍能触发且不误报成功");
                Assert(!UiTree(pop).OfType<Button>().Any(b => b.Text.Contains("清除")), "扫码窗不得出现清除登录");
                pop.Close();
            }
            File.Delete(qr);
            using (var pop = new QrPopup("test-failure", qr, "tip", false))
            {
                pop.ConfigureRefresh(() => false); pop.Show(); Application.DoEvents();
                Button button = UiTree(pop).OfType<Button>().Single(b => b.Name == "RefreshQr");
                button.PerformClick();
                Assert(button.Enabled && !pop.Scanned, "失败允许重试，不误判登录成功"); pop.Close();
            }
        }
        private static void LoginSettingsControls()
        {
            LoginYaml("login-ui");
            foreach (string section in new[] { "bilibili", "weibo" })
            using (Form form = SubsPage.CreateLoginSettings(section, section == "weibo" ? "微博" : "B站", delegate { }))
            {
                form.StartPosition = FormStartPosition.Manual; form.Location = new System.Drawing.Point(240, 160); form.TopMost = true;
                form.Show(); form.BringToFront(); form.Refresh(); Application.DoEvents();
                System.Threading.Thread.Sleep(300); Application.DoEvents();
                Assert(UiTree(form).OfType<Button>().Any(b => b.Name == "ClearPlatformLogin"), "设置页缺少清除登录");
                foreach (Control c in form.Controls)
                    Assert(form.ClientRectangle.Contains(c.Bounds), "设置页控件越界");
                using (var bmp = new System.Drawing.Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                {
                    try
                    {
                        using (var graphics = System.Drawing.Graphics.FromImage(bmp))
                            graphics.CopyFromScreen(form.PointToScreen(System.Drawing.Point.Empty), System.Drawing.Point.Empty, form.ClientSize);
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        form.DrawToBitmap(bmp, new System.Drawing.Rectangle(System.Drawing.Point.Empty, form.ClientSize));
                    }
                    bmp.Save(Path.Combine(root, section + "-settings.png"));
                }
                form.Hide();
            }
        }
        private static void DisabledLogin()
        {
            string p = LoginYaml("login-disabled");
            Assert(BotConfig.SetSectionEnabled("bilibili", false) && BotConfig.ClearLogin("bilibili", false), "停用仍可清登录");
            Assert(BotConfig.IsSectionDisabled("bilibili") && !BotConfig.HasSection("bilibili"), "清除不应启用平台");
            Assert(!File.ReadAllText(p).Contains("SESSDATA: sample"), "注释中的旧登录也应清除");
            Assert(BotConfig.ClearLogin("bilibili", true) && !BotConfig.IsSectionDisabled("bilibili"), "重新扫码应恢复平台");
            Assert(BotConfig.GetSection("bilibili")["qrlogin"] == "true", "恢复扫码开关");
        }
        private static void PlatformLights()
        {
            LoginYaml("login-lights");
            using (var cfg = new ConfigForm())
            {
                foreach (string section in new[] { "bilibili", "weibo", "twitter" })
                {
                    string name = section == "bilibili" ? "B站" : section == "weibo" ? "微博" : "推特(Twitter)";
                    var light = UiTree(cfg).Single(c => c.Name == "PlatformIndicator_" + name);
                    SubsPage.RefreshAll();
                    Assert(light.BackColor == System.Drawing.Color.FromArgb(97, 211, 156), "初始已配置应亮绿灯");
                    Assert(BotConfig.SetSectionEnabled(section, false), "停用配置应成功"); SubsPage.RefreshAll();
                    Assert(light.BackColor == System.Drawing.Color.IndianRed, "停用应转红");
                    Assert(BotConfig.SetSectionEnabled(section, true), "恢复应成功"); SubsPage.RefreshAll();
                    Assert(light.BackColor == System.Drawing.Color.FromArgb(97, 211, 156), "恢复应转绿");
                }
            }
        }
        private static void LoginRestartPreparation()
        {
            LoginYaml("login-background"); bool oldHold = G.DDBotHold;
            using (var form = new MainForm(true))
            {
                form.Show(); Application.DoEvents(); bool? done = null; bool prepared = false;
                Assert(form.RestartDDBotForLogin(delegate { prepared = G.DDBotHold; return BotConfig.ClearLogin("weibo", false); }, ok => done = ok, false), "请求应受理");
                DateTime until = DateTime.UtcNow.AddSeconds(5);
                while (!done.HasValue && DateTime.UtcNow < until) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                Assert(done == true && prepared, "后台变更应成功且期间挂起保活");
                Assert(G.DDBotHold == oldHold && !BotConfig.WeiboConfigured(), "恢复挂起状态并清凭据");
                form.Hide();
            }
        }
    }
}
