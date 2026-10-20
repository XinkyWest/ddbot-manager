# DDBOT Manager Beta

Windows 便携管理器：管理 DDBOT 与 NapCat，提供组件安装更新、登录管理、订阅配置、通知和头像切换。

## 构建与测试

需要 Windows 自带 .NET Framework 4.x 编译器；运行时无额外语言开发环境依赖。

- 在 `src` 目录执行 `build.bat`，生成 `DDBOTManagerBeta.exe`。
- 全量测试：`powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/run-tests.ps1 -OutputDirectory <不存在的新证据目录>`。
- 运行生成的程序，首次配置组件目录。NapCat Shell 使用自身登录流程，无需额外 QQ 安装引导。
- 运行配置和登录状态由用户在本地生成，不纳入仓库。

## 状态

这是 Beta 源码备份，尚未完成全部真实业务验收。2026-10-20 全新隔离回归92/92通过，安装/回滚探针FAIL=0。
待复核：老用户初始配置提示误弹、B站配置窗关闭；真实手机扫码、外网推送/邮件、掉线重登未验收。
配置红灯仅表示配置段停用，不能保证既有平台订阅停止推送。

## 来源与署名

本快照来自本地三工具整合分支，原始提交历史保存在原本地仓库。旧历史含运行信息，未直接推送。
`docs/SOURCE-HISTORY.txt` 保留来源提交、工具和模型标记；历史unknown不补写推测值。后续提交使用独立分支和Tool/Model/Task/Evidence字段。
尚未设置开源许可证；请勿据此推断获得任何额外授权。DDBOT、NapCat等上游项目遵循各自许可证。
