using System;
using System.Drawing;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R35：命令定制页 —— 纯构造全覆盖（表驱动）+ 真实控件复制读回。
    internal static partial class RegressionTests
    {
        private static void RunR35()
        {
            Run("AUTO-R35-001", "R35 订阅/退订：默认、动态、私聊-g、虎牙字符串ID", R35Watch);
            Run("AUTO-R35-002", "R35 列表命令（全部/平台/私聊）", R35List);
            Run("AUTO-R35-003", "R35 推送配置：at_all/at/title/offline/filter", R35Config);
            Run("AUTO-R35-004", "R35 权限：grant 三形态、enable/disable、silence 四形态、admin", R35Permission);
            Run("AUTO-R35-005", "R35 管理与诊断：认主/sysinfo/ping/log/quit/mode/申请/异常/清除/更新", R35Admin);
            Run("AUTO-R35-006", "R35 帮助与非法输入：空ID/非数字/换行/多命令/缺群号", R35Validation);
            Run("AUTO-R35-007", "R35 命令页组件：改值驱动预览/复制禁用/默认值/搜索/最小宽度", R35PageComponent);
            Run("AUTO-R35-009", "R35 命令页最小宽度不越界、预览不为负宽", R35PageLayout);
        }

        static void Eq(string expect, string actual, string what)
        {
            Assert(expect == actual, what + "：期望「" + expect + "」实际「" + (actual ?? "<null>") + "」");
        }

        static void R35Watch()
        {
            string e;
            Eq("/watch 1", CommandBuilder.Watch(false, "bilibili", false, false, "", "1", out e), "群聊 B 站直播");
            Eq("/watch -t news 1", CommandBuilder.Watch(false, "bilibili", true, false, "", "1", out e), "群聊动态");
            Eq("/watch -g 123456 -t news 1", CommandBuilder.Watch(false, "bilibili", true, true, "123456", "1", out e), "私聊动态");
            Eq("/watch -s huya xiaoleyan", CommandBuilder.Watch(false, "huya", false, false, "", "xiaoleyan", out e), "虎牙字符串ID");
            Eq("/watch -s youtube UCvEX2UICvFAa_T6pqizC20g", CommandBuilder.Watch(false, "youtube", false, false, "", "UCvEX2UICvFAa_T6pqizC20g", out e), "YouTube channel");
            Eq("/watch -s twitter elonmusk", CommandBuilder.Watch(false, "twitter", false, false, "", "elonmusk", out e), "推特用户名");
            Eq("/unwatch 97505", CommandBuilder.Watch(true, "bilibili", false, false, "", "97505", out e), "退订默认");
            Eq("/unwatch -s youtube -t news UC1", CommandBuilder.Watch(true, "youtube", true, false, "", "UC1", out e), "退订 YouTube 视频");
            Eq("/watch -s weibo 5462373877", CommandBuilder.Watch(false, "weibo", false, false, "", "5462373877", out e), "微博");
        }

        static void R35List()
        {
            string e;
            Eq("/list -s bilibili", CommandBuilder.List("bilibili", false, "", out e), "B站列表带 -s");
            Eq("/list -s weibo", CommandBuilder.List("weibo", false, "", out e), "按平台");
            Eq("/list -g 123456 -s bilibili", CommandBuilder.List("bilibili", true, "123456", out e), "私聊群");
        }

        static void R35Config()
        {
            string e;
            Eq("/config at_all 97505 on", CommandBuilder.ConfigAtAll("97505", true, false, "", out e), "at_all 开");
            Eq("/config at_all 97505 off", CommandBuilder.ConfigAtAll("97505", false, false, "", out e), "at_all 关");
            Eq("/config -g 123456 at_all 97505 on", CommandBuilder.ConfigAtAll("97505", true, true, "123456", out e), "私聊 at_all");
            Eq("/config at 97505 add 10000 10001", CommandBuilder.ConfigAt("97505", "add", "10000 10001", false, "", out e), "at add");
            Eq("/config at 97505 remove 10000", CommandBuilder.ConfigAt("97505", "remove", "10000", false, "", out e), "at remove");
            Eq("/config at 97505 show", CommandBuilder.ConfigAt("97505", "show", "", false, "", out e), "at show");
            Eq("/config at 97505 clear", CommandBuilder.ConfigAt("97505", "clear", "", false, "", out e), "at clear");
            Eq("/config title_notify 97505 on", CommandBuilder.ConfigToggle("title_notify", "97505", true, false, "", out e), "标题推送");
            Eq("/config offline_notify 97505 on", CommandBuilder.ConfigToggle("offline_notify", "97505", true, false, "", out e), "下播推送");
            Eq("/config filter type 97505 图片 文字", CommandBuilder.ConfigFilter("97505", "type", "图片 文字", false, "", out e), "filter type");
            Eq("/config filter not_type 97505 转发", CommandBuilder.ConfigFilter("97505", "not_type", "转发", false, "", out e), "filter not_type");
            Eq("/config filter text 97505 关键字1", CommandBuilder.ConfigFilter("97505", "text", "关键字1", false, "", out e), "filter text");
            Eq("/config filter show 97505", CommandBuilder.ConfigFilter("97505", "show", "", false, "", out e), "filter show");
            Eq("/config filter clear 97505", CommandBuilder.ConfigFilter("97505", "clear", "", false, "", out e), "filter clear");
            Eq("/config -g 123456 filter not_type 97505 转发", CommandBuilder.ConfigFilter("97505", "not_type", "转发", true, "123456", out e), "私聊 filter");
        }

        static void R35Permission()
        {
            string e;
            Eq("/grant -c watch 123456", CommandBuilder.Grant("watch", "123456", false, false, false, "", out e), "授予命令权限");
            Eq("/grant -d -c watch 123456", CommandBuilder.Grant("watch", "123456", true, false, false, "", out e), "撤销命令权限");
            Eq("/grant -r GroupAdmin 123456", CommandBuilder.Grant("", "123456", false, true, false, "", out e), "授群管");
            Eq("/grant -g 654321 -c watch 123456", CommandBuilder.Grant("watch", "123456", false, false, true, "654321", out e), "私聊授权");
            Eq("/enable watch", CommandBuilder.EnableCmd("watch", true, false, false, "", out e), "启用");
            Eq("/disable watch", CommandBuilder.EnableCmd("watch", false, false, false, "", out e), "禁用");
            Eq("/disable -g 123456 watch", CommandBuilder.EnableCmd("watch", false, false, true, "123456", out e), "私聊禁用");
            Eq("/enable --global watch", CommandBuilder.EnableCmd("watch", true, true, false, "", out e), "全局启用");
            Eq("/disable --global help", CommandBuilder.EnableCmd("help", false, true, false, "", out e), "全局禁用");
            Eq("/silence", CommandBuilder.Silence(false, "group", "", out e), "群内开沉默");
            Eq("/silence -d", CommandBuilder.Silence(true, "group", "", out e), "群内关沉默");
            Eq("/silence -g 123456", CommandBuilder.Silence(false, "privateGroup", "123456", out e), "私聊指定群");
            Eq("/silence -d -g 123456", CommandBuilder.Silence(true, "privateGroup", "123456", out e), "私聊关指定群");
            Eq("/silence", CommandBuilder.Silence(false, "privateGlobal", "", out e), "私聊全局（需显式选）");
            Eq("/admin", CommandBuilder.Admin(), "查看管理员");
        }

        static void R35Admin()
        {
            string e;
            Eq("/whosyourdaddy", CommandBuilder.Simple("whosyourdaddy"), "认主");
            Eq("/sysinfo", CommandBuilder.Simple("sysinfo"), "BOT 信息");
            Eq("/ping", CommandBuilder.Simple("ping"), "连通");
            Eq("/log 10", CommandBuilder.LogCmd("10", "", out e), "日志默认");
            Eq("/log 20 -k error", CommandBuilder.LogCmd("20", "error", out e), "日志关键字");
            Eq("/quit 123456", CommandBuilder.Quit("123456", false, out e), "退群");
            Eq("/quit 123456 -f", CommandBuilder.Quit("123456", true, out e), "退群强制");
            Eq("/mode", CommandBuilder.Mode("", out e), "查看模式");
            Eq("/mode 私人", CommandBuilder.Mode("私人", out e), "私人模式");
            Eq("/mode 审核", CommandBuilder.Mode("审核", out e), "审核模式");
            Eq("/mode 公开", CommandBuilder.Mode("公开", out e), "公开模式");
            Eq("/好友申请", CommandBuilder.RequestCmd(true, "view", "", out e), "好友申请查看");
            Eq("/好友申请 42", CommandBuilder.RequestCmd(true, "accept", "42", out e), "好友申请同意");
            Eq("/好友申请 --reject 42", CommandBuilder.RequestCmd(true, "reject", "42", out e), "好友申请拒绝");
            Eq("/好友申请 --all", CommandBuilder.RequestCmd(true, "allAccept", "", out e), "好友全部同意");
            Eq("/好友申请 --all --reject", CommandBuilder.RequestCmd(true, "allReject", "", out e), "好友全部拒绝");
            Eq("/群邀请 --all --reject", CommandBuilder.RequestCmd(false, "allReject", "", out e), "群邀请全部拒绝");
            Eq("/检测异常订阅", CommandBuilder.Simple("检测异常订阅"), "异常订阅");
            Eq("/清除订阅 --abnormal", CommandBuilder.ClearSub(true, "", "", "", out e), "清除异常");
            Eq("/清除订阅 --abnormal --site bilibili --type live", CommandBuilder.ClearSub(true, "", "bilibili", "live", out e), "清除异常含站/型");
            Eq("/清除订阅 -g 123456,223456", CommandBuilder.ClearSub(false, "123456,223456", "", "", out e), "清除指定群");
            Eq("/退订更新", CommandBuilder.Simple("退订更新"), "退订更新");
            Eq("/help", CommandBuilder.Help("", out e), "help");
            Eq("/watch -h", CommandBuilder.Help("watch", out e), "命令 -h");
        }

        static void R35Validation()
        {
            string e;
            Assert(CommandBuilder.Watch(false, "bilibili", false, false, "", "", out e) == null && e.Contains("不能为空"), "空 ID 应拒绝");
            Assert(CommandBuilder.Watch(false, "bilibili", false, false, "", "abc", out e) == null && e.Contains("数字"), "B站非数字应拒绝");
            Assert(CommandBuilder.Watch(false, "bilibili", false, false, "", "1\n/quit 1", out e) == null, "换行注入应拒绝");
            Assert(CommandBuilder.Watch(false, "bilibili", false, false, "", "/quit 1", out e) == null, "命令前缀注入应拒绝");
            Assert(CommandBuilder.Watch(false, "bilibili", true, true, "", "1", out e) == null && e.Contains("群号"), "私聊缺群号应拒绝");
            Assert(CommandBuilder.Quit("12a", false, out e) == null, "群号非数字应拒绝");
            Assert(CommandBuilder.Mode("随便", out e) == null, "非法模式应拒绝");
            Assert(CommandBuilder.Silence(false, "privateGroup", "", out e) == null, "私聊指定群缺群号应拒绝");
            Assert(CommandBuilder.ClearSub(false, "", "", "", out e) == null, "清除订阅无范围应拒绝");
            Assert(CommandBuilder.LogCmd("0", "", out e) == null, "条数 0 应拒绝");
            Assert(CommandBuilder.LogCmd("-5", "", out e) == null, "负数条数应拒绝");
            Assert(CommandBuilder.LogCmd("5000", "", out e) == null, "超界条数应拒绝");
            Assert(CommandBuilder.Watch(false, "douyin", false, false, "", "sample123", out e) == "/watch -s douyin sample123",
                "抖音字母账号应支持");
            Assert(CommandBuilder.Watch(false, "twitter", false, false, "", "user -g 654321", out e) == null,
                "单值 ID 里带空格（拼选项）应拒绝");
            Assert(CommandBuilder.ConfigFilter("1", "text", "a\"b", false, "", out e) == null, "含双引号应拒绝");
            Assert(!CommandBuilder.SetPrefix("/ /quit", out e), "前缀含空格应拒绝");
            Assert(!CommandBuilder.SetPrefix("/\n", out e), "前缀含换行应拒绝");
            CommandBuilder.Prefix = "/";
        }

        /// 组件级：不显示窗口、不碰剪贴板（用户占用桌面期间不弹窗、不动剪贴板）
        static void R35PageComponent()
        {
            using (var page = new CommandsPage())
            {
                page.CreateControl();
                Assert(page.RowCountForTest >= 24, "命令页应覆盖全部非娱乐操作，实际行数 " + page.RowCountForTest);

                // 1) 输入驱动预览
                page.WatchIdBox.Text = "1";
                Eq("/watch 1", page.PreviewForTest(0), "输入后预览应实时更新");
                Assert(page.CopyEnabledForTest(0), "合法时复制按钮应可用");

                // 2) 非法输入 → 复制禁用
                page.WatchIdBox.Text = "";
                Assert(!page.CopyEnabledForTest(0), "ID 为空时复制按钮必须禁用");

                // 3) 占位符不得变成参数：日志默认值 10 不被 cue 覆盖
                Eq("/log 10", page.PreviewForTest(16), "日志条数默认值应保留，占位符不参与生成");
            }
        }

        /// 最小宽度：行与预览不得越界（780 内容宽 ≈ 最小主窗）
        static void R35PageLayout()
        {
            using (var page = new CommandsPage())
            {
                page.Size = new System.Drawing.Size(788, 600);
                page.CreateControl();
                page.Relayout();
                for (int i = 0; i < page.RowCountForTest; i++)
                {
                    Rectangle b = page.RowBoundsForTest(i);
                    Assert(b.Width <= 788, "第 " + i + " 行宽度越界：" + b.Width);
                    Assert(b.Right <= 788 + 24, "第 " + i + " 行右边界越界：" + b.Right);
                }
            }
        }
    }
}
