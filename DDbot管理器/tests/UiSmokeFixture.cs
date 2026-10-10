using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static class UiSmokeFixture
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 1 || Directory.Exists(args[0]) || File.Exists(args[0])) return 2;
            string sandbox = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(sandbox);
            G.ScriptDir = sandbox; Util.Init();
            G.CfgSet("ManagerHome", sandbox);
            G.CfgSet("DDBotAutoPull", "0"); G.CfgSet("NapCatAutoRestart", "0"); G.CfgSet("DDScrAutoPull", "0");
            G.CfgSet("AutoStart", "0"); G.CfgSet("InjectOffline", "0");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e) {
                File.AppendAllText(Path.Combine(sandbox, "ui-errors.txt"), e.Exception.ToString().Replace(sandbox, "<sandbox>") + Environment.NewLine);
            };
            Versions.DDList = new List<VerEntry>();
            for (int i = 0; i < 8; i++) Versions.DDList.Add(new VerEntry {
                Label = "隔离测试构建 " + (i + 1) + "：多线程日志、配置完整保留与下载取消回归验证", Tag = "fixture-" + i,
                Date = "2026-10-" + (9 - i).ToString("00")
            });
            for (int i = 0; i < 3; i++) Versions.DDList.Add(new VerEntry {
                Label = "超长上限测试 " + (i + 1) + "：" + string.Concat(Enumerable.Repeat("这是用于实际触发三行上限的中文描述，包含日期旁文字和特殊字符Ag国账…，不能只用两行标题假装测试过。", 3)),
                Tag = "fixture-long-" + i, Date = "2026-09-30"
            });
            Versions.NapList = Enumerable.Range(1, 100).Select(i => new VerEntry { Label = "隔离 NapCat 版本 " + i, Tag = "", Date = "2026-09-01" }).ToList();
            Versions.QQListAll = Enumerable.Range(1, 6).Select(i => new VerEntry { Label = "隔离 QQ 条目 " + i, Ver = "9.9." + i, Date = "2026-09-01", Urls = new List<QQChannel>() }).ToList();
            Versions.QQList = Versions.QQListAll;
            using (var form = new ConfigForm())
            {
                form.Text = "DDBOT 管理器 - 隔离界面验证（无真实配置）";
                G.UiForm = form;
                form.tabs.SelectedIndex = 4;
                form.Shown += delegate {
                    ConfigForm.SetVerLabelText("隔离测试数据：11 个 DDBOT 条目（含 3 条 100+ 字标题）\r\nNapCat 100 个、QQ 6 个合成条目；不访问网络\r\n本窗口未启动中继、保活、真实组件或自动更新");
                    SaveGeometry(form, sandbox, "shown");
                };
                form.ResizeEnd += delegate { SaveGeometry(form, sandbox, "resized"); };
                form.FormClosed += delegate { SaveGeometry(form, sandbox, "closed"); };
                Application.Run(form);
            }
            return 0;
        }

        private static void SaveGeometry(Form form, string sandbox, string phase)
        {
            var entries = new List<Dictionary<string, object>>();
            Action<Control, string> visit = null;
            visit = delegate(Control c, string parent) {
                entries.Add(new Dictionary<string, object> {
                    { "type", c.GetType().Name }, { "text", c.Text.Replace(sandbox, "<sandbox>") }, { "parent", parent },
                    { "x", c.Left }, { "y", c.Top }, { "width", c.Width }, { "height", c.Height },
                    { "visible", c.Visible }, { "enabled", c.Enabled }
                });
                foreach (Control child in c.Controls) visit(child, c.GetType().Name + ":" + c.Text);
            };
            visit(form, "");
            var doc = new Dictionary<string, object> {
                {"phase", phase}, {"utc", DateTime.UtcNow.ToString("o")}, {"workingSetBytes", Process.GetCurrentProcess().WorkingSet64},
                {"clientWidth", form.ClientSize.Width}, {"clientHeight", form.ClientSize.Height},
                {"controls", entries}, {"scope", "synthetic ConfigForm only; not a full application launch or visual acceptance"}
            };
            File.WriteAllText(Path.Combine(sandbox, "geometry-" + phase + ".json"), new JavaScriptSerializer().Serialize(doc), new UTF8Encoding(false));
        }
    }
}
