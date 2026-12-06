using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace DDBOTManager
{
    /// R35：DDBOT 命令的纯构造与校验。不碰剪贴板/进程/网络，只输出命令字符串或中文错误。
    /// 语法依据：docs/evidence/20261026-r35-command-docs（官方 docs/commands 快照）。
    public static class CommandBuilder
    {
        /// 页面可改前缀，不写配置
        public static string Prefix = "/";

        /// 九个订阅平台（顺序与页面下拉一致）
        public static readonly string[] Sites =
            { "bilibili", "douyu", "huya", "acfun", "youtube", "weibo", "twitcasting", "twitter", "douyin" };

        /// 需要纯数字 ID 的平台（其余允许 @handle / 用户名）
        static bool NumericSite(string site)
        {
            // 抖音号可以是字母数字（如 sample123），不做纯数字限制
            return site == "bilibili" || site == "douyu" || site == "acfun" || site == "weibo";
        }

        /// 通用安全校验：不允许换行/控制符/以 / 开头（防多命令拼接）
        public static bool Safe(string v, string field, out string err)
        {
            err = null;
            if (v == null) return true;
            foreach (char c in v)
                if (c == '\r' || c == '\n' || c == '\t' || char.IsControl(c))
                { err = field + " 不能包含换行或控制字符"; return false; }
            if (v.TrimStart().StartsWith("/") || v.TrimStart().StartsWith("／"))
            { err = field + " 不能以命令前缀开头（不支持一次填多条命令）"; return false; }
            return true;
        }

        /// 单值字段（ID/QQ/群号/命令名）：不允许空格，防止把选项拼进参数
        public static bool Single(string v, string field, out string err)
        {
            err = null;
            if (v == null) return true;
            if (v.IndexOf(' ') >= 0) { err = field + " 不能包含空格（不要把选项写进这一栏）"; return false; }
            return Safe(v, field, out err);
        }

        public static bool Digits(string v, string field, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(v)) { err = field + " 不能为空"; return false; }
            foreach (char c in v) if (c < '0' || c > '9') { err = field + " 只能是数字"; return false; }
            return true;
        }

        /// 含空格的关键字用双引号包住（去掉内部引号，避免改变含义）
        public static string Q(string v)
        {
            if (v == null) return "";
            string t = v.Trim();
            if (t.Length == 0) return "";
            // 不静默改含义：含引号返回 null，调用方必须先校验并报错
            if (t.IndexOf('"') >= 0) return null;
            return t.IndexOf(' ') >= 0 ? "\"" + t + "\"" : t;
        }

        /// 关键字多值：逐项引用，含引号则报错
        public static bool Keywords(string raw, string field, out string[] parts, out string err)
        {
            parts = null; err = null;
            if (!Safe(raw, field, out err)) return false;
            string[] arr = (raw ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (arr.Length == 0) { err = field + " 不能为空"; return false; }
            foreach (string a in arr)
                if (a.IndexOf('"') >= 0) { err = field + " 里不能包含双引号"; return false; }
            parts = arr;
            return true;
        }

        static string P { get { return string.IsNullOrEmpty(Prefix) ? "/" : Prefix; } }

        /// 前缀：不能含空白/换行/控制符（防止一次拼出多条命令）
        public static bool SetPrefix(string v, out string err)
        {
            err = null;
            if (string.IsNullOrEmpty(v)) { Prefix = "/"; return true; }
            foreach (char c in v)
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { err = "前缀不能包含空格或换行"; return false; }
            Prefix = v;
            return true;
        }

        static string G(string group)
        {
            return string.IsNullOrEmpty(group) ? "" : "-g " + group + " ";
        }

        /// 订阅 / 退订（独立模块，同一构造）
        public static string Watch(bool unwatch, string site, bool news, bool privateChat, string group, string id, out string err)
        {
            err = null;
            if (!Single(id, "UID/账号", out err)) return null;
            if (!Single(group, "群号", out err)) return null;
            string sid = (id ?? "").Trim();
            if (sid.Length == 0) { err = "UID/账号 不能为空"; return null; }
            if (string.IsNullOrEmpty(site)) site = "bilibili";
            if (NumericSite(site) && !Digits(sid, "该平台的 UID/账号", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            string siteArg = site == "bilibili" ? "" : "-s " + site + " ";
            string typeArg = news ? "-t news " : "";
            return P + (unwatch ? "unwatch " : "watch ") + g + siteArg + typeArg + sid;
        }

        public static string List(string site, bool privateChat, string group, out string err)
        {
            err = null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            // list 没有 watch 那种默认 bilibili 过滤，省略 -s 会列全部平台
            string s = string.IsNullOrEmpty(site) ? "" : "-s " + site;
            return (P + "list " + g + s).TrimEnd();
        }

        /// /config at_all <id> on|off
        public static string ConfigAtAll(string id, bool on, bool privateChat, string group, out string err)
        {
            err = null;
            if (!Digits((id ?? "").Trim(), "订阅 ID", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            return P + "config " + g + "at_all " + id.Trim() + " " + (on ? "on" : "off");
        }

        /// /config at <id> add|remove|show|clear [QQ...]
        public static string ConfigAt(string id, string action, string qqs, bool privateChat, string group, out string err)
        {
            err = null;
            if (!Digits((id ?? "").Trim(), "订阅 ID", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            if (action != "add" && action != "remove" && action != "show" && action != "clear")
            { err = "请选择操作（add/remove/show/clear）"; return null; }
            string tail = "";
            if (action == "add" || action == "remove")
            {
                if (!Safe(qqs, "QQ 号", out err)) return null;
                string[] parts = (qqs ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) { err = "请填写至少一个 QQ 号"; return null; }
                foreach (string p in parts) if (!Digits(p, "QQ 号", out err)) return null;
                tail = " " + string.Join(" ", parts);
            }
            return P + "config " + g + "at " + id.Trim() + " " + action + tail;
        }

        /// /config title_notify|offline_notify <id> on|off
        public static string ConfigToggle(string key, string id, bool on, bool privateChat, string group, out string err)
        {
            err = null;
            if (key != "title_notify" && key != "offline_notify") { err = "未知配置项"; return null; }
            if (!Digits((id ?? "").Trim(), "订阅 ID", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            return P + "config " + g + key + " " + id.Trim() + " " + (on ? "on" : "off");
        }

        /// /config filter type|not_type|text|show|clear <id> [值...]
        public static string ConfigFilter(string id, string sub, string values, bool privateChat, string group, out string err)
        {
            err = null;
            if (!Digits((id ?? "").Trim(), "订阅 ID", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            if (sub != "type" && sub != "not_type" && sub != "text" && sub != "show" && sub != "clear")
            { err = "请选择过滤方式"; return null; }
            string tail = "";
            if (sub == "type" || sub == "not_type" || sub == "text")
            {
                string[] parts;
                if (!Keywords(values, "过滤值", out parts, out err)) return null;
                var sb = new StringBuilder();
                foreach (string p in parts)
                {
                    string q = Q(p);
                    if (q == null) { err = "过滤值里不能包含双引号"; return null; }
                    sb.Append(" ").Append(q);
                }
                tail = sb.ToString();
            }
            return P + "config " + g + "filter " + sub + " " + id.Trim() + tail;
        }

        /// /grant -c <cmd> <qq> / -d -c / -r GroupAdmin
        public static string Grant(string cmdName, string qq, bool revoke, bool role, bool privateChat, string group, out string err)
        {
            err = null;
            if (!Digits((qq ?? "").Trim(), "QQ 号", out err)) return null;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            if (role) return P + "grant " + g + "-r GroupAdmin " + qq.Trim();
            if (!Single(cmdName, "命令名", out err)) return null;
            string c = (cmdName ?? "").Trim().TrimStart('/');
            if (c.Length == 0) { err = "命令名不能为空（例如 watch）"; return null; }
            return P + "grant " + g + (revoke ? "-d -c " : "-c ") + c + " " + qq.Trim();
        }

        /// /enable|/disable [--global] <cmd>  （--global 与 -g 互斥）
        public static string EnableCmd(string cmdName, bool enable, bool global, bool privateChat, string group, out string err)
        {
            err = null;
            if (!Single(cmdName, "命令名", out err)) return null;
            string c = (cmdName ?? "").Trim().TrimStart('/');
            if (c.Length == 0) { err = "命令名不能为空（例如 watch）"; return null; }
            string verb = enable ? "enable " : "disable ";
            if (global) return P + verb + "--global " + c;
            string g = "";
            if (privateChat)
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                g = "-g " + group.Trim() + " ";
            }
            return P + verb + g + c;
        }

        /// /silence [-d] [-g 群号]；scope: group(群内) / privateGlobal / privateGroup
        public static string Silence(bool off, string scope, string group, out string err)
        {
            err = null;
            string tail = off ? "-d " : "";
            if (scope == "group") return (P + "silence " + tail).TrimEnd();
            if (scope == "privateGlobal") return (P + "silence " + tail).TrimEnd();
            if (scope == "privateGroup")
            {
                if (!Digits((group ?? "").Trim(), "私聊操作必须填群号", out err)) return null;
                return (P + "silence " + tail + "-g " + group.Trim()).TrimEnd();
            }
            err = "请选择作用范围";
            return null;
        }

        public static string Admin() { return P + "admin"; }
        public static string Simple(string name) { return P + name; }

        /// /log <条数> [-k 关键字]
        public static string LogCmd(string count, string keyword, out string err)
        {
            err = null;
            if (!Digits((count ?? "").Trim(), "条数", out err)) return null;
            int n;
            if (!int.TryParse(count.Trim(), out n) || n < 1 || n > 2000)
            { err = "条数必须是 1–2000 之间的整数"; return null; }
            if (!Safe(keyword, "关键字", out err)) return null;
            string k = (keyword ?? "").Trim();
            if (k.IndexOf('"') >= 0) { err = "关键字里不能包含双引号"; return null; }
            string qk = k.Length > 0 ? Q(k) : "";
            if (k.Length > 0 && qk == null) { err = "关键字里不能包含双引号"; return null; }
            return P + "log " + count.Trim() + (k.Length > 0 ? " -k " + qk : "");
        }

        /// /quit <群号> [-f]
        public static string Quit(string group, bool force, out string err)
        {
            err = null;
            if (!Digits((group ?? "").Trim(), "群号", out err)) return null;
            return P + "quit " + group.Trim() + (force ? " -f" : "");
        }

        /// /mode [公开|私人|审核]；空 = 查看
        public static string Mode(string mode, out string err)
        {
            err = null;
            string m = (mode ?? "").Trim();
            if (m.Length == 0) return P + "mode";
            if (m != "公开" && m != "私人" && m != "审核") { err = "模式只能是 公开/私人/审核"; return null; }
            return P + "mode " + m;
        }

        /// /好友申请 | /群邀请：action = view/accept/reject/allAccept/allReject
        public static string RequestCmd(bool friend, string action, string id, out string err)
        {
            err = null;
            string name = friend ? "好友申请" : "群邀请";
            if (action == "view") return P + name;
            if (action == "allAccept") return P + name + " --all";
            if (action == "allReject") return P + name + " --all --reject";
            if (!Digits((id ?? "").Trim(), "申请 ID", out err)) return null;
            if (action == "accept") return P + name + " " + id.Trim();
            if (action == "reject") return P + name + " --reject " + id.Trim();
            err = "请选择操作";
            return null;
        }

        /// /清除订阅 --abnormal | -g 群号,群号 [--site] [--type]
        public static string ClearSub(bool abnormal, string groups, string site, string type, out string err)
        {
            err = null;
            if (!Safe(groups, "群号", out err)) return null;
            var sb = new StringBuilder(P + "清除订阅 ");
            if (abnormal) sb.Append("--abnormal ");
            else
            {
                string gs = (groups ?? "").Trim();
                if (gs.Length == 0) { err = "请勾选「异常订阅」或填写群号"; return null; }
                foreach (string g in gs.Split(','))
                    if (!Digits(g.Trim(), "群号", out err)) return null;
                sb.Append("-g ").Append(gs.Replace(" ", "")).Append(' ');
            }
            if (!string.IsNullOrEmpty(site)) sb.Append("--site ").Append(site).Append(' ');
            if (!string.IsNullOrEmpty(type)) sb.Append("--type ").Append(type).Append(' ');
            return sb.ToString().TrimEnd();
        }

        /// /<cmd> -h
        public static string Help(string cmdName, out string err)
        {
            err = null;
            if (!Safe(cmdName, "命令名", out err)) return null;
            string c = (cmdName ?? "").Trim().TrimStart('/');
            if (c.Length == 0) return P + "help";
            return P + c + " -h";
        }
    }
}
