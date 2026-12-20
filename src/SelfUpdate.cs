using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// R66：管理器自更新（用户 2026-12-07 需求）
//   ① 主界面「退出管理器」上方一个「检查更新」按钮；查到仓库新 release → 是/否弹窗；
//   ② 是 → 下载 DDBOTManager.exe → 校验 size + sha256 → 关旧进程 → 原地替换 → 拉起；
//   ③ 自动检查 7 天一次，时间落地 ddbot-manager.ini 的 LastManagerUpdateCheck；
//   ④ 失败一律静默：只写日志，不弹窗、不阻塞 UI；所有网络都在后台线程（radio：绝不碰 UI 线程）。
// R66.1（2026-12-08，用户「为什么还叫 beta」）：程序改名 DDBOTManager.exe + 版本资源去 Beta（66.0.0.0）；
//   旧名 DDBOTManagerBeta.exe 走迁移（改名保留 *_prev-<ts>.exe，不删用户旧程序）。
[assembly: System.Reflection.AssemblyVersion("86.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("86.0.0.0")]
[assembly: System.Reflection.AssemblyTitle("DDBOT 管理器")]
[assembly: System.Reflection.AssemblyProduct("DDBOT 管理器")]
[assembly: System.Reflection.AssemblyDescription("DDBOT / NapCat 保活与掉线通知管理器")]

namespace DDBOTManager
{
    internal static class SelfUpdate
    {
        public const int CheckIntervalDays = 7;
        public const int MinCheckIntervalDays = 1;
        public const int MaxCheckIntervalDays = 90;
        public const string AssetName = "DDBOTManager.exe";

        /// <summary>自动检查更新的间隔天数（从 ini ManagerUpdateIntervalDays 读取，非法回落 7，范围 1~90）。</summary>
        public static int GetCheckIntervalDays()
        {
            int d;
            if (int.TryParse((G.CfgGet("ManagerUpdateIntervalDays") ?? "").Trim(), out d)
                && d >= MinCheckIntervalDays && d <= MaxCheckIntervalDays)
                return d;
            return CheckIntervalDays;
        }
        // 旧名资产兜底：远端仓库历史上传的是 DDBOTManagerBeta.exe，改名过渡期两种都认
        public const string LegacyAssetName = "DDBOTManagerBeta.exe";
        public const string DefaultRepo = "XinkyWest/ddbot-manager";
        // 下载备用前缀（github.com release 资产本机恒不通，api.github.com 才通；镜像只代理 github.com）
        const string DefaultDlMirror = "https://gh-proxy.com/";

        /// <summary>一次检查/下载的结果。后台线程产出 → G.PendingSelfUpdate → UI 线程消费后清空。</summary>
        public class Result
        {
            public string Stage = "";          // offer=待询问 / ready=已下载校验通过 / none=已最新 / skip=7天门禁跳过 / fail=失败(只日志)
            public bool Manual;
            public bool AutoApply;             // R74：API/CLI 触发的无人值守自更新（跳过 MessageBox 直接替换重启）
            public int LocalR;
            public int RemoteR;
            public string Tag = "";
            public string ReleaseName = "";
            public long AssetSize;
            public string AssetDigest = "";    // 已剥离 sha256: 前缀的小写 hex（可为空）
            public string AssetId = "";
            public string AssetName = SelfUpdate.AssetName;
            public string Url = "";
            public string LocalPath = "";
            public string Err = "";
        }

        /// <summary>R74：自更新只读状态快照（供 HTTP 控制面 /api/selfupdate/status 轮询）。</summary>
        public class StatusSnap
        {
            public string State = "idle";      // idle / checking / downloading / applying / up_to_date / failed
            public bool Busy;
            public int LocalR;
            public int RemoteR;
            public string Tag = "";
            public string ReleaseName = "";
            public string Err = "";
            public string UpdatedAt = "";
        }

        static int busy;   // 0=空闲 1=检查/下载中（防重复入口）
        static readonly object StatusLock = new object();
        static StatusSnap lastStatus = new StatusSnap();
        // 测试注入点（生产恒为 null，用于回归验证无人值守自更新与控制面编排，不触碰外网）
        internal static Func<bool, bool, Result> CheckOverrideForTest = null;
        internal static Func<Result, Result> DownloadOverrideForTest = null;

        public static bool Busy { get { return Thread.VolatileRead(ref busy) != 0; } }

        internal static bool IsApplying()
        {
            lock (StatusLock) { return lastStatus.State == "applying"; }
        }

        static void SetStatus(string state, int remoteR, string tag, string releaseName, string err)
        {
            lock (StatusLock)
            {
                lastStatus.State = state ?? "idle";
                lastStatus.LocalR = LocalR();
                lastStatus.RemoteR = remoteR;
                lastStatus.Tag = tag ?? "";
                lastStatus.ReleaseName = releaseName ?? "";
                lastStatus.Err = err ?? "";
                lastStatus.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            }
        }

        public static StatusSnap GetStatus()
        {
            lock (StatusLock)
            {
                StatusSnap s = new StatusSnap();
                s.State = lastStatus.State;
                s.Busy = Busy || s.State == "applying";
                s.LocalR = LocalR();
                s.RemoteR = lastStatus.RemoteR;
                s.Tag = lastStatus.Tag;
                s.ReleaseName = lastStatus.ReleaseName;
                s.Err = lastStatus.Err;
                s.UpdatedAt = lastStatus.UpdatedAt;
                return s;
            }
        }

        public static void MarkApplyFailed(string err)
        {
            lock (StatusLock)
            {
                lastStatus.State = "failed";
                lastStatus.Err = err ?? "更新脚本启动失败";
                lastStatus.UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            }
        }

        internal static void ResetForTest()
        {
            CheckOverrideForTest = null;
            DownloadOverrideForTest = null;
            Interlocked.Exchange(ref busy, 0);
            lock (StatusLock) { lastStatus = new StatusSnap(); }
        }

        public static string Repo()
        {
            string r = G.CfgGet("ManagerRepo");
            if (string.IsNullOrEmpty(r)) r = DefaultRepo;
            return r.Trim();
        }

        /// <summary>本地版本号：① ini 覆盖键 ManagerLocalR（诊断/测试用）② AssemblyVersion.Major。</summary>
        public static int LocalR()
        {
            string o = G.CfgGet("ManagerLocalR");
            int v;
            if (!string.IsNullOrEmpty(o) && int.TryParse(o.Trim(), out v) && v > 0) return v;
            try { return Assembly.GetExecutingAssembly().GetName().Version.Major; }
            catch { return 0; }
        }

        public static string LocalDisplay() { int r = LocalR(); return r > 0 ? ("R" + r) : "未知"; }

        static string ExePath()
        {
            try { return Assembly.GetExecutingAssembly().Location; }
            catch { return ""; }
        }

        static long LocalExeSize()
        {
            try { string p = ExePath(); if (p != "" && File.Exists(p)) return new FileInfo(p).Length; }
            catch { }
            return 0;
        }

        static int ParseR(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            System.Text.RegularExpressions.Match m =
                System.Text.RegularExpressions.Regex.Match(s, @"(?i)\br\s*(\d+)");
            if (!m.Success) return 0;
            int v;
            return int.TryParse(m.Groups[1].Value, out v) ? v : 0;
        }

        static string NormDigest(string d)
        {
            if (string.IsNullOrEmpty(d)) return "";
            d = d.Trim().ToLowerInvariant();
            if (d.StartsWith("sha256:")) d = d.Substring(7);
            return d;
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return "";
            return Convert.ToString(d[k]);
        }

        static bool Flag(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return false;
            try { return Convert.ToBoolean(d[k]); } catch { return false; }
        }

        static long Long(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return 0;
            try { return Convert.ToInt64(d[k]); } catch { return 0; }
        }

        static bool TryGetLastCheck(out DateTime last)
        {
            last = DateTime.MinValue;
            string s = G.CfgGet("LastManagerUpdateCheck");
            if (string.IsNullOrEmpty(s)) return false;
            return DateTime.TryParse(s.Trim(), out last);
        }

        static void PostResult(Result r)
        {
            lock (G.ResLock)
            {
                // 保护待应用的无人值守 ready 结果不被普通检查覆盖导致 SafeExit 丢失
                if (G.PendingSelfUpdate != null && G.PendingSelfUpdate.Stage == "ready"
                    && G.PendingSelfUpdate.AutoApply && (r == null || !r.AutoApply))
                    return;
                G.PendingSelfUpdate = r;
            }
        }

        // ====== 入口：手动(true) / 自动(false)。手动不受自动检查间隔限制 ======
        public static void StartCheck(bool manual, bool force = false)
        {
            if (IsApplying())
            {
                G.Log("【更新】当前正在应用更新，忽略本次" + (manual ? "手动" : "自动") + "检查");
                return;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                G.Log("【更新】上一个检查/下载还在进行，忽略本次" + (manual ? "手动" : "自动") + "请求");
                return;
            }
            bool m = manual, f = force;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Result r = DoCheck(m, f);
                    if (r.Stage == "offer") PostResult(r);
                }
                catch (Exception ex)
                {
                    G.Log("【更新】检查异常（已静默）：" + ex.Message);
                }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        /// <summary>同步执行一次检查（探针与 StartCheck 共用；返回结果，其中 Stage 说明结局）。</summary>
        public static Result DoCheck(bool manual, bool force = false)
        {
            return DoCheckCore(manual, force, false);
        }

        internal static Result DoCheckCore(bool manual, bool force, bool allowSameVersion)
        {
            if (CheckOverrideForTest != null)
            {
                Result ov = CheckOverrideForTest(manual, force) ?? new Result { Stage = "fail", Err = "test check returned null" };
                if (ov.LocalR <= 0) ov.LocalR = LocalR();
                if (allowSameVersion && ov.Stage == "none" && !string.IsNullOrEmpty(ov.Url))
                    ov.Stage = "offer";
                return ov;
            }

            Result r = new Result();
            r.Manual = manual;
            r.LocalR = LocalR();
            r.AssetName = AssetName;

            // 自动检查间隔门禁（默认 7 天，可在版本更新页自定义 1~90 天）
            if (!manual && !force)
            {
                DateTime last;
                if (TryGetLastCheck(out last))
                {
                    double days = (DateTime.Now - last).TotalDays;
                    if (days < GetCheckIntervalDays())
                    {
                        r.Stage = "skip";
                        return r;
                    }
                }
            }

            string repo = Repo();
            string url = "https://api.github.com/repos/" + repo + "/releases?per_page=20";
            G.Log("【更新】" + (manual ? "手动" : "自动") + "检查更新：本地 " + LocalDisplay() + "，仓库 " + repo);

            string body = Net.GitHubApi(url, G.CfgGet("GithubToken"), G.CfgGet("GithubMirror"), 20000);
            if (body == null)
            {
                r.Stage = "fail";
                r.Err = string.IsNullOrEmpty(G.LastApiErr) ? "网络不可达（API 无响应）" : G.LastApiErr;
                G.Log("【更新】检查失败（已静默，不弹窗）：" + r.Err);
                return r;
            }

            // 解析 releases（JavaScriptSerializer 对数组返回 ArrayList，必须按 IEnumerable 走）
            // 仅纳入包含有效 .exe 资产的 release，避免 CI 刚建 tag 未上传完资产的空壳版本阻断更新
            Dictionary<string, object> best = null;
            Dictionary<string, object> bestAsset = null;
            int bestR = -1;
            object root = null;
            try { root = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(body); }
            catch (Exception ex) { r.Stage = "fail"; r.Err = "release JSON 解析失败：" + ex.Message; G.Log("【更新】" + r.Err); return r; }

            IEnumerable list = root as IEnumerable;
            if (list != null && !(root is string))
            {
                foreach (object it in list)
                {
                    Dictionary<string, object> d = it as Dictionary<string, object>;
                    if (d == null) continue;
                    if (Flag(d, "draft") || Flag(d, "prerelease")) continue;   // 草稿与预发布不参与自更新
                    Dictionary<string, object> matchedAsset = FindReleaseExeAsset(d);
                    if (matchedAsset == null) continue;   // 跳过无 exe 资产的空壳 release
                    int rr = ParseR(Str(d, "tag_name"));
                    if (rr == 0) rr = ParseR(Str(d, "name"));
                    if (best == null || rr > bestR) { best = d; bestAsset = matchedAsset; bestR = rr; }
                }
            }
            if (best == null || bestAsset == null)
            {
                r.Stage = "fail";
                r.Err = "仓库没有可用安装包（无正式版或未上传 " + AssetName + "）";
                G.Log("【更新】" + r.Err);
                return r;
            }

            r.Tag = Str(best, "tag_name");
            r.ReleaseName = Str(best, "name");
            r.RemoteR = ParseR(r.Tag); if (r.RemoteR == 0) r.RemoteR = ParseR(r.ReleaseName);
            r.AssetSize = Long(bestAsset, "size");
            r.AssetDigest = NormDigest(Str(bestAsset, "digest"));
            r.AssetId = Str(bestAsset, "id");
            r.AssetName = Str(bestAsset, "name");
            r.Url = Str(bestAsset, "browser_download_url");

            // 新版本判定：优先 R 号比较；任一端取不到 R 号时退化为「资产 size 与本地 exe size 比对」
            bool newer;
            string why;
            if (r.RemoteR > 0 && r.LocalR > 0)
            {
                newer = r.RemoteR > r.LocalR;
                why = "R 号比较（远端 R" + r.RemoteR + " vs 本地 R" + r.LocalR + "）";
            }
            else
            {
                long ls = LocalExeSize();
                newer = (r.AssetSize > 0 && ls > 0 && r.AssetSize != ls);
                why = "退化为资产大小比较（远端 " + r.AssetSize + " B vs 本地 " + ls + " B）";
            }

            if (!newer && allowSameVersion && r.Url != "")
            {
                newer = true;
                why += "，强制重装";
            }

            // 只有真正查通才刷新检查时间（失败不消耗 7 天窗口）
            G.CfgSet("LastManagerUpdateCheck", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try { Util.SaveCfg(); } catch (Exception ex) { G.Log("【更新】写入检查时间失败：" + ex.Message); }

            if (newer && r.Url != "")
            {
                r.Stage = "offer";
                G.Log("【更新】发现新版本 " + r.Tag + "（" + why + "，资产 " + r.AssetSize + " B，sha256 " +
                         (r.AssetDigest == "" ? "无" : r.AssetDigest.Substring(0, Math.Min(16, r.AssetDigest.Length))) + "）");
            }
            else
            {
                r.Stage = "none";
                if (r.Url == "") G.Log("【更新】远端 " + r.Tag + " 里没有 " + AssetName + "，跳过（" + why + "）");
                else G.Log("【更新】已是最新（" + why + "），无需更新");
            }
            return r;
        }

        private static Dictionary<string, object> FindReleaseExeAsset(Dictionary<string, object> releaseDict)
        {
            if (releaseDict == null) return null;
            object ao = releaseDict.ContainsKey("assets") ? releaseDict["assets"] : null;
            IEnumerable assets = ao as IEnumerable;
            if (assets == null || ao is string) return null;
            foreach (object a in assets)
            {
                Dictionary<string, object> ad = a as Dictionary<string, object>;
                if (ad == null) continue;
                string an = Str(ad, "name");
                if (!string.Equals(an, AssetName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(an, LegacyAssetName, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(Str(ad, "browser_download_url"))) continue;
                return ad;
            }
            return null;
        }

        /// <summary>单渠道下载 + 三闸校验（大小 + sha256 + 64位PE）；失败自动清理脏文件以便继续下一候选源。</summary>
        internal static bool TryDownloadAndVerifyChannel(string url, string dest, Dictionary<string, string> headers,
            string token, Result r, Action<string> progressLog, out long gotSize, out string gotSha, out string err)
        {
            gotSize = 0;
            gotSha = "";
            err = "";
            try { if (File.Exists(dest)) File.Delete(dest); } catch { }
            try
            {
                Net.FastDownload(url, dest, "DDBOT-Manager/" + LocalDisplay(), headers, token, progressLog, "管理器");
            }
            catch (Exception ex)
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                err = ex.Message;
                return false;
            }
            try { gotSize = new FileInfo(dest).Length; } catch { gotSize = 0; }
            if (r.AssetSize > 0 && gotSize != r.AssetSize)
            {
                try { File.Delete(dest); } catch { }
                err = "大小校验失败（期望 " + r.AssetSize + " B，实际 " + gotSize + " B）";
                return false;
            }
            gotSha = Sha256File(dest);
            if (!string.IsNullOrEmpty(r.AssetDigest) && !string.Equals(gotSha, r.AssetDigest, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(dest); } catch { }
                err = "sha256 校验失败（期望 " + r.AssetDigest + "，实际 " + gotSha + "）";
                return false;
            }
            if (!G.SuppressProcessLaunch && !Util.IsValidPeExe(dest))
            {
                try { File.Delete(dest); } catch { }
                err = "下载文件不是有效的 Windows 可执行程序（疑似源返回错误页）";
                return false;
            }
            return true;
        }

        // ====== 用户选“是” → 后台下载 + 校验 ======
        public static void StartDownload(Result r)
        {
            if (r == null) return;
            if (IsApplying())
            {
                G.Log("【更新】当前正在应用更新，忽略重复下载请求");
                return;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                G.Log("【更新】有其它下载/检查在进行，取消本次更新下载");
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { DoDownload(r); }
                catch (Exception ex) { FailDownload(r, "下载异常：" + ex.Message); }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        static Result FailDownload(Result r, string why, bool postResult)
        {
            Result f = new Result();
            f.Stage = "fail"; f.Manual = r.Manual; f.AutoApply = r.AutoApply; f.LocalR = r.LocalR; f.RemoteR = r.RemoteR;
            f.Tag = r.Tag; f.ReleaseName = r.ReleaseName; f.Err = why;
            G.Log("【更新】下载失败（已静默）：" + why);
            if (postResult) PostResult(f);
            return f;
        }

        static void FailDownload(Result r, string why)
        {
            FailDownload(r, why, true);
        }

        /// <summary>下载到同目录 DDBOTManager.new.exe 并校验 size+sha256；成功把 Stage 置 ready 投递给 UI。</summary>
        public static void DoDownload(Result r)
        {
            DoDownloadCore(r, r != null && r.AutoApply, true);
        }

        internal static Result DoDownloadCore(Result r, bool autoApply, bool postResult)
        {
            if (r == null) return null;
            if (DownloadOverrideForTest != null)
            {
                Result ov = DownloadOverrideForTest(r);
                if (ov == null) return FailDownload(r, "下载失败", postResult);
                ov.AutoApply = autoApply;
                if (postResult) PostResult(ov);
                return ov;
            }
            string dir = Path.GetDirectoryName(ExePath());
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return FailDownload(r, "取不到程序所在目录", postResult);
            }
            string tmp = Path.Combine(dir, AssetName.Replace(".exe", ".new.exe"));
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }

            // 进度日志节流：每跨越 10% 才记一行（流式下载约 120 行进度会淹没主窗日志）
            int lastPct = -1;
            Action<string> progressLog = delegate(string m)
            {
                System.Text.RegularExpressions.Match mm = System.Text.RegularExpressions.Regex.Match(m, @"进度\s*(\d+)%");
                if (mm.Success)
                {
                    int pct2 = 0;
                    if (int.TryParse(mm.Groups[1].Value, out pct2))
                    {
                        if (lastPct >= 0 && pct2 / 10 == lastPct / 10) return;
                        lastPct = pct2;
                    }
                }
                G.Log("【更新】" + m);
            };
            G.Log("【更新】开始下载 " + r.Tag + " → " + tmp);
            bool ok = false;
            long got = 0;
            string sha = "";
            string lastErr = "";

            // 渠道①：GitHub API 资产端点（单渠道内完成下载+大小+sha256+PE校验，脏包不短路后备镜像）
            if (r.AssetId != "")
            {
                Dictionary<string, string> hdr = new Dictionary<string, string>();
                hdr["Accept"] = "application/octet-stream";
                string chErr;
                if (TryDownloadAndVerifyChannel(
                    "https://api.github.com/repos/" + Repo() + "/releases/assets/" + r.AssetId,
                    tmp, hdr, G.CfgGet("GithubToken"), r, progressLog, out got, out sha, out chErr))
                {
                    ok = true;
                }
                else
                {
                    lastErr = "API 资产渠道失败：" + chErr;
                    G.Log("【更新】" + lastErr);
                }
            }

            // 渠道②：多镜像顺序兜底 + 直连回退（若镜像为 auto，先实时检查代理并测速选源，再逐源下载校验）
            if (!ok && r.Url != "")
            {
                if (string.Equals((G.CfgGet("GithubMirror") ?? "").Trim(), "auto", StringComparison.OrdinalIgnoreCase))
                    ConfigForm.EnsureAutoMirrorPicked();
                string cfgMir = G.CfgGet("GithubMirror");
                if (string.Equals(cfgMir, "auto", StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(cfgMir) && !cfgMir.StartsWith("http")))
                    cfgMir = DefaultDlMirror;
                List<string> cands = Versions.BuildDownloadCandidates(cfgMir, Util.SystemProxyActive());
                int maxTry = Math.Min(5, cands.Count);
                for (int i = 0; i < maxTry && !ok; i++)
                {
                    string m = cands[i];
                    string dlUrl = string.IsNullOrEmpty(m) ? r.Url : (m.TrimEnd('/') + "/" + r.Url);
                    string srcName = string.IsNullOrEmpty(m) ? "直连" : m;
                    G.Log("【更新】镜像渠道尝试 " + (i + 1) + "/" + maxTry + "：" + srcName);
                    string chErr;
                    if (TryDownloadAndVerifyChannel(dlUrl, tmp, null, "", r, progressLog, out got, out sha, out chErr))
                    {
                        ok = true;
                    }
                    else
                    {
                        lastErr = srcName + " 失败：" + chErr;
                        G.Log("【更新】" + lastErr);
                    }
                }
            }

            if (!ok)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return FailDownload(r, "全部下载渠道失败（" + lastErr + "）", postResult);
            }

            G.Log("【更新】下载完成并校验通过：大小 " + got + " B，sha256 " +
                     (sha.Length >= 16 ? sha.Substring(0, 16) : sha) +
                     (r.AssetDigest == "" ? "（远端无 digest，仅校验大小）" : "（与远端 digest 一致）"));

            Result ready = new Result();
            ready.Stage = "ready"; ready.Manual = r.Manual; ready.AutoApply = autoApply; ready.LocalR = r.LocalR; ready.RemoteR = r.RemoteR;
            ready.Tag = r.Tag; ready.ReleaseName = r.ReleaseName; ready.AssetSize = got; ready.AssetDigest = sha; ready.LocalPath = tmp;
            if (postResult) PostResult(ready);
            return ready;
        }

        // ====== R74：无人值守自更新（HTTP 控制面 POST /api/selfupdate 触发）======
        public static bool StartAutoUpdate(bool force = false)
        {
            lock (StatusLock)
            {
                if (lastStatus.State == "applying")
                {
                    G.Log("【更新】当前正处于应用更新阶段，拒绝重复自动更新请求");
                    return false;
                }
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                G.Log("【更新】上一个检查/下载还在进行，拒绝本次自动更新请求");
                return false;
            }
            SetStatus("checking", 0, "", "", "");
            bool f = force;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    G.Log("【更新】开始执行无人值守自更新" + (f ? "（强制模式）" : ""));
                    Result chk = DoCheckCore(true, true, f);
                    if (chk == null)
                    {
                        SetStatus("failed", 0, "", "", "检查结果为空");
                        return;
                    }
                    if (chk.Stage == "none")
                    {
                        SetStatus("up_to_date", chk.RemoteR, chk.Tag, chk.ReleaseName, "");
                        return;
                    }
                    if (chk.Stage != "offer")
                    {
                        SetStatus("failed", chk.RemoteR, chk.Tag, chk.ReleaseName,
                            string.IsNullOrEmpty(chk.Err) ? ("检查未发现可安装版本：" + chk.Stage) : chk.Err);
                        return;
                    }
                    chk.AutoApply = true;
                    SetStatus("downloading", chk.RemoteR, chk.Tag, chk.ReleaseName, "");
                    Result dl = DoDownloadCore(chk, true, false);
                    if (dl == null || dl.Stage != "ready")
                    {
                        SetStatus("failed", chk.RemoteR, chk.Tag, chk.ReleaseName,
                            (dl != null && !string.IsNullOrEmpty(dl.Err)) ? dl.Err : "下载或校验失败");
                        return;
                    }
                    SetStatus("applying", dl.RemoteR, dl.Tag, dl.ReleaseName, "");
                    PostResult(dl);
                }
                catch (Exception ex)
                {
                    G.Log("【更新】无人值守自更新异常：" + ex.Message);
                    SetStatus("failed", 0, "", "", ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }
            });
            return true;
        }

        // ====== R74：命令行无运行实例时的同步自更新（DDBOTManager.exe --self-update）======
        public static int RunAutoUpdateSync(bool force)
        {
            if (IsApplying())
            {
                G.Log("【更新】CLI 自更新失败：当前正在应用更新");
                return 4;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                G.Log("【更新】CLI 自更新失败：已有更新任务在执行");
                return 4;
            }
            SetStatus("checking", 0, "", "", "");
            try
            {
                G.Log("【更新】CLI 模式开始自更新" + (force ? "（强制模式）" : ""));
                Result chk = DoCheckCore(true, true, force);
                if (chk == null)
                {
                    SetStatus("failed", 0, "", "", "检查结果为空");
                    return 1;
                }
                if (chk.Stage == "none")
                {
                    SetStatus("up_to_date", chk.RemoteR, chk.Tag, chk.ReleaseName, "");
                    return 0;
                }
                if (chk.Stage != "offer")
                {
                    SetStatus("failed", chk.RemoteR, chk.Tag, chk.ReleaseName, chk.Err);
                    return 1;
                }
                chk.AutoApply = true;
                SetStatus("downloading", chk.RemoteR, chk.Tag, chk.ReleaseName, "");
                Result dl = DoDownloadCore(chk, true, false);
                if (dl == null || dl.Stage != "ready")
                {
                    SetStatus("failed", chk.RemoteR, chk.Tag, chk.ReleaseName, dl != null ? dl.Err : "下载失败");
                    return 1;
                }
                SetStatus("applying", dl.RemoteR, dl.Tag, dl.ReleaseName, "");
                if (!LaunchUpdater(dl.LocalPath))
                {
                    MarkApplyFailed("更新脚本启动失败");
                    return 1;
                }
                return 0;
            }
            catch (Exception ex)
            {
                G.Log("【更新】CLI 自更新异常：" + ex.Message);
                SetStatus("failed", 0, "", "", ex.Message);
                return 1;
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        // ====== R74：命令行转发至运行中实例的 HTTP 控制面 ======
        public static int TriggerRunningInstance(bool force, bool wait)
        {
            if (G.CfgGet("CtrlEnabled") != "1")
            {
                G.Log("【更新】CLI 转发失败：控制接口未启用（CtrlEnabled≠1）");
                return 2;
            }
            int port;
            if (!int.TryParse(G.CfgGet("CtrlPort"), out port) || port < 1 || port > 65535) port = 8788;
            string token = (G.CfgGet("CtrlToken") ?? "").Trim();
            return TriggerControlApi(port, token, force, wait, 90);
        }

        private static string CtrlHttpRequest(string url, string method, string token, int timeoutMs, out int httpStatus)
        {
            httpStatus = 0;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = false;
            req.Proxy = null;
            if (!string.IsNullOrEmpty(token)) req.Headers["X-DDM-Token"] = token;
            if (method == "POST") req.ContentLength = 0;
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    httpStatus = (int)resp.StatusCode;
                    return sr.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse resp = ex.Response as HttpWebResponse;
                if (resp == null) return null;
                using (resp)
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    httpStatus = (int)resp.StatusCode;
                    return sr.ReadToEnd();
                }
            }
        }

        private static Dictionary<string, object> ParseJsonDict(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try { return new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>; }
            catch { return null; }
        }

        internal static int TriggerControlApi(int port, string token, bool force, bool wait, int timeoutSec)
        {
            if (string.IsNullOrEmpty(token))
            {
                G.Log("【更新】CLI 转发失败：未配置 CtrlToken");
                return 2;
            }
            string baseUrl = "http://127.0.0.1:" + port;
            int oldPid = 0;
            if (wait)
            {
                int stCode;
                string stBody = CtrlHttpRequest(baseUrl + "/api/status", "GET", token, 5000, out stCode);
                Dictionary<string, object> stDict = ParseJsonDict(stBody);
                Dictionary<string, object> data = stDict != null && stDict.ContainsKey("data") ? stDict["data"] as Dictionary<string, object> : null;
                Dictionary<string, object> mgr = data != null && data.ContainsKey("manager") ? data["manager"] as Dictionary<string, object> : null;
                if (mgr != null) oldPid = (int)Long(mgr, "pid");
            }

            int postStatus;
            string postUrl = baseUrl + "/api/selfupdate" + (force ? "?force=1" : "");
            string postBody = CtrlHttpRequest(postUrl, "POST", token, 10000, out postStatus);
            if (postBody == null)
            {
                G.Log("【更新】CLI 转发失败：无法连接本机控制接口 " + baseUrl);
                return 1;
            }
            Dictionary<string, object> root = ParseJsonDict(postBody);
            int code = root != null ? (int)Long(root, "code") : -1;
            if (postStatus == 403 || code == 403)
            {
                G.Log("【更新】CLI 转发被拒绝（403：令牌不匹配）");
                return 2;
            }
            if (code == 409)
            {
                G.Log("【更新】运行中实例已有自更新任务在执行（409 busy）");
                return 4;
            }
            if (postStatus != 200 || code != 0)
            {
                G.Log("【更新】运行中实例返回异常（HTTP " + postStatus + "，code=" + code + "）");
                return 1;
            }
            G.Log("【更新】已通过本机控制接口触发运行中实例自更新");
            if (!wait) return 0;

            DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSec > 0 ? timeoutSec : 90);
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(500);
                int sCode;
                string sBody = CtrlHttpRequest(baseUrl + "/api/selfupdate/status", "GET", token, 3000, out sCode);
                if (sCode == 200 && sBody != null)
                {
                    Dictionary<string, object> sd = ParseJsonDict(sBody);
                    Dictionary<string, object> data = sd != null && sd.ContainsKey("data") ? sd["data"] as Dictionary<string, object> : null;
                    string state = Str(data, "state");
                    if (state == "up_to_date")
                    {
                        G.Log("【更新】运行中实例已是最新版本");
                        return 0;
                    }
                    if (state == "failed")
                    {
                        G.Log("【更新】运行中实例自更新失败：" + Str(data, "error"));
                        return 1;
                    }
                }
                if (oldPid > 0)
                {
                    int pCode;
                    string pBody = CtrlHttpRequest(baseUrl + "/api/status", "GET", token, 3000, out pCode);
                    if (pCode == 200 && pBody != null)
                    {
                        Dictionary<string, object> pd = ParseJsonDict(pBody);
                        Dictionary<string, object> data = pd != null && pd.ContainsKey("data") ? pd["data"] as Dictionary<string, object> : null;
                        Dictionary<string, object> mgr = data != null && data.ContainsKey("manager") ? data["manager"] as Dictionary<string, object> : null;
                        int newPid = (int)Long(mgr, "pid");
                        if (newPid > 0 && newPid != oldPid)
                        {
                            G.Log("【更新】运行中实例已完成替换重启（新 PID " + newPid + "，版本 " + Str(mgr, "version") + "）");
                            return 0;
                        }
                    }
                }
            }
            G.Log("【更新】等待运行中实例自更新超时");
            return 3;
        }

        static string Sha256File(string p)
        {
            try
            {
                using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(h.Length * 2);
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        /// <summary>改名迁移：同目录残留的旧名 exe（DDBOTManagerBeta.exe）改名保留为 DDBOTManagerBeta_prev-&lt;ts&gt;.exe。
        /// 返回改名后的完整路径；无旧名、或旧名就是当前进程时返回空串（运行中的自己不能改名）。</summary>
        public static string MigrateLegacyName()
        {
            try
            {
                string self = ExePath();
                if (self == null || self == "") return "";
                string dir = Path.GetDirectoryName(self);
                if (dir == null || dir == "") return "";
                string legacy = Path.Combine(dir, LegacyAssetName);
                if (!File.Exists(legacy)) return "";
                if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase))
                {
                    G.Log("【改名】当前运行的就是旧文件名，本次不改名（旧文件退出后由下次启动处理）");
                    return "";
                }
                string prev = Path.Combine(dir, Path.GetFileNameWithoutExtension(LegacyAssetName)
                    + "_prev-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".exe");
                File.Move(legacy, prev);
                G.Log("【改名】旧文件名已保留为 " + Path.GetFileName(prev) + "（不删旧文件）");
                return prev;
            }
            catch (Exception ex)
            {
                G.Log("【改名】旧文件改名失败：" + ex.Message);
                return "";
            }
        }

        // ====== 替换：写一个独立 PowerShell 脚本等旧进程退出→Move→重启，然后由调用方 SafeExit ======
        public static bool LaunchUpdater(string newExe)
        {
            try
            {
                string target = ExePath();
                string dir = Path.GetDirectoryName(target);
                string ps1 = Path.Combine(dir, "selfupdate_apply.ps1");
                int pid = Process.GetCurrentProcess().Id;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
                sb.AppendLine("$src = '" + newExe.Replace("'", "''") + "'");
                sb.AppendLine("$dst = '" + target.Replace("'", "''") + "'");
                sb.AppendLine("$n = 0");
                sb.AppendLine("while (Get-Process -Id " + pid + " -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500; $n++; if ($n -gt 240) { break } }");
                sb.AppendLine("$bak = Join-Path (Split-Path -Parent $dst) ([IO.Path]::GetFileNameWithoutExtension($dst) + '_prev-' + (Get-Date -Format 'yyyyMMddHHmmss') + '.exe')");
                sb.AppendLine("$hasBak = $false");
                sb.AppendLine("if (Test-Path -LiteralPath $dst) { try { Copy-Item -LiteralPath $dst -Destination $bak -Force -ErrorAction Stop; $hasBak = $true } catch { } }");
                sb.AppendLine("$ok = $false");
                sb.AppendLine("for ($i = 0; $i -lt 40; $i++) {");
                sb.AppendLine("  try { Move-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop; $ok = $true; break }");
                sb.AppendLine("  catch { Start-Sleep -Milliseconds 700 }");
                sb.AppendLine("}");
                sb.AppendLine("$legacy = Join-Path (Split-Path -Parent $dst) 'DDBOTManagerBeta.exe'");
                sb.AppendLine("if ($ok -and (Test-Path -LiteralPath $legacy)) { try { $prev = Join-Path (Split-Path -Parent $dst) ([IO.Path]::GetFileNameWithoutExtension($legacy) + '_prev-' + (Get-Date -Format 'yyyyMMddHHmmss') + '.exe'); Move-Item -LiteralPath $legacy -Destination $prev -Force -ErrorAction Stop } catch { } }");
                sb.AppendLine("$needRollback = $false");
                sb.AppendLine("if ($ok) {");
                sb.AppendLine("  try {");
                sb.AppendLine("    $p = Start-Process -FilePath $dst -PassThru -ErrorAction Stop");
                sb.AppendLine("    Start-Sleep -Seconds 3");
                sb.AppendLine("    if ($p -and $p.HasExited -and $p.ExitCode -ne 0) { $needRollback = $true }");
                sb.AppendLine("  } catch { $needRollback = $true }");
                sb.AppendLine("} else {");
                sb.AppendLine("  $needRollback = $true");
                sb.AppendLine("}");
                sb.AppendLine("if ($needRollback -and $hasBak -and (Test-Path -LiteralPath $bak)) {");
                sb.AppendLine("  try { Copy-Item -LiteralPath $bak -Destination $dst -Force -ErrorAction Stop; Start-Process -FilePath $dst } catch { }");
                sb.AppendLine("}");
                sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue");
                File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));   // PS 5.1 需要 BOM

                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + ps1 + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                if (G.SuppressProcessLaunch)
                {
                    G.Log("【更新】替换脚本已生成（测试模式，抑制启动）：" + ps1);
                    return true;
                }
                Process.Start(psi);
                G.Log("【更新】替换脚本已启动（等待 PID " + pid + " 退出后替换并重启），管理器即将关闭");
                return true;
            }
            catch (Exception ex)
            {
                G.Log("【更新】启动替换脚本失败：" + ex.Message);
                return false;
            }
        }
    }
}
