---
name: ddbot-release
description: DDBOT 管理器安全部署流程——编译、换名部署（用户实例运行中也可用）、验证、构建清单、文档同步检查单。
---

# DDBOT 管理器安全发布/部署

`D:\Desktop\DDManager\DDbot管理器` 的发布流程。核心约束：**用户的运行中实例不可强杀**，exe 被占用时用换名部署。

## 换名部署（exe 被占用时）

1. `build.bat` 编译。若报 CS0016「另一个程序正在使用此文件」→ 说明用户实例在运行：
   ```powershell
   # 运行中的 exe 可以改名（进程不中断，内存里仍是旧代码）
   Rename-Item 'D:\Desktop\DDManager\DDbot管理器\DDBOTManager.exe' 'DDBOTManager_prev-<yyyyMMdd-HHmmss>.exe'
   # 重新 build → 新构建写入原名 → 用户下次重启管理器自动用新版
   ```
2. 旧 prev-*.exe 在用户确认新版正常后删除（上一版保留一份用于回退）。

## 发布检查单

- [ ] `tests/run-tests.ps1` 全量回归 0 FAIL（新证据目录）
- [ ] 安装落盘探针 FAIL=0（见 ddbot-verify skill）
- [ ] 涉及 UI 改动：真实控件探针（`probe-combobox.ps1` / `capture-dropdown-by-send.ps1`）+ 几何核对；**离屏桩通过不作数**（bug71~76 教训）
- [ ] `build-manifest.txt` 更新（全部源文件 + exe SHA-256、测试判定、证据路径）
- [ ] `docs/test-report.md` 追加本轮章节；AGENTS.md 追加 bug/轮次记录；需求/用例如有新增，编号只增不改并同步追溯表
- [ ] 隐私扫描：docs 与源码 grep `gho_|ghp_|@163|@qq|向日葵识别码` 应 0 命中（config-backup 除外，它是用户要求的本机备份）
- [ ] git commit（.gitignore 已挡 ini/用户数据；提交前 `git status` 复查无敏感文件）

## 已知部署坑（勿重蹈）

- 沙箱 GUI 实例会被全局 Mutex 拒（用户实例常驻时弹「已在运行」）——验证主窗文本类需求走反射探针，别起第二个 GUI。
- 自启计划任务指向旧路径由 Main.cs 启动期 `SetAutoStart(true, quiet)` 幂等重建，换名部署后无需手动改任务。
- 更新安装后 DDBOT 保持关闭（HoldDDBot 语义），保活不拉起——这是用户定版，不是故障。
