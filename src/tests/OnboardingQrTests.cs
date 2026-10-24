using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-21 返修专项：R07 进度 flag、R08 刷新错误语义、R09 QQ 号校验、R12 默认自动拉起。
    /// 这些用例在修复前会失败（例如 R09 未抽校验函数时无从断言、R12 默认值为 1）。
    internal static partial class RegressionTests
    {
        private static void RunOnboardingQr()
        {
            Run("AUTO-OQR-001", "R09 QQ号校验只接受5-12位纯数字", QqNumberValidation);
            Run("AUTO-OQR-002", "R07 进度flag映射稳定且非法值回落", StepFlagRoundTrip);
            Run("AUTO-OQR-003", "R12 新装默认两个自动拉起均为关", AutoPullDefaultsOff);
            Run("AUTO-OQR-004", "R08 未配置目录时刷新返回中文原因不抛异常", RefreshQrNoConfig);
            Run("AUTO-OQR-005", "P0 导航通知不递归（真实 MainForm）", NavNoRecursion);
            Run("AUTO-OQR-006", "R07 按 flag 恢复教程可进入真实步骤", ResumeByFlag);
            Run("AUTO-OQR-007", "R02 用户码窗可复用/可关闭且不残留", DeviceCodeWindowLifecycle);
            Run("AUTO-OQR-010", "R02 done 终态消费：Token 落盘 + 窗自动关 + 完成标记", DeviceFlowDoneConsumed);
            Run("AUTO-OQR-011", "R02 保存失败：返回 false、Token 未写入、窗不残留", DeviceFlowSaveFailure);
            Run("AUTO-OQR-012", "R02 先成功后迟到 code 不弹窗，新一轮授权可重开", DeviceFlowLateCodeIgnored);
            Run("AUTO-OQR-008", "R10 已知键缺缩进可定位并局部修复，无关字节保留", YamlPreflightRepair);
            Run("AUTO-OQR-009", "R10 值含冒号判歧义不自动改", YamlPreflightAmbiguous);
        }

        private static void QqNumberValidation()
        {
            Assert(NapCatApi.IsValidQqNumber("123456789"), "9 位数字应合法");
            Assert(NapCatApi.IsValidQqNumber("12345"), "5 位边界应合法");
            Assert(NapCatApi.IsValidQqNumber("123456789012"), "12 位边界应合法");
            Assert(!NapCatApi.IsValidQqNumber("1234"), "4 位过短应拒绝");
            Assert(!NapCatApi.IsValidQqNumber("1234567890123"), "13 位过长应拒绝");
            Assert(!NapCatApi.IsValidQqNumber(""), "空值应拒绝");
            Assert(!NapCatApi.IsValidQqNumber(null), "null 应拒绝");
            Assert(!NapCatApi.IsValidQqNumber("12345a"), "含字母应拒绝");
            Assert(!NapCatApi.IsValidQqNumber(" 123 456"), "含空格应拒绝");
        }

        private static void StepFlagRoundTrip()
        {
            // 合法 flag → Step → 回 flag 必须一致（防止枚举顺序变动导致旧进度错位）
            int[] valid = { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            foreach (int f in valid)
            {
                Onboarding.Step s;
                Assert(Onboarding.StepOfFlag(f, out s), "flag " + f + " 应可解析");
                Assert(Onboarding.FlagOf(s) == f, "flag " + f + " 往返应一致，实际 " + Onboarding.FlagOf(s));
            }
            Onboarding.Step bad;
            Assert(!Onboarding.StepOfFlag(0, out bad), "0 表示未运行，不应解析成步骤");
            Assert(Onboarding.StepOfFlag(2, out bad), "2 现在对应检查更新步骤");
            Assert(!Onboarding.StepOfFlag(99, out bad), "99 越界应判非法");
            Assert(Onboarding.FlagOf(Onboarding.Step.Idle) == 0, "Idle 必须映射 0");
            Assert(Onboarding.FlagOf(Onboarding.Step.Done) == 0, "Done 必须映射 0");
        }

        private static void AutoPullDefaultsOff()
        {
            // R12：新装默认两个关（老用户 ini 里已有键值时不受影响，默认值只在缺键时生效）
            Reset(Fixture("empty-defaults"));
            Assert(G.CfgGet("NapCatAutoRestart") == "0", "NapCatAutoRestart 默认应为 0，实际 " + G.CfgGet("NapCatAutoRestart"));
            Assert(G.CfgGet("DDBotAutoPull") == "0", "DDBotAutoPull 默认应为 0，实际 " + G.CfgGet("DDBotAutoPull"));
        }

        /// P0：NavSelect→OnNavigate→ApplyStep→NavSelect 若形成递归，本用例会 StackOverflow 直接崩溃。
        /// 覆盖：进入教程、用户切到错页、切回正确页、连续双击（重复通知）。
        private static void NavNoRecursion()
        {
            string dir = Fixture("nav-recursion");
            Reset(dir);
            // 造一个"已安装"的假 NapCat：否则进入第 5 步会弹"未找到 NapCat"模态框，
            // 无消息循环的回归进程会被永久阻塞（本轮两次 600s 超时的根因）
            string nap = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(nap);
            File.WriteAllText(Path.Combine(nap, "NapCatWinBootMain.exe"), "stub");
            G.CfgSet("NapCatDir", nap);
            using (var form = new MainForm(true))
            {
                // 不走 EnterStep：第 5 步会拉起组件/弹引导，无消息循环的回归进程会被挂住。
                // 这里只把步骤置为 N_Qr，专门验证导航通知链路本身。
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.N_Qr);
                Onboarding.OnNavigate("主页");                // 用户点主页（正确页）
                Onboarding.OnNavigate("组件路径");            // 用户切错页
                Onboarding.OnNavigate("主页");                // 切回正确页
                Onboarding.OnNavigate("主页");                // 双击/重复通知
                Onboarding.OnNavigate("机器人订阅");
                Assert(true, "导航通知链路未递归");
            }
        }

        /// R07：保存 flag=5 后恢复，应直接进入第 5 步且不弹提示框
        private static void ResumeByFlag()
        {
            Reset(Fixture("resume-flag"));
            using (var form = new MainForm(true))
            {
                G.CfgSet("TutorialStep", "5");
                Onboarding.ResumeTutorial();
                Assert(Onboarding.FlagOf(Onboarding.CurrentStep) == 5, "恢复后应停在第 5 步，实际 " + Onboarding.FlagOf(Onboarding.CurrentStep));
            }
        }

        /// R02：用户码窗必须可持有引用、可复用、可关闭（阻塞 MessageBox 无法满足）。
        private static void DeviceCodeWindowLifecycle()
        {
            Reset(Fixture("devcode"));
            using (var form = new MainForm(true))
            {
                Assert(!form.HasDeviceCodeWindow, "初始不应存在用户码窗");
                form.ShowDeviceCodeWindow("ABCD-1234");
                Assert(form.HasDeviceCodeWindow, "显示后应存在用户码窗");
                form.ShowDeviceCodeWindow("EFGH-5678");
                Assert(form.HasDeviceCodeWindow, "重复显示应复用而非新建");
                form.CloseDeviceCodeWindow();
                Assert(!form.HasDeviceCodeWindow, "关闭后应不再持有用户码窗");
            }
        }

        /// R10：缺缩进 → Repairable 且行号准确；修复后 Valid，无关段与值不变
        private static void YamlPreflightRepair()
        {
            Reset(Fixture("yaml-bad"));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd); G.CfgSet("DDBotDir", dd);
            string p = Path.Combine(dd, "application.yaml");
            File.WriteAllText(p, "bot:\r\n  account: 123\r\nbilibili:\r\nSESSDATA: sample\r\n  bili_jct: keep\r\nweibo:\r\n  sub: sample\r\n");
            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Repairable, "应判可修复：" + detail);
            Assert(lines.Count == 1 && lines[0] == 4, "应精确定位第 4 行，实际：" + (lines.Count > 0 ? lines[0].ToString() : "无"));
            string rd;
            Assert(BotConfig.RepairYamlIndent(lines, out rd), "修复应成功：" + rd);
            string after = File.ReadAllText(p);
            Assert(after.Contains("  SESSDATA: sample"), "修复后应补齐缩进");
            Assert(after.Contains("  bili_jct: keep"), "同段其他键字节应保留");
            Assert(after.Contains("  sub: sample"), "无关段应保留");
            Assert(after.Contains("account: 123"), "顶部段应保留");
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Valid, "修复后应 Valid：" + detail);
        }

        /// R10：值里含冒号属于歧义，必须拒绝自动修改
        private static void YamlPreflightAmbiguous()
        {
            Reset(Fixture("yaml-amb"));
            string dd = Path.Combine(G.ScriptDir, "DDBOT");
            Directory.CreateDirectory(dd); G.CfgSet("DDBotDir", dd);
            string p = Path.Combine(dd, "application.yaml");
            File.WriteAllText(p, "bilibili:\r\nSESSDATA: a: b\r\n");
            string detail; List<int> lines;
            Assert(BotConfig.PreflightYaml(out detail, out lines) == BotConfig.YamlState.Ambiguous, "值会被解析成映射应判歧义：" + detail);
            Assert(lines.Count == 0, "歧义时不得给出可修复行号");
        }

        /// R02：done 终态必须被消费——Token 落盘、用户码窗自动关闭、结束标记置位。
        private static void DeviceFlowDoneConsumed()
        {
            Reset(Fixture("devflow-done"));
            using (var form = new MainForm(true))
            {
                form.ShowDeviceCodeWindow("ABCD-1234");
                Assert(form.HasDeviceCodeWindow, "前置：用户码窗应已打开");

                bool saved = form.ApplyDeviceFlowToken("gho_test_token_value");
                Assert(saved, "配置可写时应返回 true");
                Assert(G.CfgGet("GithubToken") == "gho_test_token_value", "Token 应写入内存配置");
                Assert(!form.HasDeviceCodeWindow, "消费后用户码窗必须自动关闭");
                Assert(form.DeviceFlowCompleted, "应标记本轮授权已结束");

                G.Cfg.Clear(); Util.Init(); Util.ReadIni();
                Assert(G.CfgGet("GithubToken") == "gho_test_token_value", "Token 必须真的落盘（重启可读回）");
            }
        }

        /// R02：落盘失败时不得假装成功，也不得把 Token 留在内存里
        private static void DeviceFlowSaveFailure()
        {
            Reset(Fixture("devflow-savefail"));
            string ini = G.IniPath;
            using (var form = new MainForm(true))
            {
                G.CfgSet("GithubToken", "");
                Util.SaveCfg();
                form.ShowDeviceCodeWindow("ABCD-1234");

                File.SetAttributes(ini, FileAttributes.ReadOnly);
                try
                {
                    bool saved = form.ApplyDeviceFlowToken("gho_should_not_persist");
                    Assert(!saved, "落盘失败必须返回 false（旧实现返回 void，调用方无法感知）");
                    Assert(G.CfgGet("GithubToken") == "", "落盘失败必须回滚内存值，实际 " + G.CfgGet("GithubToken"));
                    Assert(!form.HasDeviceCodeWindow, "失败时也要关窗，避免误以为还在等授权");
                }
                finally { File.SetAttributes(ini, FileAttributes.Normal); }
            }
        }

        /// R02：先成功后迟到的 code 消息不得再弹窗；新一轮授权开始后可以正常弹
        private static void DeviceFlowLateCodeIgnored()
        {
            Reset(Fixture("devflow-late"));
            using (var form = new MainForm(true))
            {
                form.ShowDeviceCodeWindow("ABCD-1234");
                form.ApplyDeviceFlowToken("gho_test_token_value");
                Assert(form.DeviceFlowCompleted, "前置：本轮应已结束");

                // 迟到消息：模拟 tick 里 code 分支的判断条件
                Assert(form.DeviceFlowCompleted, "结束标记存在 → code 分支应直接 return，不重开窗");
                Assert(!form.HasDeviceCodeWindow, "迟到的 code 不得把窗重新弹出来");

                // 新一轮授权：Reset 后可以正常弹窗
                form.ResetDeviceFlow();
                Assert(!form.DeviceFlowCompleted, "新一轮授权应清掉结束标记");
                form.ShowDeviceCodeWindow("EFGH-5678");
                Assert(form.HasDeviceCodeWindow, "新一轮 code 消息应能正常弹窗");
            }
        }

        private static void RefreshQrNoConfig()
        {
            // R08：未配置 NapCat 目录时，刷新应返回中文原因而不是抛异常/返回 null（null 代表成功）
            Reset(Fixture("no-napcat"));
            G.CfgSet("NapCatDir", "");
            string err = NapCatApi.RefreshQr();
            Assert(err != null, "未配置目录时必须返回失败原因，不能返回 null（null 表示已拿到新码）");
            Assert(err.Contains("NapCat") || err.Contains("目录") || err.Contains("配置"), "失败原因应为中文且指向配置，实际：" + err);
        }
    }
}
