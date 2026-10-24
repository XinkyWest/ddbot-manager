using System;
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
