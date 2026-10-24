using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R10 返修专项：对应 Codex r3 独立复现的三个 YAML 缺陷。
    /// 三个用例在修复前都会 FAIL（跨段误修 / 单空格漏检 / 行尾被改写）。
    internal static partial class RegressionTests
    {
        private static string YamlFile(string name, string content)
        {
            Reset(Fixture(name));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            string p = Path.Combine(dd, "application.yaml");
            File.WriteAllText(p, content, new UTF8Encoding(false));
            return p;
        }

        private static void RunYamlPreflight()
        {
            Run("AUTO-YML-001", "R10 已知键落在无关段必须判歧义不得缩进进去", YamlCrossSectionAmbiguous);
            Run("AUTO-YML-002", "R10 同段已知键缩进不一致须检出并补齐", YamlMixedIndentRepairable);
            Run("AUTO-YML-003", "R10 修复保留混合行尾与末尾无换行", YamlPreserveBytes);
            Run("AUTO-YML-004", "R10 整段统一 1 空格缩进属合法，不误报", YamlUniformIndentValid);
            Run("AUTO-YML-005", "R10 启动闸门映射：歧义/未知一律中止，绝不放行", YamlGateMapping);
            Run("AUTO-YML-006", "R10 预检读取失败时闸门中止（旧实现 catch 后放行）", YamlGateAbortsOnReadError);
            Run("AUTO-YML-007", "R10 修复写失败时原文件字节不变、临时文件不残留", YamlRepairFailureKeepsOriginal);
            Run("AUTO-YML-008", "R10 写入凭据前预检，缩进损坏时拒绝写入且不改文件", YamlWriteRefusedWhenBroken);
            Run("AUTO-YML-010", "R10 两已知键全丢缩进须检出并补到 2 空格", YamlAllKeysNoIndent);
            Run("AUTO-YML-011", "R10 单键丢缩进（weibo.sub）须检出", YamlSingleKeyNoIndent);
            Run("AUTO-YML-012", "R10 整段统一 4 空格合法，不误报", YamlUniformFourSpaces);
            Run("AUTO-YML-013", "R10 4/1 混用按 4 空格目标修复且复检通过", YamlMixedFourOne);
            Run("AUTO-YML-014", "R10 拒绝修复时文件字节不变（不启动路径）", YamlRefuseKeepsBytes);
            Run("AUTO-YML-015", "R10 BOM + 混合换行修复后保真", YamlBomPreserved);
            Run("AUTO-YML-016", "R10 值只有行尾注释（注释里带冒号）不得判歧义", YamlCommentOnlyValueValid);
            Run("AUTO-YML-017", "R10 值里 a:b 属合法纯量，只有\": \"才算歧义", YamlPlainScalarColonValid);
        }

        /// 场景1：bilibili 段之后是 other 段，顶层 sub 属于 other 而不是 weibo → 不能自动缩进
        private static void YamlCrossSectionAmbiguous()
        {
            YamlFile("yml-cross",
                "bilibili:\r\n  SESSDATA: \"test-only\"\r\nother:\r\nsub: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Ambiguous,
                "已知键在无关段内必须判歧义，实际 " + st + "；" + detail);
            Assert(lines.Count == 0, "歧义时不得给出可修复行号");
        }

        /// 场景2：同段内 SESSDATA 2 空格、bili_jct 1 空格 → 必须检出
        private static void YamlMixedIndentRepairable()
        {
            string p = YamlFile("yml-mixed",
                "bilibili:\r\n  SESSDATA: \"test-only\"\r\n bili_jct: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Repairable, "缩进不一致必须可修复，实际 " + st + "；" + detail);
            Assert(lines.Count == 1 && lines[0] == 3, "应定位第 3 行，实际 " + (lines.Count > 0 ? lines[0].ToString() : "无"));
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);
            string after = File.ReadAllText(p);
            Assert(after.Contains("\r\n  bili_jct: \"test-only\""), "修复后 bili_jct 应为 2 空格缩进");
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Valid,
                "修复后应 Valid：" + detail);
        }

        /// 场景3：混合 CRLF/LF 且末尾无换行，修复后无关字节与行尾必须原样
        private static void YamlPreserveBytes()
        {
            string before = "bilibili:\r\n  SESSDATA: \"test-only\"\r\nbili_jct: \"test-only\"\nother:\n  value: \"unchanged\"";
            string p = YamlFile("yml-bytes", before);
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Repairable, "应判可修复，实际 " + st + "；" + detail);
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);

            byte[] got = File.ReadAllBytes(p);
            string expected = before.Replace("\nbili_jct:", "\n  bili_jct:");
            byte[] want = Encoding.UTF8.GetBytes(expected);
            Assert(got.Length == want.Length, "修复后长度应只增加 2 字节，实际 " + got.Length + " vs " + want.Length);
            bool same = got.Length == want.Length;
            if (same) for (int i = 0; i < got.Length; i++) if (got[i] != want[i]) { same = false; break; }
            Assert(same, "修复后字节必须与预期完全一致（含混合行尾、末尾无换行）");
            Assert(!File.ReadAllText(p).EndsWith("\n"), "末尾不得被补上换行");
        }

        /// 整段统一 1 空格缩进是合法 YAML，不能误报为需修复
        private static void YamlUniformIndentValid()
        {
            YamlFile("yml-uniform",
                "bilibili:\r\n SESSDATA: \"test-only\"\r\n bili_jct: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Valid, "整段一致的 1 空格不应误报，实际 " + st + "；" + detail);
        }

        /// 闸门映射：只有 Valid 放行，Repairable 询问，其余一律中止
        private static void YamlGateMapping()
        {
            Assert(MainForm.GateOf(BotConfig.YamlState.Valid) == MainForm.YamlGate.Pass, "Valid 应放行");
            Assert(MainForm.GateOf(BotConfig.YamlState.Repairable) == MainForm.YamlGate.AskRepair, "Repairable 应询问修复");
            Assert(MainForm.GateOf(BotConfig.YamlState.Ambiguous) == MainForm.YamlGate.Abort, "Ambiguous 必须中止");
        }

        /// 文件被独占打开 → PreflightYaml 内部异常 → 闸门必须 Abort。
        /// 旧实现 Main.EnsureYamlReady 的 catch 直接 return true，会放行坏配置。
        private static void YamlGateAbortsOnReadError()
        {
            string p = YamlFile("yml-locked", "bilibili:\r\n  SESSDATA: \"test-only\"\r\n");
            using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                string detail; List<int> lines;
                var gate = MainForm.PreflightGate(out detail, out lines);
                Assert(gate == MainForm.YamlGate.Abort, "预检读取失败必须中止启动，实际 " + gate + "；" + detail);
            }
        }

        /// 修复失败（目标文件只读）时：返回 false、原文件字节不变、不残留 .mgrnew
        private static void YamlRepairFailureKeepsOriginal()
        {
            string before = "bilibili:\r\n  SESSDATA: \"test-only\"\r\nbili_jct: \"test-only\"\r\n";
            string p = YamlFile("yml-repairfail", before);
            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Repairable,
                "前置：应判可修复；" + detail);

            File.SetAttributes(p, FileAttributes.ReadOnly);
            try
            {
                string rd;
                bool ok = BotConfig.RepairYamlIndent(lines, out rd);
                Assert(!ok, "目标只读时修复必须返回 false，不能假装成功");
                Assert(File.ReadAllText(p) == before, "修复失败后原文件内容必须原样");
                Assert(!File.Exists(p + ".mgrnew"), "修复失败不得残留 .mgrnew 临时文件");
            }
            finally { File.SetAttributes(p, FileAttributes.Normal); }
        }

        /// 写入凭据前预检：缩进损坏（Repairable）时拒绝写入，文件字节不变。
        /// 覆盖"启停配置 / 扫码写入"两个入口（都走 WriteLoginYaml）。
        private static void YamlWriteRefusedWhenBroken()
        {
            string before = "bilibili:\r\n  SESSDATA: \"keep-me\"\r\n bili_jct: \"keep-me\"\r\n";
            string p = YamlFile("yml-writegate", before);
            byte[] orig = File.ReadAllBytes(p);

            Assert(!BotConfig.SetSectionEnabled("bilibili", false), "缩进损坏时停用配置必须拒绝写入");
            Assert(!BotConfig.ClearLogin("bilibili", false), "缩进损坏时清除登录必须拒绝写入");

            byte[] now = File.ReadAllBytes(p);
            bool same = now.Length == orig.Length;
            if (same) for (int i = 0; i < now.Length; i++) if (now[i] != orig[i]) { same = false; break; }
            Assert(same, "被拒绝的写入不得改动文件任何字节");
        }

        /// review-r4 第 1 项：同段已知键全为 0 缩进时旧实现判 Valid（mixed=false 漏检）
        private static void YamlAllKeysNoIndent()
        {
            string p = YamlFile("yml-zero", "bilibili:\r\nSESSDATA: \"test-only\"\r\nbili_jct: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Repairable, "全 0 缩进的段内键必须可修复，实际 " + st + "；" + detail);
            Assert(lines.Count == 2, "应给出两行待修复，实际 " + lines.Count);
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);
            Assert(File.ReadAllText(p).Contains("\r\n  SESSDATA:"), "应补到 2 空格缩进");
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Valid,
                "修复后应 Valid：" + detail);
        }

        private static void YamlSingleKeyNoIndent()
        {
            YamlFile("yml-zero-one", "weibo:\r\nsub: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Repairable, "单键丢缩进必须检出，实际 " + st + "；" + detail);
            Assert(lines.Count == 1 && lines[0] == 2, "应定位第 2 行");
        }

        private static void YamlUniformFourSpaces()
        {
            YamlFile("yml-four", "bilibili:\r\n    SESSDATA: \"test-only\"\r\n    bili_jct: \"test-only\"\r\n");
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Valid, "整段统一 4 空格是合法 YAML，实际 " + st + "；" + detail);
        }

        /// review-r4 第 2 项：旧实现硬补到 2，4/1 混用修完仍 Repairable
        private static void YamlMixedFourOne()
        {
            string p = YamlFile("yml-4-1", "bilibili:\r\n    SESSDATA: \"test-only\"\r\n bili_jct: \"test-only\"\r\n");
            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Repairable,
                "4/1 混用应判可修复；" + detail);
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);
            string after = File.ReadAllText(p);
            Assert(after.Contains("\r\n    bili_jct:"), "应按同段目标 4 空格补齐，实际内容：" + after.Replace("\r\n", "\\r\\n"));
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Valid,
                "修复后复检必须 Valid（否则会陷入反复修复）：" + detail);
        }

        /// 拒绝修复（闸门返回 AskRepair 但用户说不）时，文件一个字节都不能动
        private static void YamlRefuseKeepsBytes()
        {
            string before = "bilibili:\r\n  SESSDATA: \"test-only\"\r\n bili_jct: \"test-only\"\r\n";
            string p = YamlFile("yml-refuse", before);
            string detail; List<int> lines;
            var gate = MainForm.PreflightGate(out detail, out lines);
            Assert(gate == MainForm.YamlGate.AskRepair, "应询问是否修复，实际 " + gate);
            // 用户拒绝 → 不调用 RepairYamlIndent，直接中止启动
            byte[] now = File.ReadAllBytes(p);
            byte[] orig = Encoding.UTF8.GetBytes(before);
            bool same = now.Length == orig.Length;
            if (same) for (int i = 0; i < now.Length; i++) if (now[i] != orig[i]) { same = false; break; }
            Assert(same, "拒绝修复后原文必须原样");
        }

        /// BOM 与混合换行：修复后只多出补齐的空格，其它字节原样
        private static void YamlBomPreserved()
        {
            Reset(Fixture("yml-bom"));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd); G.CfgSet("DDBotDir", dd);
            string p = Path.Combine(dd, "application.yaml");
            byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF };
            string body = "bilibili:\r\n    SESSDATA: \"test-only\"\r\n bili_jct: \"test-only\"\nweibo:\n  sub: \"keep\"";
            byte[] content = new byte[bom.Length + Encoding.UTF8.GetByteCount(body)];
            Buffer.BlockCopy(bom, 0, content, 0, bom.Length);
            Buffer.BlockCopy(Encoding.UTF8.GetBytes(body), 0, content, bom.Length, content.Length - bom.Length);
            File.WriteAllBytes(p, content);

            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Repairable,
                "应判可修复；" + detail);
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);

            byte[] got = File.ReadAllBytes(p);
            Assert(got.Length == content.Length + 3, "只应多出 3 个空格，实际 " + (got.Length - content.Length));
            Assert(got[0] == 0xEF && got[1] == 0xBB && got[2] == 0xBF, "BOM 必须保留");
            Assert(Encoding.UTF8.GetString(got).Contains("\n  sub: \"keep\""), "无关段必须原样（含 LF 行尾）");
        }

        /// 按行写 yaml（用 WriteAllLines，避免在源码里写转义序列被工具链改坏）
        private static void YamlFileLines(string name, string[] lines)
        {
            Reset(Fixture(name));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd);
            G.CfgSet("DDBotDir", dd);
            File.WriteAllLines(Path.Combine(dd, "application.yaml"), lines, new UTF8Encoding(false));
        }

        /// 真实用户文件第 149 行：`  sub:   # 说明（mode: login 时可选）。`
        /// 值是空的，注释里的冒号不是 YAML 语义——旧实现把整段当值判成歧义，直接卡死扫码重启。
        private static void YamlCommentOnlyValueValid()
        {
            YamlFileLines("yml-comment-value", new string[] {
                "weibo:",
                "  interval: 30s",
                "  sub:   # 微博号或对方账号的 Cookie 夹入此段（mode: login 时可选）。",
                "  qrlogin: true"
            });
            string detail; List<int> lines;
            BotConfig.YamlState st = BotConfig.PreflightYaml(out detail, out lines);
            Assert(st == BotConfig.YamlState.Valid, "值只有注释时应判合法，实际 " + st + "；" + detail);
        }

        /// YAML 里 key: a:b 是合法纯量；只有 key: a: b / key: a: 才会变成映射
        private static void YamlPlainScalarColonValid()
        {
            YamlFileLines("yml-plain-colon", new string[] {
                "weibo:", "  sub: 123456:abc", "  qrlogin: true"
            });
            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Valid,
                "a:b 纯量不应判歧义；" + detail);

            YamlFileLines("yml-mapping-colon", new string[] {
                "weibo:", "  sub: a: b"
            });
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Ambiguous,
                "a: b 会解析成映射，必须判歧义；" + detail);
        }
    }
}
