---
name: ddbot-verify
description: DDBOT 管理器一键全量验证——隔离回归、安装落盘探针、UI 几何、下拉探针。改完代码或交付前必跑。
---

# DDBOT 管理器全量验证

对 `D:\Desktop\DDManager` 的 C# 管理器执行完整验证。全部为硬数据验证（控件自报指标/文件哈希/日志文本），不依赖截图判读。输出目录必须为新目录（脚本强制），证据落 `docs/evidence/<轮次名>/`。

## 步骤

1. **编译**：`powershell -Command "cd 'D:\Desktop\DDManager\DDbot管理器'; cmd /c build.bat"`（系统 csc，/codepage:65001）。Build OK 才继续。

2. **隔离回归**（当前 64 例）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File 'D:\Desktop\DDManager\DDbot管理器\tests\run-tests.ps1' -OutputDirectory 'D:\Desktop\DDManager\docs\evidence\<轮次名>'
   ```
   读 `results.json` 的 total/passed/failed；任何 FAIL 先看 detail 再改代码，不许跳过。

3. **安装落盘探针**（18 项，验证备份进文件夹/变体选择/回滚还原/Hold）：
   ```powershell
   $out='D:\Desktop\DDManager\docs\evidence\<轮次名>-landing'; New-Item -ItemType Directory -Force -Path $out | Out-Null
   $csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
   $files = @("Util.cs","Net.cs","Versions.cs","Main.cs","ConfigForm.cs","BotConfig.cs","SubsPage.cs","Templates.cs") | ForEach-Object { Join-Path "D:\Desktop\DDManager\DDbot管理器" $_ }
   & $csc /nologo /target:exe /main:DDBOTManagerTests.InstallLandingProbe /platform:anycpu /optimize+ /codepage:65001 "/out:$out\probe.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll $files "D:\Desktop\DDManager\DDbot管理器\tests\InstallLandingProbe.cs"
   & "$out\probe.exe" "$out\sandbox"
   ```
   FAIL=0 才算过。

4. **UI 几何 + 下拉探针**（可选，短暂弹窗约 10 秒）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File 'D:\Desktop\DDManager\DDbot管理器\tests\build-ui-fixture.ps1' -OutputDirectory 'D:\Desktop\DDManager\docs\evidence\<轮次名>-ui'
   # 启动 fixture（无 Mutex，可与用户实例并存）→ probe-combobox.ps1 读条目数/弹窗尺寸 → 关闭
   ```
   判据：条目统一 3 行高、弹窗 DDBOT≈596px、五页签无控件溢出（页内可用高 = tab高−33）。

## 纪律

- **绝不** `Stop-Process -Name DDBOTManager`（会杀用户实例）；只杀自己按 PID 启动的进程。
- 不碰用户真实 `ddbot-manager.ini`、`DDBOT\`、`NapCat\`；沙箱自造 ini。
- 证据目录不可覆盖；历史 PASS 不继承，每轮重跑。
- 修改 `out string` 内联声明等 C#5 限制见 AGENTS.md；主工程 /warn:0 过了不代表测试工程 /warn:4 过。
