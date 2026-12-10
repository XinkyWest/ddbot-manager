// SubsPage.cs — 「机器人订阅」页签：WS 连接配置 + 各平台订阅配置对话框 + 部署教程
// 独立成文件避免 ConfigForm 过长；由 ConfigForm 调用 ShowBotPage()
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DDBOTManager
{
    public static class SubsPage
    {
        // DDBOT 文档给出的默认 WS 地址（正向 ws-server 模式，NapCat 连过来）
        public const string DefaultWsUrl = "ws://127.0.0.1:15630";

        public static void Build(TabPage tp, ConfigForm host)
        {
            Label tip0 = new Label();
            tip0.Location = new Point(10, 6); tip0.Size = new Size(596, 34);
            tip0.Font = new Font("Microsoft Sans Serif", 8);
            tip0.Text = "① 连接 NapCat 与 DDBOT：同机保持默认地址，端口须一致。\r\n② 选择直播平台，按提示登录并在 QQ 中发送订阅指令。";
            tp.Controls.Add(tip0);
            int y = 46;

// ---- 默认值（与 DDBOT 文档一致；「恢复默认配置」按钮与程序首次安装共用同一份）----
            const string DefWsUrl = "ws://127.0.0.1:15630";
            const string DefWsAddr = "127.0.0.1:15630";

            // ================= 四项输入框 =================
            // ① NapCat WS 地址（NapCat 客户端要连的目标）
            Label wsLbl2 = new Label();
            wsLbl2.Location = new Point(10, y); wsLbl2.Size = new Size(145, 22);
            wsLbl2.Text = "① NapCat WS 地址"; wsLbl2.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(wsLbl2);
            TextBox wsBox = new TextBox();
            wsBox.Location = new Point(155, y); wsBox.Size = new Size(240, 22);
            wsBox.Font = new Font("Consolas", 9);
            wsBox.Text = G.CfgGet("NapCatWsUrl");
            if (wsBox.Text.Length == 0) wsBox.Text = DefWsUrl;
            tp.Controls.Add(wsBox);

            Panel dot = new Panel();
            dot.Location = new Point(405, y + 4); dot.Size = new Size(14, 14);
            tp.Controls.Add(dot);
            Label dotLbl = new Label();
            dotLbl.Location = new Point(423, y); dotLbl.Size = new Size(60, 22);
            dotLbl.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(dotLbl);

            // R62：手动「重新登录QQ」——挂在「已配置/未配置」徽标右侧。
            // 语义＝备份并清除本机 QQ 免扫码凭据 → 重启 NapCat（不带 QQ 号）→ 等新码 → 强制弹窗。
            // 与自动巡检分离：手动路径绕过新鲜度门，自动巡检仍走四行判据表（日志前缀可分辨）。
            // 🔴 几何：页内可用宽 ≈606（tip0/gb 都是 10+596）；徽标收到 60 宽后按钮 488..600，
            //    右缘留 6px 余量——曾写 500..618 会顶出页边被裁（R62 自检抓到）。
            Button relogin = new Button();
            relogin.Location = new Point(488, y - 2); relogin.Size = new Size(112, 26);
            relogin.Text = "重新登录QQ"; relogin.Font = new Font("Microsoft Sans Serif", 8.5f);
            tp.Controls.Add(relogin);
            host.ctrls["NapReloginBtn"] = relogin;
            relogin.Click += delegate
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf == null) { MessageBox.Show("管理器尚未就绪，请稍后重试。", "操作未执行"); return; }
                string nd = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(nd) || !Directory.Exists(nd))
                {
                    MessageBox.Show("NapCat 路径未配置或目录不存在。\r\n请先到『设置 - 组件路径』指定 NapCat 目录，再点本按钮。",
                        "无法重新登录");
                    return;
                }
                int qqN = 0;
                try { qqN = Process.GetProcessesByName("QQ").Length; } catch { }
                string msg = "将做三件事：\r\n" +
                    "  1) 备份并清除本机 QQ 免扫码登录凭据（现存 " + QqLoginState.Present() + " 个文件）\r\n" +
                    "  2) 重启 NapCat 并生成新的登录二维码\r\n" +
                    "  3) 弹出二维码窗口引导你扫码\r\n\r\n" +
                    "⚠ 将结束本机全部 QQ 进程（含你正在用的 QQ；当前 " + (qqN > 0 ? qqN + " 个在运行" : "未运行") + "）。\r\n" +
                    "⚠ 将清除本机免扫码登录凭据，需要重新扫码。\r\n\r\n" +
                    "备份会存到 NapCat 目录下的 login-backup-<时间戳>\\，可回退。确定继续？";
                // 默认焦点在「取消」，防回车误触
                DialogResult r = MessageBox.Show(msg, "重新登录机器人QQ",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.OK) { G.Log("[手动重新登录QQ] 用户取消"); return; }
                if (mf.RestartQqLogin("manual")) G.Log("[手动重新登录QQ] 已受理，进度见主界面日志");
            };

            // ② DDBOT WS 地址（DDBOT 服务端监听地址，独立可改）
            y += 27;
            Label addrLbl = new Label();
            addrLbl.Location = new Point(10, y); addrLbl.Size = new Size(145, 22);
            addrLbl.Text = "② DDBOT WS 地址"; addrLbl.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(addrLbl);
            TextBox addrBox = new TextBox();
            addrBox.Location = new Point(155, y); addrBox.Size = new Size(240, 22);
            addrBox.Font = new Font("Consolas", 9);
            addrBox.Text = G.CfgGet("DDBotWsAddr");
            if (addrBox.Text.Length == 0) addrBox.Text = DefWsAddr;
            tp.Controls.Add(addrBox);

            // ③ DDBOT WS 令牌（两边必须一致；留空=不校验）
            y += 27;
            Label tokLbl = new Label();
            tokLbl.Location = new Point(10, y); tokLbl.Size = new Size(145, 22);
            tokLbl.Text = "③ DDBOT WS 令牌"; tokLbl.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(tokLbl);
            TextBox tokBox = new TextBox();
            tokBox.Location = new Point(155, y); tokBox.Size = new Size(240, 22);
            tokBox.Font = new Font("Consolas", 9);
            tokBox.Text = G.CfgGet("DDBotWsToken");
            tp.Controls.Add(tokBox);
            Label tokTip = new Label();
            tokTip.Location = new Point(400, y); tokTip.Size = new Size(100, 22);
            tokTip.Font = new Font("Microsoft Sans Serif", 8);
            tokTip.Text = "留空=不校验";
            tp.Controls.Add(tokTip);

            // ④ NapCat 令牌（NapCat 侧 OneBot 的鉴权令牌，与 ③ 分开：③ 是 DDBOT 侧校验用）
            y += 27;
            Label napTokLbl = new Label();
            napTokLbl.Location = new Point(10, y); napTokLbl.Size = new Size(145, 22);
            napTokLbl.Text = "④ NapCat 令牌"; napTokLbl.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(napTokLbl);
            TextBox napTokBox = new TextBox();
            napTokBox.Location = new Point(155, y); napTokBox.Size = new Size(240, 22);
            napTokBox.Font = new Font("Consolas", 9);
            napTokBox.Text = G.CfgGet("NapCatWsToken");
            tp.Controls.Add(napTokBox);
            Label napTip = new Label();
            napTip.Location = new Point(400, y); napTip.Size = new Size(100, 22);
            napTip.Font = new Font("Microsoft Sans Serif", 8);
            napTip.Text = "NapCat 自身校验";
            tp.Controls.Add(napTip);

            // 状态灯：只回答一个问题——"指向 ① 地址的 DDBOT 连接配了没有"。
            // NapCat 的 websocketClients 是数组，可同时挂 astrobot 等其他 bot 的连接——
            // 那些连接与本管理器无关，不参与判定、不做"地址不同"提示（用户定版：不要金色态）
            Action refresh = delegate
            {
                bool ok = NapCatConfig.IsWsConfigured(wsBox.Text, tokBox.Text.Trim().Length > 0 ? tokBox.Text.Trim() : napTokBox.Text.Trim());
                dot.BackColor = ok ? Color.LimeGreen : Color.Crimson;
                dotLbl.Text = ok ? "已配置" : "未配置";
                dotLbl.ForeColor = ok ? Color.FromArgb(97, 211, 156) : Color.FromArgb(255, 140, 130);
            };

            // ---- 两个按钮：连接到 DDBOT / 恢复默认配置 ----
            y += 30;
            Button applyWs = new Button();
            applyWs.Location = new Point(10, y); applyWs.Size = new Size(244, 28);   // 文字全显（曾 180 宽截断）
            applyWs.Text = "连接到 DDBOT（自动配置 NapCat）"; applyWs.Font = new Font("Microsoft Sans Serif", 8.5f);
            tp.Controls.Add(applyWs);
            host.ctrls["ApplyWsBtn"] = applyWs;
            Button resetWs = new Button();
            resetWs.Location = new Point(264, y); resetWs.Size = new Size(120, 28);
            resetWs.Text = "恢复默认配置"; resetWs.Font = new Font("Microsoft Sans Serif", 8.5f);
            tp.Controls.Add(resetWs);

            applyWs.Click += delegate
            {
                string url = wsBox.Text.Trim();
                if (!url.StartsWith("ws://") && !url.StartsWith("wss://"))
                {
                    // 隔离/探针模式不弹模态（无消息循环会挂死整轮）
                    if (G.SuppressProcessLaunch) { G.Log("连接配置未写入：WS 地址应以 ws:// 开头"); return; }
                    MessageBox.Show("① NapCat WS 地址应以 ws:// 开头，例如 " + DefWsUrl, "地址格式不对");
                    return;
                }
                string addr = addrBox.Text.Trim();
                string tok = tokBox.Text.Trim();
                G.CfgSet("NapCatWsUrl", url);
                G.CfgSet("DDBotWsAddr", addr);
                G.CfgSet("DDBotWsToken", tok);
                G.CfgSet("NapCatWsToken", napTokBox.Text.Trim());
                Util.SaveCfg();
                string msg;
                bool napOk = NapCatConfig.WriteWsClient(url, tok.Length > 0 ? tok : napTokBox.Text.Trim(), out msg);
                // 🔴 双写都校验（计划①）：DDBOT 侧写失败不能假装成功——教程推进/重启询问只看全量结果
                bool ddOk = Util.SetDDBotWsServer(url, addr);
                bool ok = napOk && ddOk;
                RefreshAll();
                try { refresh(); } catch { }
                if (ok)
                {
                    // 教程模式：跳过询问，直接自动重启（用户定版流程）
                    if (Onboarding.Active)
                    {
                        MainForm mf = G.UiForm as MainForm;
                        bool postBili = Onboarding.IsPostBiliReconnect;
                        if (mf != null)
                        {
                            // R35：B 站扫码后的再连接——NapCat 已在线，不再重启它（否则又要扫 QQ）
                            if (!postBili) mf.RestartNapCatSafe();
                            // 🔴 关闭的 DDBOT 也要启动（计划①）：连接配置刚写入，DDBOT 必须跑起来
                            // 才能收到 NapCat 的连接——旧代码"在运行才重启"会让首次安装停在半路
                            mf.RestartDDBotSafe();
                        }
                        if (postBili) G.Log("教程：B 站扫码后的再连接完成（NapCat 保持在线，不重启）");
                        Onboarding.NotifyConnect();
                    }
                    else
                    {
                        // 2026-10-24 死锁修复：MessageBox 线程模态会禁用 TopMost 码窗 → 互锁；
                        // 询问期间降置顶、关闭后还原（窗保持打开，各自独立）
                        MainForm mf0 = G.UiForm as MainForm;
                        if (mf0 != null) mf0.DemoteQrPopups();
                        DialogResult dr;
                        try
                        {
                            dr = MessageBox.Show(
                                msg + "\r\n\r\nNapCat 必须重启才会用新地址连接；DDBOT 需重启（或启动）以应用新配置。\r\n\r\n是否马上重启相关组件？",
                                "已配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        }
                        finally { if (mf0 != null) mf0.RestoreQrTopMost(); }
                        if (dr == DialogResult.Yes)
                        {
                            MainForm mf = G.UiForm as MainForm;
                            if (mf != null)
                            {
                                mf.RestartNapCatSafe();
                                mf.RestartDDBotSafe();
                            }
                            else G.Log("主窗不可用，请手动重启 NapCat 使配置生效");
                        }
                    }
                }
                else
                {
                    // 🔴 部分失败明示哪边失败（计划①）：允许修好后重试，不推进教程
                    string side = !napOk && !ddOk ? "NapCat 与 DDBOT 两边都" : (!napOk ? "NapCat" : "DDBOT");
                    MessageBox.Show("写入" + side + "失败：" + msg + "\r\n\r\n请检查对应目录/权限后重试。", "配置失败");
                }
            };

            resetWs.Click += delegate
            {
                DialogResult dr = MessageBox.Show("将把四项输入框恢复为默认值：\r\n\r\n" +
                    "① NapCat WS 地址 = " + DefWsUrl + "\r\n② DDBOT WS 地址 = " + DefWsAddr +
                    "\r\n③ DDBOT WS 令牌 = （空）\r\n④ NapCat 令牌 = （空）\r\n\r\n确定继续？",
                    "恢复默认配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
                wsBox.Text = DefWsUrl;
                addrBox.Text = DefWsAddr;
                tokBox.Text = "";
                napTokBox.Text = "";
                G.CfgSet("NapCatWsUrl", DefWsUrl);
                G.CfgSet("DDBotWsAddr", DefWsAddr);
                G.CfgSet("DDBotWsToken", "");
                G.CfgSet("NapCatWsToken", "");
                Util.SaveCfg();
                try { refresh(); } catch { }
                G.Log("已恢复默认 WS 配置");
            };

            wsBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            addrBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            tokBox.TextChanged += (s, e) => { try { refresh(); } catch { } };
            napTokBox.TextChanged += (s, e) => { try { refresh(); } catch { } };

            y += 34;
            GroupBox gb = new GroupBox();
            gb.Location = new Point(10, y); gb.Size = new Size(596, 250);
            gb.Text = "平台订阅（DDBOT 命令均以 / 开头，私聊机器人或群内 @机器人 发送）";
            gb.Font = new Font("Microsoft Sans Serif", 9);
            tp.Controls.Add(gb);

            // 平台卡片：状态灯 + 按钮
            // TwitCasting 已并入 Twitter 对话框（同属推特系订阅，用户要求合并）
            string[] names = { "B站", "微博", "推特(Twitter)", "YouTube", "虎牙", "斗鱼", "acfun" };
            for (int i = 0; i < names.Length; i++)
            {
                int col = i % 4, row = i / 4;
                int bx = 12 + col * 145, by = 26 + row * 52;
                Label nm = new Label();
                nm.Location = new Point(bx, by); nm.Size = new Size(80, 20);
                nm.Text = names[i] == "推特(Twitter)" ? "推特" : names[i]; nm.Font = new Font("Microsoft Sans Serif", 9, FontStyle.Bold);
                gb.Controls.Add(nm);
                Panel d = new Panel();
                d.Name = "PlatformIndicator_" + names[i];
                d.Location = new Point(bx + 84, by + 5); d.Size = new Size(8, 8);
                gb.Controls.Add(d);
                Label dl = new Label();
                dl.Location = new Point(bx + 96, by); dl.Size = new Size(48, 20);
                dl.Font = new Font("Microsoft Sans Serif", 8);
                gb.Controls.Add(dl);
                string key = names[i];
                Button b = new Button();
                b.Location = new Point(bx, by + 22); b.Size = new Size(130, 22);
                if (key == "推特(Twitter)") b.Size = new Size(138, 22);
                b.Text = "配置"; b.Font = new Font("Microsoft Sans Serif", 8);
                gb.Controls.Add(b);

                Action repaint = delegate
                {
                    bool on;
                    if (key == "B站") on = BotConfig.BiliConfigured();
                    else if (key == "微博") on = BotConfig.WeiboConfigured();
                    else if (key == "推特(Twitter)") on = BotConfig.TwitterConfigured();
                    else if (key == "YouTube") on = BotConfig.ProxyConfigured();
                    else on = true;   // 虎牙/斗鱼/acfun 无需配置
                    bool disabled = BotConfig.IsSectionDisabled(key == "B站" ? "bilibili" : key == "微博" ? "weibo" : key == "推特(Twitter)" ? "twitter" : "");
                    d.BackColor = on ? Color.FromArgb(97, 211, 156) : Color.IndianRed;
                    bool needsConfig = key == "B站" || key == "微博" || key == "推特(Twitter)" || key == "YouTube";
                    dl.Text = !needsConfig ? "可订阅" : disabled ? "已停用" : on ? "已配置" : "待配置";
                    dl.ForeColor = on ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
                    b.Text = key == "B站" || key == "微博" ? "配置 / 登录管理" : on ? "查看用法" : "配置";
                };
                // 点击灯停用/恢复本地配置；配置灯不是 DDBOT 运行时推送开关。
                // 仅对有独立配置段的平台生效；YouTube 的 proxy 段是全局代理不在此列。
                // 🔴 stop 必须定义在 repaint 赋值之后（CS0165：闭包内调用未明确赋值的局部变量）
                {
                    string sec = key == "B站" ? "bilibili" : key == "微博" ? "weibo" : key == "推特(Twitter)" ? "twitter" : null;
                    if (sec != null)
                    {
                        EventHandler stop = delegate
                        {
                            bool disabled = BotConfig.IsSectionDisabled(sec);
                            if (!disabled && !BotConfig.HasSection(sec)) return;
                            string verb = disabled ? "恢复" : "停用";
                            if (MessageBox.Show(verb + " " + key + " 配置？\r\n\r\n停用会注释保留该段，恢复会还原。重启 DDBOT 后生效。\r\n红灯仅表示配置停用，不保证现有订阅停止推送；请在 QQ 中使用对应平台的 all off 命令。",
                                verb + "配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                            if (!BotConfig.SetSectionEnabled(sec, disabled))
                            { MessageBox.Show("配置写入失败，请检查 application.yaml 是否可写或被占用。", "操作失败"); return; }
                            G.Log("已" + verb + " " + key + " 配置，重启 DDBOT 后生效");
                            repaint();
                        };
                        d.Cursor = Cursors.Hand;
                        d.Click += stop;
                        dl.Click += stop;
                    }
                }
                b.Click += delegate { ShowPlatform(key, repaint); };
                // repaint 需要在闭包外可用
                if (i == 0) { }
                PlatformRepaints[key] = repaint;
            }

            Button guide = new Button();
            guide.Location = new Point(10, y + 258); guide.Size = new Size(150, 30);
            guide.Text = "部署教程（小白引导）";
            guide.BackColor = MainForm.Accent;
            tp.Controls.Add(guide);
            guide.Click += delegate { Guide.Show(); };

            RefreshAll();
            try { refresh(); } catch { }          // 初始化状态灯（否则只在输入框变化时才刷新）
            if (tp.Tag == null) tp.Tag = new Action(refresh);
        }

        private static Dictionary<string, Action> PlatformRepaints = new Dictionary<string, Action>();

        public static void RefreshAll()
        {
            foreach (KeyValuePair<string, Action> kv in PlatformRepaints.ToArray())
                try { if (kv.Value != null) kv.Value(); } catch { }
        }

// ================= 推特系合并对话框（Twitter + TwitCasting） =================
        // 用户要求：TwitCasting 与 Twitter 放在一起（同属推特系订阅），一次对话框配好两项
        private static void ShowTwitterAndTC(Action repaint)
        {
            bool twOn = BotConfig.HasSection("twitter");
            bool tcOn = BotConfig.TwitcastingConfigured();

            Form dlg = new Form();
            dlg.Text = "推特订阅配置（Twitter / TwitCasting）";
            dlg.ClientSize = new Size(560, 430);
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.Font = new Font("Microsoft Sans Serif", 9);

            Label tip = new Label();
            tip.Location = new Point(10, 8); tip.Size = new Size(540, 34);
            tip.Font = new Font("Microsoft Sans Serif", 8.5f);
            tip.Text = "两项均为推特系订阅，可分别启用。nitter 镜像易失效，失效时需更换 baseurl 或补 useragent/cf_clearance。";
            dlg.Controls.Add(tip);

            // ---- Twitter ----
            GroupBox g1 = new GroupBox();
            g1.Location = new Point(10, 48); g1.Size = new Size(540, 120);
            g1.Text = "① Twitter（Nitter 订阅）";
            dlg.Controls.Add(g1);
            Label t1s = new Label();
            t1s.Location = new Point(12, 24); t1s.Size = new Size(180, 20);
            t1s.Text = twOn ? "当前状态：已启用" : "当前状态：未启用";
            t1s.ForeColor = twOn ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            g1.Controls.Add(t1s);
            Label t1h = new Label();
            t1h.Location = new Point(12, 50); t1h.Size = new Size(120, 20);
            t1h.Text = "nitter 镜像：";
            g1.Controls.Add(t1h);
            TextBox t1u = new TextBox();
            t1u.Location = new Point(130, 48); t1u.Size = new Size(300, 22);
            t1u.Font = new Font("Consolas", 9);
            Dictionary<string, string> tsec = BotConfig.GetSection("twitter");
            string v; tsec.TryGetValue("baseurl", out v);
            t1u.Text = string.IsNullOrEmpty(v) ? "https://nitter.net/" : v.Trim().Trim('"');
            g1.Controls.Add(t1u);
            Button t1b = new Button();
            t1b.Location = new Point(440, 48); t1b.Size = new Size(90, 24);
            t1b.Text = twOn ? "停用" : "启用"; t1b.Font = new Font("Microsoft Sans Serif", 8);
            g1.Controls.Add(t1b);
            Label t1n = new Label();
            t1n.Location = new Point(12, 80); t1n.Size = new Size(510, 34);
            t1n.Font = new Font("Microsoft Sans Serif", 8);
            t1n.Text = "命令：/twitter 用户名或链接 · /twitter all on|off · /twitter list\r\n若镜像失效：浏览器访问 lightbrd.com 取 cookie，把 useragent / cf_clearance 填进 application.yaml 的 twitter 段";
            g1.Controls.Add(t1n);

            // ---- TwitCasting ----
            GroupBox g2 = new GroupBox();
            g2.Location = new Point(10, 176); g2.Size = new Size(540, 168);
            g2.Text = "② TwitCasting（授权码模式，需注册应用获取）";
            dlg.Controls.Add(g2);
            Label t2s = new Label();
            t2s.Location = new Point(12, 24); t2s.Size = new Size(200, 20);
            t2s.Text = tcOn ? "当前状态：已配置 clientId/clientSecret" : "当前状态：未配置";
            t2s.ForeColor = tcOn ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            g2.Controls.Add(t2s);
            Label t2h = new Label();
            t2h.Location = new Point(12, 52); t2h.Size = new Size(110, 20);
            t2h.Text = "clientId：";
            g2.Controls.Add(t2h);
            TextBox t2a = new TextBox();
            t2a.Location = new Point(125, 50); t2a.Size = new Size(300, 22);
            t2a.Font = new Font("Consolas", 9);
            Dictionary<string, string> csec = BotConfig.GetSection("twitcasting");
            csec.TryGetValue("clientId", out v); t2a.Text = (v ?? "").Trim().Trim('"');
            g2.Controls.Add(t2a);
            Label t2h2 = new Label();
            t2h2.Location = new Point(12, 80); t2h2.Size = new Size(110, 20);
            t2h2.Text = "clientSecret：";
            g2.Controls.Add(t2h2);
            TextBox t2b2 = new TextBox();
            t2b2.Location = new Point(125, 78); t2b2.Size = new Size(300, 22);
            t2b2.Font = new Font("Consolas", 9);
            csec.TryGetValue("clientSecret", out v); t2b2.Text = (v ?? "").Trim().Trim('"');
            g2.Controls.Add(t2b2);
            Button t2open = new Button();
            t2open.Location = new Point(12, 108); t2open.Size = new Size(120, 24);
            t2open.Text = "打开注册页"; t2open.Font = new Font("Microsoft Sans Serif", 8);
            g2.Controls.Add(t2open);
            Label t2n = new Label();
            t2n.Location = new Point(140, 112); t2n.Size = new Size(390, 20);
            t2n.Font = new Font("Microsoft Sans Serif", 8);
            t2n.Text = "developer.php 注册应用后复制两项（文档：apiv2-doc.twitcasting.tv）";
            g2.Controls.Add(t2n);
            Button t2b = new Button();
            t2b.Location = new Point(440, 108); t2b.Size = new Size(90, 24);
            t2b.Text = tcOn ? "停用" : "保存并启用"; t2b.Font = new Font("Microsoft Sans Serif", 8);
            g2.Controls.Add(t2b);

            Label tcCmds = new Label();
            tcCmds.Location = new Point(12, 138); tcCmds.Size = new Size(510, 20);
            tcCmds.Font = new Font("Microsoft Sans Serif", 8);
            tcCmds.Text = "命令：/tc 用户ID 或直播间链接 · /tc all on|off · /tc list";
            g2.Controls.Add(tcCmds);

            t1b.Click += delegate
            {
                if (BotConfig.HasSection("twitter"))
                {
                    BotConfig.RemoveSection("twitter");
                    G.Log("已停用 Twitter 订阅（移除 twitter 段），重启 DDBOT 生效");
                }
                else
                {
                    BotConfig.EnsureSection("twitter", new string[] { "baseurl: \"" + t1u.Text.Trim() + "\"", "interval: 300s", "useragent: \"\"", "cfclearance: \"\"" });
                    G.Log("已启用 Twitter 订阅（写入 twitter 段），重启 DDBOT 生效");
                    // Twitter 依赖 FFmpeg：非 CGO 版且本机无 ffmpeg 时，提示改用 CGO 重装（用户定版）
                    Versions.CheckFfmpegForTwitter();
                }
                repaint();
                t1b.Text = BotConfig.HasSection("twitter") ? "停用" : "启用";
                t1s.Text = BotConfig.HasSection("twitter") ? "当前状态：已启用" : "当前状态：未启用";
                t1s.ForeColor = BotConfig.HasSection("twitter") ? Color.FromArgb(97, 211, 156) : MainForm.FgDim;
            };
            t2open.Click += delegate { try { Process.Start("https://twitcasting.tv/developer.php"); } catch { } };
            t2b.Click += delegate
            {
                if (BotConfig.TwitcastingConfigured())
                {
                    BotConfig.RemoveSection("twitcasting");
                    G.Log("已停用 TwitCasting 订阅（移除 twitcasting 段），重启 DDBOT 生效");
                    repaint(); dlg.Close();
                    return;
                }
                if (t2a.Text.Trim().Length == 0 || t2b2.Text.Trim().Length == 0)
                { MessageBox.Show("clientId 与 clientSecret 都要填写（点『打开注册页』注册应用获取）。", "还缺参数"); return; }
                BotConfig.EnsureSection("twitcasting", new string[] {
                    "clientId: " + t2a.Text.Trim(), "clientSecret: " + t2b2.Text.Trim(),
                    "broadcaster:", "  title: false", "  created: true", "  image: false",
                    "nameStrategy: \"name\"" });
                G.Log("已写入 twitcasting 配置，重启 DDBOT 生效");
                repaint(); dlg.Close();
            };

            Button ok = new Button();
            ok.Location = new Point(10, 352); ok.Size = new Size(160, 30); ok.Text = "完成";
            ok.BackColor = MainForm.Accent; ok.ForeColor = Color.White;
            ok.Click += delegate { dlg.Close(); };
            dlg.Controls.Add(ok);
            Button cancel = new Button();
            cancel.Location = new Point(180, 352); cancel.Size = new Size(80, 30); cancel.Text = "关闭";
            cancel.Click += delegate { dlg.Close(); };
            dlg.Controls.Add(cancel);
            dlg.AcceptButton = ok; dlg.CancelButton = cancel;
            G.StyleDarkDialog(dlg);
            dlg.ShowDialog();
        }

        // ================= 各平台配置对话框 =================
        private static void ShowPlatform(string name, Action repaint)
        {
            if (name == "虎牙") { ShowCmd("虎牙订阅", new string[] { "/huya 房间号或房间链接", "/huya all on|off", "/huya list" }, "虎牙无需额外配置，订阅后 DDBOT 会在该直播间开播时推送。"); return; }
            if (name == "斗鱼") { ShowCmd("斗鱼订阅", new string[] { "/douyu 房间号或房间链接", "/douyu all on|off", "/douyu list" }, "斗鱼无需额外配置。"); return; }
            if (name == "acfun") { ShowCmd("acfun 订阅", new string[] { "/acfun 直播号", "/acfun all on|off", "/acfun list" }, "acfun 无需额外配置。"); return; }

            if (name == "YouTube")
            {
                if (!BotConfig.ProxyConfigured())
                {
                    MessageBox.Show(
                        "YouTube 订阅需要你本机能直连 YouTube。\r\n\r\n" +
                        "如果无法直连，请在 DDBOT 的 application.yaml 里配置代理（proxy 段，type 设为 localProxyPool 或 pyProxyPool），\r\n" +
                        "代理地址形如 127.0.0.1:7890，由你自己的代理软件提供。\r\n\r\n" +
                        "管理器不会代你处理代理（需要你自己的代理客户端）。配置好代理后，下方命令即可直接使用。",
                        "YouTube 需要代理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                ShowCmd("YouTube 订阅", new string[] { "/youtube 频道ID 或频道链接", "/youtube all on|off", "/youtube list" },
                    BotConfig.ProxyConfigured() ? "检测到已配置代理（proxy 段）。" : "未配置代理：无法直连 YouTube 时订阅不会推送。");
                return;
            }

            if (name == "推特(Twitter)") { ShowTwitterAndTC(repaint); return; }
            if (name == "B站") { ShowBili(repaint); return; }
            if (name == "微博") { ShowWeibo(repaint); return; }
        }

        // 设置页的登录管理与扫码窗口分离：清除登录只在设置配置页出现。
        private static void ShowBili(Action repaint) { ShowLoginSettings("bilibili", "B站", repaint); }
        private static void ShowWeibo(Action repaint) { ShowLoginSettings("weibo", "微博", repaint); }

        private static void ShowLoginSettings(string section, string name, Action repaint)
        {
            using (Form form = CreateLoginSettings(section, name, repaint)) form.ShowDialog(G.UiForm);
        }
        internal static Form CreateLoginSettings(string section, string name, Action repaint)
        {
                Form form = new Form();
                form.Text = name + "订阅配置"; form.ClientSize = new Size(480, 205);
                form.Font = new Font("Microsoft Sans Serif", 9);
                form.BackColor = MainForm.Card; form.ForeColor = MainForm.Fg;
                form.StartPosition = FormStartPosition.CenterParent; form.MaximizeBox = false;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                Label info = new Label { Location = new Point(16, 14), Size = new Size(448, 100),
                    Text = "扫码登录：获取新码或切换账号，将重启 DDBOT。\r\n清除登录：清空本地登录凭据并关闭自动扫码，保留其他设置。\r\n这不会撤销网站上的会话，也不会删除已有订阅。\r\n停用配置请点击平台状态灯；实际推送请使用 QQ 订阅命令关闭。" };
                Button login = new Button { Name = "StartPlatformLogin", Text = "扫码登录", Location = new Point(16, 126), Size = new Size(136, 32) };
                Button clear = new Button { Name = "ClearPlatformLogin", Text = "清除登录", Location = new Point(172, 126), Size = new Size(136, 32) };
                Button usage = new Button { Text = "查看订阅用法", Location = new Point(328, 126), Size = new Size(136, 32) };
                Label state = new Label { Name = "LoginState", Location = new Point(16, 172), Size = new Size(448, 24) };
                Action update = delegate
                {
                    if (repaint != null) repaint();
                    if (form.IsDisposed) return;
                    login.Enabled = clear.Enabled = true;
                    state.Text = BotConfig.IsSectionDisabled(section) ? "当前：配置已停用" :
                        (section == "bilibili" ? BotConfig.BiliConfigured() : BotConfig.WeiboConfigured()) ? "当前：已保存登录凭据" : "当前：未保存登录凭据";
                };
                form.Controls.AddRange(new Control[] { info, login, clear, usage, state });
                update();
                foreach (Button button in new[] { login, clear, usage })
                {
                    button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
                    button.BackColor = MainForm.Deep; button.ForeColor = MainForm.Fg;
                }
                login.BackColor = MainForm.Accent;
                G.StyleDarkDialog(form);
                login.Click += delegate
                {
                    if (!ConfirmLoginAction("将清除 " + name + " 的旧登录凭据并重启 DDBOT 获取二维码，继续？")) return;
                    if (!ApplyPlatformLogin(section, true, update)) return;
                    login.Enabled = clear.Enabled = false; state.Text = "正在重新获取二维码…";
                    string qr = LoginQrPath(section);
                    QrPopup pop = CreatePlatformQr(section, qr, repaint);
                    // R7：基线不在这里重置——ApplyPlatformLogin 只是把清除任务入队（异步），
                    // 此时凭据还没清；此刻重置在旧凭据非空时会得到 null 基线，后续本轮成功永远不关窗。
                    // 基线统一在 ApplyPlatformLogin 的 completed(ok=true) 里按会话代次重置。
                    pop.Show();
                };
                clear.Click += delegate
                {
                    if (!ConfirmLoginAction("清除 " + name + " 本地登录并重启 DDBOT？其他设置及已有订阅会保留。")) return;
                    if (ApplyPlatformLogin(section, false, update))
                    { login.Enabled = clear.Enabled = false; state.Text = "正在清除本地登录…"; }
                };
                usage.Click += delegate
                {
                    if (section == "bilibili") ShowCmd("B站订阅", new[] { "/bili b站主页链接或UID", "/bili all on|off", "/bili list", "/bili unfollow", "/bili watch" }, "使用 all off 关闭对应范围内的推送；配置灯仅表示本地账号配置。");
                    else ShowCmd("微博订阅", new[] { "/weibo 用户主页链接", "/weibo all on|off", "/weibo list" }, "扫码登录后使用；配置灯不代表订阅推送开关。");
                };
                return form;
        }

        internal static string LoginQrPath(string section)
        {
            return Path.Combine(G.CfgGet("DDBotDir") ?? "", section == "weibo" ? "weibo_debug.png" : "qrcode.png");
        }
        internal static QrPopup CreatePlatformQr(string section, string qr, Action repaint)
        {
            QrPopup existing;
            if (loginWindows.TryGetValue(section, out existing) && !existing.IsDisposed) return existing;
            string name = section == "weibo" ? "微博" : "B站";
            QrPopup pop = new QrPopup("DDBOT - " + name + "扫码登录", qr, "请用手机 " + name + " App 扫码（建议使用小号）", false);
            pop.Platform = section;   // 2026-10-24：平台文案（过期提示不再误写"机器人QQ"）
            loginWindows[section] = pop;
            pop.ResetPlatformBaseline(section);   // R6：创建时记录本轮基线（凭据为空才参与自动关窗）
            pop.ConfigureRefresh(delegate
            {
                if (!ConfirmLoginAction("重新获取将清除旧登录并重启 DDBOT，继续？")) return false;
                return ApplyPlatformLogin(section, true, repaint);
            });
            pop.FormClosed += delegate { if (repaint != null) repaint(); };
            return pop;
        }
        private static readonly Dictionary<string, QrPopup> loginWindows = new Dictionary<string, QrPopup>();

        /// 2026-10-24 死锁修复配套：线程模态期间把所有平台登录窗降置顶/还原（窗保持打开）。
        internal static void DemoteAllLoginWindows(bool topMost)
        {
            try
            {
                foreach (var kv in loginWindows)
                    if (kv.Value != null && !kv.Value.IsDisposed) kv.Value.TopMost = false;
            }
            catch { }
        }
        /// R7：登录/清除动作的用户确认钩子（生产=null=真实模态框；测试注入避免无泵挂死，
        /// 并能注入"拒绝"路径）。仅替换询问本身，不改变后续生产流程。
        internal static Func<string, bool> LoginConfirmHook = null;
        private static bool ConfirmLoginAction(string text)
        {
            if (LoginConfirmHook != null) return LoginConfirmHook(text);
            return MessageBox.Show(text, "扫码登录", MessageBoxButtons.YesNo) == DialogResult.Yes;
        }
        /// R7：每个平台的登录会话代次——ApplyPlatformLogin 每次入队自增；completed 回调只在
        /// 代次仍是自己时才重置窗口基线，防止迟到的旧回调覆盖新一轮会话状态。
        private static readonly Dictionary<string, int> loginGen = new Dictionary<string, int>();
        /// R6：按平台取当前存活的平台码窗（NapCat 码窗不走此表，天然平台隔离）
        internal static QrPopup GetLoginWindow(string section)
        {
            QrPopup p;
            return loginWindows.TryGetValue(section ?? "", out p) && !p.IsDisposed ? p : null;
        }
        internal static bool LoginWindowVisible(string section)
        {
            QrPopup p = GetLoginWindow(section);
            return p != null && p.Visible;
        }
        /// R7：internal 供生产路径回归直接驱动（走真实确认/决策/停启钩子，不做 ClearLogin 级 mock）。
        internal static bool ApplyPlatformLogin(string section, bool qrLogin, Action repaint)
        {
            MainForm main = G.UiForm as MainForm;
            if (main == null || G.InstallInProgress || G.MigrationInProgress)
            { MessageBox.Show("管理器尚未就绪或正在安装/迁移，请稍后重试。", "操作未执行"); return false; }
            // R61：手动「重新获取」意图——5 分钟窗内绕过微博码新鲜度/幂等门（DdbotLog.WeiboQrShouldShow）
            if (section == "weibo") DdbotLog.UserRequestedQrAt = DateTime.Now;
            // 换码起点先清掉旧图（QQ/B站/微博统一）：重新获取/扫码登录一旦发起，
            // 旧二维码立即标记为失效，防止用户在这段空窗期扫到过期码（文件删除仍在后台流程内）
            QrPopup openPop = GetLoginWindow(section);
            if (openPop != null && !openPop.IsDisposed)
                openPop.ClearQrImage("旧二维码已失效，正在获取新码…");
            // R7：本轮会话代次——入队即自增；completed 只认最新代次。
            int prevGen; loginGen.TryGetValue(section, out prevGen);
            int gen = prevGen + 1;
            loginGen[section] = gen;
            return main.RestartDDBotForLogin(delegate
            {
                if (!BotConfig.ClearLogin(section, qrLogin)) return false;
                try { string qr = LoginQrPath(section); if (File.Exists(qr)) File.Delete(qr); }
                catch { G.Log("旧二维码无法清理，请以新生成的二维码为准"); return false; }
                // R8：会话武装点=清除成功+旧码已删+组件尚未启动（先于任何 StartDDBot/Hook）。
                // 直接置基线、不重读凭据——此刻凭据必为空；快速登录（启动回调里就写入新凭据）
                // 不会像"完成回调重读"那样把已武装的有效会话抹掉。
                int armGen; loginGen.TryGetValue(section, out armGen);
                if (armGen == gen)
                {
                    QrPopup w = GetLoginWindow(section);
                    if (w != null && !w.IsDisposed) w.PlatformOpenedEmptyAt = DateTime.Now;
                }
                return true;
            }, delegate(bool ok)
            {
                if (repaint != null) repaint();
                if (!ok) { LoginWriteFailed(); return; }
                G.Log(qrLogin ? "已请求生成新的平台二维码" : "已清除平台本地登录，自动扫码已关闭");
                // R8：完成回调不再触碰基线——启动回调可能已完成快速登录（凭据非空），
                // 任何"重读凭据再定基线"都会抹掉有效会话（Codex R8 实测 FAIL 根因）。
            }, qrLogin,
            delegate
            {
                // R7：只读决策——先于停组件执行；拒绝/歧义返回 false 时零副作用
                //（不停启组件、不写凭据、不删二维码）。写入阶段 ClearLogin 内部会再次快路径复检。
                string stage, detail;
                return BotConfig.EnsureYamlReadyForWrite(BotConfig.RepairConfirm, out stage, out detail);
            });
        }
        /// R7：失败提示钩子（生产=null=真实模态框；测试注入记录器避免无泵挂死）。
        internal static Action<string> LoginFailHook = null;
        private static bool LoginWriteFailed()
        {
            if (LoginFailHook != null) { LoginFailHook("操作未全部完成"); return false; }
            MessageBox.Show("操作未全部完成，配置可能已更新。请查看管理器日志，检查 application.yaml 是否可写及 DDBOT 是否启动成功。", "操作失败"); return false;
        }
        internal static void ShowCmd(string title, string[] cmds, string note)
        {
            ShowCmd(title, cmds, note, null);
        }

        /// decorate：可选，调用方在窗体显示前追加自己的控件（R12 最终指令窗放自动拉起开关）
        internal static void ShowCmd(string title, string[] cmds, string note, Action<Form> decorate)
        {
            Form d = new Form();
            d.Text = title + " - 使用说明";
            d.ClientSize = new Size(520, 320);
            d.StartPosition = FormStartPosition.CenterParent;
            d.Font = new Font("Microsoft Sans Serif", 9);
            Label n = new Label();
            n.Location = new Point(12, 10); n.Size = new Size(496, 44);
            n.Text = (note ?? "") + "\r\n（发送方式：私聊机器人，或群内 @机器人 后发送）";
            n.Font = new Font("Microsoft Sans Serif", 8);
            d.Controls.Add(n);
            ListBox lb = new ListBox();
            lb.Location = new Point(12, 60); lb.Size = new Size(496, 150);
            lb.Font = new Font("Consolas", 10);
            lb.Items.AddRange(cmds);
            d.Controls.Add(lb);
            Button copy = new Button();
            copy.Location = new Point(12, 222); copy.Size = new Size(140, 28);
            copy.Text = "复制全部指令";
            copy.Click += delegate
            {
                try { Clipboard.SetText(string.Join("\r\n", cmds)); MessageBox.Show("已复制到剪贴板。", "完成"); } catch { }
            };
            d.Controls.Add(copy);
            Button ok = new Button();
            ok.Location = new Point(160, 222); ok.Size = new Size(100, 28); ok.Text = "关闭";
            ok.Click += delegate { d.Close(); };
            d.Controls.Add(ok);
            if (decorate != null)
            {
                try { decorate(d); } catch (Exception ex) { G.Log("追加控件失败（已跳过）：" + Util.L10N(ex.Message)); }
            }
            G.StyleDarkDialog(d);
            d.ShowDialog();
        }
    }

    // ================= 部署教程（小白引导） =================
    public static class Guide
    {
        public static void Show()
        {
            Form d = new Form();
            d.Text = "DDBOT 部署教程（跟着点，一步到位）";
            d.ClientSize = new Size(640, 560);
            d.StartPosition = FormStartPosition.CenterParent;
            d.Font = new Font("Microsoft Sans Serif", 9);
            ListBox lb = new ListBox();
            lb.Location = new Point(10, 8); lb.Size = new Size(620, 460);
            lb.Font = new Font("Microsoft YaHei", 9.5f);
            string[] steps = {
                "【第 1 步】安装 NapCat（QQ 机器人端）",
                "   1) 确认已安装 QQ（建议小号），在『设置 - 组件路径』点『NapCat 安装』装好 NapCat",
                "   2) 启动 NapCat（会弹 QQ 登录窗口，扫码登录小号）",
                "",
                "【第 2 步】安装 DDBOT（机器人主体）",
                "   1) 设置 - 版本更新 - 点『检查更新』，DDBOT 版本下拉选一个（建议『稳定版』）",
                "   2) 点『安装 DDBOT 更新』→ 确认。装完 DDBOT 保持关闭（这是正常的）",
                "",
                "【第 3 步】连接两者（最关键）",
                "   1) 设置 - 机器人订阅 - 『NapCat WS 地址』保持默认 ws://127.0.0.1:15630",
                "   2) 点『连接到DDBOT』，右侧小圆点变绿=已配置",
                "   3) 重启 NapCat 使 WS 配置生效",
                "   4) 手动启动 DDBOT（主窗口『重启 DDBOT』）",
                "",
                "【第 4 步】把 QQ 号加成管理员",
                "   用小号 QQ 私聊机器人，发送：/whosyourdaddy",
                "   成功后这个号就是管理员（只能用一次）",
                "   （可选）公开模式会加好友/进群，介意就发 /mode 私人",
                "",
                "【第 5 步】订阅直播间",
                "   1) 设置 - 机器人订阅 - 点『B站 → 配置』→ 扫码登录 B 站小号",
                "   2) 私聊机器人发：/bili https://space.bilibili.com/你的UP主ID",
                "   3) 虎牙/斗鱼/acfun 不用配置，直接 /huya 房间号 等",
                "",
                "【常用命令速查】",
                "   /whosyourdaddy  设置管理员（仅首次有效）",
                "   /mode 公开|私人|审核   运行模式",
                "   /bili 主页链接或UID    订阅B站；/bili list 查看；/bili all off 全关",
                "   /huya 房间号   /douyu 房间号   /acfun 直播号",
                "   /unsub all      取消全部订阅（防刷屏）",
                "   /silence        减少输出（熟练后可用）",
                "",
                "【出问题了看这里】",
                "   · 机器人不回消息：检查 DDBOT 是否在运行、NapCat 的 WS 圆点是否绿",
                "   · 没收到开播推送：确认 /mode 不是私人、确认订阅成功（/bili list）",
                "   · DDBOT 没启动：主窗口点『刷新状态』看日志",
            };
            lb.Items.AddRange(steps);
            d.Controls.Add(lb);
            Button prev = new Button(); prev.Location = new Point(10, 476); prev.Size = new Size(90, 30); prev.Text = "复制全文";
            prev.Click += delegate { try { Clipboard.SetText(string.Join("\r\n", steps)); } catch { } };
            d.Controls.Add(prev);
            Button close = new Button(); close.Location = new Point(110, 476); close.Size = new Size(90, 30); close.Text = "关闭";
            close.Click += delegate { d.Close(); };
            d.Controls.Add(close);
            Button toSub = new Button(); toSub.Location = new Point(210, 476); toSub.Size = new Size(160, 30);
            toSub.Text = "去『机器人订阅』页";
            toSub.BackColor = MainForm.Accent; toSub.ForeColor = Color.White;
            toSub.Click += delegate { d.Close(); ConfigForm.SelectSubPage(); };
            d.Controls.Add(toSub);
            G.StyleDarkDialog(d);
            d.ShowDialog();
        }
    }
}
