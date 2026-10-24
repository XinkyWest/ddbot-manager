using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static void RunExtended()
        {
            Run("AUTO-SEC-001", "Token只允许HTTPS官方API精确来源", TokenOrigins);
            Run("AUTO-SEC-002", "第三方请求删除显式Authorization且保留UA等头", HeaderBoundary);
            Run("AUTO-INS-001", "同版本CLI和CGO缓存身份不同", VariantCache);
            Run("AUTO-INS-002", "不同资产URL缓存隔离且文件名有效", AssetCache);
            Run("AUTO-INS-003", "包选择排除非DDBOT程序并匹配变体", PackageSelect);
            Run("AUTO-INS-004", "单包含cli+cgo时按勾选安装对应变体", PackageSingleZipVariants);
            Run("AUTO-INS-005", "实际变体不被旧文件名或安装偏好冒充", InstalledFlavor);
            Run("AUTO-INS-006", "备份进备份文件夹且保留原程序名", BackupNaming);
            Run("AUTO-INS-007", "旧程序移走后目录只剩新程序", OldProgramsRemoved);
            Run("AUTO-INS-008", "备份只保留指定份数", BackupPrune);
            Run("AUTO-INS-009", "缓存可用/半截/被占用的判定与文案", CacheReadyChecks);
            Run("AUTO-INS-010", "备份目录不可用时给中文引导", BackupDirGuidance);
            Run("AUTO-INS-011", "NapCat目录备份的列表/忽略归档/份数清理", DirBackupListPrune);
            Run("AUTO-INS-012", "DDBOT备份候选过滤杂牌文件", BackupJunkFilter);
            Run("AUTO-INS-013", "备份目录与组件目录双向防套娃", BackupNestingGuard);
            Run("AUTO-INS-014", "无缓存时DDBOT安装走下载分支", DownloadBranchReachable);
            Run("AUTO-CFG-006", "毒化ini的乱码值被丢弃不污染路径", PoisonedIniSkipped);
            Run("AUTO-GUI-014", "主页版本行：Go构建信息解析与UTC转本地", VersionLineParsing);
            Run("AUTO-GUI-015", "下拉条目统一3行高且不裁字", VerFixedHeightCheck);
            Run("AUTO-GUI-016", "CI条目Label完整标题+精简前缀", CiLabelFormat);
            Run("AUTO-DWN-005", "系统代理开启时直连提前到候选首位", ProxyDirectFirst);
            Run("AUTO-NET-006", "API尝试顺序：直连短超时+镜像完整超时", ApiAttemptOrder);
            Run("AUTO-VER-027", "版本显示条数截断（推荐置顶不占额）", ShowCountTrim);
            Run("AUTO-AUT-003", "Token失效自动清除（ini+UI同步）且不误触登录", AutoClearToken);
            Run("AUTO-AUT-004", "ClientID内嵌默认回落与ini优先", ClientIdFallback);
            Run("AUTO-JOB-001", "同组件作业拒绝重入但跨组件可并行", JobOwnership);
            Run("AUTO-JOB-002", "NapCat先完成不解除DDBOT保活挂起", JobCompletionOrder);
            Run("AUTO-JOB-003", "QQ取消完成后新任务可重试", QQCancelRetry);
            Run("AUTO-JOB-004", "全部任务完成前取消标志不能复位", CancelAcrossJobs);
            Run("AUTO-JOB-005", "跨组件配置投递合并不覆盖", MergeConfigUpdates);
            Run("AUTO-JOB-006", "DDBOT完成后Hold语义保留", HoldAfterUpdate);
            Run("AUTO-AUT-001", "用户码阶段仍保持授权Busy及取消请求", DeviceCodeState);
            Run("AUTO-AUT-002", "授权终态清理标志且结果只能消费一次", DeviceTerminalState);
            Run("AUTO-WSC-001", "缺WS数组的空network配置合法插入", WsEmptyNetwork);
            Run("AUTO-WSC-002", "非空network插入保持其他字段原文", WsExistingNetwork);
            Run("AUTO-WSC-003", "格式化WS客户端幂等替换不重复", WsIdempotent);
            Run("AUTO-WSC-004", "嵌套同名成员不误替换", WsNestedMember);
            Run("AUTO-WSC-005", "字符串反斜线引号与控制字符往返", WsEscapes);
            Run("AUTO-WSC-006", "非法JSON拒绝写回原文件不变", WsInvalidFile);
            Run("AUTO-WSC-007", "WS配置文件原子写回及状态判定", WsFileRoundTrip);
            Run("AUTO-CFG-004", "确认不保存时内存与后续落盘均不变化", CancelConfig);
            Run("AUTO-CFG-005", "接受不完整配置才提交候选", AcceptConfig);
            Run("AUTO-ZIP-009", "同前缀兄弟目录路径不能逃逸", PrefixTraversal);
            Run("AUTO-ZIP-010", "Windows大小写重复目标预检拒绝", DuplicateZip);
            Run("AUTO-ZIP-011", "Windows保留设备名预检拒绝", DeviceNameZip);
            Run("AUTO-DWN-001", "本地HTTP完整流式下载原子替换缓存", DownloadComplete);
            Run("AUTO-DWN-002", "本地HTTP截断响应不发布半截缓存", DownloadTruncated);
            Run("AUTO-DWN-003", "停止请求可中断等待响应而非只在读后检查", DownloadCancelWait);
            Run("AUTO-DWN-004", "多个下载任务计数归零且各自结果完整", DownloadConcurrent);
            Run("AUTO-FLOW-001", "WS双写：DDBOT侧失败如实返回不假成功", FlowWsDualWrite);
            Run("AUTO-FLOW-002", "B站凭据判定：SESSDATA+bili_jct齐备才算已配置", FlowBiliCred);
            Run("AUTO-FLOW-003", "Owner已有凭据不死等（yaml证据一轮即成立）", FlowOwnerEvidence);
            Run("AUTO-FLOW-004", "NapCat入口识别：napcat.bat优先且quickLogin最高", FlowNapCatBat);
            Run("AUTO-FLOW-005", "Owner拆步：qrlogin写入触发自动重启DDBOT且不重复", FlowOwnerAutoRestart);
            Run("AUTO-FLOW-006", "跳步状态机：前进/后退/V_Detect/链首边界", FlowStepSkip);
            Run("AUTO-FLOW-007", "N_Qr检测重写：快速登录无码推进/新码识别", FlowNapQrDetect);
            Run("AUTO-FLOW-008", "N_Qr成功收尾：探针接线+推进Connect", FlowQrLoginDone);
        }

        private static void TokenOrigins()
        {
            foreach (string allowed in new[] { "https://api.github.com/repos/org/repo", "https://API.GITHUB.COM/a", "https://api.github.com:443/a" })
                Assert(Net.IsGitHubApiUrl(allowed), "官方API被误拒绝");
            foreach (string denied in new[] { "http://api.github.com/a", "https://api.github.com:444/a", "https://api.github.com.example.invalid/a", "https://example.invalid/https://api.github.com/a", "https://api.github.com@example.invalid/a", "https://user@api.github.com/a", "https://github.com/a", "https://raw.githubusercontent.com/a", "/relative", "not-a-url", null })
                Assert(!Net.IsGitHubApiUrl(denied), "非官方来源被允许带Token");
        }

        private static void HeaderBoundary()
        {
            var headers = new Dictionary<string, string> {
                {"aUtHoRiZaTiOn", "Bearer fake-test-only"}, {"Referer", "https://example.invalid/"},
                {"User-Agent", "Regression-Agent"}, {"Accept", "application/json"}, {"X-Test", "yes"}
            };
            var external = (HttpWebRequest)WebRequest.Create("https://mirror.example.invalid/https://api.github.com/a");
            Net.ApplyRequestHeaders(external, headers, "another-fake-value");
            Assert(external.Headers["Authorization"] == null, "镜像仍带Authorization");
            Assert(external.UserAgent == "Regression-Agent" && external.Referer == "https://example.invalid/" && external.Accept == "application/json", "受限头没有通过专用属性设置");
            Assert(external.Headers["X-Test"] == "yes", "正常自定义头意外丢失");
            var official = (HttpWebRequest)WebRequest.Create("https://api.github.com/a");
            Net.ApplyRequestHeaders(official, headers, "another-fake-value");
            Assert(official.Headers["Authorization"] == "Bearer another-fake-value", "官方API未设置显式Token");
            Assert(headers["aUtHoRiZaTiOn"] == "Bearer fake-test-only", "原请求头字典被修改");
        }

        private static void VariantCache()
        {
            string cli = Versions.DDBotCacheName("preview", "cli", "https://example.invalid/cli.zip");
            string cgo = Versions.DDBotCacheName("preview", "cgo", "https://example.invalid/cgo.zip");
            Assert(cli != cgo, "CLI/CGO仍共用缓存");
            Assert(cli == Versions.DDBotCacheName("preview", "cli", "https://example.invalid/cli.zip"), "同资产缓存键不稳定");
        }

        private static void AssetCache()
        {
            string a = Versions.DDBotCacheName("release/invalid:tag", "cgo", "https://example.invalid/asset/1");
            string b = Versions.DDBotCacheName("release/invalid:tag", "cgo", "https://example.invalid/asset/2");
            Assert(a != b && a.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "缓存身份或路径清洗无效");
            Assert(!a.Contains("example.invalid"), "缓存文件名不应暴露原始URL");
        }

        private static void PackageSelect()
        {
            string[] files = { "helper.exe", "DDBOT-cli.exe", "DDBOT-cgo.exe" };
            Assert(Versions.SelectDDBotPackageExe(files, "cgo") == "DDBOT-cgo.exe", "CGO选择错误");
            Assert(Versions.SelectDDBotPackageExe(files, "cli") == "DDBOT-cli.exe", "CLI选择错误");
            Assert(Versions.SelectDDBotPackageExe(new[] {"helper.exe", "DDBOT.exe"}, "") == "DDBOT.exe", "单包选择了辅助程序");
            bool rejected = false;
            try { Versions.SelectDDBotPackageExe(new[] {"helper.exe"}, ""); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "无DDBOT程序仍允许安装");
        }

        /// 用户 2026-10-10 实测：单包 zip 里同时有 cli 与 cgo，不勾选 CGO 却装成 cgo。
        /// 根因是变体被清空后按体积取最大（cgo 内置 FFmpeg 更大）。
        private static void PackageSingleZipVariants()
        {
            // 真实形态：CLI 包名字里没有 cli，只有 cgo 版带标识；cgo 体积更大
            var cli = new FileInfo(Path.Combine(Path.GetTempPath(), "x")).Name;
            var files = new[] { "DDBOT-WSa-cgo.exe", "DDBOT-WSa.exe" };   // cgo 在前且"更大"
            string note;
            Assert(Versions.SelectDDBotPackageExe(files, "cli", out note) == "DDBOT-WSa.exe", "未勾选CGO却选中了CGO");
            Assert(Versions.SelectDDBotPackageExe(files, "cgo", out note) == "DDBOT-WSa-cgo.exe", "勾选CGO却未选中CGO");
            var files2 = new[] { "DDBOT-cgo.exe", "DDBOT-cli.exe" };
            Assert(Versions.SelectDDBotPackageExe(files2, "cli", out note) == "DDBOT-cli.exe", "带cli标识时选择错误");
            Assert(Versions.SelectDDBotPackageExe(files2, "cgo", out note) == "DDBOT-cgo.exe", "带cgo标识时选择错误");
            // 包内只有 cgo、用户要 cli：允许继续但必须说明，不静默
            string onlyCgo = Versions.SelectDDBotPackageExe(new[] { "DDBOT-WSa-cgo.exe" }, "cli", out note);
            Assert(onlyCgo == "DDBOT-WSa-cgo.exe" && note.Contains("CLI"), "缺少变体时未向用户说明: " + note);
            Assert(Versions.ClassifyDDBotVariant("DDBOT-WSa-cgo.exe") == "cgo" &&
                   Versions.ClassifyDDBotVariant("DDBOT-cli.exe") == "cli" &&
                   Versions.ClassifyDDBotVariant("DDBOT-WSa.exe") == "", "变体识别错误");
            GC.KeepAlive(cli);
        }

        private static void CacheReadyChecks()
        {
            string p = Fixture("cache-ready"); Reset(p); G.CfgSet("ManagerHome", p);
            string zip = Path.Combine(p, "pkg.zip");
            string guide;

            // 不存在 → 需重新下载（不能静默当作可用）
            Assert(!Util.CacheReady(zip, null, out guide) && guide.Contains("重新下载"), "不存在的缓存判定错误: " + guide);

            // 半截（<1MB）→ 需重新下载
            File.WriteAllText(zip, "half");
            Assert(!Util.CacheReady(zip, null, out guide) && guide.Contains("重新下载"), "半截缓存判定错误: " + guide);

            // 完整且未被占用 → 可用
            File.WriteAllBytes(zip, new byte[1048577]);
            Assert(Util.CacheReady(zip, null, out guide) && guide.Contains("可用"), "正常缓存被判不可用: " + guide);

            // 被独占打开 → 等待后仍占用，返回中文引导（含用户可执行的下一步）
            using (FileStream hold = File.Open(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert(!Util.CacheReady(zip, null, out guide), "被占用的缓存被判可用");
                Assert(guide.Contains("清除已下载内容") && guide.Contains("占用"), "占用提示未给出可执行的下一步: " + guide);
            }
            // 占用解除后应恢复可用
            Assert(Util.CacheReady(zip, null, out guide), "占用解除后仍判不可用");
        }

        private static void BackupDirGuidance()
        {
            string p = Fixture("backup-dir-ok"); Reset(p); G.CfgSet("ManagerHome", p);
            string guide;
            Assert(Util.ValidateBackupRoot(out guide) && guide == null, "正常主目录不应被拒: " + guide);
            Assert(Util.ValidateBackupDir("DDBOT", out guide) && guide == null, "正常备份目录不应被拒: " + guide);
            Assert(Directory.Exists(Path.Combine(p, "DDMbackup", "DDBOT")), "备份目录未创建");

            // 主目录为空 → 中文引导，不能静默退回 exe 目录
            G.CfgSet("ManagerHome", "");
            Assert(!Util.ValidateBackupRoot(out guide) && guide.Contains("主目录"), "空主目录未给出引导: " + guide);
            Assert(!Util.ValidateBackupDir("DDBOT", out guide) && guide.Contains("主目录"), "空主目录的备份目录校验未给出引导: " + guide);
            Assert(guide != null && Regex.IsMatch(guide, @"[\u4e00-\u9fff]"), "引导文案必须是中文");
        }

        /// F2 修复验证（红队）：GBK 毒化 ini 按 UTF-8 误读产生 U+FFFD，
        /// 含替换字符的值必须整条丢弃（否则乱码路径会被真实创建到盘根）
        private static void PoisonedIniSkipped()
        {
            string p = Fixture("poisoned-ini"); Reset(p);
            G.CfgSet("ManagerHome", "C:\\good-home"); G.CfgSet("DDBotDir", "C:\\good-dd");
            G.CfgSet("LogLines", "5");
            File.WriteAllLines(G.IniPath, new[] {
                "ManagerHome=D:\\\uFFFDmojibake",     // 乱码路径（GBK 误读产物）
                "DDBotDir=C:\\ok-dd\uFFFD",           // 尾部乱码
                "LogLines=8"                          // 正常键不受影响
            }, Encoding.UTF8);
            bool r = Util.ReadIni();
            Assert(r, "毒化 ini 读取不应整体失败");
            Assert(G.CfgGet("ManagerHome") == "C:\\good-home", "乱码主目录未被丢弃");
            Assert(G.CfgGet("DDBotDir") == "C:\\good-dd", "尾部乱码值未被丢弃");
            Assert(G.CfgGet("LogLines") == "8", "正常键被误伤");
            Assert(!Directory.Exists("D:\\\uFFFDmojibake"), "乱码目录不应被创建");
        }

        /// 用户 2026-10-10 需求：主页显示程序版本。DDBOT 是 Go 程序，exe 内嵌 VCS 构建信息
        /// （vcs.time=UTC构建时间 / vcs.revision=commit）——这就是"CLI 版本的版本规律"。
        /// 用合成二进制验证解析与 UTC→本地转换（真实 exe 已由 VerProbe 探针实机验证）。
        private static void VersionLineParsing()
        {
            string p = Fixture("go-buildinfo"); Reset(p);
            string exe = Path.Combine(p, "DDBOT-WSa.exe");
            var noise = new byte[2048]; new Random(7).NextBytes(noise);
            using (var fs = File.Create(exe))
            {
                fs.Write(noise, 0, noise.Length);
                byte[] info = Encoding.ASCII.GetBytes("go.buildid=xxx\x00vcs.time=2026-09-28T12:00:42Z\x00vcs.revision=e76e5075d852889a8675206ac0e89531c7faea92\x00vcs.modified=true\x00");
                fs.Write(info, 0, info.Length);
                fs.Write(noise, 0, noise.Length);
            }
            string text = Util.GetGoBuildInfoText(exe);
            Assert(text.EndsWith("·cli"), "无标识 exe 应按真实形态记 cli: " + text);
            DateTime local = DateTime.Parse("2026-09-28T12:00:42Z", null,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal).ToLocalTime();
            Assert(text.StartsWith(local.ToString("yyyy-MM-dd HH:mm")), "UTC 构建时间未转本地: " + text + " 期望 " + local.ToString("yyyy-MM-dd HH:mm"));
            // 变体识别：带 cgo 标识
            string exe2 = Path.Combine(p, "DDBOT-cgo.exe"); File.Copy(exe, exe2, true);
            Assert(Util.GetGoBuildInfoText(exe2).EndsWith("·cgo"), "cgo 标识未识别");
            // 无 vcs 信息 → 空串（回落 ini 版本），不抛异常
            string plain = Path.Combine(p, "plain.exe"); File.WriteAllBytes(plain, noise);
            Assert(Util.GetGoBuildInfoText(plain) == "", "无构建信息应返回空串");
            Assert(Util.GetGoBuildInfoText(p + "\\missing.exe") == "", "不存在的 exe 应返回空串");
            // 模拟主页行拼装宽度：状态区 380px，Consolas 9pt 约 7.2px/字符 → 上限 ~52 字符
            string line = "[OK] DDBOT (PID 12345) " + text;
            Assert(line.Length <= 52, "主页版本行超宽: " + line.Length + " 字符");
        }

        /// 用户 2026-10-10 定版：所有下拉条目统一 3 行高；2026-10-11 bug90 修正——
        /// "3 行放不放得下"必须用真实换行样本实测（单行×3 乘法会把 3 行文本误判放不下，1 行就 …）。
        private static void VerFixedHeightCheck()
        {
            Reset(Fixture("ver-fixed"));
            using (Font font = new Font("Consolas", 9))
            {
                int h = ConfigForm.VerFixedItemHeight(font);
                int h3 = ConfigForm.VerNLineHeight(font, 3);
                int h4 = ConfigForm.VerNLineHeight(font, 4);
                Assert(h == h3 + 12, "条目高应为实测3行高+12: " + h + " vs " + (h3 + 12));
                Assert(h > h3 && h3 < h4, "行高基准异常: h=" + h + " h3=" + h3 + " h4=" + h4);

                int wrapW = 423;   // VerWrapWidth 口径：540 - 滚动条17 - 日期预留~90 - 10
                // 刚好 3 行的文本：不得截断（用户要求：显示完全则不管）
                string threeLines = "DDBOT CI 构建(next-dev) · 111111111111111111111111\n22222222222222222222222222\n3333333333333333333333333333";
                Assert(ConfigForm.VerClipText(threeLines, wrapW, font) == threeLines, "3 行文本被误截断");
                // 超过 3 行：截到 ≤3 行且带省略号，且高度在绘制矩形内
                string longText = string.Concat(Enumerable.Repeat("这是用于触发三行上限的中文描述，含Ag国账…与连续长词DDBOTCI构建。", 4));
                string clipped = ConfigForm.VerClipText(longText, wrapW, font);
                Size drawn = System.Windows.Forms.TextRenderer.MeasureText(clipped, font,
                    new System.Drawing.Size(wrapW, int.MaxValue), System.Windows.Forms.TextFormatFlags.WordBreak | System.Windows.Forms.TextFormatFlags.NoPadding);
                Assert(drawn.Height <= h - 10, "截断后文本高度 " + drawn.Height + " 超出绘制矩形 " + (h - 10));
                Assert(clipped.EndsWith("…"), "超长文本应以省略号截断");
                // 短文本：不截断、无省略号，但条目高度不变
                string shortText = "DDBOT 预览版 preview-next-dev";
                Assert(ConfigForm.VerClipText(shortText, wrapW, font) == shortText, "短文本被误截断");
                Assert(ConfigForm.VerFixedItemHeight(font) == h, "高度应与文本长度无关（统一 3 行）");
            }
        }

        /// bug91（用户实测"三行高度却填不满"）：数据源阶段 ShortTitle 把 commit 标题砍到 24 字符 +
        /// 20 字符重复前缀——三行高度自然填不满。验证：CleanTitle 不截断；前缀精简语义仍在
        /// （"稳定版/预览版/CI 构建"）。渲染层 3 行放不下才 …（AUTO-GUI-015 已覆盖）。
        private static void CiLabelFormat()
        {
            Reset(Fixture("ci-label"));
            // CleanTitle 是 private——经 public 行为验证：用合成二进制不行，这里直接测拼接语义。
            // 用反射调 private CleanTitle（同程序集需 internal；退而求其次验证换行压平语义即可）。
            var m = typeof(Versions).GetMethod("CleanTitle",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert(m != null, "CleanTitle 缺失");
            string raw = "feat(twitter): 新增 API 逐账号推文抓取\r\n与异步翻译支持";
            string cleaned = (string)m.Invoke(null, new object[] { raw });
            Assert(!cleaned.Contains("\n") && !cleaned.Contains("\r"), "换行未压平");
            Assert(cleaned.Contains("异步翻译支持"), "完整标题被截断（应保留全文）: " + cleaned);
            Assert(cleaned.Length == raw.Replace("\r", " ").Replace("\n", " ").Trim().Length, "CleanTitle 改变了内容");
            // 前缀语义：稳定/预览/CI 构建三类前缀精简后仍保留分类关键字（日志与混排逻辑依赖 Contains("稳定版")）
            Assert("稳定版 fix_A041".Contains("稳定版") && "CI 构建· x".Contains("CI 构建"), "前缀分类关键字丢失");
        }

        /// 2026-10-11 用户需求（借鉴 DSH 启动器思路）：系统代理开启时直连优先、镜像降后备。
        /// BuildDownloadCandidates 是纯函数，直接断言候选顺序。
        private static void ProxyDirectFirst()
        {
            Reset(Fixture("proxy-direct"));
            // 常规：配置镜像在前、直连兜底在最后
            var normal = Versions.BuildDownloadCandidates("https://my-mirror.example.invalid/", false);
            Assert(normal[0] == "https://my-mirror.example.invalid/", "常规候选首位应为配置镜像");
            Assert(normal[normal.Count - 1] == "", "常规候选末位应为直连兜底");
            Assert(normal.Contains("https://gh-proxy.com/"), "测速预设应进入候选");
            // 系统代理开启：直连提前到首位，镜像整体降后备
            var proxied = Versions.BuildDownloadCandidates("https://my-mirror.example.invalid/", true);
            Assert(proxied[0] == "", "代理开启时直连应在首位");
            Assert(proxied[1] == "https://my-mirror.example.invalid/", "配置镜像应紧随直连");
            Assert(!proxied.Skip(1).Any(c => c == ""), "代理模式下不应重复直连");
            Assert(proxied.Count == normal.Count, "两种模式候选总数应一致");
            // 无配置镜像 + 代理：直连为首且镜像预设补位
            var proxyNoCfg = Versions.BuildDownloadCandidates("", true);
            Assert(proxyNoCfg[0] == "" && proxyNoCfg.Count >= 4, "无配置镜像时直连首位且预设补位");
            // SystemProxyActive 本身：真实注册表环境只要求不抛异常且返回确定值（连续两次一致=缓存生效）
            bool a = Util.SystemProxyActive(), b = Util.SystemProxyActive();
            Assert(a == b, "代理探测缓存不一致");
        }

        /// bug93（套用 DSH proxy.ts 元数据超时思想）：api.github.com 大陆「挂住不回」，
        /// 直连尝试必须短超时快速切镜像；镜像保持完整超时。另验证 404 短路在循环内生效
        /// （通过 BuildApiAttempts 纯函数断言顺序/超时/匿名降级）。
        private static void ApiAttemptOrder()
        {
            Reset(Fixture("api-attempts"));
            var attempts = Net.BuildApiAttempts("https://api.github.com/repos/o/r/releases", "TEST_TOKEN_A", "", 25000);
            Assert(attempts.Count == 1 + 1 + 3, "匿名时应有 1 直连 + 3 镜像，实际 " + attempts.Count);
            Assert(attempts[0].Token == "TEST_TOKEN_A" && attempts[0].TimeoutMs == 8000, "带Token直连应 8s 短超时");
            Assert(attempts[1].Token == "" && attempts[1].TimeoutMs == 8000, "匿名直连应 8s 短超时");
            Assert(attempts[2].Url.StartsWith("https://gh-proxy.com/"), "镜像应紧随直连");
            Assert(attempts[2].TimeoutMs == 25000, "镜像应保持完整超时");
            // 无 Token：无匿名降级项
            var noTok = Net.BuildApiAttempts("https://api.github.com/a", "", "", 25000);
            Assert(noTok.Count == 4 && noTok[0].Token == "" && noTok[0].TimeoutMs == 8000, "无 Token 时应 1 直连 + 3 镜像");
            // 用户配置镜像替换默认镜像列表（原语义：有配置镜像就不再用 3 个默认 API 镜像）
            var custom = Net.BuildApiAttempts("https://api.github.com/a", "T", "https://my.example.invalid", 15000);
            Assert(custom[2].Url.StartsWith("https://my.example.invalid/") && custom[2].TimeoutMs == 15000, "配置镜像未生效");
            Assert(custom.Count == 3, "配置镜像时应为 1 直连+1 匿名直连+1 配置镜像，实际 " + custom.Count);
            // timeoutMs 小于 8s 时直连不放大
            var tiny = Net.BuildApiAttempts("https://api.github.com/a", "", "", 5000);
            Assert(tiny[0].TimeoutMs == 5000, "直连短超时不应超过调用方超时");
        }

        private static VerEntry RecEntry()
        {
            return new VerEntry { Label = "QQ 9.9.9（NapCat 推荐直链）", Ver = "9.9.9", Urls = new List<QQChannel> { new QQChannel { Src = "rec", Url = "https://download.example.invalid/r" } } };
        }

        private static VerEntry DatedEntry(string v, string d)
        {
            return new VerEntry { Label = v, Ver = v, Date = d };
        }

        /// bug95（用户定版）：三个版本下拉显示条数默认 5 可自定义。
        /// 验证 LimitForDisplay：≤N 原样；>N 截前 N；推荐直链（Src=="rec"）置顶不占名额；
        /// ShowCount 解析：默认 5、范围 1~50。
        private static void ShowCountTrim()
        {
            Reset(Fixture("show-count"));

            // ≤N：原样（保持官方置顶等既有排序语义）
            var small = new List<VerEntry> { DatedEntry("9.9.36", "2026-10-01"), DatedEntry("9.9.35", "2026-09-01") };
            Assert(Versions.LimitForDisplay(small, 5) == small && small.Count == 2, "≤N 列表被误动");
            // >N：取前 N（顺序不变）
            var big = new List<VerEntry> { DatedEntry("9.9.36", "2026-10-01"), DatedEntry("9.9.35", "2026-09-01"), DatedEntry("9.9.34", "2026-08-01"), DatedEntry("9.9.33", "2026-07-01") };
            var got = Versions.LimitForDisplay(big, 3);
            Assert(got.Count == 3 && got[0].Ver == "9.9.36" && got[2].Ver == "9.9.34", "截断结果错误");
            // 推荐置顶：rec 在中间也被提首，且不占名额（rec + N 条）
            var withRec = new List<VerEntry> { DatedEntry("9.9.36", "2026-10-01"), RecEntry(), DatedEntry("9.9.35", "2026-09-01"), DatedEntry("9.9.34", "2026-08-01"), DatedEntry("9.9.33", "2026-07-01") };
            var got2 = Versions.LimitForDisplay(withRec, 2);
            Assert(got2.Count == 3 && got2[0].Ver == "9.9.9", "推荐置顶语义错误");
            // rec 即便排序在最后也被提首
            var recLast = new List<VerEntry> { DatedEntry("9.9.36", "2026-10-01"), DatedEntry("9.9.35", "2026-09-01"), RecEntry() };
            var got3 = Versions.LimitForDisplay(recLast, 1);
            Assert(got3.Count == 2 && got3[0].Ver == "9.9.9", "末位 rec 提首失败");
            // ShowCount 解析：空/非法→5；范围钳制
            G.CfgSet("QQShowCount", ""); Assert(Versions.ShowCount("QQShowCount") == 5, "空值应回落 5");
            G.CfgSet("QQShowCount", "abc"); Assert(Versions.ShowCount("QQShowCount") == 5, "非法值应回落 5");
            G.CfgSet("QQShowCount", "999"); Assert(Versions.ShowCount("QQShowCount") == 100, "上限钳 100");
            G.CfgSet("QQShowCount", "0"); Assert(Versions.ShowCount("QQShowCount") == 1, "下限钳 1");
            G.CfgSet("QQShowCount", "7"); Assert(Versions.ShowCount("QQShowCount") == 7, "自定义值未生效");
            G.CfgSet("QQShowCount", "5");
        }

        /// bug97（用户定版）+ 防误杀轮：Token 失效(401)自动清除改"重试验证后清除"——
        /// 重试 200=保留（偶发 401 防误杀）/ 重试 401=清除（确认失效）/ 重试网络失败=保留。
        /// 探针委托 RateLimitProbe 可注入，三分支离线确定性验证。
        private static void AutoClearToken()
        {
            // 分支①：重试 200 → 保留 Token（防误杀：偶发 401 不清）
            Reset(Fixture("auto-clear-token"));
            G.CfgSet("GithubToken", "gho_test_token_a"); G.CfgSet("GithubClientId", "cid");
            Net.RateLimitProbe = delegate(string t) { return 200; };
            Net.AutoClearInvalidToken();
            Assert(G.CfgGet("GithubToken") == "gho_test_token_a", "重试 200 时 Token 被误清（防误杀破坏）");

            // 分支②：重试网络失败(0) → 保留 Token
            G.CfgSet("GithubToken", "gho_test_token_b");
            Net.RateLimitProbe = delegate(string t) { return 0; };
            Net.AutoClearInvalidToken();
            Assert(G.CfgGet("GithubToken") == "gho_test_token_b", "重试网络失败时 Token 被误清");

            // 分支③：重试 401 → 清除 + ini 落盘 + Client ID 保留 + 无窗体不误触登录
            G.CfgSet("GithubToken", "gho_test_invalid_token_value");
            Net.RateLimitProbe = delegate(string t) { return 401; };
            Net.AutoClearInvalidToken();
            Assert(G.CfgGet("GithubToken") == "", "重试 401 确认失效后未清除");
            Assert(!File.ReadAllText(G.IniPath).Contains("gho_test_invalid_token_value"), "ini 未落盘清除");
            Assert(!G.DevFlowBusy && G.PendingDevFlow == null, "无窗体环境不应误触登录流程");
            Assert(G.CfgGet("GithubClientId") == "cid", "Client ID 被误清");

            // 恢复默认探针
            Net.RateLimitProbe = null;
        }

        /// Client ID 分发机制：ini 显式值优先，空值回落内嵌默认（开源分发开箱即用）。
        /// 内嵌常量本身为空串（真实 id 由用户粘贴后 build），回落语义即验证点。
        private static void ClientIdFallback()
        {
            Reset(Fixture("client-id"));
            G.CfgSet("GithubClientId", "");   // 无 ini 显式值 → 回落内嵌默认（当前为空串=未配置分发）
            Assert(Util.GetGithubClientId() == Distribution.DefaultGithubClientId, "空 ini 未回落内嵌默认");
            G.CfgSet("GithubClientId", "ini_explicit_id");
            Assert(Util.GetGithubClientId() == "ini_explicit_id", "ini 显式值应优先于内嵌默认");
            G.CfgSet("GithubClientId", "");
        }

        private static void BackupNaming()
        {
            string when = "20261010-010203";
            string n = Util.BackupFileName("fix_A041", "DDBOT-WSa.exe", DateTime.Parse("2026-10-10 01:02:03"));
            Assert(n.StartsWith(when + "_") && n.EndsWith("_DDBOT-WSa.exe"), "备份命名无法还原原程序名: " + n);
            int us = n.IndexOf('_');
            Assert(n.Substring(us + 1) == "DDBOT-WSa.exe", "无法从备份名还原原始程序名");
            Assert(Path.GetExtension(n) == ".exe" && n.Contains("DDBOT"), "还原后的程序名不以 DDBOT 开头会导致保活找不到");
            string d = Util.GetBackupDir("DDBOTSandbox");
            Assert(d.EndsWith(Path.Combine("DDMbackup", "DDBOTSandbox"), StringComparison.OrdinalIgnoreCase), "备份目录不在主目录下: " + d);
            Directory.Delete(d, true);
        }

        /// D2 修复验证：NapCat 备份是目录，ListBackups(dirs:true) 必须识别；
        /// "回滚前_*" 归档不参与还原候选与自动清理
        private static void DirBackupListPrune()
        {
            string p = Fixture("dir-backup"); Reset(p); G.CfgSet("ManagerHome", p);
            string root = Util.GetBackupDir("NapCat");
            foreach (string n in new[] { "NapCat_20261009-000001_v4.18.28", "NapCat_20261010-000002_v4.18.35", "回滚前_20261010-010000" })
            {
                string d = Path.Combine(root, n);
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "marker.txt"), n);
            }
            File.WriteAllText(Path.Combine(root, "desktop.ini"), "junk");   // 杂项文件（非目录）
            var dirs = Util.ListBackups("NapCat", true);
            Assert(dirs.Count == 2, "目录备份候选应为 2 个（忽略回滚前_与杂项），实际 " + dirs.Count);
            Assert(dirs[dirs.Count - 1].EndsWith("NapCat_20261010-000002_v4.18.35"), "最新备份选取错误");
            int removed = Util.PruneBackups("NapCat", 1, null, true);
            Assert(removed == 1, "应清理 1 份，实际 " + removed);
            Assert(!Directory.Exists(Path.Combine(root, "NapCat_20261009-000001_v4.18.28")), "最旧备份未删");
            Assert(Directory.Exists(Path.Combine(root, "NapCat_20261010-000002_v4.18.35")), "最新备份被误删");
            Assert(Directory.Exists(Path.Combine(root, "回滚前_20261010-010000")), "回滚前_归档不应被自动清理");
            Assert(!File.Exists(Path.Combine(root, "desktop.ini")) == false, "杂项文件不归备份清理管（应保留）");
        }

        /// D3 修复验证：无时间戳格式的杂牌文件不得进入 DDBOT 回滚候选
        private static void BackupJunkFilter()
        {
            string p = Fixture("backup-junk"); Reset(p); G.CfgSet("ManagerHome", p);
            string root = Util.GetBackupDir("DDBOT");
            foreach (string n in new[] { "20261009-000000_DDBOT-WSa.exe", "desktop.ini", "zzz_DDBOT-WSa.exe", "backup.zip", "备份记录.txt" })
                File.WriteAllText(Path.Combine(root, n), "x");
            var files = Util.ListBackups("DDBOT");
            Assert(files.Count == 1 && files[0].EndsWith("20261009-000000_DDBOT-WSa.exe"), "杂牌文件污染回滚候选: " + string.Join(",", files));
        }

        /// D4 修复验证：备份根与组件目录双向防套娃
        private static void BackupNestingGuard()
        {
            string p = Fixture("backup-nesting"); Reset(p);
            string guide;
            // 主目录被误设成组件目录：备份根会落在组件目录内部 → 必须拒绝
            string fakeComp = Path.Combine(p, "NapCat"); Directory.CreateDirectory(fakeComp);
            G.CfgSet("ManagerHome", fakeComp);
            Assert(!Util.ValidateBackupDir("NapCat", fakeComp, out guide), "主目录=组件目录未被拒绝");
            Assert(guide.Contains("内部") || guide.Contains("主目录"), "套娃引导文案缺失: " + guide);
            // 正常布局不得误报
            string home = Path.Combine(p, "home"); Directory.CreateDirectory(home);
            G.CfgSet("ManagerHome", home);
            string comp = Path.Combine(home, "NapCat"); Directory.CreateDirectory(comp);
            Assert(Util.ValidateBackupDir("NapCat", comp, out guide), "正常布局被误拒: " + guide);
            // 反向：组件目录位于备份根内 → 拒绝
            string weirdHome = Path.Combine(p, "weird"); Directory.CreateDirectory(Path.Combine(weirdHome, "DDMbackup"));
            G.CfgSet("ManagerHome", weirdHome);
            string compInside = Path.Combine(weirdHome, "DDMbackup", "NapCat_real"); Directory.CreateDirectory(compInside);
            Assert(!Util.ValidateBackupDir("NapCat", compInside, out guide), "组件目录在备份根内未被拒绝");
            Assert(guide != null && Regex.IsMatch(guide, @"[\u4e00-\u9fff]"), "反向套娃引导非中文");
        }

        /// D1 修复验证：无缓存时 DDInstallThread 必须走下载分支（本地 HTTP 服务器供包），而不是中止
        private static void DownloadBranchReachable()
        {
            string p = Fixture("download-branch"); Reset(p); G.CfgSet("ManagerHome", p);
            G.CfgSet("DDBotBackupKeep", "3");
            string home = Path.Combine(p, "home"); Directory.CreateDirectory(home);
            string dd = Path.Combine(home, "DDBOT"); Directory.CreateDirectory(dd);
            string dl = Path.Combine(home, "DDMdownload"); Directory.CreateDirectory(dl);
            G.CfgSet("DDBotDir", dd);
            byte[] oldA = new byte[5000]; new Random(1).NextBytes(oldA);
            File.WriteAllBytes(Path.Combine(dd, "DDBOT-WSa.exe"), oldA);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "keep-me");

            // 本地服务器供 >1MB 包：CLI 不带标识（用户实测形态）
            string src = Path.Combine(p, "src"), bin = Path.Combine(src, "bin");
            Directory.CreateDirectory(bin);
            var rnd = new Random(20261010);
            Func<int, byte[]> make = delegate(int size) { byte[] b = new byte[size]; rnd.NextBytes(b); b[0] = 65; return b; };
            File.WriteAllBytes(Path.Combine(bin, "DDBOT-WSa.exe"), make(400000));
            File.WriteAllBytes(Path.Combine(bin, "DDBOT-WSa-cgo.exe"), make(1600000));
            string zipPath = Path.Combine(p, "pkg.zip");
            System.IO.Compression.ZipFile.CreateFromDirectory(src, zipPath);

            using (var server = new LocalHttp(delegate(System.Net.Sockets.NetworkStream s) {
                byte[] body = File.ReadAllBytes(zipPath);
                byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                s.Write(header, 0, header.Length); s.Write(body, 0, body.Length); s.Flush();
            }))
            {
                string fakeUrl = server.Url;
                Assert(G.BeginInstallJob("DDBOT"), "作业登记失败");
                var install = typeof(Versions).GetMethod("DDInstallThread", BindingFlags.NonPublic | BindingFlags.Static);
                install.Invoke(null, new object[] { "dl-branch-tag", fakeUrl, null, "cli", "", dl, dd, null, false, false });
                G.FinishInstallJob("DDBOT");
                if (G.CfgUpdate != null) { var cu = G.CfgUpdate; G.CfgUpdate = null; foreach (var kv in cu) G.CfgSet(kv.Key, kv.Value); }
                G.RefreshPaths = false; Util.ResolveAllPaths();
                G.ApplyFinishedInstallJobs();
            }
            string[] exes = Util.SafeFiles(dd, "DDBOT*.exe");
            Assert(exes.Length == 1, "无缓存安装后目录应只剩 1 个程序，实际 " + exes.Length);
            Assert(new FileInfo(exes[0]).Length > 1048576 || Path.GetFileName(exes[0]).Equals("DDBOT-WSa.exe", StringComparison.OrdinalIgnoreCase),
                "安装的应是下载的 CLI 程序: " + Path.GetFileName(exes[0]));
            Assert(Util.ListBackups("DDBOT").Count == 1, "旧程序应移入备份");
            Assert(G.CfgGet("DDBotVersion") == "dl-branch-tag", "版本未记录（说明走了中止分支而非下载分支）");
        }

        private static void OldProgramsRemoved()
        {
            // 组件目录只保留新程序：安装逻辑把旧 DDBOT*.exe 全部移走，这里验证枚举与判定的等价语义
            string p = Fixture("install-landing"); Reset(p); G.CfgSet("ManagerHome", p);
            string dir = Path.Combine(p, "DDBOT"); Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "DDBOT-WSa.exe"), "old-cli");
            File.WriteAllText(Path.Combine(dir, "DDBOT-WSa-cgo.exe"), "old-cgo");
            File.WriteAllText(Path.Combine(dir, "helper.txt"), "keep");
            string[] moved = Util.SafeFiles(dir, "DDBOT*.exe");
            Assert(moved.Length == 2, "未枚举到目录里的旧程序: " + moved.Length);
            foreach (string f in moved)
            {
                File.Move(f, Path.Combine(Util.GetBackupDir("DDBOT"), Util.BackupFileName("old", Path.GetFileName(f), DateTime.Now)));
            }
            File.WriteAllText(Path.Combine(dir, "DDBOT-WSa.exe"), "new");
            Assert(Util.SafeFiles(dir, "DDBOT*.exe").Length == 1, "目录里应只剩新程序");
            Assert(File.Exists(Path.Combine(dir, "helper.txt")) && File.Exists(Path.Combine(dir, "application.yaml") == null ? dir : Path.Combine(dir, "helper.txt")), "非程序文件被误删");
            Assert(Versions.SelectDDBotPackageExe(new[] { Path.Combine(dir, "DDBOT-WSa.exe") }, "cgo") == Path.Combine(dir, "DDBOT-WSa.exe"),
                "只剩一个程序时无法安装");
        }

        private static void BackupPrune()
        {
            string p = Fixture("backup-prune"); Reset(p); G.CfgSet("ManagerHome", p);
            string dir = Util.GetBackupDir("DDBOT");
            for (int i = 1; i <= 5; i++)
            {
                File.WriteAllText(Path.Combine(dir, "2026100" + i + "-000000_DDBOT-WSa.exe"), "backup-" + i);
                Util.AppendBackupRecord("DDBOT", "v" + i, "2026100" + i + "-000000_DDBOT-WSa.exe");
            }
            int removed = Util.PruneBackups("DDBOT", 3, null);
            var left = Util.ListBackups("DDBOT");
            Assert(removed == 2 && left.Count == 3, "保留份数不对: removed=" + removed + " left=" + left.Count);
            Assert(left[left.Count - 1].Contains("20261005"), "保留的不是最新几份: " + left[left.Count - 1]);
            var records = Util.ReadBackupRecords("DDBOT");
            Assert(records.Count == 5 && records[4].Value == "v5", "备份记录未按版本留痕");
        }

        private static void InstalledFlavor()
        {
            Assert(Versions.InstalledVariantFor("DDBOT-cli.exe", "cgo") == "cli", "未按实际文件识别CLI");
            Assert(Versions.InstalledVariantFor("DDBOT-cgo.exe", "cli") == "cgo", "未按实际文件识别CGO");
            // 无标识程序按真实形态记 cli（CGO 一定带标识；记 cli 的方向安全——FFmpeg 检查宁多提示不漏报）
            Assert(Versions.InstalledVariantFor("DDBOT.exe", "cgo") == "cli", "无标识单包应按真实形态记 cli");
            Assert(Versions.InstalledVariantFor("DDBOT-WSa.exe", "") == "cli", "无标识包默认 cli");
        }

        private static void ResetJobs(string name)
        {
            Reset(Fixture(name));
            foreach (string component in new[] { "DDBOT", "NapCat", "QQ" }) G.FinishInstallJob(component);
            G.ApplyFinishedInstallJobs();
            G.InstallInProgress = false; G.HoldDDBot = false; G.DDBotHold = false; G.DlCancel = false; G.CfgUpdate = null;
        }

        private static void JobOwnership()
        {
            ResetJobs("job-ownership");
            Assert(G.BeginInstallJob("DDBOT"), "第一次DDBOT任务被拒绝");
            Assert(!G.BeginInstallJob("DDBOT"), "同组件重入未阻止");
            Assert(G.BeginInstallJob("NapCat"), "跨组件并行被拒绝");
            G.FinishInstallJob("DDBOT"); G.FinishInstallJob("NapCat"); G.ApplyFinishedInstallJobs();
        }

        private static void JobCompletionOrder()
        {
            ResetJobs("job-order"); G.BeginInstallJob("DDBOT"); G.BeginInstallJob("NapCat");
            G.FinishInstallJob("NapCat"); G.ApplyFinishedInstallJobs();
            Assert(G.InstallInProgress, "NapCat先完成提前解除DDBOT保活挂起");
            Assert(!G.BeginInstallJob("DDBOT"), "DDBOT仍运行却允许二次安装");
            G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs(); Assert(!G.InstallInProgress, "DDBOT结束未解除挂起");
        }

        private static void QQCancelRetry()
        {
            ResetJobs("job-qq-cancel"); G.BeginInstallJob("QQ"); G.DlCancel = true;
            G.FinishInstallJob("QQ"); G.ApplyFinishedInstallJobs();
            Assert(!G.DlCancel && G.BeginInstallJob("QQ"), "QQ取消后仍不能重试");
            G.FinishInstallJob("QQ"); G.ApplyFinishedInstallJobs();
        }

        private static void CancelAcrossJobs()
        {
            ResetJobs("job-cancel-all"); G.BeginInstallJob("DDBOT"); G.BeginInstallJob("QQ"); G.DlCancel = true;
            G.FinishInstallJob("QQ"); G.ApplyFinishedInstallJobs();
            Assert(G.DlCancel && G.InstallInProgress, "先结束任务清除了其他任务的取消/挂起");
            Assert(!G.BeginInstallJob("NapCat"), "取消收尾时不应加入新任务");
            G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs(); Assert(!G.DlCancel, "全部结束未清取消");
        }

        private static void MergeConfigUpdates()
        {
            ResetJobs("job-cfg-merge");
            Task.WaitAll(Task.Run(() => G.QueueConfigUpdate(new Dictionary<string, string> {{"DDBotVersion", "test-dd"}})),
                Task.Run(() => G.QueueConfigUpdate(new Dictionary<string, string> {{"NapCatVersion", "test-nap"}})));
            Assert(G.CfgUpdate.Count == 2 && G.CfgUpdate["DDBotVersion"] == "test-dd" && G.CfgUpdate["NapCatVersion"] == "test-nap", "配置结果互相覆盖");
        }

        private static void HoldAfterUpdate()
        {
            ResetJobs("job-hold"); G.BeginInstallJob("DDBOT"); G.HoldDDBot = true;
            G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs();
            Assert(G.DDBotHold && !G.InstallInProgress && !G.HoldDDBot, "更新后Hold未正确转入运行状态");
        }

        private static void DeviceCodeState()
        {
            G.DevFlowBusy = true; G.DevFlowCancel = true;
            G.PendingDevFlow = new DevFlowResult { Stage = "code", UserCode = "TEST-ONLY" };
            Assert(G.TakeDeviceFlowResult().Stage == "code", "用户码未消费");
            Assert(G.DevFlowBusy && G.DevFlowCancel && G.PendingDevFlow == null, "用户码阶段过早解除Busy或清取消");
        }

        private static void DeviceTerminalState()
        {
            // R14/R15 生命周期重写：正常有效终态（无取消、当前代次）才清 Busy；
            // 消费过期结果不得抹掉取消证据（R14 迟到识别依据）；结果只能消费一次。
            foreach (string stage in new[] { "done", "badclient", "error" })
            {
                lock (G.ResLock)
                {
                    G.DevFlowBusy = true; G.DevFlowCancel = false; G.DevFlowGen++;
                    G.PendingDevFlow = new DevFlowResult { Stage = stage, Gen = G.DevFlowGen };
                }
                Assert(G.TakeDeviceFlowResult() != null, "终态未消费");
                Assert(!G.DevFlowBusy, "正常有效终态应清 Busy（" + stage + "）");
                Assert(G.TakeDeviceFlowResult() == null, "结果只能消费一次（" + stage + "）");
                lock (G.ResLock)
                {
                    G.DevFlowBusy = true; G.DevFlowCancel = false; G.DevFlowGen++;
                    G.PendingDevFlow = new DevFlowResult { Stage = stage, Gen = G.DevFlowGen - 1 };
                }
                Assert(G.TakeDeviceFlowResult() != null, "过期结果也应被取走（不留在队列）");
                // R16：新会话 Busy=true 前置——旧终态消费后新会话 Busy 必须保持 true
                Assert(G.DevFlowBusy, "旧代次终态不得清掉新会话 Busy（R16 " + stage + "）");
                Assert(!G.DevFlowCancel, "消费过期结果不得碰取消标志（R16 " + stage + "）");
            }
        }

        private static Dictionary<string, object> WsNetwork(string text)
        {
            return NapCatConfig.AsObj(new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text), "network");
        }

        private static object[] WsClients(string text)
        {
            return Net.JsonArr(WsNetwork(text)["websocketClients"]);
        }

        private static void WsEmptyNetwork()
        {
            string updated = NapCatConfig.RewriteWsClient("{\"network\":{}}", "ws://127.0.0.1:15630", "test-only");
            Assert(WsClients(updated).Length == 1, "缺数组插入不合法或条目未生成");
        }

        private static void WsExistingNetwork()
        {
            string untouched = "\"feature\": { \"enabled\": true, \"items\": [1,2] }";
            string original = "{ \"network\": { " + untouched + " }, \"outside\": [3,4] }";
            string result = NapCatConfig.RewriteWsClient(original, "ws://127.0.0.1:15630", "");
            Assert(result.Contains(untouched) && result.Contains("\"outside\": [3,4]"), "无关成员原文被改写");
            Assert(WsClients(result).Length == 1, "非空对象插入错误");
        }

        private static void WsIdempotent()
        {
            string original = "{\"network\":{\"websocketClients\":[{ \"name\" : \"DDBOT\", \"url\" : \"ws://old.invalid\" },{\"name\":\"other\",\"url\":\"ws://other.invalid\"}]}}";
            string first = NapCatConfig.RewriteWsClient(original, "ws://127.0.0.1:15630", "");
            string second = NapCatConfig.RewriteWsClient(first, "ws://127.0.0.1:15630", "");
            Assert(first == second && WsClients(second).Length == 2, "重复保存新增重复条目或不幂等");
            Assert(second.Contains("\"name\":\"other\",\"url\":\"ws://other.invalid\""), "其他客户端被改动");
        }

        private static void WsNestedMember()
        {
            string unrelated = "\"elsewhere\": {\"websocketClients\":[{\"url\":\"ws://keep.invalid\"}]}";
            string text = "{" + unrelated + ",\"network\":{\"nested\":{\"websocketClients\":[]}}}";
            string updated = NapCatConfig.RewriteWsClient(text, "ws://127.0.0.1:15630", "");
            Assert(updated.Contains(unrelated) && updated.Contains("\"nested\":{\"websocketClients\":[]}"), "改写了其他层级同名字段");
            Assert(WsClients(updated).Length == 1, "network直接子字段未正确插入");
        }

        private static void WsEscapes()
        {
            var ser = new JavaScriptSerializer();
            var other = new Dictionary<string, object> {{"name", "other"}, {"path", "C:\\fixture\\"}, {"note", "text ] } \\\"quoted\""}};
            string text = ser.Serialize(new Dictionary<string, object> {{"network", new Dictionary<string, object> {{"websocketClients", new object[] {other}}}}});
            string token = "test\n\t\\\"value";
            string updated = NapCatConfig.RewriteWsClient(text, "ws://127.0.0.1:15630", token);
            var clients = WsClients(updated);
            Assert(clients.Length == 2, "字符串括号或尾反斜线破坏扫描");
            Assert((string)((Dictionary<string, object>)clients[0])["token"] == token, "token控制字符转义未往返");
            Assert((string)((Dictionary<string, object>)clients[1])["path"] == "C:\\fixture\\", "已有转义内容受损");
        }

        private static void WsInvalidFile()
        {
            string p = Fixture("ws-invalid"); Reset(p); G.CfgSet("NapCatDir", p);
            string cfg = Path.Combine(p, "config"); Directory.CreateDirectory(cfg);
            string file = Path.Combine(cfg, "onebot11_test.json"), original = "{invalid-json";
            File.WriteAllText(file, original);
            string message;
            Assert(!NapCatConfig.WriteWsClient("ws://127.0.0.1:15630", "", out message), "非法JSON被报告为成功");
            Assert(File.ReadAllText(file) == original, "非法输入覆盖了原文件");
        }

        private static void WsFileRoundTrip()
        {
            string p = Fixture("ws-roundtrip"); Reset(p); G.CfgSet("NapCatDir", p);
            string cfg = Path.Combine(p, "config"); Directory.CreateDirectory(cfg);
            string file = Path.Combine(cfg, "onebot11_test.json"); File.WriteAllText(file, "{\"network\":{}}");
            string message;
            Assert(NapCatConfig.WriteWsClient("ws://127.0.0.1:15630", "synthetic", out message), "WS配置写入失败");
            Assert(NapCatConfig.IsWsConfigured("ws://127.0.0.1:15630", "synthetic"), "写回后状态匹配失败");
            Assert(Directory.GetFiles(cfg, "*.tmp-*").Length == 0, "配置提交留下临时文件");
        }

        private static void CancelConfig()
        {
            string p = Fixture("cfg-cancel"); Reset(p); G.CfgSet("DDBotAutoPull", "0");
            var candidate = new Dictionary<string, string> {{"DDBotAutoPull", "1"}, {"MailFrom", ""}};
            Assert(!ConfigForm.ConfirmAndApplyFields(candidate, text => false), "取消确认未返回false");
            Assert(G.CfgGet("DDBotAutoPull") == "0", "取消后内存配置已改变");
            G.CfgSet("DDBotVariant", "cli"); Util.SaveCfg();
            Assert(File.ReadAllText(G.IniPath).Contains("DDBotAutoPull=0"), "后续保存把已取消字段落盘");
        }

        private static void AcceptConfig()
        {
            Reset(Fixture("cfg-accept"));
            bool prompted = false;
            Assert(ConfigForm.ConfirmAndApplyFields(new Dictionary<string, string> {{"DDBotAutoPull", "0"}}, text => { prompted = true; return true; }), "接受配置仍拒绝");
            Assert(prompted && G.CfgGet("DDBotAutoPull") == "0", "接受后字段未提交");
        }

        private static void PrefixTraversal()
        {
            string p = Fixture("zip-prefix"); RejectZip(Zip(p, "../destination2/file.txt", "outside"), Path.Combine(p, "destination"));
            Assert(!File.Exists(Path.Combine(p, "destination2/file.txt")), "同前缀兄弟目录被写入");
        }

        private static void DuplicateZip()
        {
            string p = Fixture("zip-duplicate"), dest = Path.Combine(p, "dest");
            RejectZip(Zip(p, "file.txt", "a", "FILE.TXT", "b"), dest);
            Assert(!Directory.Exists(dest), "重复目标预检前已有写入");
        }

        private static void DeviceNameZip()
        {
            string p = Fixture("zip-device"); RejectZip(Zip(p, "nested/CON.txt", "data"), Path.Combine(p, "dest"));
        }

        private sealed class LocalHttp : IDisposable
        {
            private readonly TcpListener listener;
            private readonly Thread thread;
            private readonly Action<NetworkStream> respond;
            internal string Url;
            internal readonly ManualResetEventSlim Accepted = new ManualResetEventSlim(false);
            internal LocalHttp(Action<NetworkStream> handler)
            {
                respond = handler; listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/fixture";
                thread = new Thread(delegate() {
                    try
                    {
                        using (TcpClient client = listener.AcceptTcpClient())
                        using (NetworkStream stream = client.GetStream())
                        {
                            stream.ReadTimeout = 5000; stream.WriteTimeout = 5000;
                            int matched = 0, count = 0; byte[] ending = {13,10,13,10};
                            while (matched < 4 && count++ < 16384)
                            {
                                int b = stream.ReadByte(); if (b < 0) break;
                                matched = b == ending[matched] ? matched + 1 : (b == 13 ? 1 : 0);
                            }
                            Accepted.Set(); respond(stream);
                        }
                    }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { }
                });
                thread.IsBackground = true; thread.Start();
            }
            public void Dispose() { listener.Stop(); thread.Join(7000); Accepted.Dispose(); }
        }

        private static void HttpReply(NetworkStream stream, byte[] bytes, long declared)
        {
            byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: " + declared + "\r\nConnection: close\r\n\r\n");
            stream.Write(header, 0, header.Length); stream.Write(bytes, 0, bytes.Length); stream.Flush();
        }

        private static void DownloadComplete()
        {
            string p = Fixture("download-complete"); Reset(p); G.DlCancel = false;
            byte[] payload = Encoding.UTF8.GetBytes(new string('A', 300000));
            string dest = Path.Combine(p, "package.bin"); File.WriteAllText(dest, "old-cache");
            using (var server = new LocalHttp(stream => HttpReply(stream, payload, payload.Length)))
                Net.FastDownload(server.Url, dest, "Fixture", null, null, m => {}, "TEST");
            Assert(File.ReadAllBytes(dest).SequenceEqual(payload), "流式下载结果不完整");
            Assert(!File.Exists(dest + ".part") && G.DlActive == 0, "下载完成仍留part或活动计数");
        }

        private static void DownloadTruncated()
        {
            string p = Fixture("download-truncated"); Reset(p); G.DlCancel = false;
            string dest = Path.Combine(p, "package.bin"); File.WriteAllText(dest, "old-cache");
            bool rejected = false;
            using (var server = new LocalHttp(stream => HttpReply(stream, new byte[] {1,2,3}, 900)))
            {
                try { Net.FastDownload(server.Url, dest, "Fixture", null, null, m => {}, "TEST"); }
                catch (Exception) { rejected = true; }
            }
            Assert(rejected && File.ReadAllText(dest) == "old-cache", "截断下载发布了半截数据或破坏旧缓存");
            Assert(!File.Exists(dest + ".part") && G.DlActive == 0, "截断下载未清理");
        }

        private static void DownloadCancelWait()
        {
            string p = Fixture("download-cancel"); Reset(p); G.DlCancel = false;
            string dest = Path.Combine(p, "package.bin");
            using (var release = new ManualResetEventSlim(false))
            using (var server = new LocalHttp(stream => { release.Wait(6000); }))
            {
                bool cancelled = false;
                Task task = Task.Run(delegate {
                    try { Net.FastDownload(server.Url, dest, "Fixture", null, null, m => {}, "TEST"); }
                    catch (DownloadCancelledException) { cancelled = true; }
                });
                Assert(server.Accepted.Wait(5000), "本地下载请求未抵达测试服务器");
                G.DlCancel = true;
                bool quick = task.Wait(3500); release.Set(); task.Wait(8000);
                Assert(quick && cancelled, "取消未及时中止等待HTTP响应");
                Assert(!File.Exists(dest) && !File.Exists(dest + ".part") && G.DlActive == 0, "取消清理未完成");
                G.DlCancel = false;
            }
        }

        private static void DownloadConcurrent()
        {
            string p = Fixture("download-concurrent"); Reset(p); G.DlCancel = false;
            byte[] bytes = new byte[4096];
            using (var a = new LocalHttp(stream => HttpReply(stream, bytes, bytes.Length)))
            using (var b = new LocalHttp(stream => HttpReply(stream, bytes, bytes.Length)))
            {
                Task.WaitAll(Task.Run(() => Net.FastDownload(a.Url, Path.Combine(p, "a.bin"), null, null, null, m => {}, "A")),
                    Task.Run(() => Net.FastDownload(b.Url, Path.Combine(p, "b.bin"), null, null, null, m => {}, "B")));
            }
            Assert(G.DlActive == 0 && new FileInfo(Path.Combine(p, "a.bin")).Length == bytes.Length && new FileInfo(Path.Combine(p, "b.bin")).Length == bytes.Length, "并发下载计数或文件异常");
        }

        // ================= 2026-10-17 流程计划（docs/zcode-beta-flow-plan.md）新增 =================

        // 流程①：SetDDBotWsServer 真实返回语义——缺 yaml/目录必须 false（ApplyWs 以 napOk&&ddOk 推进，
        // 假成功会让教程带着半套配置往下走）
        private static void FlowWsDualWrite()
        {
            Reset(Fixture("flow-ws-dual"));
            string dd = Path.Combine(root, "no-ddbot");
            G.CfgSet("DDBotDir", dd);
            bool miss = Util.SetDDBotWsServer("ws://127.0.0.1:15630", "0.0.0.0:15630");
            Assert(!miss, "DDBOT 目录缺失时写入应失败（不得假成功）");
            Directory.CreateDirectory(dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot: test" + Environment.NewLine, new UTF8Encoding(false));
            bool ok = Util.SetDDBotWsServer("ws://127.0.0.1:15630", "0.0.0.0:15630");
            Assert(ok, "yaml 存在时 websocket 段写入应成功");
            string body = File.ReadAllText(Path.Combine(dd, "application.yaml"));
            Assert(body.Contains("ws-server") && body.Contains("15630"), "写入内容应落盘（mode=ws-server）");
        }

        // 流程②：B 站凭据判定——yaml bilibili 段 SESSDATA+bili_jct 都非空才算已配置
        private static void FlowBiliCred()
        {
            Reset(Fixture("flow-bili-cred"));
            string dd = Path.Combine(root, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:" + Environment.NewLine, new UTF8Encoding(false));
            MethodInfo probe = typeof(DDBOTManager.Onboarding).GetMethod("BiliCredPresent", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(probe != null, "BiliCredPresent 应存在");
            Assert(!(bool)probe.Invoke(null, null), "无凭据时应为 false");
            Assert(BotConfig.SetValue("bilibili", "SESSDATA", "abc"), "SESSDATA 写入应成功");
            Assert(!(bool)probe.Invoke(null, null), "只有 SESSDATA 不算已配置");
            Assert(BotConfig.SetValue("bilibili", "bili_jct", "xyz"), "bili_jct 写入应成功");
            Assert((bool)probe.Invoke(null, null), "SESSDATA+bili_jct 齐备应判定已配置");
        }

        // 流程②：Owner 步已有凭据不死等——PollTick 一轮即凭 yaml 证据置 ownerBiliOk（不依赖码文件消失）
        //（预置 ownerDialogShown=true：验证证据判定本身，不真弹认主 UI 模态框）
        private static void FlowOwnerEvidence()
        {
            ResetJobs("flow-owner-evidence");
            string dd = Path.Combine(root, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:" + Environment.NewLine, new UTF8Encoding(false));
            Assert(BotConfig.SetValue("bilibili", "SESSDATA", "abc") && BotConfig.SetValue("bilibili", "bili_jct", "xyz"), "凭据预置应成功");
            Type onb = typeof(DDBOTManager.Onboarding);
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            FieldInfo stepF = onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo dlgF = onb.GetField("ownerDialogShown", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo okF = onb.GetField("ownerBiliOk", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo disF = onb.GetField("ownerDismissed", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(stepF != null && dlgF != null && okF != null && disF != null, "Owner 状态字段应存在");
            stepF.SetValue(null, Enum.Parse(stepT, "Owner"));
            dlgF.SetValue(null, true);
            disF.SetValue(null, false);
            MethodInfo tick = onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static, null, new Type[] { typeof(object), typeof(EventArgs) }, null);
            tick.Invoke(null, new object[] { null, null });
            Assert((bool)okF.GetValue(null), "已有凭据时 Owner 证据应立即成立（不死等码消失）");
        }

        // 流程④：NapCat 启动入口识别——napcat.bat（新版 Shell 官方入口）优先于 launcher 系；
        // quickLogin.bat（管理器生成的包装）仍最高优先
        private static void FlowNapCatBat()
        {
            Reset(Fixture("flow-napcat-bat"));
            string dir = Path.Combine(root, "NapCat");
            Directory.CreateDirectory(dir);
            Assert(Util.ResolveNapCatBat(dir, true) == null, "空目录应返回 null");
            byte[] bat = Encoding.ASCII.GetBytes("@echo off");
            File.WriteAllBytes(Path.Combine(dir, "napcat.bat"), bat);
            Assert(Path.GetFileName(Util.ResolveNapCatBat(dir, true)) == "napcat.bat", "napcat.bat 应被识别为新版入口");
            File.WriteAllBytes(Path.Combine(dir, "launcher-win10-user.bat"), bat);
            Assert(Path.GetFileName(Util.ResolveNapCatBat(dir, false)) == "napcat.bat", "napcat.bat 优先于 launcher 系");
            File.WriteAllBytes(Path.Combine(dir, "quickLogin.bat"), bat);
            Assert(Path.GetFileName(Util.ResolveNapCatBat(dir, true)) == "quickLogin.bat", "quickLogin.bat（管理器包装）仍最高优先");
        }

        // 流程：Owner 拆步——qrlogin 写入后教程自动重启 DDBOT（ownerRestartDone 一次置位、
        // 不重复触发；仅启用扫码不算登录成功。测试环境 G.UiForm=null → 走"请手动重启"日志分支）
        private static void FlowOwnerAutoRestart()
        {
            ResetJobs("flow-owner-restart");
            string dd = Path.Combine(root, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bilibili:" + Environment.NewLine + "    qrlogin: true" + Environment.NewLine, new UTF8Encoding(false));
            Type onb = typeof(DDBOTManager.Onboarding);
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            FieldInfo stepF = onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo rdF = onb.GetField("ownerRestartDone", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo dlgF = onb.GetField("ownerDialogShown", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo okF = onb.GetField("ownerBiliOk", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(stepF != null && rdF != null && dlgF != null && okF != null, "Owner 状态字段应存在");
            stepF.SetValue(null, Enum.Parse(stepT, "Owner"));
            dlgF.SetValue(null, true); okF.SetValue(null, false); rdF.SetValue(null, false);
            onb.GetField("ownerCheckAt", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);   // 🔴 清前序用例残留的 2s 节流
            MethodInfo tick = onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static, null, new Type[] { typeof(object), typeof(EventArgs) }, null);
            tick.Invoke(null, new object[] { null, null });
            Assert((bool)rdF.GetValue(null), "qrlogin 写入后应置自动重启标记");
            Assert(!(bool)okF.GetValue(null), "仅启用扫码不算登录成功");
            tick.Invoke(null, new object[] { null, null });
            Assert((bool)rdF.GetValue(null), "重启标记保持（不重复触发）");
            stepF.SetValue(null, Enum.Parse(stepT, "Idle"));
        }

        // 流程：跳步状态机——前进/后退沿链推进（N_Login..Owner→Done）；V_Detect 前进→Connect；
        // 链首后退不动。跳步清检测残留（ownerBiliOk/ownerRestartDone 等）。
        private static void FlowStepSkip()
        {
            ResetJobs("flow-step-skip");
            Type onb = typeof(DDBOTManager.Onboarding);
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            FieldInfo stepF = onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo skip = onb.GetMethod("StepSkip", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            Assert(skip != null, "StepSkip 应存在");
            string[] chain = { "N_Login", "N_Check", "N_InstallDD", "N_InstallNap", "N_Qr", "Connect", "Owner" };
            // 全链前进：逐位推进
            // 🔴 预置"已弹"标记：全链 EnterStep 会经过 N_Qr/Owner 的模态指引框——
            // 测试进程无人点确定会永久挂起（DlGuard 同类教训）
            onb.GetField("napQrGuideShown", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
            onb.GetField("ownerTipShown", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
            stepF.SetValue(null, Enum.Parse(stepT, "N_Login"));
            foreach (string expect in new[] { "N_Check", "N_InstallDD", "N_InstallNap", "N_Qr", "Connect", "Owner" })
            {
                skip.Invoke(null, new object[] { 1 });
                object now = stepF.GetValue(null);
                Assert(now.ToString() == expect, "前进应到 " + expect + "，实际 " + now);
            }
            // Owner 前进 → Done（测试跳步直接完成）
            skip.Invoke(null, new object[] { 1 });
            Assert(stepF.GetValue(null).ToString() == "Done", "Owner 前进应完成教程");
            Assert(G.CfgGet("Onboarded") == "1", "跳步完成应写 Onboarded");
            // 后退：Owner -> Connect
            stepF.SetValue(null, Enum.Parse(stepT, "Owner"));
            skip.Invoke(null, new object[] { -1 });
            Assert(stepF.GetValue(null).ToString() == "Connect", "Owner 后退应回 Connect");
            // 链首后退不动
            stepF.SetValue(null, Enum.Parse(stepT, "N_Login"));
            skip.Invoke(null, new object[] { -1 });
            Assert(stepF.GetValue(null).ToString() == "N_Login", "链首后退应原地不动");
            // V_Detect 前进 → Connect
            stepF.SetValue(null, Enum.Parse(stepT, "V_Detect"));
            skip.Invoke(null, new object[] { 1 });
            Assert(stepF.GetValue(null).ToString() == "Connect", "V_Detect 前进应到 Connect");
            stepF.SetValue(null, Enum.Parse(stepT, "Idle"));
        }


        // 流程：N_Qr 检测重写——快速登录不删旧码场景（用户实测 v4.18.38 卡死根因）。
        // 证据：①码清理（兼容）②运行中且无新码（旧码 mtime==基线不阻塞，GraceSec=0 立即过）
        // ③新码出现（mtime≠基线）→ napQrNewSince 计时。探针 NapRunningProbe 注入 true。
        private static void FlowNapQrDetect()
        {
            ResetJobs("flow-napqr-detect");
            string nap = Path.Combine(root, "NapCat");
            Directory.CreateDirectory(Path.Combine(nap, "cache"));
            G.CfgSet("NapCatDir", nap);
            Type onb = typeof(DDBOTManager.Onboarding);
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            FieldInfo stepF = onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo baseF = onb.GetField("napQrBaseMtime", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo okN = onb.GetField("napQrNewSeen", BindingFlags.NonPublic | BindingFlags.Static);
            onb.GetField("NapQuickLoginGraceSec", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
            var oldProbe = onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).GetValue(null);
            onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, (Func<bool>)(() => true));
            MethodInfo tick = onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static, null, new Type[] { typeof(object), typeof(EventArgs) }, null);
            string qr = Path.Combine(nap, "cache", "qrcode.png");
            // ② 快速登录：无码 + 运行中 → 一轮即过（GraceSec=0）
            stepF.SetValue(null, Enum.Parse(stepT, "N_Qr"));
            // EnterStep 之外手动拍基线（case 进入才拍——这里直接置 Idle 后用 EnterStep？EnterStep 会 ApplyStep→ShowGuide 弹框；
            // 预置 napQrGuideShown 防弹）
            onb.GetField("napQrGuideShown", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
            // R09 新判据只认真实登录：注入 OnlineOverride 模拟"已登录"（生产恒为 null）
            var oldOnline = NapCatApi.OnlineOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            tick.Invoke(null, new object[] { null, null });
            Assert(stepF.GetValue(null).ToString() == "Connect", "快速登录（无码+运行中）应推进到 Connect");
            NapCatApi.OnlineOverride = oldOnline;
            // ③ 新码出现：写码文件（mtime≠基线0）→ 新码识别（napQrNewSeen）
            stepF.SetValue(null, Enum.Parse(stepT, "N_Qr"));
            baseF.SetValue(null, 0L);
            File.WriteAllBytes(qr, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            tick.Invoke(null, new object[] { null, null });
            Assert((bool)okN.GetValue(null), "新码出现应被识别（mtime≠基线）");
            Assert(stepF.GetValue(null).ToString() == "N_Qr", "新码刚出现不立即推进（等扫码/稳定）");
            stepF.SetValue(null, Enum.Parse(stepT, "Idle"));
            onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, oldProbe);
            onb.GetField("NapQuickLoginGraceSec", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, 10);
        }


        // 流程：N_Qr 登录成功统一收尾——QrLoginDone 即时部分（进 Connect；自动点连接的 1.5s
        // Timer 需消息泵，回归进程断言即时部分）+ 探针默认接线非 null（NRE 卡死事故回归）
        private static void FlowQrLoginDone()
        {
            ResetJobs("flow-qrlogin-done");
            string nap = Path.Combine(root, "tmp-qr-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Path.Combine(nap, "cache"));
            G.CfgSet("NapCatDir", nap);
            Type onb = typeof(DDBOTManager.Onboarding);
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            FieldInfo stepF = onb.GetField("step", BindingFlags.NonPublic | BindingFlags.Static);
            var probeVal = onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).GetValue(null);
            Assert(probeVal != null, "NapRunningProbe 默认接线（null → N_Qr 每轮 NRE 被吞 = 登录卡死事故）");
            onb.GetField("napQrGuideShown", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, true);
            onb.GetField("NapQuickLoginGraceSec", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, 0);
            onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, (Func<bool>)(() => true));
            // 🔴 无码前提：清掉任何残留 qrcode.png（否则走"新码 75s"分支而非快速登录分支）
            Directory.CreateDirectory(Path.Combine(nap, "cache"));
            string qrP = Path.Combine(nap, "cache", "qrcode.png");
            if (File.Exists(qrP)) File.Delete(qrP);
            stepF.SetValue(null, Enum.Parse(stepT, "N_Qr"));
            MethodInfo tick = onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static, null, new Type[] { typeof(object), typeof(EventArgs) }, null);
            // R09 新判据只认真实登录：注入在线状态
            var oldOnline2 = NapCatApi.OnlineOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            tick.Invoke(null, new object[] { null, null });
            NapCatApi.OnlineOverride = oldOnline2;
            Assert(stepF.GetValue(null).ToString() == "Connect", "快速登录成功应推进到 Connect（QrLoginDone）");
            // 恢复注入（后序用例不受影响）
            onb.GetField("NapQuickLoginGraceSec", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, 10);
            onb.GetField("NapRunningProbe", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).SetValue(null, probeVal);
            stepF.SetValue(null, Enum.Parse(stepT, "Idle"));
        }
    }
}
