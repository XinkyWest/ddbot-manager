using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R35：用官方文档 78 条示例逐项校验真实构造器（不是把样例当 PASS）。
    internal static partial class RegressionTests
    {
        private static void RunR35Matrix()
        {
            Run("AUTO-R35-020", "R35 官方 78 条命令示例逐项对照", R35OfficialMatrix);
        }

        static string V(Dictionary<string, object> v, string k)
        {
            object o;
            return v.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : "";
        }

        static bool B(Dictionary<string, object> v, string k)
        {
            object o;
            return v.TryGetValue(k, out o) && o is bool && (bool)o;
        }

        /// 允许"等价选项顺序"：先精确比，再按空白分词排序比
        static bool Same(string a, string b)
        {
            if (a == b) return true;
            if (a == null || b == null) return false;
            string[] x = a.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string[] y = b.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Array.Sort(x); Array.Sort(y);
            return string.Join(" ", x) == string.Join(" ", y);
        }

        static string BuildFamily(string family, Dictionary<string, object> v)
        {
            string e;
            switch (family)
            {
                case "watch":
                    return CommandBuilder.Watch(false, V(v, "site"), B(v, "news"), B(v, "private"), V(v, "group"), V(v, "id"), out e);
                case "unwatch":
                    return CommandBuilder.Watch(true, V(v, "site"), B(v, "news"), B(v, "private"), V(v, "group"), V(v, "id"), out e);
                case "list":
                    return CommandBuilder.List(V(v, "site"), B(v, "private"), V(v, "group"), out e);
                case "config at_all":
                    return CommandBuilder.ConfigAtAll(V(v, "id"), V(v, "state") == "on", B(v, "private"), V(v, "group"), out e);
                case "config title_notify":
                    return CommandBuilder.ConfigToggle("title_notify", V(v, "id"), V(v, "state") == "on", B(v, "private"), V(v, "group"), out e);
                case "config offline_notify":
                    return CommandBuilder.ConfigToggle("offline_notify", V(v, "id"), V(v, "state") == "on", B(v, "private"), V(v, "group"), out e);
                case "config at add":
                    return CommandBuilder.ConfigAt(V(v, "id"), "add", V(v, "members"), B(v, "private"), V(v, "group"), out e);
                case "config at remove":
                    return CommandBuilder.ConfigAt(V(v, "id"), "remove", V(v, "members"), B(v, "private"), V(v, "group"), out e);
                case "config at show":
                    return CommandBuilder.ConfigAt(V(v, "id"), "show", "", B(v, "private"), V(v, "group"), out e);
                case "config at clear":
                    return CommandBuilder.ConfigAt(V(v, "id"), "clear", "", B(v, "private"), V(v, "group"), out e);
                case "config filter type":
                    return CommandBuilder.ConfigFilter(V(v, "id"), "type", V(v, "value"), B(v, "private"), V(v, "group"), out e);
                case "config filter not_type":
                    return CommandBuilder.ConfigFilter(V(v, "id"), "not_type", V(v, "value"), B(v, "private"), V(v, "group"), out e);
                case "config filter text":
                    return CommandBuilder.ConfigFilter(V(v, "id"), "text", V(v, "value"), B(v, "private"), V(v, "group"), out e);
                case "config filter show":
                    return CommandBuilder.ConfigFilter(V(v, "id"), "show", "", B(v, "private"), V(v, "group"), out e);
                case "config filter clear":
                    return CommandBuilder.ConfigFilter(V(v, "id"), "clear", "", B(v, "private"), V(v, "group"), out e);
                case "grant command":
                    return CommandBuilder.Grant(V(v, "command"), V(v, "qq"), false, false, B(v, "private"), V(v, "group"), out e);
                case "revoke command":
                    return CommandBuilder.Grant(V(v, "command"), V(v, "qq"), true, false, B(v, "private"), V(v, "group"), out e);
                case "grant role":
                    return CommandBuilder.Grant("", V(v, "qq"), false, true, B(v, "private"), V(v, "group"), out e);
                case "enable":
                    return CommandBuilder.EnableCmd(V(v, "command"), true, false, B(v, "private"), V(v, "group"), out e);
                case "disable":
                    return CommandBuilder.EnableCmd(V(v, "command"), false, false, B(v, "private"), V(v, "group"), out e);
                case "enable global":
                    return CommandBuilder.EnableCmd(V(v, "command"), true, true, false, "", out e);
                case "disable global":
                    return CommandBuilder.EnableCmd(V(v, "command"), false, true, false, "", out e);
                case "silence":
                    if (B(v, "private"))
                        return CommandBuilder.Silence(B(v, "off"), "privateGroup", V(v, "group"), out e);
                    return CommandBuilder.Silence(B(v, "off"), "group", "", out e);
                case "whosyourdaddy": return CommandBuilder.Simple("whosyourdaddy");
                case "sysinfo": return CommandBuilder.Simple("sysinfo");
                case "ping": return CommandBuilder.Simple("ping");
                case "admin": return CommandBuilder.Admin();
                case "检测异常订阅": return CommandBuilder.Simple("检测异常订阅");
                case "退订更新": return CommandBuilder.Simple("退订更新");
                case "help": return CommandBuilder.Help("", out e);
                case "log":
                    return CommandBuilder.LogCmd(V(v, "count"), V(v, "keyword"), out e);
                case "quit":
                    return CommandBuilder.Quit(V(v, "group"), B(v, "force"), out e);
                case "mode":
                    return CommandBuilder.Mode(V(v, "mode"), out e);
                case "好友申请":
                    return CommandBuilder.RequestCmd(true, MapAction(V(v, "action")), V(v, "id"), out e);
                case "群邀请":
                    return CommandBuilder.RequestCmd(false, MapAction(V(v, "action")), V(v, "id"), out e);
                case "清除订阅":
                    return CommandBuilder.ClearSub(B(v, "abnormal"), V(v, "groups"), V(v, "site"), V(v, "type"), out e);
                case "command help":
                    return CommandBuilder.Help(V(v, "command"), out e);
                default:
                    return "<未实现:" + family + ">";
            }
        }

        static string MapAction(string a)
        {
            switch (a)
            {
                case "show": return "view";
                case "accept": return "accept";
                case "reject": return "reject";
                case "accept_all": return "allAccept";
                case "all-accept": return "allAccept";
                case "reject_all": return "allReject";
                case "all-reject": return "allReject";
                default: return a;
            }
        }

        private static void R35OfficialMatrix()
        {
            // 从探针所在目录逐级向上找清单（证据目录层级随轮次变化，不能写死）
            string path = null;
            string dir = Path.GetDirectoryName(typeof(RegressionTests).Assembly.Location);
            for (int i = 0; i < 8 && dir != null && path == null; i++)
            {
                string cand = Path.Combine(dir, "docs", "evidence", "20261026-r35", "docs", "expected-command-cases.json");
                if (File.Exists(cand)) path = cand;
                else dir = Path.GetDirectoryName(dir);
            }
            if (path == null) path = Path.Combine(root, "docs", "evidence", "20261026-r35", "docs", "expected-command-cases.json");
            Assert(File.Exists(path), "找不到官方用例清单：" + path);

            var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            var doc = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
            var cases = (System.Collections.ArrayList)doc["cases"];
            int ok = 0, bad = 0;
            var fails = new StringBuilder();
            foreach (object o in cases)
            {
                var c = (Dictionary<string, object>)o;
                string family = Convert.ToString(c["family"]);
                var values = (Dictionary<string, object>)c["values"];
                string expect = Convert.ToString(c["expected_example"]);
                string got = BuildFamily(family, values);
                if (Same(expect, got)) ok++;
                else
                {
                    bad++;
                    if (bad <= 8) fails.Append("\n  " + family + " 期望「" + expect + "」实际「" + (got ?? "<null>") + "」");
                }
            }
            Assert(bad == 0, "官方示例未全部通过：OK=" + ok + " FAIL=" + bad + fails);
        }
    }
}
