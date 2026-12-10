// Versions.cs - 检查更新（DDBOT 稳定/预览/Actions + NapCat 100 + QQ 多源）、安装/回滚、NapCat QQ 探针
// 逻辑与 保活ddbot.ps1 v4.1（bug 44~50 终态）逐条对齐
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DDBOTManager
{
    public static class Versions
    {
        // 全局选中项（对应 PS 的 $global:DDBotSel/NapCatSel/QQSel 与列表）
        public static VerEntry DDBotSel = null;
        public static VerEntry NapCatSel = null;
        public static VerEntry QQSel = null;
        public static List<VerEntry> DDList = new List<VerEntry>();
        public static List<VerEntry> NapList = new List<VerEntry>();
        public static List<VerEntry> QQList = new List<VerEntry>();
        public static List<VerEntry> QQListAll = new List<VerEntry>();
        public static string SelNapMinQQ = "";

        public static string LastProbedNapTag = "";

        // ================= 检查更新（后台线程） =================
        public static void StartUpdateCheck()
        {
            Task.Run(delegate
            {
                try { RunCheckUpdate(); }
                catch (Exception ex) { G.Log("检查更新异常: " + Util.L10N(ex.Message)); }
            });
        }

        private static string TrimDate(object o)
        {
            string s = Net.JsonStr(o);
            return s.Length >= 10 ? s.Substring(0, 10) : s;
        }

        /// 🔴 bug91（2026-10-11 用户实测"三行高度却填不满"）：此前这里把 commit 标题截到 24 字符——
        ///   那是旧单行排版时代的遗留；现在条目统一 3 行高，**数据源必须给完整标题**，
        ///   3 行放不下时由渲染层 VerClipText 统一以 … 截断（测量与绘制同函数，不会裁字）。
        ///   只压平换行/回车（Label 是单行文本），不做长度截断。
        /// 版本下拉显示条数（bug95 用户定版：默认 5，可自定义；范围 1~50，DDBOT 逻辑最少 2）。
        public static int ShowCount(string key)
        {
            int v;
            if (!int.TryParse(G.CfgGet(key).Trim(), out v)) v = 5;
            return Math.Max(1, Math.Min(100, v));
        }

        /// 显示截断：保留推荐直链条目置顶（不占名额），其余按现有顺序取前 n 条。
        /// 顺序语义由调用方保证（官方/推荐置顶 + 日期降序）。
        internal static List<VerEntry> LimitForDisplay(List<VerEntry> list, int n)
        {
            if (list == null || list.Count <= n) return list;
            VerEntry rec = list.FirstOrDefault(e => e.Urls != null && e.Urls.Count > 0 && e.Urls[0].Src == "rec");
            var rest = list.Where(e => e != rec).Take(n).ToList();
            return rec == null ? rest : new List<VerEntry> { rec }.Concat(rest).ToList();
        }

        private static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static void RunCheckUpdate()
        {
            string ddbotRepo = G.CfgGet("DDBotRepo"), napcatRepo = G.CfgGet("NapCatRepo"), qqRepo = G.CfgGet("QQRepo");
            string ddbotVer = G.CfgGet("DDBotVersion"), napcatVer = G.CfgGet("NapCatVersion");
            string napcatDir = G.CfgGet("NapCatDir"), cfgToken = G.CfgGet("GithubToken"), mirror = G.CfgGet("GithubMirror");

            // 本地 NapCat 版本：优先配置 NapCatVersion，其次日志 Core Version，再次本地 qqnt.json 兜底
            string napLocal = napcatVer;
            string napSelfVer = "";
            try
            {
                if (!string.IsNullOrEmpty(napcatDir) && Directory.Exists(napcatDir))
                {
                    string qjEarly = Path.Combine(napcatDir, "qqnt.json");
                    if (File.Exists(qjEarly))
                    {
                        Dictionary<string, object> qdEarly = Net.JsonDict(File.ReadAllText(qjEarly, Encoding.UTF8));
                        if (qdEarly != null)
                        {
                            string qvEarly = Net.JsonStr(Net.JsonGet(qdEarly, "version")).Trim();
                            string qbEarly = Net.JsonStr(Net.JsonGet(qdEarly, "buildVersion")).Trim();
                            if (!string.IsNullOrEmpty(qvEarly)) napSelfVer = qvEarly;
                            else if (!string.IsNullOrEmpty(qbEarly)) napSelfVer = "build " + qbEarly;
                        }
                    }
                    if (string.IsNullOrEmpty(napLocal))
                    {
                        string logDir = Path.Combine(napcatDir, "log");
                        if (Directory.Exists(logDir))
                        {
                            var lf = new DirectoryInfo(logDir).GetFiles("*.log", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
                            if (lf != null)
                            {
                                foreach (string line in File.ReadLines(lf.FullName))
                                {
                                    Match m = Regex.Match(line, @"Core Version:\s*v?([0-9.]+)");
                                    if (m.Success) { napLocal = m.Groups[1].Value; break; }
                                }
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(napLocal) && !string.IsNullOrEmpty(napSelfVer))
                        napLocal = "本地 " + napSelfVer;
                }
            }
            catch { }

            // R63（#4888-2 ①）：本地 NapCat 版本自检——不再只靠日志里的 "Core Version:"
            // 日志可能缺失/未刷新/被轮转，这里直接读安装目录的实际产物取证：
            //   napcat.mjs  → 字节数 + 修改日期 + sha256 前 16 位（判断是否真换过文件）
            //   qqnt.json   → version / buildVersion（NapCat 自己声明支持的 QQ 版本）
            // 只读、不写、不改任何文件；异常一律降级成一行文字，不影响检查更新主流程。
            string napSelfCheck = "";
            try
            {
                if (!string.IsNullOrEmpty(napcatDir) && Directory.Exists(napcatDir))
                {
                    List<string> facts = new List<string>();
                    string mjs = Path.Combine(napcatDir, "napcat.mjs");
                    if (File.Exists(mjs))
                    {
                        FileInfo fi = new FileInfo(mjs);
                        facts.Add(string.Format("napcat.mjs {0} B / {1:yyyy-MM-dd} / sha16 {2}",
                            fi.Length, fi.LastWriteTime, Util.Sha256File16(mjs)));
                    }
                    string qjSelf = Path.Combine(napcatDir, "qqnt.json");
                    if (File.Exists(qjSelf))
                    {
                        Dictionary<string, object> qd = Net.JsonDict(File.ReadAllText(qjSelf, Encoding.UTF8));
                        string qv = qd == null ? "" : Net.JsonStr(Net.JsonGet(qd, "version"));
                        string qb = qd == null ? "" : Net.JsonStr(Net.JsonGet(qd, "buildVersion"));
                        if (qv.Length > 0 || qb.Length > 0)
                            facts.Add(string.Format("qqnt.json {0}（build {1}）",
                                qv.Length > 0 ? qv : "?", qb.Length > 0 ? qb : "?"));
                    }
                    if (facts.Count == 0)
                        facts.Add("napcat.mjs / qqnt.json 都不存在（该目录可能不是 NapCat 安装目录）");
                    napSelfCheck = string.Join("；", facts.ToArray());
                }
                else napSelfCheck = "NapCat 目录未配置或不存在";
            }
            catch (Exception exSelf) { napSelfCheck = "自检异常：" + exSelf.Message; }

            G.Log(string.Format("检查更新：DDBOT({0}) / NapCat({1}) / QQ({2})...", ddbotRepo, napcatRepo, qqRepo));
            G.Log("  NapCat 本地自检：" + napSelfCheck);
            List<string> lines = new List<string>();
            VerLists vl = new VerLists();

            // ---- DDBOT（用户定版 2026-10-09）：release 只取最新 2 个（每版**一条**，条内同时带 cli/cgo
            //      两变体地址；Label 不再出现 CLI/CGO，改由『使用 CGO 版』复选框决定装哪个）+ CI 构建补足剩余名额（bug95：显示条数可调，默认 5=稳定1+预览1+CI3）
            //      （CI 与 release 混排，按日期新→旧——日期越接近今天越靠上） ----
            const int DdMaxReleases = 2;
            int ddCount = ShowCount("DDBotShowCount");
            int ddMaxCi = Math.Max(0, ddCount - 2);   // 稳定+预览各 1 占 2 名额（bug95）；上限 100（bug96）
            List<VerEntry> ddList = new List<VerEntry>();
            string relBody = Net.GitHubApi("https://api.github.com/repos/" + ddbotRepo + "/releases?per_page=10", cfgToken, mirror, 25000);
            object[] ddRel = Net.JsonArr(relBody == null ? null : Net.JsonArray(relBody));
            string ddRelErr = G.LastApiErr;   // releases 失败原因先存：Actions 成功会清 LastApiErr
            if (relBody != null && ddRel.Length == 0)
                G.Log("  DDBOT 响应诊断：长度=" + relBody.Length + " 开头=" + relBody.Substring(0, Math.Min(80, relBody.Length)).Replace("\n", " "));
            int ddRelTaken = 0;
            foreach (object ro in ddRel)
            {
                if (ddRelTaken >= DdMaxReleases) break;
                Dictionary<string, object> r = Net.JsonObj(ro);
                if (r == null) continue;
                string tag = Net.JsonStr(Net.JsonGet(r, "tag_name"));
                object pvo = Net.JsonGet(r, "prerelease");
                bool pre = pvo is bool && (bool)pvo;
                List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
                foreach (object ao in Net.JsonArr(Net.JsonGet(r, "assets"))) { var d = Net.JsonObj(ao); if (d != null) assets.Add(d); }
                string pub = TrimDate(Net.JsonGet(r, "published_at"));
                Func<Dictionary<string, object>, string> an = delegate(Dictionary<string, object> a) { return Net.JsonStr(Net.JsonGet(a, "name")); };
                Func<Dictionary<string, object>, string> au = delegate(Dictionary<string, object> a) { return Net.JsonStr(Net.JsonGet(a, "browser_download_url")); };
                var winZips = assets.Where(a => an(a).Contains("windows-amd64") && an(a).EndsWith(".zip") && !an(a).EndsWith(".md5")).ToList();
                var aCli = winZips.FirstOrDefault(a => an(a).Contains("-cli"));
                var aCgo = winZips.FirstOrDefault(a => an(a).Contains("-cgo"));
                var aOne = winZips.FirstOrDefault(a => !an(a).Contains("-cli") && !an(a).Contains("-cgo"));
                if (aCli == null && aCgo == null && aOne == null) continue;   // 旧格式（裸 .exe / tar.gz）不进下拉
                Func<Dictionary<string, object>, string> md5Of = delegate(Dictionary<string, object> a) {
                    if (a == null) return "";
                    var m = assets.FirstOrDefault(x => an(x) == an(a) + ".md5");
                    return m != null ? au(m) : "";
                };
                ddList.Add(new VerEntry
                {
                    Tag = tag, Date = pub,
                    Label = (pre ? "预览版 " : "稳定版 ") + tag,
                    ZipUrl = aOne != null ? au(aOne) : "", Md5Url = md5Of(aOne),
                    ZipUrlCli = aCli != null ? au(aCli) : "", Md5UrlCli = md5Of(aCli),
                    ZipUrlCgo = aCgo != null ? au(aCgo) : "", Md5UrlCgo = md5Of(aCgo)
                });
                ddRelTaken++;
            }
            // ---- Actions 测试版（next-dev CI）：runs/artifacts 列表匿名可读，仅下载需 Bearer（bug 44） ----
            //      新版 CI 的 artifact 名带 cli/cgo 标注时按变体分别记录，否则按单包处理
            // 🔴 失败必须**说明原因**（限流/网络），绝不能静默丢条目——用户会以为"CI 版本不存在"
            int ddCiTotal = -1, ddCiShown = 0;
            string ddCiErr = "";
            try
            {
                string runsBody = Net.GitHubApi("https://api.github.com/repos/" + ddbotRepo + "/actions/runs?branch=next-dev&status=success&per_page=" + Math.Min(100, ddMaxCi * 2 + 10), cfgToken, mirror, 25000);
                if (runsBody == null)
                {
                    ddCiErr = G.LastApiErr;
                }
                else
                {
                    Dictionary<string, object> runs = Net.JsonDict(runsBody);
                    object tc = Net.JsonGet(runs, "total_count");
                    if (tc != null) { int tv; if (int.TryParse(tc.ToString(), out tv)) ddCiTotal = tv; }
                    foreach (object ro in Net.JsonArr(Net.JsonGet(runs, "workflow_runs")))
                    {
                        if (ddCiShown >= ddMaxCi) break;
                        Dictionary<string, object> r = Net.JsonObj(ro);
                        if (r == null) continue;
                        string wfName = Net.JsonStr(Net.JsonGet(r, "name"));
                        if (wfName.Equals("CodeQL", StringComparison.OrdinalIgnoreCase) ||
                            wfName.IndexOf("PR quality", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        string rid = Net.JsonStr(Net.JsonGet(r, "id"));
                        string created = TrimDate(Net.JsonGet(r, "created_at"));
                        string title = CleanTitle(Net.JsonStr(Net.JsonGet(r, "display_title")));
                        string artBody = Net.GitHubApi("https://api.github.com/repos/" + ddbotRepo + "/actions/runs/" + rid + "/artifacts", cfgToken, mirror, 25000);
                        if (artBody == null) continue;
                        Dictionary<string, object> arts = Net.JsonDict(artBody);
                        Func<Dictionary<string, object>, string> cn = delegate(Dictionary<string, object> a) { return Net.JsonStr(Net.JsonGet(a, "name")); };
                        Func<Dictionary<string, object>, bool> live = delegate(Dictionary<string, object> a) {
                            object ex = Net.JsonGet(a, "expired");
                            return !(ex is bool && (bool)ex);
                        };
                        var winArts = Net.JsonArr(Net.JsonGet(arts, "artifacts")).Select(o => Net.JsonObj(o))
                            .Where(d => d != null && cn(d).StartsWith("windows_amd64") && live(d)).ToList();
                        Func<Dictionary<string, object>, string> curl = delegate(Dictionary<string, object> a) { return Net.JsonStr(Net.JsonGet(a, "archive_download_url")); };
                        var bCli = winArts.FirstOrDefault(a => cn(a).IndexOf("cli", StringComparison.OrdinalIgnoreCase) >= 0);
                        var bCgo = winArts.FirstOrDefault(a => cn(a).IndexOf("cgo", StringComparison.OrdinalIgnoreCase) >= 0);
                        var bOne = winArts.FirstOrDefault(a => cn(a).IndexOf("cli", StringComparison.OrdinalIgnoreCase) < 0 && cn(a).IndexOf("cgo", StringComparison.OrdinalIgnoreCase) < 0);
                        if (bCli == null && bCgo == null && bOne == null) continue;
                        string tokNote = string.IsNullOrEmpty(cfgToken) ? "·需Token " : "";
                        // 🔴 bug91：前缀精简——"DDBOT CI 构建(next-dev)" 20+ 字符每条重复，占掉首行大半；
                        //   下拉本身就在 DDBOT 下、CI 全部来自 next-dev 分支，两者冗余。完整标题 + 3 行
                        //   渲染层裁剪（VerClipText）才是用户要的"三行填满"。
                        ddList.Add(new VerEntry
                        {
                            Label = "CI 构建" + tokNote + "· " + title,
                            Tag = "CI-" + rid,
                            ZipUrl = bOne != null ? curl(bOne) : "",
                            ZipUrlCli = bCli != null ? curl(bCli) : "",
                            ZipUrlCgo = bCgo != null ? curl(bCgo) : "",
                            Date = created
                        });
                        ddCiShown++;
                    }
                }
            }
            catch (Exception ex) { ddCiErr = ddCiErr.Length > 0 ? ddCiErr : Util.L10N(ex.Message); }
            // release 与 CI 混排，按日期新→旧（日期越接近今天越靠上——用户要求）
            ddList = ddList.OrderByDescending(e => e.Date).ToList();
            var ddStable = ddList.FirstOrDefault(e => e.Label.Contains("稳定版"));
            string ddLatest = ddStable != null ? ddStable.Tag : (ddList.Count > 0 ? ddList[0].Tag : "");
            // 🔴 计数要**说清是"已列出"还是"仓库实有"**，CI 查询失败必须明写原因——
            //    否则用户看到"可选 2 版"会以为 CI 版本不存在（2026-10-09 用户反馈）
            string ddCiNote = "";
            if (ddCiErr.Length > 0)
                ddCiNote = "；🔴 CI 构建未加载：" + ddCiErr + (string.IsNullOrEmpty(cfgToken) ? "（配置 GitHub Token 可提高限额）" : "");
            else if (ddCiTotal > ddCiShown)
                ddCiNote = "（CI 共 " + ddCiTotal + " 个成功构建，其中 " + ddCiShown + " 个含可用 Windows 安装包）";
            if (ddLatest.Length > 0)
                lines.Add(string.Format("DDBOT  当前: {0}  最新: {1}（已列出 {2} 个可选条目{3}）",
                    string.IsNullOrEmpty(ddbotVer) ? "未知" : ddbotVer, ddLatest, ddList.Count, ddCiNote));
            else
                lines.Add("DDBOT   查询失败（" + (ddRelErr.Length > 0 ? ddRelErr : G.LastApiErr) + "）");
            lines.Add("提示：Twitter 订阅依赖 FFmpeg——CGO 版内置；CLI 版需自备 ffmpeg。安装的变体由『使用 CGO 版』复选框决定。");
            vl.Dd = ddList;

            // ---- NapCat：列出最近 100 个 release（用户要求展示最近一百个） ----
            // 🔴 per_page=100 是**分页上限不是总数**——实测 NapCat 第 3 页仍有 100 条（远超 100 个），
            //    日志若写"可选 100 版"会被误读成"仓库一共就 100 个版本"（2026-10-09 用户反馈）。
            //    真实总数用 Link 头的 last page × per_page 换算，只多 1 次 HEAD 请求。
            Dictionary<string, string[]> napPanUrls = new Dictionary<string, string[]>();
            string napBody = Net.GitHubApi("https://api.github.com/repos/" + napcatRepo + "/releases?per_page=100", cfgToken, mirror, 60000);
            string napRelErr = G.LastApiErr;   // R63（#4888-2 ②）：releases 失败原因先存——后面 QQ/其它调用会覆盖 LastApiErr
            object[] napRel = Net.JsonArr(napBody == null ? null : Net.JsonArray(napBody));
            int napRealTotal = -1;
            if (napBody != null && napRel.Length == 0)
                G.Log("  NapCat 响应诊断：长度=" + napBody.Length + " 开头=" + napBody.Substring(0, Math.Min(80, napBody.Length)).Replace("\n", " "));
            // 真实总数（Link 头），失败就算了，不影响主流程；查不到时**不猜**——
            // 🔴 拿不到总数就只说"列出 100 个"，绝不谎称"已列出全部"（2026-10-09 用户反馈）
            try
            {
                Dictionary<string, string> hdr;
                string hUrl = "https://api.github.com/repos/" + napcatRepo + "/releases?per_page=100&page=1";
                if (!Net.FetchHeaders(hUrl, cfgToken, 15000, out hdr) && !string.IsNullOrEmpty(mirror) && mirror.StartsWith("http"))
                    Net.FetchHeaders(mirror.TrimEnd('/') + "/" + hUrl, cfgToken, 15000, out hdr);
                napRealTotal = Net.LastPageFromLink(hdr, 100);
            }
            catch { }
            foreach (object ro in napRel)
            {
                Dictionary<string, object> r = Net.JsonObj(ro);
                if (r == null) continue;
                List<string> pans = new List<string>();
                foreach (Match m in Regex.Matches(Net.JsonStr(Net.JsonGet(r, "body")), @"https://share\.weiyun\.com/\w+"))
                    pans.Add(m.Value);
                if (pans.Count > 0) napPanUrls[Net.JsonStr(Net.JsonGet(r, "tag_name"))] = pans.ToArray();
            }
            // 🔴 QQ 多源之一：NapCat 历次 release body 里的推荐 QQ 官方直链（hash 不可推导只能抓现成的）
            Dictionary<string, string> napQqLinks = new Dictionary<string, string>();
            foreach (object ro in napRel)
            {
                Dictionary<string, object> r = Net.JsonObj(ro);
                if (r == null) continue;
                foreach (Match m in Regex.Matches(Net.JsonStr(Net.JsonGet(r, "body")), @"https://dldir1\.qq\.com/qqfile/qq/QQNT/[0-9a-f]+/QQ([0-9.]+)_x64\.exe"))
                {
                    string v = m.Groups[1].Value;
                    if (!napQqLinks.ContainsKey(v)) napQqLinks[v] = m.Value;
                }
            }
            G.Log("  QQ 源扫描：NapCat 历史推荐直链 " + napQqLinks.Count + " 版（hash 不可推导，只能从 release body 抓）");
            List<VerEntry> napList = new List<VerEntry>();
            bool firstNap = true;
            foreach (object ro in napRel)
            {
                Dictionary<string, object> r = Net.JsonObj(ro);
                if (r == null) continue;
                string tag = Net.JsonStr(Net.JsonGet(r, "tag_name"));
                var assets = Net.JsonArr(Net.JsonGet(r, "assets")).Select(o => Net.JsonObj(o)).Where(d => d != null);
                var asset = assets.FirstOrDefault(a => Net.JsonStr(Net.JsonGet(a, "name")) == "NapCat.Shell.zip");
                if (asset != null)
                {
                    string suffix = firstNap ? "·最新" : ""; if (firstNap) firstNap = false;
                    string panNote = napPanUrls.ContainsKey(tag) ? "·网盘备用" : "";
                    napList.Add(new VerEntry
                    {
                        Label = "NapCat " + tag + panNote + suffix, Tag = tag,
                        ZipUrl = Net.JsonStr(Net.JsonGet(asset, "browser_download_url")),
                        PanUrls = napPanUrls.ContainsKey(tag) ? napPanUrls[tag] : new string[0],
                        Date = TrimDate(Net.JsonGet(r, "published_at"))
                    });
                }
            }
            // bug95：显示条数限制（默认 5）——API 返回本身按时间降序，保险再排一次后取前 N
            napList = napList.OrderByDescending(e => e.Date).Take(ShowCount("NapCatShowCount")).ToList();
            string napLatest = napList.Count > 0 ? napList[0].Tag : "";
            if (napLatest.Length > 0)
            {
                // 🔴 区分"列出的条数"与"仓库实有条数"——per_page=100 只是分页上限；
                // 查不到总数时只报"列出 N 个"，**不谎称已全部列出**
                string napNote = napList.Count < 100 ? "" :
                    (napRealTotal > napList.Count ? "；仓库实有约 " + napRealTotal + " 个版本，已列出最近 " + napList.Count + " 个"
                                                 : "；已列出最近 " + napList.Count + " 个（更早的版本需缩小检索词或手动指定）");
                lines.Add(string.Format("NapCat 当前: {0}  最新: {1}（已列出 {2} 个可选版本{3}）",
                    string.IsNullOrEmpty(napLocal) ? "未知" : napLocal, napLatest, napList.Count, napNote));
            }
            else
            {
                // R64：官方源为空 → 回落备源仓库（默认 XinkyWest/NapCatQQ 自建编译产物）。
                // 只取最新一份；安装仍走 NapInstallThread 的备份/替换流程，不覆盖正在用的 NapCat。
                string fbRepo = G.CfgGet("NapCatFallbackRepo");
                if (!string.IsNullOrEmpty(fbRepo))
                {
                    string fbErr = null;
                    try
                    {
                        string fbBody = Net.GitHubApi("https://api.github.com/repos/" + fbRepo + "/releases?per_page=10", cfgToken, mirror, 30000);
                        fbErr = G.LastApiErr;
                        object[] fbRel = Net.JsonArr(fbBody == null ? null : Net.JsonArray(fbBody));
                        foreach (object ro in fbRel)
                        {
                            Dictionary<string, object> fr = Net.JsonObj(ro);
                            if (fr == null) continue;
                            var fassets = Net.JsonArr(Net.JsonGet(fr, "assets")).Select(o => Net.JsonObj(o)).Where(d => d != null).ToList();
                            var fasset = fassets.FirstOrDefault(a => Net.JsonStr(Net.JsonGet(a, "name")) == "NapCat.Shell.zip");
                            if (fasset == null) fasset = fassets.FirstOrDefault(a => { string n = Net.JsonStr(Net.JsonGet(a, "name")); return n.StartsWith("NapCat.") && n.EndsWith(".zip"); });
                            if (fasset == null) continue;
                            string ftag = Net.JsonStr(Net.JsonGet(fr, "tag_name"));
                            napList.Add(new VerEntry
                            {
                                Label = "NapCat " + ftag + "·备源",
                                Tag = ftag,
                                ZipUrl = Net.JsonStr(Net.JsonGet(fasset, "browser_download_url")),
                                PanUrls = new string[0],
                                Date = TrimDate(Net.JsonGet(fr, "published_at"))
                            });
                            break;   // 只取最新一份，不铺历史
                        }
                        if (napList.Count > 0)
                        {
                            napLatest = napList[0].Tag;
                            lines.Add(string.Format("NapCat 当前: {0}  最新: {1}（官方源已停更，已回落备源 {2}，仅列最新一份）",
                                string.IsNullOrEmpty(napLocal) ? "未知" : napLocal, napLatest, fbRepo));
                            G.Log("  NapCat：官方源为空 → 回落备源 " + fbRepo + "，取到 " + napLatest);
                        }
                        else
                            G.Log("  NapCat：官方源为空，备源 " + fbRepo + " 无可用 NapCat*.zip（" + (fbErr ?? "无 release") + "）");
                    }
                    catch (Exception exFb) { G.Log("  NapCat：备源查询异常 " + exFb.Message); }
                }
                if (napList.Count == 0)
                {
                    // R63（#4888-2 ②）：上游 NapNeko/NapCatQQ 已清空（size 1KB / releases 0 条 / latest 404）。
                    // 「查不到版本」不是网络问题，必须说清是上游停更——绝不写成「已是最新」，也不用含糊的「查询失败」糊过去。
                    bool napUpstreamGone = napBody != null || (napRelErr != null && napRelErr.IndexOf("404") >= 0);
                    if (napUpstreamGone)
                        lines.Add("NapCat  上游已停止维护（仓库已清空，0 个 release），无法检查更新；本地实况：" + napSelfCheck
                            + "——换版本请点『手动更新』填 URL 或本地 zip");
                    else
                        lines.Add("NapCat  查询失败（" + napRelErr + "）；本地实况：" + napSelfCheck
                            + "——可点『手动更新』填 URL 或本地 zip");
                    G.Log(string.Format("  NapCat：napBody={0} / napRel={1} / napRelErr={2} ⇒ 判定={3}",
                        napBody == null ? "null" : napBody.Length + "B", napRel.Length, napRelErr ?? "",
                        napUpstreamGone ? "上游停更" : "查询失败"));
                }
            }
            vl.Nap = napList;
            string ddScrRepo = G.CfgGet("DDScrRepo");
            string ddScrDir = G.CfgGet("DDScrDir");
            if (!string.IsNullOrEmpty(ddScrRepo))
            {
                try
                {
                    string ddsBody = Net.GitHubApi("https://api.github.com/repos/" + ddScrRepo + "/releases?per_page=10", cfgToken, mirror, 25000);
                    object[] ddsRel = Net.JsonArr(ddsBody == null ? null : Net.JsonArray(ddsBody));
                    string ddsLatest = ""; int ddsCnt = 0;
                    foreach (object ro in ddsRel)
                    {
                        Dictionary<string, object> r = Net.JsonObj(ro);
                        if (r == null) continue;
                        string t = Net.JsonStr(Net.JsonGet(r, "tag_name"));
                        if (string.IsNullOrEmpty(t)) continue;
                        if (string.IsNullOrEmpty(ddsLatest)) ddsLatest = t;
                        ddsCnt++;
                    }
                    string ddsLocal = "未知";
                    if (!string.IsNullOrEmpty(ddScrDir) && File.Exists(Path.Combine(ddScrDir, "DD_Screen.exe")))
                        ddsLocal = FileVersionInfo.GetVersionInfo(Path.Combine(ddScrDir, "DD_Screen.exe")).FileVersion ?? "已安装";
                    if (ddsLatest.Length > 0)
                        lines.Add(string.Format("DD_Screen 当前: {0}  最新: {1}（仓库 {2}，共 {3} 个 release）", ddsLocal, ddsLatest, ddScrRepo, ddsCnt));
                    else
                        lines.Add(string.Format("DD_Screen 当前: {0}  最新: 暂无 release（仓库 {1}）", ddsLocal, ddScrRepo));
                }
                catch (Exception exDds) { G.Log("  DD_Screen 查询异常: " + Util.L10N(exDds.Message)); }
            }

            // ---- QQ：官方最新（rainbow）+ qq-versions 镜像仓库 + NapCat body 直链合并 ----
            Dictionary<string, string> qqOfficial = new Dictionary<string, string>();
            try
            {
                int scTmp;
                string pcBody = Net.HttpGet("https://qq-web.cdn-go.cn/im.qq.com_new/latest/rainbow/pcConfig.json?t=" + (int)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds,
                    new Dictionary<string, string> { { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)" } }, 15000, out scTmp);
                if (pcBody != null)
                {
                    var pc = Net.JsonDict(pcBody);
                    var win = Net.JsonObj(Net.JsonGet(pc, "Windows"));
                    if (win != null && Net.JsonStr(Net.JsonGet(win, "version")).Length > 0)
                    {
                        qqOfficial["ver"] = Net.JsonStr(Net.JsonGet(win, "version"));
                        string du = Net.JsonStr(Net.JsonGet(win, "ntDownloadX64Url"));
                        if (du.Length > 0) qqOfficial["exeUrl"] = du;
                        string ud = Net.JsonStr(Net.JsonGet(win, "updateDate"));
                        if (ud.Length > 0) qqOfficial["date"] = ud;
                    }
                }
            }
            catch { }
            Dictionary<string, string> qqLogDates = new Dictionary<string, string>();
            try
            {
                int sc;
                string wlr = Net.HttpGet("https://qq-web.cdn-go.cn/im.qq.com_new/latest/rainbow/windowsLog.js",
                    new Dictionary<string, string> { { "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)" } }, 15000, out sc);
                if (wlr != null)
                {
                    foreach (Match vm in Regex.Matches(wlr, "\"version\"\\s*:\\s*\"[^\"]*?([0-9]+\\.[0-9]+\\.[0-9]+)\"\\s*,\\s*\"date\"\\s*:\\s*\"([0-9-]+)\""))
                    {
                        string v3 = vm.Groups[1].Value;
                        if (!qqLogDates.ContainsKey(v3)) qqLogDates[v3] = vm.Groups[2].Value;
                    }
                }
            }
            catch { }
            List<VerEntry> qqAll = new List<VerEntry>();
            Dictionary<string, bool> seenQQ = new Dictionary<string, bool>();
            string qqBody = Net.GitHubApi("https://api.github.com/repos/" + qqRepo + "/releases?per_page=100", cfgToken, mirror, 60000);
            object[] qqRel = Net.JsonArr(qqBody == null ? null : Net.JsonArray(qqBody));
            if (qqBody != null && qqRel.Length == 0)
                G.Log("  QQ 响应诊断：长度=" + qqBody.Length + " 开头=" + qqBody.Substring(0, Math.Min(80, qqBody.Length)).Replace("\n", " "));
            foreach (object ro in qqRel)
            {
                Dictionary<string, object> r = Net.JsonObj(ro);
                if (r == null) continue;
                foreach (object ao in Net.JsonArr(Net.JsonGet(r, "assets")))
                {
                    Dictionary<string, object> a = Net.JsonObj(ao);
                    if (a == null) continue;
                    string an = Net.JsonStr(Net.JsonGet(a, "name"));
                    // ⚠ 两种资产名格式都要吃：QQ_9.9.33_260813_x64_01.exe（现行）/ QQ_9.9.30-260511_x64_01.exe（旧快照）
                    Match am = Regex.Match(an, @"^QQ_([0-9]+\.[0-9]+\.[0-9]+)[-_]([0-9]+)_x64(?:_[0-9]+)?\.exe$");
                    if (!am.Success) continue;
                    string ver = am.Groups[1].Value;
                    if (seenQQ.ContainsKey(ver)) continue;
                    seenQQ[ver] = true;
                    string qqDate = qqLogDates.ContainsKey(ver) ? qqLogDates[ver] : "";
                    if (qqDate.Length == 0)
                    {
                        Match dm = Regex.Match(an, "_((?:[0-9]{2})(?:[0-9]{4}))_");
                        if (dm.Success && dm.Groups[1].Value.Length == 6)
                        {
                            string ymd = dm.Groups[1].Value;
                            qqDate = "20" + ymd.Substring(0, 2) + "-" + ymd.Substring(2, 2) + "-" + ymd.Substring(4, 2);
                        }
                    }
                    qqAll.Add(new VerEntry
                    {
                        Ver = ver, Label = "QQ " + ver + "（镜像仓库历史版）",
                        Urls = new List<QQChannel> { new QQChannel { Src = "repo", Url = Net.JsonStr(Net.JsonGet(a, "browser_download_url")) } },
                        Date = qqDate
                    });
                }
                if (qqAll.Count >= 50) break;
            }
            int qqHistCount = qqAll.Count;
            // NapCat body 直链版本并入：同版本号合并进渠道首位（重复只留一条）
            foreach (var kv in napQqLinks)
            {
                var dup = qqAll.FirstOrDefault(e => e.Ver == kv.Key);
                if (dup != null)
                {
                    if (dup.Urls.All(u => u.Url != kv.Value))
                        dup.Urls.Insert(0, new QQChannel { Src = "napcat-rec", Url = kv.Value });
                }
                else
                {
                    qqAll.Add(new VerEntry
                    {
                        Ver = kv.Key, Label = "QQ " + kv.Key + "（NapCat 历史推荐直链）",
                        Urls = new List<QQChannel> { new QQChannel { Src = "napcat-rec", Url = kv.Value } }, Date = ""
                    });
                }
            }
            // 官方最新条目：同版本合并直链排最前，否则插到最前
            if (qqOfficial.ContainsKey("ver"))
            {
                string over = qqOfficial["ver"], ourl = qqOfficial.ContainsKey("exeUrl") ? qqOfficial["exeUrl"] : "", odate = qqOfficial.ContainsKey("date") ? qqOfficial["date"] : "";
                var dup = qqAll.FirstOrDefault(e => e.Ver == over);
                var officialSrc = new QQChannel { Src = "official", Url = ourl };
                if (dup != null)
                {
                    qqAll.Remove(dup);
                    dup.Urls.Insert(0, officialSrc);
                    dup.Label = "QQ " + dup.Ver + "（官方最新·直连·多渠道）";
                    dup.Date = odate;
                    qqAll.Insert(0, dup);
                }
                else
                {
                    qqAll.Insert(0, new VerEntry
                    {
                        Ver = over, Label = "QQ " + over + "（官方最新·直连）",
                        Urls = new List<QQChannel> { officialSrc }, Date = odate
                    });
                }
            }
            // 历史包按版本号降序（官方最新条目保持第一位）
            if (qqAll.Count > 1 && qqAll[0].Urls != null && qqAll[0].Urls.Count > 0 && qqAll[0].Urls[0].Src == "official")
            {
                var head = qqAll[0];
                var rest = qqAll.Skip(1).OrderByDescending(e => VerTuple(e.Ver)).ToList();
                qqAll = new List<VerEntry> { head };
                qqAll.AddRange(rest);
            }
            else if (qqAll.Count > 1)
            {
                qqAll = qqAll.OrderByDescending(e => VerTuple(e.Ver)).ToList();
            }
            // NapCat 最低 QQ：读已装 NapCat 的 qqnt.json（选中其它版本由探针覆盖）
            string napMinQQ = "";
            try
            {
                if (!string.IsNullOrEmpty(napcatDir))
                {
                    string qj = Path.Combine(napcatDir, "qqnt.json");
                    if (File.Exists(qj))
                    {
                        var q = Net.JsonDict(File.ReadAllText(qj, Encoding.UTF8));
                        string qv = q == null ? "" : Net.JsonStr(Net.JsonGet(q, "version"));
                        Match m = Regex.Match(qv, @"^([0-9]+\.[0-9]+\.[0-9]+)");
                        if (m.Success) napMinQQ = m.Groups[1].Value;
                    }
                }
            }
            catch { }
            List<VerEntry> qqList = new List<VerEntry>();
            foreach (VerEntry e in qqAll)
            {
                if (e.Urls != null && e.Urls.Count > 0 && e.Urls[0].Src == "official") { qqList.Add(e); continue; }
                if (string.IsNullOrEmpty(napMinQQ)) { qqList.Add(e); continue; }
                if (VerGE(e.Ver, napMinQQ)) qqList.Add(e);
            }
            if (qqAll.Count > 0)
            {
                string note;
                if (!string.IsNullOrEmpty(napMinQQ))
                    note = string.Format("（按 NapCat 最低要求 >= {0} 过滤：保留 {1}/{2} 条）", napMinQQ, qqList.Count, qqAll.Count);
                else
                    note = string.Format("（未装 NapCat 或未读到版本要求，全量 {0} 条）", qqList.Count);
                if (qqHistCount == 0 && G.LastApiErr.Length > 0) note += "；历史包查询失败（" + G.LastApiErr + "）";
                lines.Add(string.Format("QQ  官方最新: {0}  已列出 {1} 个可选版本{2}", qqOfficial.ContainsKey("ver") ? qqOfficial["ver"] : "-", qqList.Count, note));
                lines.Add("说明：QQNT 官方直链的发布目录 hash 无法按版本推导，历史版本以镜像仓库归档与 NapCat 推荐直链为准（能程序化获取的源已全部并入，不是官方全量版本数）。");
            }
            else
            {
                lines.Add("QQ      版本列表获取失败（可稍后重试或直接去 im.qq.com 下载）");
            }
            qqList = LimitForDisplay(qqList.OrderByDescending(e => e.Date).ToList(), ShowCount("QQShowCount"));
            vl.Qq = qqList; vl.QqAll = qqAll; vl.NapMinQQ = napMinQQ;

            foreach (string l in lines) G.Log("  " + l);
            lock (G.ResLock)
            {
                G.PendingVerLists = vl;
                // 🔴 必须用 CRLF：WinForms 多行 TextBox 不识别裸 LF
                G.PendingVerLabel = string.Join("\r\n", lines.ToArray());
            }
        }

        private static long VerTuple(string v)
        {
            long a = 0, b = 0, c = 0;
            string[] p = (v ?? "").Split('.');
            int t;
            if (p.Length >= 1 && int.TryParse(p[0], out t)) a = t;
            if (p.Length >= 2 && int.TryParse(p[1], out t)) b = t;
            if (p.Length >= 3 && int.TryParse(p[2], out t)) c = t;
            return a * 1000000 + b * 1000 + c;
        }

        public static bool VerGE(string a, string b) { return VerTuple(a) >= VerTuple(b); }

        public static List<VerEntry> FilterQQList(string minQQ, bool ignore)
        {
            List<VerEntry> all = QQListAll;
            if (all == null || all.Count == 0) return QQList;
            if (ignore || string.IsNullOrEmpty(minQQ)) return all;   // 用户勾选忽略=主动看全部，不受显示条数限
            return LimitForDisplay(all.Where(e => VerGE(e.Ver, minQQ)).ToList(), ShowCount("QQShowCount"));
        }

        // ================= NapCat 版本 -> QQ 兼容探针（后台） =================
        public static void StartNapQQProbe(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return;
            if (LastProbedNapTag == tag) return;
            LastProbedNapTag = tag;
            string repo = G.CfgGet("NapCatRepo"), mirror = G.CfgGet("GithubMirror");
            Task.Run(delegate
            {
                NapProbeResult outp = new NapProbeResult { Tag = tag };
                try
                {
                    // qqnt.json（源码仓库按 tag）
                    string raw = "https://raw.githubusercontent.com/" + repo + "/" + tag + "/packages/napcat-shell-loader/qqnt.json";
                    string url = string.IsNullOrEmpty(mirror) ? raw : mirror.TrimEnd('/') + "/" + raw;
                    int sc;
                    string txt = Net.HttpGet(url, null, 10000, out sc);
                    if (txt != null)
                    {
                        Match m = Regex.Match(txt, "\"version\"\\s*:\\s*\"([0-9]+\\.[0-9]+\\.[0-9]+)");
                        if (m.Success) outp.MinQQ = m.Groups[1].Value;
                    }
                    // release body（推荐 QQ 官方直链）——API 直连失败走镜像前缀兜底
                    string rel = Net.GitHubApi("https://api.github.com/repos/" + repo + "/releases/tags/" + tag, G.CfgGet("GithubToken"), mirror, 20000);
                    if (rel != null)
                    {
                        Dictionary<string, object> rd = Net.JsonDict(rel);
                        string body = rd == null ? "" : Net.JsonStr(Net.JsonGet(rd, "body"));
                        string link = Regex.Match(body, @"https://dldir1\.qq\.com/qqfile/qq/QQNT/[0-9a-f]+/QQ[0-9.]+_x64\.exe").Value;
                        if (!string.IsNullOrEmpty(link))
                        {
                            outp.RecVer = Regex.Match(link, @"QQ([0-9.]+)_x64").Groups[1].Value;
                            // 直链必须先验证可达性——明确 404=腾讯下线该 hash（不显示）；网络错误/403=保留（多渠道兜底）
                            bool reachable = true;
                            try
                            {
                                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(link);
                                req.Method = "GET";
                                req.AddRange(0, 2047);
                                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                                req.Timeout = 8000;
                                using (var resp = (HttpWebResponse)req.GetResponse()) { }
                            }
                            catch (WebException wex)
                            {
                                HttpWebResponse er = wex.Response as HttpWebResponse;
                                if (er != null && (int)er.StatusCode == 404) reachable = false;
                            }
                            if (reachable)
                            {
                                outp.RecUrl = link;
                                Match mb = Regex.Match(body, @"最低可以使用(\d{4,6})版本");
                                if (mb.Success) G.Log(string.Format("NapCat {0} 推荐 QQ {1}（官方直链可用），最低 build {2}", tag, outp.RecVer, mb.Groups[1].Value));
                                else G.Log(string.Format("NapCat {0} 推荐 QQ {1}（官方直链可用）", tag, outp.RecVer));
                            }
                            else
                            {
                                G.Log(string.Format("NapCat {0} 的推荐 QQ {1} 直链已被腾讯下线，不加入下拉。", tag, outp.RecVer));
                                G.Log("  如需该版本可自行用其他下载器（如迅雷）下载：" + link);
                            }
                        }
                    }
                    if (outp.MinQQ.Length > 0 && outp.RecUrl.Length == 0)
                        G.Log("NapCat " + tag + " 最低支持 QQ " + outp.MinQQ + "（未找到可用的推荐直链）");
                }
                catch { }
                lock (G.ResLock) { G.PendingNapProbe = outp; }
            });
        }

        // ================= 安装主目录 / 安装目标 =================
        public static string GetDownloadDir()
        {
            // 🔴 F3/F4 修复（红队 2026-10-10）：主目录含引号等非法字符时 Path.Combine 直接抛英文
            //   ArgumentException 糊脸；创建失败也被 catch{} 吞掉返回不存在的路径。
            //   统一改为：非法 → 中文日志 + null（入口 EnsureManagerHome 已引导，此处兜底）。
            string home = G.CfgGet("ManagerHome");
            if (string.IsNullOrEmpty(home)) return null;
            if (home.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                G.Log("主目录含非法字符（" + home + "），无法确定下载缓存目录——请在设置中修正主目录");
                return null;
            }
            string d;
            try { d = Path.Combine(home, "DDMdownload"); }
            catch (Exception ex) { G.Log("下载缓存目录拼接失败（" + Util.L10N(ex.Message) + "），请检查主目录配置"); return null; }
            if (!Directory.Exists(d))
            {
                try { Directory.CreateDirectory(d); }
                catch (Exception ex) { G.Log("无法创建下载缓存目录 " + d + "：" + Util.L10N(ex.Message) + "——请确认主目录可写或换目录"); return null; }
            }
            return d;
        }

        // 安装目标解析（主目录模型）：已有独立安装原地更新；否则 <主目录>\DDBOT / NapCat
        public static string GetInstallTarget(string kind, string currentDir, string sub)
        {
            if (!string.IsNullOrEmpty(currentDir) && Directory.Exists(currentDir)) return currentDir;
            string home = G.CfgGet("ManagerHome");
            if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
            {
                string p = Path.Combine(home, sub);
                return p;
            }
            return null;
        }

        public static void SaveInstallTarget(string key, string dir)
        {
            G.CfgSet(key, dir);
            Util.SaveCfg();
            ConfigForm.SyncInstallTargetBox(key, dir);
        }

        // ================= 安装入口（UI 线程：校验+确认，后台线程执行） =================
        public static void StartDDBotInstall()
        {
            if (!ConfigForm.EnsureManagerHome()) return;
            string dlDir = GetDownloadDir();
            if (dlDir == null) return;
            VerEntry sel = DDBotSel;
            if (sel == null && ConfigForm.Instance != null && !ConfigForm.Instance.IsDisposed && DDList.Count > 0)
                sel = DDList.FirstOrDefault(e => e.Label == ConfigForm.Instance.DDVerComboText());
            if (sel == null)
            {
                if (DDList.Count == 0)
                {
                    StartUpdateCheck();
                    MessageBox.Show("版本列表为空，已自动在后台刷新版本数据。\n\n请等主窗口日志出现 DDBOT 的最新版本信息后，\n在『DDBOT 版本』下拉中选择版本，再点『安装 DDBOT 更新』。", "提示");
                    return;
                }
                MessageBox.Show("请在『DDBOT 版本』下拉中选择要安装的版本/变体（支持下拉点选或输入模糊检索）。", "提示");
                return;
            }
            // Actions 构建产物下载强制认证：无 Token 提前拦截（别让用户下载到一半 401）
            if (sel.Tag.StartsWith("CI-") && string.IsNullOrEmpty(G.CfgGet("GithubToken")))
            {
                MessageBox.Show("该版本是 GitHub Actions 构建产物，下载必须携带 GitHub Token。\n请先在版本更新页点『登录获取』或手动填入 Token 并保存。", "需要 GitHub Token");
                return;
            }
            string dir = GetInstallTarget("DDBOT", G.CfgGet("DDBotDir"), "DDBOT");
            if (dir == null)
            {
                MessageBox.Show("无法解析安装目录：主目录未设置且现有 DDBOT 目录无效。", "无法安装");
                return;
            }
            SaveInstallTarget("DDBotDir", dir);
            string mirror = ConfigForm.ResolveMirror();
            if (mirror == null) return;
            bool fresh = true;
            if (!string.IsNullOrEmpty(G.DDBotExe) && File.Exists(G.DDBotExe)) fresh = false;
            else if (Util.SafeFiles(dir, "DDBOT*.exe").Length > 0) fresh = false;
            // 变体：复选框决定 cli/cgo。
            // 🔴 单包条目（只有 ZipUrl）里往往同时含 cli 与 cgo 两个 exe —— 期望变体必须一路传到底，
            //   不能因为"只有一个包"就把 variant 置空（那样会按体积挑中更大的 cgo，用户实测 2026-10-10）。
            bool useCgo = ConfigForm.DDBotUseCgo();
            string wantVariant = useCgo ? "cgo" : "cli";
            string zipUrl = useCgo ? sel.ZipUrlCgo : sel.ZipUrlCli;
            string md5Url = useCgo ? sel.Md5UrlCgo : sel.Md5UrlCli;
            if (string.IsNullOrEmpty(zipUrl))
            {
                zipUrl = sel.ZipUrl; md5Url = sel.Md5Url;
                G.Log("安装 DDBOT " + sel.Tag + "：只有单一安装包，将从包内挑选 " + wantVariant.ToUpper() + " 版程序");
            }
            if (string.IsNullOrEmpty(zipUrl))
            {
                bool fbCli = useCgo;
                zipUrl = fbCli ? sel.ZipUrlCli : sel.ZipUrlCgo;
                md5Url = fbCli ? sel.Md5UrlCli : sel.Md5UrlCgo;
                if (zipUrl.Length > 0)
                    G.Log("安装 DDBOT " + sel.Tag + "：没有" + wantVariant.ToUpper() + "变体包，改用 " + (fbCli ? "CLI" : "CGO") + " 包");
            }
            if (string.IsNullOrEmpty(zipUrl)) { MessageBox.Show("该版本没有可用的 Windows 安装包。", "无法安装"); return; }
            string confirm = fresh
                ? "确定全新安装 DDBOT " + sel.Tag + "（" + wantVariant.ToUpper() + " 版）？\n\n目标目录：" + dir + "\n将下载并解压主程序（目录中已有文件不受影响）。"
                : "确定安装 DDBOT " + sel.Tag + "（" + wantVariant.ToUpper() + " 版）？\n\n将关闭 DDBOT，把现有程序移入备份文件夹（" + Util.GetBackupDir("DDBOT") + "），\n再用新程序替换——组件目录里只保留新版本。\napplication.yaml / template / 数据库不会被改动。";
            if (MessageBox.Show(confirm, "安装确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            if (!G.BeginInstallJob("DDBOT")) return;
            string tag = sel.Tag;
            string ddbotExe = G.DDBotExe;
            Task.Run(delegate {
                ConfigForm.EnsureAutoMirrorPicked();   // 「自动」镜像：确认后才实测选源并写回选择（不卡 UI，后续安装不重复检测）
                mirror = ConfigForm.ResolveMirror();
                DDInstallThread(tag, zipUrl, md5Url, wantVariant, mirror, dlDir, dir, ddbotExe, false, fresh);
            });
        }

        // ================= Twitter/FFmpeg 依赖检查（用户定版 2026-10-09） =================
        // 已安装的是否 CGO 版（内置 FFmpeg）：exe 名带 cgo 优先；否则看安装时记录的变体
        public static bool InstalledIsCgo()
        {
            string exe = G.DDBotExe;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                string dir = G.CfgGet("DDBotDir");
                if (!string.IsNullOrEmpty(dir))
                {
                    try
                    {
                        string f = Util.SafeFiles(dir, "DDBOT*.exe").OrderByDescending(x => new FileInfo(x).Length).FirstOrDefault();
                        if (f != null) exe = f;
                    }
                    catch { }
                }
            }
            bool haveExe = !string.IsNullOrEmpty(exe) && File.Exists(exe);
            if (haveExe && Path.GetFileName(exe).IndexOf("cgo", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!haveExe) return false;   // 没装 DDBOT 不能当作 CGO
            return G.CfgGet("DDBotInstalledVariant").Trim().Equals("cgo", StringComparison.OrdinalIgnoreCase);
        }

        // 本机是否有 ffmpeg：DDBOT 目录旁 或 系统 PATH
        public static bool FfmpegAvailable()
        {
            string dir = G.CfgGet("DDBotDir");
            if (!string.IsNullOrEmpty(dir))
            {
                try { if (File.Exists(Path.Combine(dir, "ffmpeg.exe"))) return true; } catch { }
            }
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string p in path.Split(';'))
                {
                    string t = p.Trim().Trim('"');
                    if (t.Length == 0) continue;
                    try { if (File.Exists(Path.Combine(t, "ffmpeg.exe"))) return true; } catch { }
                }
            }
            catch { }
            return false;
        }

        // Twitter 配置成功后的依赖检查：CGO 版或本机有 ffmpeg → 忽略；
        // 否则提示是否改用 CGO 版重装——用**当前版本**检索对应 cgo 包，找不到则引导去版本更新页
        public static void CheckFfmpegForTwitter()
        {
            if (InstalledIsCgo() || FfmpegAvailable()) return;
            DialogResult dr = MessageBox.Show(
                "Twitter 订阅依赖 FFmpeg。\r\n\r\n" +
                "当前 DDBOT 不是 CGO 版（CGO 版内置 FFmpeg），本机也未在 PATH 或 DDBOT 目录找到 ffmpeg。\r\n\r\n" +
                "是否改用 CGO 版重新安装？（会用当前版本检索对应的 CGO 安装包）",
                "Twitter 需要 FFmpeg", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (dr != DialogResult.Yes) return;

            if (DDList.Count == 0)
            {
                StartUpdateCheck();
                MessageBox.Show("版本列表尚未加载，已在后台查询。\r\n请等主窗口日志出现版本信息后，到『版本更新』页手动选择 CGO 版本安装。", "提示");
                ConfigForm.SelectVerPage();
                return;
            }
            string cur = G.CfgGet("DDBotVersion");
            VerEntry e = null;
            if (!string.IsNullOrEmpty(cur))
                e = DDList.FirstOrDefault(x => x.Tag == cur && !string.IsNullOrEmpty(x.ZipUrlCgo));
            if (e == null)
            {
                MessageBox.Show("没有找到当前版本" + (string.IsNullOrEmpty(cur) ? "（未记录）" : " " + cur) +
                    " 对应的 CGO 安装包。\r\n请到『版本更新』页手动选择一个 CGO 版本安装。", "需要手动选择");
                ConfigForm.SelectVerPage();
                return;
            }
            DDBotSel = e;
            ConfigForm.SetDDBotVariant(true);
            ConfigForm.SelectVerPage();
            StartDDBotInstall();
        }

        // 多镜像顺序兜底下载：配置的镜像优先 -> 其余镜像按测速延迟升序 -> 直连，最多 4 次。
        // 取消立即上抛；腾讯直链/CI artifact（需专属头或 Bearer）不走镜像。
        // label=组件标签（DDBOT/NapCat/QQ），进度日志带 [label] 前缀区分并发下载（用户实测反馈）
        /// 下载候选源顺序（纯函数，可测）：
        /// 常规 = 配置镜像 → 测速排序镜像（≤4）→ 直连兜底；
        /// 系统代理开启 = **直连提前到首位**（直连经代理访问 GitHub 更快，2026-10-11 用户需求），
        /// 镜像整体降为后备。
        internal static List<string> BuildDownloadCandidates(string configuredMirror, bool proxyOn)
        {
            List<string> cands = new List<string>();
            if (proxyOn) cands.Add("");
            if (!string.IsNullOrEmpty(configuredMirror)) cands.Add(configuredMirror.TrimEnd('/') + '/');
            var sorted = ConfigForm.MirrorPresets
                .Where(p => !cands.Contains(p))
                .OrderBy(p => { int v; return ConfigForm.MirrorLatency.TryGetValue(p, out v) && v >= 0 ? v : int.MaxValue; })   // 失败(-1)排最后
                .ToList();
            foreach (string p in sorted) { if (cands.Count >= (proxyOn ? 5 : 4)) break; cands.Add(p); }
            if (!proxyOn) cands.Add("");   // 直连兜底
            return cands;
        }

        /// 解压缓存 zip；失败即删坏缓存并给中文指引（用户实测：镜像 200 返回 553 字节 HTML
        /// 错误页被存成 zip → "找不到中央目录结尾记录" → 坏文件留在 DDMdownload 反复炸）。
        /// FastDownload 的 PK 魔数守卫拦截**新下载**；这里兜底**已落盘的坏缓存**（含历史遗留）。
        private static void ExtractZipCached(string zip, string xdir)
        {
            try { Util.ExtractZip(zip, xdir, null); }
            catch (Exception ex)
            {
                try { File.Delete(zip); } catch { }
                G.Log("  压缩包校验失败（" + Util.L10N(ex.Message) + "），已自动删除损坏的缓存文件");
                G.Log("  请再点一次安装重新下载（若再次失败，建议到 设置→版本更新 换一个 GitHub 镜像）");
                throw new Exception("下载缓存损坏（已清除，请重试安装）");
            }
        }

        private static void DownloadResilient(string rawUrl, string dest, string ua,
            Dictionary<string, string> headers, string token, Action<string> log, string configuredMirror, bool allowMirror, string label)
        {
            string t = string.IsNullOrEmpty(label) ? "  " : "[" + label + "] ";
            bool isTencent = Regex.IsMatch(rawUrl, @"dldir1\.qq\.com|qqdl\.gtimg\.cn|qq\.com");
            if (!allowMirror || isTencent || rawUrl.StartsWith("https://api.github.com/"))
            {
                Net.FastDownload(rawUrl, dest, ua, headers, token, log, label);
                return;
            }
            List<string> cands = BuildDownloadCandidates(configuredMirror, Util.SystemProxyActive());
            Exception last = null;
            int total = Math.Min(5, cands.Count);
            for (int i = 0; i < total; i++)
            {
                string m = cands[i];
                string url = string.IsNullOrEmpty(m) ? rawUrl : m + rawUrl;
                string srcName = string.IsNullOrEmpty(m) ? "直连" : m;
                try
                {
                    log(string.Format("{0}下载源尝试 {1}/{2}: {3}", t, i + 1, total, srcName));
                    Net.FastDownload(url, dest, ua, headers, token, log, label);
                    return;
                }
                catch (DownloadCancelledException) { throw; }
                catch (Exception ex) { last = ex; log(t + "下载源失败: " + Util.L10N(ex.Message)); }
            }
            throw last != null ? last : new Exception("全部下载源均失败");
        }

        internal static string DDBotCacheName(string tag, string variant, string sourceUrl)
        {
            string safeTag = Regex.Replace(tag ?? "", @"[\\/:""*?<>|]", "_");
            if (safeTag.Length > 60) safeTag = safeTag.Substring(0, 60);
            string flavor = variant == "cgo" || variant == "cli" ? variant : "single";
            byte[] digest;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                digest = sha.ComputeHash(Encoding.UTF8.GetBytes(sourceUrl ?? ""));
            string identity = BitConverter.ToString(digest, 0, 8).Replace("-", "").ToLowerInvariant();
            return "DDBOT_" + safeTag + "_" + flavor + "_" + identity + ".zip";
        }

        internal static string ClassifyDDBotVariant(string exePath)
        {
            string n = Path.GetFileNameWithoutExtension(exePath) ?? "";
            if (n.IndexOf("cli", StringComparison.OrdinalIgnoreCase) >= 0) return "cli";
            if (n.IndexOf("cgo", StringComparison.OrdinalIgnoreCase) >= 0) return "cgo";
            return "";
        }

        /// 按用户勾选的变体挑 exe。
        /// 🔴 单包 zip 内同时含 cli 与 cgo 时（用户实测 2026-10-10）：旧实现把 variant 清空后
        ///   按文件大小取最大，永远选中内置 FFmpeg 的 cgo —— 不勾选 CGO 也装成 cgo。
        ///   现在**始终**传入期望变体；只有包内确实没有该变体时才改装另一个并明确说明。
        internal static string SelectDDBotPackageExe(IEnumerable<string> orderedPaths, string expectedVariant, out string note)
        {
            note = "";
            var files = (orderedPaths ?? Enumerable.Empty<string>())
                .Where(p => Path.GetFileName(p).StartsWith("DDBOT", StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count == 0) throw new InvalidDataException("安装包内未找到 DDBOT 主程序，未替换本地文件");
            string want = expectedVariant == "cgo" || expectedVariant == "cli" ? expectedVariant : "";
            if (files.Count == 1)
            {
                string only = ClassifyDDBotVariant(files[0]);
                if (want.Length > 0 && only.Length > 0 && only != want)
                    note = "  安装包内只有 " + only.ToUpper() + " 版（本次选择的是 " + want.ToUpper() + "），已改装该版本";
                else if (want == "cgo" && only.Length == 0)
                    note = "  安装包内只有未带变体标识的程序（按真实形态视为 CLI 版），没有 CGO 包";
                return files[0];
            }
            string exact = files.FirstOrDefault(f => ClassifyDDBotVariant(f) == want);
            if (exact != null) return exact;
            // 没有带期望变体标识的程序时：无标识的那个才是另一种变体
            // （真实形态：DDBOT-WSa.exe = CLI，DDBOT-WSa-cgo.exe = CGO）
            string plain = files.FirstOrDefault(f => ClassifyDDBotVariant(f).Length == 0);
            if (plain != null)
            {
                note = "  安装包内没有 " + want.ToUpper() + " 标识的程序，按未带变体标识的程序安装";
                return plain;
            }
            string tagged = files.FirstOrDefault(f => ClassifyDDBotVariant(f).Length > 0);
            if (tagged != null)
            {
                note = "  安装包内只有 " + ClassifyDDBotVariant(tagged).ToUpper() + " 版（本次选择的是 " + want.ToUpper() + "），已改装该版本";
                return tagged;
            }
            return files[0];
        }

        internal static string SelectDDBotPackageExe(IEnumerable<string> orderedPaths, string expectedVariant)
        {
            string note;
            return SelectDDBotPackageExe(orderedPaths, expectedVariant, out note);
        }

        internal static string InstalledVariantFor(string exePath, string packageVariant)
        {
            string name = Path.GetFileNameWithoutExtension(exePath);
            if (name.IndexOf("cgo", StringComparison.OrdinalIgnoreCase) >= 0) return "cgo";
            if (name.IndexOf("cli", StringComparison.OrdinalIgnoreCase) >= 0) return "cli";
            // 无标识程序按真实形态视为 CLI（真实单包形态里 CLI 不带标识；CGO 一定带）——
            // 记 cli 的方向是安全的：FFmpeg 检查会多提示一次，而不是漏报
            return "cli";
        }

        private static void DDInstallThread(string tag, string zipUrl, string md5Url, string variant, string mirror, string dlDir, string ddbotDir, string ddbotExe, bool wasEmpty, bool fresh)
        {
            Action<string> ulog = delegate(string m) { G.Log(m); };
            string prevVer = G.CfgGet("DDBotVersion");   // 被替换的当前版本——回滚提示与版本号回退用
            // 🔴 targetExe 在线程内按 PS 语义重解析（UI 判 fresh 后 exe 可能已被进程/路径变化影响）
            if (string.IsNullOrEmpty(ddbotExe) || !File.Exists(ddbotExe))
            {
                var cand = Util.SafeFiles(ddbotDir, "DDBOT*.exe")
                    .Select(f => new FileInfo(f)).OrderByDescending(f => f.Length).FirstOrDefault();
                if (cand != null) ddbotExe = cand.FullName;
            }
            string temp = Path.Combine(Path.GetTempPath(), "ddbot-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(temp);
                string zip = Path.Combine(dlDir, DDBotCacheName(tag, variant, zipUrl));
                // 🔴 D1 修复（白盒审计 2026-10-10）：只在缓存已存在时才做占用检查。
                //   旧写法把 CacheReady(false=无缓存) 当致命错误直接 return——全新安装必然无缓存，
                //   下载分支永不可达，DDBOT 安装整体失效。必须与 NapInstallThread 同构：
                //   无缓存 → 走下载；有缓存但被占用 → 等待重试/给中文引导后才中止。
                if (File.Exists(zip) && new FileInfo(zip).Length > 1048576)
                {
                    string cacheIssue = null;
                    if (!Util.CacheReady(zip, m => G.Log(m), out cacheIssue))
                    {
                        G.Log(string.Format("安装 DDBOT {0}：{1}", tag, cacheIssue));
                        G.Log("  可点『清除已下载内容』删除半成品后重装，或等待当前操作/杀毒扫描结束再试");
                        G.MarkInstallResult("DDBOT", "缓存的 zip 被占用（" + cacheIssue + "）");
                        return;
                    }
                    G.Log(string.Format("安装 DDBOT {0}：已缓存 {1} MB 的 zip（DDMdownload），跳过下载", tag, Math.Round(new FileInfo(zip).Length / 1048576.0, 1)));
                }
                else
                {
                    bool isCI = zipUrl.StartsWith("https://api.github.com/");
                    G.Log("安装 DDBOT " + tag + "：下载中（流式，实时显示进度）...");
                    DownloadResilient(zipUrl, zip, "DDBOT-Manager", null, isCI ? G.CfgGet("GithubToken") : null, ulog, mirror, !isCI, "DDBOT");
                    G.Log(string.Format("  下载完成 {0} MB（已保留在 DDMdownload）", Math.Round(new FileInfo(zip).Length / 1048576.0, 1)));
                }
                if (!string.IsNullOrEmpty(md5Url))
                {
                    try
                    {
                        bool isCIMd = md5Url.StartsWith("https://api.github.com/");
                        string mdl = (isCIMd || string.IsNullOrEmpty(mirror)) ? md5Url : mirror.TrimEnd('/') + "/" + md5Url;
                        Dictionary<string, string> h = null;
                        if (!string.IsNullOrEmpty(G.CfgGet("GithubToken"))) h = new Dictionary<string, string> { { "Authorization", "Bearer " + G.CfgGet("GithubToken") } };
                        int sc;
                        string md5Text = Net.HttpGet(mdl, h, 60000, out sc);
                        if (md5Text == null) throw new Exception("下载失败");
                        string expected = md5Text.Trim().Split(new char[] { ' ', '\t' })[0].ToLower();
                        string actual = CalcMd5(zip);
                        if (expected != actual)
                        {
                            G.Log("  MD5 校验失败（预期 " + expected + " / 实际 " + actual + "），已中止，本地文件未改动");
                            G.MarkInstallResult("DDBOT", "MD5 校验失败（预期 " + expected + " / 实际 " + actual + "）");
                            return;
                        }
                        G.Log("  MD5 校验通过");
                    }
                    catch (Exception ex) { G.Log("  MD5 文件下载失败，跳过校验继续（" + Util.L10N(ex.Message) + "）"); }
                }
                string xdir = Path.Combine(temp, "x");
                ExtractZipCached(zip, xdir);
                var cands = Directory.GetFiles(xdir, "*.exe", SearchOption.AllDirectories);
                string pickNote;
                FileInfo newExe = new FileInfo(SelectDDBotPackageExe(cands, variant, out pickNote));
                if (!string.IsNullOrEmpty(pickNote)) G.Log(pickNote);
                // 🔴 安装期 PE 自检：包内主程序必须是有效 64 位 Windows 程序——坏包/HTML 假 zip
                // 的垃圾文件在此拦下（中文提示+删除坏缓存重下），绝不落进安装目录（否则启动时
                // Windows 弹"不支持的 16 位应用程序"，用户看不懂）。
                // 探针模式（SuppressProcessLaunch）跳过——探针伪造的假 exe 本就不是有效 PE
                if (!G.SuppressProcessLaunch && !Util.IsValidWin64Exe(newExe.FullName))
                    throw new Exception("包内程序 " + newExe.Name + " 不是有效的 64 位 Windows 程序——安装包可能损坏或不是 DDBOT 官方包，已中止（坏缓存已清除，请重试或换下载源）");
                G.Log("  将安装：" + newExe.Name + "（" + Math.Round(newExe.Length / 1048576.0, 1) + " MB，" + variant.ToUpper() + " 变体）");
                if (G.DlCancel) throw new DownloadCancelledException();

                // 🔴 落盘顺序（用户定版 2026-10-10）：关闭 → 旧程序移入备份文件夹（=删除原文件）→ 新程序就位。
                //   旧实现是 targetExe + ".bak" 留在组件目录，且只替换同名文件——目录里同时留着旧版本名的
                //   程序，会让保活/启动找错 exe，也正是"已有别的版本程序就装不上"的来源。
                string backupDir = Util.GetBackupDir("DDBOT");
                string bkGuide = null;
                if (!Util.ValidateBackupDir("DDBOT", ddbotDir, out bkGuide))
                {
                    G.Log("  备份文件夹不可用：" + bkGuide);
                    G.Log("  新程序未复制；旧程序仍在组件目录（" + ddbotDir + "），请处理好备份问题后重试");
                    G.MarkInstallResult("DDBOT", "备份文件夹不可用（" + bkGuide + "）");
                    return;
                }
                int keep = 3; int.TryParse(G.CfgGet("DDBotBackupKeep"), out keep); if (keep < 1) keep = 3;
                G.Log("  关闭 DDBOT...");
                // R9：只停止本安装目录下确知归属的实例（归属核验+正常关闭优先）——
                // 旧实现按目录枚举 exe 名后全局 Kill，另一套安装的同名进程会被误杀。
                string[] oldNames = Util.SafeFiles(ddbotDir, "DDBOT*.exe");
                Util.StopOwnedDDBot(ddbotDir);
                Thread.Sleep(2000);
                List<string> moved = new List<string>();
                foreach (string f in Util.SafeFiles(ddbotDir, "DDBOT*.exe"))
                {
                    string dest = Path.Combine(backupDir, Util.BackupFileName(prevVer, Path.GetFileName(f), DateTime.Now));
                    // 同秒碰撞去重（审计边缘项）：极小概率同名，加序号避免 File.Move 抛错中止安装
                    for (int n = 2; File.Exists(dest); n++)
                        dest = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(dest) + " (" + n + ")" + Path.GetExtension(dest));
                    File.Move(f, dest);       // 移动 = 原文件从组件目录消失（备份留在备份文件夹）
                    Util.AppendBackupRecord("DDBOT", prevVer, Path.GetFileName(dest));
                    moved.Add(dest);
                }
                foreach (string m in moved)
                    G.Log("  已备份旧程序 -> " + m);
                if (moved.Count > 1)
                    G.Log("  组件目录中原有 " + moved.Count + " 个 DDBOT 程序（" +
                          string.Join("、", Array.ConvertAll(oldNames, f => Path.GetFileNameWithoutExtension(f))) +
                          "），已全部移入备份，只保留新版本以免保活找错程序");
                Util.PruneBackups("DDBOT", keep, ulog);
                File.Copy(newExe.FullName, Path.Combine(ddbotDir, newExe.Name), true);
                G.Log("  新程序已就位：" + newExe.Name);
                if (fresh)
                {
                    G.Log("全新安装 DDBOT " + tag + " 完成（application.yaml / template 将由 DDBOT 首次运行时生成）");
                    try
                    {
                        Util.StartProcess(Path.Combine(ddbotDir, newExe.Name), ddbotDir, Util.GetDDBotWindowTitle());
                        Thread.Sleep(3000);
                        var r = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(newExe.Name));
                        if (r.Length > 0) G.Log("  已启动 DDBOT (PID " + r[0].Id + ")，此后由保活接管");
                        else G.Log("  启动未确认，可手动点『重启 DDBOT』");
                    }
                    catch (Exception ex) { G.Log("  启动失败: " + Util.L10N(ex.Message) + "，可手动点『重启 DDBOT』"); }
                }
                else
                {
                    G.Log("安装 DDBOT " + tag + " 完成（application.yaml / template / 数据库均未触碰）");
                    // 记录被替换的版本：『回滚 DDBOT』据此明示回滚目标（用户要求可辨）
                    G.CfgSet("DDBotBackupVersion", prevVer);
                    G.DDBotHold = false;
                    string installedPath = Path.Combine(ddbotDir, newExe.Name);
                    if (!G.SuppressProcessLaunch)
                    {
                        try
                        {
                            if (!Util.IsValidWin64Exe(installedPath))
                                G.Log("  新程序 " + newExe.Name + " 不是有效的 64 位程序，跳过自动启动（请手动检查或回滚）");
                            else
                            {
                                Util.StartProcess(installedPath, ddbotDir, Util.GetDDBotWindowTitle());
                                Thread.Sleep(3000);
                                var r = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(installedPath));
                                if (r.Length > 0) G.Log("  新版本 DDBOT 已启动 (PID " + r[0].Id + ")，自动拉起已恢复");
                                else G.Log("  新版本启动未确认，已恢复自动拉起（可手动点『重启 DDBOT』）");
                            }
                        }
                        catch (Exception ex) { G.Log("  启动失败: " + Util.L10N(ex.Message) + "，已恢复自动拉起（可手动点『重启 DDBOT』）"); }
                    }
                    else
                    {
                        G.Log("  已解除自动拉起挂起（测试模式跳过拉起进程）");
                    }
                }
                Dictionary<string, string> cu = new Dictionary<string, string>();
                cu["DDBotVersion"] = tag;
                cu["DDBotInstalledExe"] = newExe.Name;
                cu["DDBotInstalledVariant"] = InstalledVariantFor(newExe.Name, variant);
                if (!fresh) cu["DDBotBackupVersion"] = prevVer;
                if (wasEmpty) cu["DDBotDir"] = ddbotDir;
                lock (G.ResLock) { G.QueueConfigUpdate(cu); G.RefreshPaths = true; }
            }
            catch (DownloadCancelledException)
            {
                G.Log("安装 DDBOT 已取消（本地文件未改动，半截下载已清除）");
                G.MarkInstallResult("DDBOT", "下载已取消");
            }
            catch (Exception ex)
            {
                G.Log("安装 DDBOT 失败: " + Util.L10N(ex.Message));
                G.Log("  旧程序已移入备份文件夹 " + Util.GetBackupDir("DDBOT") + "，可点『回滚 DDBOT』恢复");
                G.MarkInstallResult("DDBOT", Util.L10N(ex.Message));
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
                G.FinishInstallJob("DDBOT");
            }
        }

        public static string CalcMd5(string file)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            using (var fs = File.OpenRead(file))
            {
                byte[] h = md5.ComputeHash(fs);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

public static void StartDDBotRollback()
        {
            if (!G.BeginInstallJob("DDBOT")) return;
            string ddbotExe = G.DDBotExe;
            string curVer = G.CfgGet("DDBotVersion");
            string bakVer = G.CfgGet("DDBotBackupVersion");
            Task.Run(delegate
            {
                try
                {
                    string dir = G.CfgGet("DDBotDir");
                    if (string.IsNullOrEmpty(ddbotExe) && string.IsNullOrEmpty(dir)) { G.Log("回滚 DDBOT：exe 路径未知"); return; }
                    // 备份文件夹里最新的一份（用户定版 2026-10-10）；兼容旧版的 <exe>.bak
                    string bak = null, bakRecordVer = null, originalName = null;
                    var list = Util.ListBackups("DDBOT");
                    if (list.Count > 0)
                    {
                        bak = list[list.Count - 1];
                        var records = Util.ReadBackupRecords("DDBOT");   // 文件名 -> 版本
                        foreach (var rec in records)
                            if (rec.Key.Equals(Path.GetFileName(bak), StringComparison.OrdinalIgnoreCase)) bakRecordVer = rec.Value;
                        // 备份名 = 时间戳_原程序名 -> 还原出原始程序名
                        string fn = Path.GetFileName(bak);
                        int us = fn.IndexOf('_');
                        originalName = us > 0 && us + 1 < fn.Length ? fn.Substring(us + 1) : fn;
                    }
                    else if (!string.IsNullOrEmpty(ddbotExe) && File.Exists(ddbotExe + ".bak"))
                    {
                        bak = ddbotExe + ".bak";
                        originalName = Path.GetFileName(ddbotExe);
                    }
                    if (bak == null)
                    {
                        G.Log("回滚 DDBOT：没有可用备份——" +
                            (Util.ListBackups("DDBOT").Count == 0 ? "备份文件夹 " + Util.GetBackupDir("DDBOT") + " 为空"
                                : "当前没有已装 DDBOT exe（可能是全新安装尚未被替换过）"));
                        return;
                    }
                    string restoreVer = bakRecordVer != null && bakRecordVer != "未知" ? bakRecordVer
                        : (bakVer.Length > 0 ? bakVer : "未知（备份早于版本记录功能）");
                    // 版本明示（用户要求可辨）：当前 → 备份
                    G.Log(string.Format("回滚 DDBOT：当前版本 {0} → 备份版本 {1}",
                        curVer.Length > 0 ? curVer : "未知", restoreVer));
                    G.Log("  使用备份：" + Path.GetFileName(bak) + "（原始程序名 " + originalName + "）");
                    G.Log("  （回滚先关闭 DDBOT，再把备份程序还原回组件目录；配置/数据库不动）");
                    string targetDir = string.IsNullOrEmpty(dir) ? Path.GetDirectoryName(ddbotExe) : dir;
                    // R9：统一归属核验后停止本目录的 DDBOT 变体进程（名枚举+身份核验+优雅关闭）。
                    // 旧实现遍历全进程按"exe 目录相等"硬杀，既可能误伤同目录其他程序，
                    // 也没有正常关闭与实例复检环节。
                    Util.StopOwnedDDBot(targetDir);
                    Thread.Sleep(2000);
                    string dest = Path.Combine(targetDir, originalName);
                    // 🔴 还原前先把当前程序移入备份（保留可再回滚的副本），失败也不丢原件
                    string currentSave = null;
                    foreach (string cur in Util.SafeFiles(targetDir, "DDBOT*.exe"))
                    {
                        try
                        {
                            string keep = Path.Combine(Util.GetBackupDir("DDBOT"),
                                Util.BackupFileName(curVer, Path.GetFileName(cur), DateTime.Now));
                            File.Move(cur, keep);
                            Util.AppendBackupRecord("DDBOT", curVer, Path.GetFileName(keep));
                            currentSave = keep;
                            G.Log("  回滚前的程序已存入备份：" + Path.GetFileName(keep));
                        }
                        catch (Exception keepEx)
                        {
                            G.Log("  ⚠ 当前程序未能移入备份（" + Util.L10N(keepEx.Message) + "），将直接覆盖，回滚不可再撤销");
                        }
                    }
                    File.Copy(bak, dest, true);
                    // 组件目录里只保留回滚后的这一份，删掉其它版本的程序（避免保活找错 exe）
                    foreach (string f in Util.SafeFiles(targetDir, "DDBOT*.exe"))
                    {
                        if (!f.Equals(dest, StringComparison.OrdinalIgnoreCase))
                        { try { File.Delete(f); G.Log("  已移除组件目录里的其它版本程序：" + Path.GetFileName(f)); } catch { } }
                    }
                    GC.KeepAlive(currentSave);
                    G.Log("已回滚 DDBOT，正在启动...");
                    var cu = new Dictionary<string, string>();
                    cu["DDBotVersion"] = restoreVer;     // 版本号回退为备份版本
                    cu["DDBotInstalledExe"] = originalName; // 记录实际文件名，保活/启动按它找
                    cu["DDBotInstalledVariant"] = ClassifyDDBotVariant(originalName) == "cgo" ? "cgo" : "cli";
                    lock (G.ResLock) { G.QueueConfigUpdate(cu); }
                    // 回滚成功后直接启动（用户要求）；同时解除更新挂起
                    G.DDBotHold = false;
                    try
                    {
                        // 🔴 启动前 PE 自检：备份还原出的文件若不是有效 64 位程序（坏备份/测试残留），
                        // 绝不拉起——否则 Windows 弹"不支持的 16 位应用程序"
                        if (!Util.IsValidWin64Exe(dest))
                            G.Log("  回滚目标 " + Path.GetFileName(dest) + " 不是有效的 64 位程序，跳过自动启动（请手动检查）");
                        else
                        {
                            Util.StartProcess(dest, targetDir, Util.GetDDBotWindowTitle());
                            Thread.Sleep(3000);
                            var r = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(dest));
                            if (r.Length > 0) G.Log("  DDBOT 已启动 (PID " + r[0].Id + ")，此后由保活接管");
                            else G.Log("  启动未确认，可手动点『重启 DDBOT』");
                        }
                    }
                    catch (Exception ex) { G.Log("  启动失败: " + Util.L10N(ex.Message) + "，可手动点『重启 DDBOT』"); }
                }
                catch (Exception ex) { G.Log("回滚 DDBOT 失败: " + Util.L10N(ex.Message)); }
                finally { G.FinishInstallJob("DDBOT"); }
            });
        }

        // ================= NapCat 安装 / 回滚 =================
        public static void StartNapCatInstall()
        {
            if (!ConfigForm.EnsureManagerHome()) return;
            string dlDir = GetDownloadDir();
            if (dlDir == null) return;
            VerEntry sel = NapCatSel;
            if (sel == null && ConfigForm.Instance != null && !ConfigForm.Instance.IsDisposed && NapList.Count > 0)
                sel = NapList.FirstOrDefault(e => e.Label == ConfigForm.Instance.NapVerComboText());
            if (sel == null)
            {
                if (NapList.Count == 0)
                {
                    StartUpdateCheck();
                    MessageBox.Show("版本列表为空，已自动在后台刷新版本数据。\n\n请等主窗口日志出现 NapCat 的最新版本信息后，\n在『NapCat 版本』下拉中选择版本，再点『安装 NapCat 更新』。", "提示");
                    return;
                }
                MessageBox.Show("请在『NapCat 版本』下拉中选择要安装的版本（支持下拉点选或输入模糊检索）。", "提示");
                return;
            }
            string dir = GetInstallTarget("NapCat", G.CfgGet("NapCatDir"), "NapCat");
            if (dir == null) { MessageBox.Show("无法解析安装目录：主目录未设置且现有 NapCat 目录无效。", "无法安装"); return; }
            SaveInstallTarget("NapCatDir", dir);
            string mirror = ConfigForm.ResolveMirror();
            if (mirror == null) return;
            bool fresh = !Directory.Exists(dir) || Directory.GetFileSystemEntries(dir).Length == 0;
            string confirm = fresh
                ? "确定全新安装 NapCat " + sel.Tag + "？\n\n目标目录：" + dir
                : "确定安装 NapCat " + sel.Tag + "？\n\n将关闭 NapCat、整目录备份为 .bak 并更新（config 等个人数据保留）。";
            if (MessageBox.Show(confirm, "安装确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            if (!G.BeginInstallJob("NapCat")) return;
            G.NapCatMuteUntil = DateTime.Now.AddSeconds(180);
            string tag = sel.Tag, zipUrl = sel.ZipUrl; string[] pans = sel.PanUrls;
            Task.Run(delegate {
                ConfigForm.EnsureAutoMirrorPicked();
                mirror = ConfigForm.ResolveMirror();
                NapInstallThread(tag, zipUrl, mirror, dlDir, dir, false, fresh, pans);
            });
        }

        /// R63（#4888-2 ③）：手动更新入口——上游 NapNeko/NapCatQQ 已清空，正常渠道查不到任何版本，
        /// 留一条「用户自己给包」的活路：填 URL（http/https）或本地 zip 的完整路径。
        /// 本地包先复制进 DDMdownload 缓存位（dlDir\NapCat_&lt;tag&gt;.zip，.part 原子落盘），
        /// 随即命中 NapInstallThread 的缓存分支；下载校验/备份/解压/重启全链路与正常安装完全一致，该线程无需改动。
        public static void StartNapCatManualUpdate(string src)
        {
            src = (src ?? "").Trim().Trim('"');
            if (src.Length == 0) return;
            if (!ConfigForm.EnsureManagerHome()) return;
            string dlDir = GetDownloadDir();
            if (dlDir == null) return;

            bool isUrl = src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            string tag;
            if (isUrl)
            {
                // tag 只用于版本标记与备份名：取文件名主干，过长截断
                string fn = src;
                int qm = fn.IndexOfAny(new char[] { '?', '#' });
                if (qm >= 0) fn = fn.Substring(0, qm);
                int sl = fn.LastIndexOf('/');
                if (sl >= 0) fn = fn.Substring(sl + 1);
                try { fn = Uri.UnescapeDataString(fn); } catch { }
                if (fn.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) fn = fn.Substring(0, fn.Length - 4);
                if (fn.Length > 40) fn = fn.Substring(0, 40);
                tag = "manual-" + (fn.Length > 0 ? fn : DateTime.Now.ToString("yyMMddHHmm"));
            }
            else
            {
                string local = src;
                if (!File.Exists(local)) { MessageBox.Show("本地文件不存在：\n" + local, "手动更新"); return; }
                if (!local.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                { MessageBox.Show("只接受 .zip 安装包（官方 NapCat.Shell.zip，或自编译产物打成的 zip）。\n当前文件：" + Path.GetFileName(local), "手动更新"); return; }
                long len = 0;
                try { len = new FileInfo(local).Length; } catch { }
                if (len < 1048576)
                { MessageBox.Show("文件只有 " + len + " 字节，不像完整的 NapCat 安装包（应 ≥1MB）。\n" + local, "手动更新"); return; }
                tag = "manual-" + DateTime.Now.ToString("yyMMddHHmm");
                string dest = Path.Combine(dlDir, "NapCat_" + tag + ".zip");
                try
                {
                    if (!Directory.Exists(dlDir)) Directory.CreateDirectory(dlDir);
                    string part = dest + ".part";
                    File.Copy(local, part, true);
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(part, dest);
                    G.Log("手动更新：取用本地包 " + Path.GetFileName(local) + "（" + (len / 1048576) + " MB）→ " + dest);
                }
                catch (Exception ex)
                { MessageBox.Show("复制本地包失败：" + Util.L10N(ex.Message), "手动更新"); return; }
                src = dest;   // 交给 NapInstallThread：命中缓存分支，不会再联网下载
            }

            string dir = GetInstallTarget("NapCat", G.CfgGet("NapCatDir"), "NapCat");
            if (dir == null) { MessageBox.Show("无法解析安装目录：主目录未设置且现有 NapCat 目录无效。", "无法安装"); return; }
            SaveInstallTarget("NapCatDir", dir);
            string mirror = ConfigForm.ResolveMirror();
            if (mirror == null) return;
            bool fresh = !Directory.Exists(dir) || Directory.GetFileSystemEntries(dir).Length == 0;
            string confirm = (fresh
                ? "确定全新安装 NapCat（手动包）？\n\n来源：" + src
                : "确定用手动包更新 NapCat？\n\n将关闭 NapCat、整目录备份为 .bak 并更新（config 等个人数据保留）。\n\n来源：" + src)
                + "\n目标目录：" + dir;
            if (MessageBox.Show(confirm, "手动更新确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            if (!G.BeginInstallJob("NapCat")) return;
            G.NapCatMuteUntil = DateTime.Now.AddSeconds(180);
            string mTag = tag, mSrc = src;
            Task.Run(delegate {
                ConfigForm.EnsureAutoMirrorPicked();
                string m2 = ConfigForm.ResolveMirror();
                NapInstallThread(mTag, mSrc, m2, dlDir, dir, false, fresh, null);
            });
        }

        private static void NapInstallThread(string tag, string zipUrl, string mirror, string dlDir, string napcatDir, bool wasEmpty, bool fresh, string[] panUrls)
        {
            string prevNapVer = G.CfgGet("NapCatVersion");   // 被替换的当前版本——回滚提示用
            try
            {
                if (string.IsNullOrEmpty(zipUrl)) { G.Log("安装 NapCat：无下载地址，请先『检查更新』"); G.MarkInstallResult("NapCat", "无下载地址（请先检查更新）"); return; }
                if (string.IsNullOrEmpty(napcatDir) || !Directory.Exists(napcatDir)) { G.Log("安装 NapCat：目录无效"); G.MarkInstallResult("NapCat", "安装目录无效"); return; }
                string temp = Path.Combine(Path.GetTempPath(), "napcat-update-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                // 备份统一放 <主目录>\DDMbackup\NapCat\（用户定版 2026-10-10），组件目录旁不再留 .bak
                string bakRoot = Util.GetBackupDir("NapCat");
                string napBkGuide = null;
                if (!Util.ValidateBackupDir("NapCat", napcatDir, out napBkGuide))
                {
                    G.Log("  备份文件夹不可用：" + napBkGuide);
                    G.MarkInstallResult("NapCat", "备份文件夹不可用");
                    G.Log("  新程序未复制；旧 NapCat 仍在组件目录（" + napcatDir + "），请处理好备份问题后重试");
                    return;
                }
                // 已 ValidateBackupDir，但仍保留此检查兜底用户把组件目录直接当作备份根的情况
                if (napcatDir.TrimEnd('\\', '/').StartsWith(bakRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) &&
                    bakRoot != napcatDir.TrimEnd('\\', '/'))
                    throw new IOException("备份文件夹不能位于 NapCat 目录内部，请把主目录换个位置");
                int napKeep = 1; int.TryParse(G.CfgGet("NapCatBackupKeep"), out napKeep); if (napKeep < 1) napKeep = 1;
                string bak = Path.Combine(bakRoot, "NapCat_" + Util.BackupFileName(prevNapVer, tag, DateTime.Now));
                // F5（红队）：同秒同版本重复安装时目录同名 → robocopy 会合并进旧目录污染备份，加序号去重
                for (int n = 2; Directory.Exists(bak); n++)
                    bak = Path.Combine(bakRoot, "NapCat_" + Util.BackupFileName(prevNapVer, tag, DateTime.Now) + " (" + n + ")");
                try
                {
                    Directory.CreateDirectory(temp);
                    string zip = Path.Combine(dlDir, "NapCat_" + Regex.Replace(tag, @"[\\/:""*?<>|]", "_") + ".zip");
                    string napCacheIssue = null;
                    if (File.Exists(zip) && new FileInfo(zip).Length > 1048576)
                    {
                        if (!Util.CacheReady(zip, m => G.Log(m), out napCacheIssue))
                        {
                            G.Log(string.Format("安装 NapCat {0}：{1}", tag, napCacheIssue));
                            G.Log("  可点『清除已下载内容』删除半成品后重装，或等待当前操作/杀毒扫描结束再试");
                            G.MarkInstallResult("NapCat", "缓存的 zip 被占用（" + napCacheIssue + "）");
                            return;
                        }
                        G.Log(string.Format("安装 NapCat {0}：已缓存 {1} MB 的 zip（DDMdownload），跳过下载", tag, Math.Round(new FileInfo(zip).Length / 1048576.0, 1)));
                    }
                    else
                    {
                        G.Log("安装 NapCat " + tag + "：下载中（流式，实时显示进度）...");
                        DownloadResilient(zipUrl, zip, "DDBOT-Manager", null, null, m => G.Log(m), mirror, true, "NapCat");
                        G.Log(string.Format("  下载完成 {0} MB（已保留在 DDMdownload）", Math.Round(new FileInfo(zip).Length / 1048576.0, 1)));
                    }
                    string xdir = Path.Combine(temp, "x");
                    ExtractZipCached(zip, xdir);
                    if (G.DlCancel) throw new DownloadCancelledException();
                    // 🔴 安装期 PE 自检：NapCat 包主程序必须是有效 64 位 Windows 程序（探针模式跳过）
                    if (!G.SuppressProcessLaunch)
                    {
                        string napBoot = Directory.GetFiles(xdir, "NapCatWinBootMain.exe", SearchOption.AllDirectories).FirstOrDefault();
                        if (napBoot == null || !Util.IsValidWin64Exe(napBoot))
                            throw new Exception("NapCat 包内未找到有效的 64 位主程序（NapCatWinBootMain.exe）——安装包可能损坏或不是官方包，已中止（坏缓存已清除，请重试或换下载源）");
                    }
                    G.NapCatMuteUntil = DateTime.Now.AddSeconds(180);
                    Net.StopOfflineWS();
                    G.Log("  关闭 NapCat...");
                    // R9：只关闭确认属于本 NapCat 目录的启动窗（归属核验+正常关闭优先）——
                    // 旧实现全局杀所有启动窗，另一套安装/用户自己的 cmd 窗口会误伤。
                    Util.StopOwnedNapCatLaunchers(napcatDir);
                    Thread.Sleep(3000);
                    if (fresh) G.Log("  全新安装：无旧数据，跳过备份");
                    else
                    {
                        G.Log("  备份当前目录 -> 备份文件夹\\NapCat\\" + Path.GetFileName(bak) + " ...");
                        int rc = RunRobocopy(napcatDir, bak);
                        if (rc >= 8)
                        {
                            G.Log("  备份失败（robocopy 退出码 " + rc + "），已中止，本地未改动");
                            G.Log("  若 NapCat 在 Program Files 下，请以管理员身份运行管理器后再试");
                            G.MarkInstallResult("NapCat", "备份失败（robocopy 退出码 " + rc + "）");
                            return;
                        }
                        Util.AppendBackupRecord("NapCat", prevNapVer, Path.GetFileName(bak));
                        Util.PruneBackups("NapCat", napKeep, m => G.Log(m), true);
                    }
                    bool keepCfg = Directory.Exists(Path.Combine(napcatDir, "config"));
                    if (keepCfg) G.Log("  覆盖安装（config/ cache/ logs/ 等个人数据保留不动）...");
                    else G.Log("  解压安装（含默认 config，首次运行后可自行修改）...");
                    foreach (string src in Directory.GetFileSystemEntries(xdir))
                    {
                        if (keepCfg && Path.GetFileName(src).Equals("config", StringComparison.OrdinalIgnoreCase)) continue;
                        string dst = Path.Combine(napcatDir, Path.GetFileName(src));
                        if (Directory.Exists(src)) CopyDir(src, dst);
                        else { File.Copy(src, dst, true); }
                    }
                    string bat = null;
                    foreach (string cand in new string[] { "quickLogin.bat", "quicklogin.bat", "launcher-win10-user.bat" })
                    {
                        string q = Path.Combine(napcatDir, cand);
                        if (File.Exists(q)) { bat = q; break; }
                    }
                    if (bat == null)
                    {
                        var ls = Util.SafeFiles(napcatDir, "launcher*.bat");
                        if (ls.Length > 0) bat = ls[0];
                    }
                    if (bat != null)
                    {
                        G.NapCatMuteUntil = DateTime.Now.AddSeconds(45);
                        Util.StartBat(bat, "", napcatDir, Util.GetNapCatWindowTitle());
                        G.Log("安装 NapCat " + tag + " 完成，已重新拉起并恢复自动拉起（如需扫码请在窗口扫码）");
                    }
                    else G.Log("安装 NapCat " + tag + " 完成（未找到启动脚本，请手动启动）");
                    G.CfgSet("NapCatBackupVersion", prevNapVer);
                    Dictionary<string, string> cu = new Dictionary<string, string>();
                    cu["NapCatVersion"] = tag;
                    if (!fresh) cu["NapCatBackupVersion"] = prevNapVer;
                    if (wasEmpty) cu["NapCatDir"] = napcatDir;
                    lock (G.ResLock) { G.QueueConfigUpdate(cu); G.RefreshPaths = true; }
                }
                finally { try { Directory.Delete(temp, true); } catch { } }
            }
            catch (DownloadCancelledException)
            {
                G.Log("安装 NapCat 已取消（本地文件未改动，半截下载已清除）");
                G.MarkInstallResult("NapCat", "下载已取消");
            }
            catch (Exception ex)
            {
                G.Log("安装 NapCat 失败: " + Util.L10N(ex.Message));
                G.Log("  旧版本完整备份在 备份文件夹\\NapCat，可点『回滚 NapCat』恢复");
                G.MarkInstallResult("NapCat", Util.L10N(ex.Message));
                if (panUrls != null && panUrls.Length > 0)
                {
                    G.Log("  GitHub 渠道失败，打开 NapCat 官方微云网盘页（手动下载 Shell.zip 后放入安装目录）：");
                    foreach (string pu in panUrls) G.Log("    " + pu);
                    try { Util.StartProcess(panUrls[0], null); } catch { }
                }
            }
            finally { G.FinishInstallJob("NapCat"); }
        }

        private static int RunRobocopy(string src, string dst)
        {
            // robocopy 路径经环境变量 %DDS_SRC%/%DDS_DST% 传入（命令行恒为常量，注入面清零）；
            // 引号包裹 + CmdSafe 去引号保证 & 等特殊字符按字面处理。cmd /c 透传 robocopy 退出码。
            src = Util.CmdSafe(src); dst = Util.CmdSafe(dst);
            if (src.IndexOf("..", StringComparison.Ordinal) >= 0 || dst.IndexOf("..", StringComparison.Ordinal) >= 0)
            { G.Log("robocopy 路径含越界片段，已拒绝"); return 16; }
            return Util.StartViaCmdReturn("robocopy \"%DDS_SRC%\" \"%DDS_DST%\" /E /R:1 /W:1 /NFL /NDL /NP /NJH /NJS",
                null, new System.Collections.Hashtable { { "DDS_SRC", src }, { "DDS_DST", dst } });
        }

        private static void CopyDir(string src, string dst)
        {
            if (!Directory.Exists(dst)) Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        public static void StartNapCatRollback()
        {
            if (!G.BeginInstallJob("NapCat")) return;
            string napcatDir = G.CfgGet("NapCatDir");
            // 🔴 回滚杀 NapCat 是预期行为：静默 180s 防误发【掉线·NapCat崩溃】邮件+防自动恢复竞争（审查 D3）
            G.NapCatMuteUntil = DateTime.Now.AddSeconds(180);
            Net.StopOfflineWS();
            Task.Run(delegate
            {
                try
                {
                    if (string.IsNullOrEmpty(napcatDir)) { G.Log("回滚 NapCat：目录未知"); return; }
                    // 备份文件夹里最新的一份（用户定版 2026-10-10）；兼容旧版 <目录>.bak
                    string bak = null, bakRecordVer = null;
                    var dirs = Util.ListBackups("NapCat", true);   // 目录备份（D2 修复）
                    if (dirs.Count > 0)
                    {
                        bak = dirs[dirs.Count - 1];
                        foreach (var rec in Util.ReadBackupRecords("NapCat"))
                            if (rec.Key.Equals(Path.GetFileName(bak), StringComparison.OrdinalIgnoreCase)) bakRecordVer = rec.Value;
                    }
                    else if (Directory.Exists(napcatDir + ".bak")) bak = napcatDir + ".bak";
                    if (bak == null)
                    {
                        G.Log("回滚 NapCat：没有可用备份——" +
                            (Util.ListBackups("NapCat", true).Count == 0 ? "备份文件夹 " + Util.GetBackupDir("NapCat") + " 为空"
                                : "找不到已备份的目录（可能是全新安装尚未被替换过）"));
                        return;
                    }
                    // R9：只关闭确认属于本 NapCat 目录的启动窗（归属核验+正常关闭优先）——
                    // 旧实现全局杀所有启动窗，另一套安装/用户自己的 cmd 窗口会误伤。
                    Util.StopOwnedNapCatLaunchers(napcatDir);
                    Thread.Sleep(3000);
                    // 当前目录挪进备份文件夹（不再留在组件目录旁堆 .broken-*）
                    string backupRoot = Util.GetBackupDir("NapCat");
                    string broken = Path.Combine(backupRoot, "回滚前_" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    if (Directory.Exists(broken)) { try { Directory.Delete(broken, true); } catch { } }
                    try { Directory.Move(napcatDir, broken); }
                    catch (Exception moveEx)
                    {
                        G.Log("  无法把当前目录移到备份文件夹（可能被占用）：" + Util.L10N(moveEx.Message));
                        G.Log("  已中止回滚，当前 NapCat 未改动（" + napcatDir + "）");
                        return;
                    }
                    if (RunRobocopy(bak, napcatDir) >= 8)
                    {
                        G.Log("  还原失败，已把原目录移回：" + napcatDir);
                        try { Directory.Move(broken, napcatDir); }
                        catch (Exception backEx) { G.Log("  ⚠ 原目录未能自动移回，请手动检查：" + Util.L10N(backEx.Message) + "（仍在 " + broken + "）"); }
                        return;
                    }
                    int napKeep = 1; int.TryParse(G.CfgGet("NapCatBackupKeep"), out napKeep); if (napKeep < 1) napKeep = 1;
                    Util.PruneBackups("NapCat", napKeep, m => G.Log(m), true);
                    string bakNapVer = bakRecordVer != null && bakRecordVer != "未知" ? bakRecordVer : G.CfgGet("NapCatBackupVersion");
                    G.Log(string.Format("已回滚 NapCat：当前版本 {0} → 备份版本 {1}（回滚前的目录保留在 备份文件夹\\NapCat\\{2}）",
                        G.CfgGet("NapCatVersion").Length > 0 ? G.CfgGet("NapCatVersion") : "未知",
                        bakNapVer.Length > 0 ? bakNapVer : "未知（备份早于版本记录功能）",
                        Path.GetFileName(broken)));
                    // PS 版回滚后自动拉起（NapCat 无常驻保活，不拉会一直停着）
                    string bat = null;
                    foreach (string cand in new string[] { "quickLogin.bat", "quicklogin.bat", "launcher-win10-user.bat" })
                    {
                        string q = Path.Combine(napcatDir, cand);
                        if (File.Exists(q)) { bat = q; break; }
                    }
                    if (bat == null)
                    {
                        var ls = Util.SafeFiles(napcatDir, "launcher*.bat");
                        if (ls.Length > 0) bat = ls[0];
                    }
                    if (bat != null)
                    {
                        Util.StartBat(bat, "", napcatDir, Util.GetNapCatWindowTitle());
                        G.Log("已重新拉起 NapCat（" + Path.GetFileName(bat) + "）");
                    }
                    else G.Log("未找到启动脚本，请手动启动 NapCat");
                    lock (G.ResLock)
                    {
                        // 版本号回退为备份版本（双源统一：备份记录优先，其次旧 ini 字段——审计边缘项）
                        G.QueueConfigUpdate(new Dictionary<string, string>
                        {
                            { "NapCatVersion", bakNapVer.Length > 0 ? bakNapVer : "未知" },
                            { "NapCatBackupVersion", "" }
                        });
                    }
                }
                catch (Exception ex) { G.Log("回滚 NapCat 失败: " + Util.L10N(ex.Message)); }
                finally { G.FinishInstallJob("NapCat"); }
            });
        }

        // ================= QQ 安装（多渠道顺序尝试，官方/直链排前） =================
        public static void StartQQInstall()
        {
            if (!ConfigForm.EnsureManagerHome()) return;
            string dlDir = GetDownloadDir();
            if (dlDir == null) return;
            VerEntry sel = QQSel;
            if (sel == null && ConfigForm.Instance != null && !ConfigForm.Instance.IsDisposed)
            {
                string qt = ConfigForm.Instance.QQVerComboText();
                sel = QQListAll.FirstOrDefault(e => e.Label == qt) ?? QQList.FirstOrDefault(e => e.Label == qt);
            }
            if (sel == null)
            {
                if (QQListAll.Count == 0)
                {
                    StartUpdateCheck();
                    MessageBox.Show("版本列表为空，已自动在后台刷新版本数据。\n\n请等主窗口日志出现 QQ 的最新版本信息后，\n在『QQ 版本』下拉中选择版本，再点『安装 QQ』。", "提示");
                    return;
                }
                MessageBox.Show("请在『QQ 版本』下拉中选择要安装的版本（支持下拉点选或输入模糊检索）。\n（QQ 下拉默认按已装 NapCat 的 qqnt.json 过滤兼容版本；未装 NapCat 时为空，可勾选『忽略过滤NapCat版本限制』看全部）", "提示");
                return;
            }
            if (sel.Urls == null || sel.Urls.Count == 0) { MessageBox.Show("该条目没有可用的下载地址。", "无法安装"); return; }
            if (MessageBox.Show("确定安装 QQ " + sel.Ver + "？\n\n将下载官方安装包（约 300MB，存于 主目录\\DDMdownload）并启动安装向导。",
                "安装确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string ver = sel.Ver;
            List<QQChannel> urls = sel.Urls.ToList();
            if (!G.BeginInstallJob("QQ")) return;
            Task.Run(delegate {
                ConfigForm.EnsureAutoMirrorPicked();
                string mirror = ConfigForm.ResolveMirror();
                QQInstallThread(ver, urls, mirror, dlDir);
            });
        }

        private static void QQInstallThread(string ver, List<QQChannel> qqUrls, string mirror, string dlDir)
        {
            try
            {
                if (qqUrls == null || qqUrls.Count == 0) { G.Log("安装 QQ：无下载地址，请先『检查更新 / 刷新版本列表』"); return; }
                if (!Directory.Exists(dlDir)) Directory.CreateDirectory(dlDir);
                string exe = Path.Combine(dlDir, "QQ_" + ver + "_x64.exe");
                // 缓存命中：之前下过（>30MB 视为完整）就直接重开安装程序
                if (File.Exists(exe) && new FileInfo(exe).Length > 30 * 1048576)
                {
                    if (!Util.TestFileUsable(exe))
                    {
                        // 🔴 D5 修复（白盒审计）：与 DDBOT/NapCat 同口径——先等 3 秒重试，
                        //   仍占用才删除重下，且明示将要重新下载约 300MB。
                        G.Log("QQ " + ver + " 安装包被其它程序占用（可能是上次下载未结束或杀毒在扫描），3 秒后重试...");
                        Thread.Sleep(3000);
                    }
                    if (Util.TestFileUsable(exe))
                    {
                        G.Log("QQ " + ver + " 安装包已存在于 " + dlDir + "，直接启动安装程序（不重复下载）");
                        Util.StartProcess(exe, null);
                        return;
                    }
                    G.Log("  仍被占用，将删除后重新下载约 300MB 安装包");
                    try { File.Delete(exe); }
                    catch (Exception delEx) { throw new Exception("安装包被占用且无法删除：" + Util.L10N(delEx.Message)); }
                }
                string ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
                bool done = false, cancelled = false;
                foreach (QQChannel ch in qqUrls)
                {
                    string url = ch.Url;
                    bool isTencent = Regex.IsMatch(url, @"dldir1\.qq\.com|qqdl\.gtimg\.cn|qq\.com");
                    string srcName = ch.Src == "official" ? "官方直链" : ch.Src == "rec" ? "NapCat 推荐直链" : ch.Src == "napcat-rec" ? "NapCat 历史推荐直链" : "镜像仓库";
                    try
                    {
                        G.Log("安装 QQ " + ver + "：从" + srcName + "下载中（实时显示进度）...");
                        if (File.Exists(exe)) { try { File.Delete(exe); } catch { } }
                        Dictionary<string, string> hdr = isTencent ? new Dictionary<string, string> { { "Referer", "https://im.qq.com/" } } : null;
                        DownloadResilient(url, exe, isTencent ? ua : "DDBOT-Manager", hdr, null, m => G.Log(m), mirror, !isTencent, "QQ");
                        if (new FileInfo(exe).Length < 10 * 1048576)
                            throw new Exception("文件过小（" + Math.Round(new FileInfo(exe).Length / 1048576.0, 1) + " MB），疑似错误页");
                        done = true;
                        G.Log(string.Format("  {0}下载成功 {1} MB", srcName, Math.Round(new FileInfo(exe).Length / 1048576.0, 1)));
                        break;
                    }
                    catch (DownloadCancelledException)
                    {
                        cancelled = true;
                        G.Log("安装 QQ 已取消（半截下载已清除）");
                        break;
                    }
                    catch (Exception ex)
                    {
                        string le = ex.Message; if (le.Length > 100) le = le.Substring(0, 100);
                        G.Log("  " + srcName + "失败: " + le);
                    }
                }
                if (cancelled) return;
                if (!done)
                {
                    try { if (File.Exists(exe)) File.Delete(exe); } catch { }
                    List<string> tencentLinks = new List<string>();
                    foreach (QQChannel ch in qqUrls)
                    {
                        if (Regex.IsMatch(ch.Url, @"qq\.com|gtimg\.cn"))
                        {
                            G.Log("安装 QQ " + ver + " 失败：腾讯已下线该链接或本机网络无法直连官方 CDN。");
                            G.Log("  可自行使用其他下载器（如迅雷）下载安装，下载链接为：" + ch.Url);
                            tencentLinks.Add(ch.Url);
                        }
                    }
                    G.Log("  或换 QQ 下拉里的其他版本/条目（历史包走镜像仓库，可用性更好）");
                    // 弹提示框 + 链接自动复制（用户实测反馈：失败时用户不知道链接在哪、怎么用）
                    if (tencentLinks.Count > 0)
                    {
                        string links = string.Join("\r\n", tencentLinks.ToArray());
                        G.Ui(delegate
                        {
                            try { Clipboard.SetText(links); } catch { }
                            MessageBox.Show("QQ " + ver + " 全部渠道下载失败（腾讯 CDN 已下线该链接或本机无法直连）。\n\n" +
                                "下载链接已复制到剪贴板，可粘贴到浏览器地址栏或迅雷等下载器下载尝试\n（迅雷等多源下载器可以绕过部分 CDN 防盗链）。\n\n" +
                                "也可以在 QQ 版本下拉里换其他版本/条目（历史包走镜像仓库，可用性更好）。",
                                "QQ 下载失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                    }
                    return;
                }
                G.Log("  启动官方安装程序，请在弹出的向导中完成安装（QQNT 会装到系统默认位置）");
                G.Log("  安装包已保留在 " + dlDir + "（下次安装同版本不再重复下载）");
                Util.StartProcess(exe, null);
            }
            catch (DownloadCancelledException) { G.Log("安装 QQ 已取消"); }
            catch (Exception ex) { G.Log("安装 QQ 异常: " + Util.L10N(ex.Message)); }
            finally { G.FinishInstallJob("QQ"); }
        }
    }
}
