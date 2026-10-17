// Templates.cs - 内嵌掉线/上线通知模板（固化进 exe，安装模板即写入，无需随包携带 .tmpl 文件）
// 来源：notify.bot.offline.tmpl v6.1 / notify.bot.online.tmpl v1（生成于 2026-10-06，勿手改——改桌面模板后重新生成）
namespace DDBOTManager
{
    public static class Embedded
    {
        public const string OfflineTmpl = @"{{- /* notify.bot.offline.tmpl  v6.1 掉线通知（2026-10-02）                              */ -}}
{{- /* 触发：DDBOT 派发 bot_offline 事件时执行；冷却时长取 notify.conf 的 cd_offline   */ -}}
{{- /* 凭据不在本文件，全部从 notify.conf 读取（该文件由 DDBOT 管理器写入）             */ -}}
{{- /* 通道1 本地中继 127.0.0.1:8787（保活ddbot.ps1 内置，管理器在跑就可用）           */ -}}
{{- /* 通道2 luckycola 邮件（独立于管理器的兜底通道）                                  */ -}}
{{- /* 每次执行都把流转结果追加到 DDBOT 目录的 offline_notify.log                      */ -}}
{{- /* 注意：模板 stdout 不进 DDBOT 日志（loader.go 丢弃返回值），所以用 updateFile    */ -}}
{{- /* 读取配置注意：findReadLine 找不到 key 时返回空串，必须用 len 守卫再 index，       */ -}}
{{- /*          否则 slice index out of range 会中断整个模板（key 缺失=模板崩溃）       */ -}} 
{{- /* v6.1：冷却时长改读 conf 的 cd_offline（v6 写死 15m、读了没用）；                  */ -}}
{{- /*       新增 test_mode=1（管理器「测试注入」按钮写入）：跳过冷却检查，              */ -}} 
{{- /*       且不写冷却键——测试不消耗真实掉线的冷却；日志行加【测试】前缀。              */ -}}
{{- /*       注意 Go 模板的 or 不短路，必须用 if 守卫 cooldown 调用本身。               */ -}}

{{- /* ---- 读取配置（必须先于冷却判断：cd_offline 要喂给 cooldown，test_mode 决定是否跳过） ---- */ -}}
{{- $cdLine := findReadLine ""notify.conf"" ""cd_offline="" -}}
{{- $cdParts := split ""="" $cdLine -}}
{{- $cdOffline := ""15m"" -}}
{{- if gt (len $cdParts) 1 -}}{{- $cdOffline = trim (index $cdParts 1) -}}{{- end -}}
{{- if eq $cdOffline """" -}}{{- $cdOffline = ""15m"" -}}{{- end -}}

{{- $testLine := findReadLine ""notify.conf"" ""test_mode="" -}}
{{- $testParts := split ""="" $testLine -}}
{{- $testMode := ""0"" -}}
{{- if gt (len $testParts) 1 -}}{{- $testMode = trim (index $testParts 1) -}}{{- end -}}
{{- $isTest := eq $testMode ""1"" -}}

{{- $gate := $isTest -}}
{{- if not $isTest -}}{{- $gate = cooldown $cdOffline ""bot_offline_notify"" -}}{{- end -}}
{{- if $gate -}}

{{- $portLine := findReadLine ""notify.conf"" ""relay_port="" -}}
{{- $portParts := split ""="" $portLine -}}
{{- $relayPort := ""8787"" -}}
{{- if gt (len $portParts) 1 -}}{{- $relayPort = trim (index $portParts 1) -}}{{- end -}}

{{- $toLine := findReadLine ""notify.conf"" ""notify_to="" -}}
{{- $toParts := split ""="" $toLine -}}
{{- $notifyTo := """" -}}
{{- if gt (len $toParts) 1 -}}{{- $notifyTo = trim (index $toParts 1) -}}{{- end -}}

{{- $userLine := findReadLine ""notify.conf"" ""smtp_user="" -}}
{{- $userParts := split ""="" $userLine -}}
{{- $smtpUser := """" -}}
{{- if gt (len $userParts) 1 -}}{{- $smtpUser = trim (index $userParts 1) -}}{{- end -}}

{{- $passLine := findReadLine ""notify.conf"" ""smtp_pass="" -}}
{{- $passParts := split ""="" $passLine -}}
{{- $smtpPass := """" -}}
{{- if gt (len $passParts) 1 -}}{{- $smtpPass = trim (index $passParts 1) -}}{{- end -}}

{{- $uidLine := findReadLine ""notify.conf"" ""cola_uid="" -}}
{{- $uidParts := split ""="" $uidLine -}}
{{- $colaUid := """" -}}
{{- if gt (len $uidParts) 1 -}}{{- $colaUid = trim (index $uidParts 1) -}}{{- end -}}

{{- $keyLine := findReadLine ""notify.conf"" ""cola_appkey="" -}}
{{- $keyParts := split ""="" $keyLine -}}
{{- $colaKey := """" -}}
{{- if gt (len $keyParts) 1 -}}{{- $colaKey = trim (index $keyParts 1) -}}{{- end -}}

{{- $ts := getTime ""now"" ""2006-01-02 15:04:05"" -}}
{{- $testTag := """" -}}
{{- if $isTest -}}{{- $testTag = ""【测试】"" -}}{{- end -}}
{{- $sent := false -}}
{{- $log := printf ""[%s] %s掉线通知"" $ts $testTag -}}

{{- /* ---- 通道1：本地中继（主） ---- */ -}}
{{- $relayText := printf ""来源：DDBOT 模板 · 本地邮件中继\n时间：%s\n现象：QQ 机器人已离线（bot_offline 事件）\n建议：请检查 NapCat 登录状态，必要时重启 NapCat"" $ts -}}
{{- $relayOpt := dict ""DDBOT_REQ_TIMEOUT"" ""8s"" -}}
{{- $relayResp := httpGet (printf ""http://127.0.0.1:%s/send?mail=%s&title=%s&text=%s"" $relayPort (uriEncode $notifyTo) (uriEncode ""【掉线·中继】DDBOT 掉线通知"") (uriEncode $relayText)) $relayOpt | toString -}}
{{- if and (ne $relayResp """") (ne $relayResp ""[]"") (contains ""ok\"":true"" $relayResp) -}}
{{- $sent = true -}}
{{- $log = printf ""%s | 通道1 本地中继: 成功"" $log -}}
{{- else -}}
{{- $log = printf ""%s | 通道1 本地中继: 失败(%s)"" $log (trunc 200 ($relayResp | toString)) -}}
{{- end -}}

{{- /* ---- 通道2：luckycola 邮件（备用，通道1失败才走） ---- */ -}}
{{- if not $sent -}}
{{- $mailText := printf ""来源：DDBOT 模板 · luckycola 邮件\n时间：%s\n现象：QQ 机器人已离线（bot_offline 事件）\n建议：请检查 NapCat 登录状态，必要时重启 NapCat"" $ts -}}
{{- $colaKeyJson := httpPostJson ""https://luckycola.com.cn/ai/getColaKey"" (dict ""uid"" $colaUid ""appKey"" $colaKey ""DDBOT_REQ_TIMEOUT"" ""10s"") | toString | toGJson -}}
{{- if and $colaKeyJson (eq ($colaKeyJson.Get ""code"").Int 0) -}}
{{- $ColaKey := ($colaKeyJson.Get ""data.cola_key"").String -}}
{{- if ne $ColaKey """" -}}
{{- $mailData := dict ""ColaKey"" $ColaKey ""tomail"" $notifyTo ""fromTitle"" ""DDBOT"" ""subject"" ""【掉线·luckycola】DDBOT 掉线通知"" ""content"" $mailText ""isTextContent"" true ""smtpCode"" $smtpPass ""smtpEmail"" $smtpUser ""smtpCodeType"" ""163"" ""DDBOT_REQ_TIMEOUT"" ""10s"" -}}
{{- $mailJson := httpPostJson ""https://luckycola.com.cn/tools/customMail"" $mailData | toString | toGJson -}}
{{- if and $mailJson (eq ($mailJson.Get ""code"").Int 0) -}}
{{- $sent = true -}}
{{- $log = printf ""%s | 通道2 luckycola邮件: 成功"" $log -}}
{{- else -}}
{{- $log = printf ""%s | 通道2 luckycola邮件: 失败(%s)"" $log (trunc 200 ($mailJson | toString)) -}}
{{- end -}}
{{- else -}}
{{- $log = printf ""%s | 通道2 luckycola邮件: 失败(ColaKey为空)"" $log -}}
{{- end -}}
{{- else -}}
{{- $log = printf ""%s | 通道2 luckycola邮件: 失败(取ColaKey失败 %s)"" $log (trunc 200 ($colaKeyJson | toString)) -}}
{{- end -}}
{{- end -}}

{{- if $sent -}}
{{- $log = printf ""%s | 已送达"" $log -}}
{{- else -}}
{{- $log = printf ""%s | 全部通道失败，通知未送达"" $log -}}
{{- end -}}
{{- $_ := updateFile ""offline_notify.log"" (printf ""%s\n"" $log) -}}
{{- end -}}
";
        public const string OnlineTmpl = @"{{- /* notify.bot.online.tmpl  v1 上线处理（2026-10-02）                            */ -}}
{{- /* 触发：DDBOT 派发 bot_online 事件时执行（启动首次上线 + WS 重连都会触发）        */ -}}
{{- /* 作用：清除 offline 模板的冷却锁，让下次掉线能立即发邮件                          */ -}}
{{- /* 冷却键构造（对照 DDBOT 源码 lsp/buntdb/key.go NamedKey + funcs_ext.go cooldown）： */ -}}
{{- /*   cooldown ""15m"" ""bot_offline_notify""  ->  实际键 ""TemplateCooldown:bot_offline_notify"" */ -}}
{{- /* 所以这里用同名 key + 极短 TTL 覆盖，等效于解锁。                                */ -}}
{{- /* 注意：本模板 stdout 不进 DDBOT 日志，需要可观测就配合 notify.conf 里的日志开关    */ -}}
{{- setCooldown ""1s"" ""bot_offline_notify"" -}}
";
    }
}
