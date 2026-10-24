# Beta 提交、同步与测试流程

这些工具用于开发和验收，未改变管理器产品源码。当前仓库的产品基线仍为初始脱敏导入
`ca3daaaf795a3c95b35381112f5a3ecd9c492ca5`。本地交接候选
`5f64bf339cb5781aeec40cd300190d1ec492b38a` 尚未同步，不能把下列旧版结果当作新版验收。

## 云端安装与验证

在仓库根目录执行：

```bash
bash tools/cloud/install.sh
bash tools/cloud/build.sh
python3 -m unittest discover -s tools/tests -v
bash tools/cloud/check.sh regression
bash tools/cloud/check.sh landing
bash tools/cloud/check.sh download-guard
bash tools/cloud/check.sh ui
```

各检查独立执行；完整回归失败后仍应继续独立探针。脚本保留退出码，并在
`/workspace/.ddbot-cloud` 创建新的证据目录。`latest-regression` 等文件保存最新目录路径；
回归包含 `results.json`，功能探针包含执行日志，界面检查包含 `geometry-shown.json`。
编译输入发生变化后必须重新构建，检查入口会拒绝过期产物。

安装使用 Debian 13 x86_64、APT 签名索引、HTTPS 和包校验，将 Mono、WinForms 依赖、
Xvfb 等解包到工作区，普通用户即可运行。每个任务使用已有独立检出，无需新建 worktree。
每次界面检查启动自己的虚拟显示器并在检查后清理，不依赖上一任务的后台进程。

## Windows 自动测试

`.github/workflows/windows-checks.yml` 在推送、PR 或手动运行时：

1. 通过原有 `src/build.bat` 构建。
2. 运行原有完整回归，并检查测试数大于零且没有失败。
3. 编译并执行原有安装/回滚、下载守卫探针。
4. 即使失败也上传本轮证据，保留七天。

工作流使用固定版本的 Actions、只读仓库权限，不需要业务密钥，不执行安装部署。
Linux 作业另外验证源码导出工具。

本地 Windows 可执行：

```powershell
# 在 src 目录
.\build.bat
# 回到仓库根目录；下面两个目录都必须不存在
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/run-tests.ps1 -OutputDirectory <全新回归目录>
powershell -NoProfile -ExecutionPolicy Bypass -File tools/windows-probes.ps1 -OutputDirectory <全新探针目录>
```

托管 CI 的隔离回归不等于完整原生业务验收。R17 的真实首启教程、完整主窗、多窗互锁、
恢复链及真人扫码仍按候选需求书在 Windows 桌面验证。工作流已提交也不代表它已经运行通过。

## 已定位的 Linux 基线

当前旧版全量共 92 项，已执行结果为 87 PASS / 5 FAIL，退出码 1：

| 测试 | Linux/Mono 差异 |
| --- | --- |
| AUTO-LOG-005 | TEMP/TMP 与 Unix TMPDIR 的临时目录选择不同 |
| AUTO-ZIP-003 | Unix 不将转换后的反斜线路径识别为绝对路径 |
| AUTO-START-001 | 不支持 WScript.Shell COM 激活 |
| AUTO-INS-013 | 备份目录包含判断使用 Windows 分隔符 |
| AUTO-LOGIN-001 | 配置输出 LF，测试检查 CRLF |

安装/回滚探针 18 项通过，下载守卫 5 项通过；隔离设置窗口成功生成 197 个控件。
这些是云端旧版结果。本地交接中新版 Windows 180/180 是历史报告，本云环境未独立复验。

## 交接、提交与同步

仓库技能位于 `.agents/skills/ddbot-beta-workflow/SKILL.md`，`AGENTS.md` 会指引后续任务读取。
本地接续指令见 [LOCAL-CONTINUATION.md](LOCAL-CONTINUATION.md)。

用户已授权必要的提交、同步与测试。工作流改动使用独立分支；候选源码只同步到明确标记
NOT ACCEPTED 的脱敏调试分支。原始本机 Git 历史、运行配置及凭据不推送。
提交消息保留 Tool/Model/Task/Evidence 字段，未知模型标识记为 unknown。
整体验收通过之前不合并产品候选、不替换桌面实际安装。
