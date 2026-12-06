using System;
using System.IO;
using System.Reflection;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-22/23 返修专项 R09：机器人QQ号回填与码窗/二维码文件完全解耦，
    /// 失败有界退避，旧会话/旧请求回调不得改新会话任何字段。
    /// 走完整 tick → 取号 → 落地链路（NapQqSyncForTest 让回填同步执行），不是只调落地函数。
    internal static partial class RegressionTests
    {
        private static void RunNapCatSession()
        {
            Run("AUTO-SES-001", "R09 无 qrcode.png 且真实 ONLINE 时也会回填（且不重复发起）", SessionTriggersWithoutQr);
            Run("AUTO-SES-002", "R09 首次取号失败不标已填，退避到点后可重试", SessionRetryAfterFailure);
            Run("AUTO-SES-003", "R09 第二次成功后落盘、标已填，重启可读回", SessionPersistAndReload);
            Run("AUTO-SES-004", "R09 保存失败回滚内存值、退避重试、不标已填", SessionSaveFailureRollback);
            Run("AUTO-SES-005", "R09 掉线后旧会话回调被丢弃，不写入配置", SessionStaleCallbackDropped);
            Run("AUTO-SES-006", "R09 旧请求晚到不得清新请求在途标记（下一 tick 不重复发起）", SessionStaleKeepsNewPending);
        }

        private static void WithSync(Action body)
        {
            bool old = MainForm.NapQqSyncForTest;
            MainForm.NapQqSyncForTest = true;
            try { body(); }
            finally { MainForm.NapQqSyncForTest = old; }
        }

        /// 把退避清零，模拟 15s 已过
        private static void ClearRetry(MainForm form)
        {
            typeof(MainForm).GetField("napQqRetryAt", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(form, null);
        }

        /// 沙箱里故意不放 qrcode.png，只有 ONLINE 注入为真。
        /// 旧实现把回填塞在 File.Exists(qr) 分支内，此例必失败。
        private static void SessionTriggersWithoutQr()
        {
            string dir = Fixture("ses-noqr");
            Reset(dir);
            string qr = Path.Combine(dir, "qrcode.png");
            if (File.Exists(qr)) File.Delete(qr);

            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            NapCatApi.QqNumberOverride = (Func<string>)(() => "100012345");
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        Assert(!File.Exists(qr), "前置条件：沙箱不应存在 qrcode.png");
                        Assert(form.TickNapCatSession(), "无码但真实在线时必须触发回填");
                        Assert(form.NapQqFilled, "同步链路应已回填成功");
                        Assert(!form.NapQqPending, "落地后应清空在途标记");
                        Assert(G.CfgGet("NapCatQQ") == "100012345", "应写入机器人QQ号");
                        Assert(!form.TickNapCatSession(), "本在线周期已回填，不得重复取号");
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
        }

        private static void SessionRetryAfterFailure()
        {
            Reset(Fixture("ses-retry"));
            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            NapCatApi.QqNumberOverride = (Func<string>)(() => null);   // 接口临时失败
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        Assert(form.TickNapCatSession(), "在线且未填过，应发起回填");
                        Assert(!form.NapQqFilled, "取号失败不得标记已填（否则本在线周期永不重试）");
                        Assert(form.NapQqRetryAt != null, "失败后应设置退避时间点");
                        Assert(!form.NapQqPending, "失败落地后应清空在途标记");
                        Assert(!form.TickNapCatSession(), "退避未到点前不得再次发起");
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
        }

        private static void SessionPersistAndReload()
        {
            string dir = Fixture("ses-persist");
            Reset(dir);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            bool first = true;
            NapCatApi.QqNumberOverride = (Func<string>)(() =>
            {
                if (first) { first = false; return null; }   // 第一次失败
                return "100012345";                          // 第二次成功
            });
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        form.TickNapCatSession();                 // 第一次：失败
                        Assert(!form.NapQqFilled, "第一次失败不得标已填");
                        ClearRetry(form);
                        Assert(form.TickNapCatSession(), "退避到点应允许重试");
                        Assert(form.NapQqFilled, "第二次成功后应标已填");
                        Assert(form.NapQqRetryAt == null, "成功后应清掉退避");
                        Assert(G.CfgGet("NapCatQQ") == "100012345", "内存配置应写入新号");
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
            // 模拟重启：重新从 ini 载入
            G.Cfg.Clear(); Util.Init();
            Assert(Util.ReadIni(), "重启时应能读回 ini");
            Assert(G.CfgGet("NapCatQQ") == "100012345", "重启后应从 ini 读回机器人QQ号，实际 " + G.CfgGet("NapCatQQ"));
        }

        private static void SessionSaveFailureRollback()
        {
            string dir = Fixture("ses-savefail");
            Reset(dir);
            string ini = G.IniPath;
            G.CfgSet("NapCatQQ", "100000001");
            Assert(Util.SaveCfg(), "前置：初始值应能落盘");

            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            NapCatApi.QqNumberOverride = (Func<string>)(() => "100000002");
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        File.SetAttributes(ini, FileAttributes.ReadOnly);
                        try
                        {
                            form.TickNapCatSession();
                            Assert(G.CfgGet("NapCatQQ") == "100000001", "落盘失败必须回滚内存值，实际 " + G.CfgGet("NapCatQQ"));
                            Assert(!form.NapQqFilled, "落盘失败不得标记已填");
                            Assert(form.NapQqRetryAt != null, "落盘失败应退避后重试");
                        }
                        finally { File.SetAttributes(ini, FileAttributes.Normal); }
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
        }

        private static void SessionStaleCallbackDropped()
        {
            Reset(Fixture("ses-stale"));
            G.CfgSet("NapCatQQ", "100000001");
            Util.SaveCfg();

            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            bool online = true;
            int oldGen = 0, oldReq = 0;
            NapCatApi.OnlineOverride = (Func<bool>)(() => online);
            NapCatApi.QqNumberOverride = (Func<string>)(() => null);
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        form.TickNapCatSession();          // 会话 A（取号失败，但记下身份）
                        oldGen = form.NapQqGen; oldReq = form.NapQqReqIdSnapshot;
                        online = false;
                        form.TickNapCatSession();          // 掉线：代次自增，作废在途
                        Assert(form.NapQqGen != oldGen, "掉线后会话代次必须变化");

                        form.ApplyNapCatQq(oldGen, oldReq, "100000003");   // 旧回调晚到
                        Assert(G.CfgGet("NapCatQQ") == "100000001", "旧会话结果不得写入配置，实际 " + G.CfgGet("NapCatQQ"));
                        Assert(!form.NapQqFilled, "旧回调不得标记已填");
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
        }

        /// review-r4 00:15：旧请求晚到把新请求的 pending 清掉 → 下一 tick 又发一次并发取号。
        /// 这里让旧回调在新请求仍在途时插进来（由取号回调内部触发），断言 pending 不被清。
        private static void SessionStaleKeepsNewPending()
        {
            Reset(Fixture("ses-stale-pending"));
            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;

            int staleGen = 0, staleReq = 0;
            bool sawStale = false;
            var form = new MainForm(true);
            try
            {
                WithSync(delegate
                {
                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    NapCatApi.QqNumberOverride = (Func<string>)(() => null);
                    form.TickNapCatSession();                        // 请求 A：失败，记下身份
                    staleGen = form.NapQqGen; staleReq = form.NapQqReqIdSnapshot;

                    // 掉线再上线：新会话 + 新请求 B
                    NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                    form.TickNapCatSession();
                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    ClearRetry(form);

                    NapCatApi.QqNumberOverride = (Func<string>)(delegate
                    {
                        sawStale = true;
                        form.ApplyNapCatQq(staleGen, staleReq, "100000009");   // A 的晚到回调
                        Assert(form.NapQqPending, "旧请求回调不得清掉新请求的在途标记");
                        Assert(form.NapQqPendingReq != 0, "在途请求身份不得被旧回调重置");
                        return "100000010";
                    });

                    Assert(form.TickNapCatSession(), "新会话应发起取号");
                    Assert(sawStale, "用例应真的插入过旧回调");
                    Assert(form.NapQqFilled, "新请求成功后应标已填");
                    Assert(G.CfgGet("NapCatQQ") == "100000010", "只允许新请求的值落盘，实际 " + G.CfgGet("NapCatQQ"));
                    Assert(!form.TickNapCatSession(), "已回填，下一 tick 不得再发起");
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
                form.Dispose();
            }
        }
    }
}
