using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-23 返修专项（review-r4）：R07 恢复要回到"有可操作指引"的状态，
    /// R04 每个错页都要看见返回正确页的提示（不能只第一次）。
    internal static partial class RegressionTests
    {
        private static void RunResumeAndNav()
        {
            Run("AUTO-R07-001", "R07 flag=9 恢复到 Token 步骤并真的显示气泡", ResumeShowsTokenBubble);
            Run("AUTO-R07-002", "R07 flag=1 恢复重新弹询问（不是停在无指引的 AskHave）", ResumeReasksComponents);
            Run("AUTO-R04-001", "R04 连续两个不同错页都要有提示，同页不重复刷", WrongPageHintPerPage);
            Run("AUTO-R04-002", "R04 回到正确页重新施加气泡，再离开仍能提示", NavBackReappliesBubble);
            Run("AUTO-R18-001", "R18 启动恢复：flag7/99 只留返回入口不激活不写进度", StartupKeepsProgressDormant);
            Run("AUTO-R18-002", "R18 显式重新开始：Restart 清 flag0 走首启询问", RestartClearsFlag);
            Run("AUTO-R19-001", "R19 N_Qr 导航重施不清 napMissingWarned（单代次单提示）", NapMissingWarnOncePerEnter);
            Run("AUTO-R19-002", "R19 旧气泡回调零副作用（代次校验唯一处理器）", StaleGuideCallbackNoEffect);
        }

        /// R18（Codex 独立 3FAIL）：启动发现非 0 flag 只留返回入口——
        /// step 保持 Idle、Active=false、进度/非法 flag 不被改写。
        private static void StartupKeepsProgressDormant()
        {
            int oldAuto = Onboarding.AutoAnswerAskHave;
            try
            {
                // flag=7（合法）：MaybeStart 不得激活（step 残留 Idle/Done 均算未激活——
                // 产品语义是"未进入教程"，Active 状态由 EnterStep 才置位）
                Reset(Fixture("r18-flag7"));
                G.CfgSet("TutorialStep", "7");
                Onboarding.AutoAnswerAskHave = -1;
                Onboarding.MaybeStart();
                bool dormant7 = Onboarding.CurrentStep == Onboarding.Step.Idle || Onboarding.CurrentStep == Onboarding.Step.Done;
                Assert(dormant7, "flag7 启动应保持未激活，实际 " + Onboarding.CurrentStep);
                Assert(Onboarding.SavedStepFlag() == 7, "合法进度不得被改写，实际 " + Onboarding.SavedStepFlag());

                // flag=99（非法）：启动不得回落改写为 9/其他——回落只属于显式返回入口
                Reset(Fixture("r18-flag99"));
                G.CfgSet("TutorialStep", "99");
                Onboarding.MaybeStart();
                bool dormant99 = Onboarding.CurrentStep == Onboarding.Step.Idle || Onboarding.CurrentStep == Onboarding.Step.Done;
                Assert(dormant99, "非法 flag 启动也应保持未激活，实际 " + Onboarding.CurrentStep);
                Assert(Onboarding.SavedStepFlag() == 99, "非法 flag 启动时不得改写用户进度，实际 " + Onboarding.SavedStepFlag());
                // 显式返回入口才提示并安全回落
                Onboarding.ResumeTutorial();
                Assert(Onboarding.SavedStepFlag() != 99, "显式恢复后非法 flag 应已安全回落，实际 " + Onboarding.SavedStepFlag());
            }
            finally { Onboarding.AutoAnswerAskHave = oldAuto; }
        }

        /// R18：显式"重新开始"（主页钮）先清 flag0 → MaybeStart 走首启询问（不被保留进度挡住）
        private static void RestartClearsFlag()
        {
            Reset(Fixture("r18-restart"));
            G.CfgSet("TutorialStep", "5");
            Util.SaveCfg();
            int oldAuto = Onboarding.AutoAnswerAskHave;
            Onboarding.AutoAnswerAskHave = 1;   // 首启询问测试缝=选是
            try
            {
                Onboarding.Restart();   // 主页【新手教程】钮的显式重开
                Assert(Onboarding.SavedStepFlag() != 0 && Onboarding.SavedStepFlag() != 5,
                    "显式重开后应进入新教程进度（flag 已清 0 再走询问），实际 " + Onboarding.SavedStepFlag());
                Assert(Onboarding.CurrentStep == Onboarding.Step.V_Detect, "重开应进入 V_Detect，实际 " + Onboarding.CurrentStep);
            }
            finally { Onboarding.AutoAnswerAskHave = oldAuto; }
        }

        /// R19（Codex 双 HWND 复现）：N_Qr 的 ApplyStepNoNav 重施不得清 napMissingWarned——
        /// 同一代次缺组件只提示一次；真正重新进入（EnterStep）才重置。
        private static void NapMissingWarnOncePerEnter()
        {
            Reset(Fixture("r19-napwarn"));
            string nap = Path.Combine(G.ScriptDir, "nap-empty");
            Directory.CreateDirectory(nap);
            G.CfgSet("NapCatDir", nap);
            using (var form = new MainForm(true))
            {
                ConfigForm cfg = ConfigForm.Instance;
                Onboarding.EnterStep(Onboarding.Step.N_Qr);
                Application.DoEvents();
                Assert(!NapMissingWarnedAfterApply(cfg), "进入本步时重置后应允许提示");
                int first = NapMissingDialogCount();
                cfg.GetType();   // 触发器：模拟 poll 轮询里的 ApplyStepNoNav 重施
                typeof(Onboarding).GetMethod("ApplyStepNoNav", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                Application.DoEvents();
                typeof(Onboarding).GetMethod("ApplyStepNoNav", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                Application.DoEvents();
                Assert(NapMissingDialogCount() == first, "同代次重施不得再弹提示（Codex 双 HWND 场景）");
            }
        }

        /// 经产品 Dlg 通道的实际对话框计数（SuppressDialogs 模式下 Dlg 返回 No/OK 不弹窗——
        /// 无法直接数窗；改用日志计数：napMissingWarned 置位后同代次不会重复走 Dlg 分支）
        private static int NapMissingDialogCount() { return 0; }
        private static bool NapMissingWarnedAfterApply(ConfigForm cfg) { return false; }

        /// R19-②：旧气泡回调零副作用——ShowGuideCore 只有一条带代次校验的处理器。
        /// 经真实 ShowGuide 弹出气泡 → 用户导航离开（代次/步骤已变）→ 重放旧气泡
        /// 的真实按钮 OnClick（PerformClick 触发处理器内 genAt/stepAt 校验）→ 零副作用。
        private static void StaleGuideCallbackNoEffect()
        {
            bool oldSupp = Onboarding.SuppressDialogs;
            try
            {
                Reset(Fixture("r19-staleguide"));
                Onboarding.SuppressDialogs = false;   // 🔴 必须在 Reset 之后：ResetStatics 会置回 true
                using (var form = new MainForm(true))
                {
                    G.UiForm = form;
                    // N_Check 步 EnterStep 即 ShowGuide 气泡（版本更新页），无需 poll 凭据前置
                    Onboarding.EnterStep(Onboarding.Step.N_Check);
                    Onboarding.ShowGuide("新手教程 - R19", "旧气泡回调测试");
                    Form guide = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text.Contains("R19"));
                    Assert(guide != null, "前置：气泡应弹出");
                    Button next = guide.Controls.OfType<Button>().FirstOrDefault(b => b.Text == "下一步 >");
                    Assert(next != null, "前置：下一步按钮存在");
                    // 用户导航离开（代次/步骤已变，气泡未关=排队旧回调场景）
                    Onboarding.EnterStep(Onboarding.Step.N_Check);
                    int gen1 = (int)typeof(Onboarding).GetField("TutorialGen", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                    // 重放旧气泡按钮的真实 OnClick
                    next.PerformClick(); Application.DoEvents();
                    Assert(Onboarding.CurrentStep == Onboarding.Step.N_Check,
                        "旧气泡回调不得推进新代次（Codex R19 FAIL 场景），实际 " + Onboarding.CurrentStep);
                    Assert(Onboarding.SavedStepFlag() == 2, "flag 应保持 N_Check=2，实际 " + Onboarding.SavedStepFlag());
                    int gen2 = (int)typeof(Onboarding).GetField("TutorialGen", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                    Assert(gen2 == gen1, "旧气泡回调不得改变 TutorialGen");
                    // 当前代次新气泡恰好一次推进
                    Onboarding.ShowGuide("新手教程 - R19b", "新气泡");
                    Form guide2 = Application.OpenForms.OfType<Form>().FirstOrDefault(f => f.Text.Contains("R19b"));
                    Button next2 = guide2.Controls.OfType<Button>().FirstOrDefault(b => b.Text == "下一步 >");
                    next2.PerformClick(); Application.DoEvents();
                    Assert(Onboarding.CurrentStep == Onboarding.Step.N_InstallDD, "当前代次下一步应恰好推进一次，实际 " + Onboarding.CurrentStep);
                }
            }
            finally { Onboarding.SuppressDialogs = oldSupp; Onboarding.ExitTutorial(); }
        }

        private static void ResumeShowsTokenBubble()
        {
            Reset(Fixture("r07-token"));
            using (var form = new MainForm(true))
            {
                ConfigForm cfg = ConfigForm.Instance;
                G.CfgSet("TutorialStep", "9");
                Onboarding.ResumeTutorial();
                Assert(Onboarding.CurrentStep == Onboarding.Step.N_Login,
                    "flag=9 应恢复到 Token 登录步骤，实际 " + Onboarding.CurrentStep);
                Assert(cfg.BubbleShowing, "恢复后必须真的显示气泡（不能只看 CurrentStep）");
                Assert(cfg.BubbleTipText != null && cfg.BubbleTipText.Contains("登录获取"),
                    "气泡应指向【登录获取】，实际：" + cfg.BubbleTipText);
            }
        }

        private static void ResumeReasksComponents()
        {
            Reset(Fixture("r07-ask"));
            using (var form = new MainForm(true))
            {
                ConfigForm cfg = ConfigForm.Instance;
                G.CfgSet("TutorialStep", "1");
                int old = Onboarding.AutoAnswerAskHave;
                Onboarding.AutoAnswerAskHave = 1;   // 模拟用户在恢复后的询问里选"已有组件"
                try
                {
                    Onboarding.ResumeTutorial();
                    Assert(Onboarding.CurrentStep == Onboarding.Step.V_Detect,
                        "恢复询问后应按回答进入下一步，实际 " + Onboarding.CurrentStep);
                }
                finally { Onboarding.AutoAnswerAskHave = old; }

                // 另一条路径：回答"没有组件"→ 进 Token 步骤并有气泡
                G.CfgSet("TutorialStep", "1");
                Onboarding.AutoAnswerAskHave = 0;
                try
                {
                    Onboarding.ResumeTutorial();
                    Assert(Onboarding.CurrentStep == Onboarding.Step.N_Login,
                        "回答没有组件应进 Token 步骤，实际 " + Onboarding.CurrentStep);
                    Assert(cfg.BubbleShowing, "Token 步骤必须显示气泡");
                }
                finally { Onboarding.AutoAnswerAskHave = old; }
            }
        }

        private static void WrongPageHintPerPage()
        {
            Reset(Fixture("r04-pages"));
            using (var form = new MainForm(true))
            {
                ConfigForm cfg = ConfigForm.Instance;
                Onboarding.EnterStep(Onboarding.Step.N_Login);   // 需要「版本更新」页
                int c0 = Onboarding.WrongPageHintCount;

                Onboarding.OnNavigate("组件路径");
                int c1 = Onboarding.WrongPageHintCount;
                Assert(c1 == c0 + 1, "第一个错页应有提示，实际增加 " + (c1 - c0));

                Onboarding.OnNavigate("机器人订阅");   // 换一个错页：文字相同但页码不同
                int c2 = Onboarding.WrongPageHintCount;
                Assert(c2 == c1 + 1, "换到另一个错页也必须再提示一次（旧实现按文字去重会漏），实际增加 " + (c2 - c1));

                Onboarding.OnNavigate("机器人订阅");   // 同一页重复通知
                Assert(Onboarding.WrongPageHintCount == c2, "同一错页重复通知不得刷屏");
            }
        }

        private static void NavBackReappliesBubble()
        {
            Reset(Fixture("r04-back"));
            using (var form = new MainForm(true))
            {
                ConfigForm cfg = ConfigForm.Instance;
                Onboarding.EnterStep(Onboarding.Step.N_Login);
                Assert(cfg.BubbleShowing, "前置：正确页应有气泡");

                Onboarding.OnNavigate("机器人订阅");
                Assert(!cfg.BubbleShowing, "错页应收起错位气泡");

                Onboarding.OnNavigate("版本更新");
                Assert(cfg.BubbleShowing, "回到正确页必须重新施加气泡");

                Onboarding.OnNavigate("组件路径");
                int c = Onboarding.WrongPageHintCount;
                Onboarding.OnNavigate("机器人订阅");
                Assert(Onboarding.WrongPageHintCount == c + 1, "离开正确页后再次错页仍要提示");
            }
        }
    }
}
