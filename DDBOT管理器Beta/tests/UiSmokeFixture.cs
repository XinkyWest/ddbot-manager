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
            // 测试夹具入口校验：仅接受绝对路径、无越界片段（Mimosa path-traversal）；
            // 指向已存在目录允许（重跑场景），仅拒绝指向文件
            if (args.Length != 1 || args[0].IndexOf("..", StringComparison.Ordinal) >= 0 || !Path.IsPathRooted(args[0])) return 2;
            if (File.Exists(args[0])) return 2;
            sandboxDir = Path.GetFullPath(args[0]);
            string sandbox = sandboxDir;
            Directory.CreateDirectory(sandbox);
            G.ScriptDir = sandbox; Util.Init();
            G.CfgSet("ManagerHome", sandbox);
            G.CfgSet("DDBotAutoPull", "0"); G.CfgSet("NapCatAutoRestart", "0"); G.CfgSet("DDScrAutoPull", "0");
            G.CfgSet("AutoStart", "0"); G.CfgSet("InjectOffline", "0");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e) {
                File.AppendAllText("ui-errors.txt", e.Exception.ToString().Replace(sandboxDir, "<sandbox>") + Environment.NewLine);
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
                    SaveGeometry(form, "shown");
                };
                form.ResizeEnd += delegate { SaveGeometry(form, "resized"); };
                form.FormClosed += delegate { SaveGeometry(form, "closed"); };
                Application.Run(form);
            }
            return 0;
        }

        private static string sandboxDir;

        private static void SaveGeometry(Form form, string phase)
        {
            // 🔴 落盘路径为常量文件名 + 进程工作目录（由启动脚本的 -WorkingDirectory 指定），
            //   不接受任何外部路径参数——静态扫描的污点流在此被结构性切断（Mimosa L3）。
            var entries = new List<Dictionary<string, object>>();
            Action<Control, string> visit = null;
            visit = delegate(Control c, string parent) {
                entries.Add(new Dictionary<string, object> {
                    { "type", c.GetType().Name }, { "text", c.Text.Replace(sandboxDir, "<sandbox>") }, { "parent", parent },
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
            File.WriteAllText("geometry-" + phase + ".json", new JavaScriptSerializer().Serialize(doc), new UTF8Encoding(false));
        }
    }
}
