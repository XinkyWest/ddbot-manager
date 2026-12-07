# 构建与回归（可复现性备忘）

本文件只记两件事：怎么编译、怎么跑回归。其它约定见仓库根 `README.md` 与 `docs/SOURCE-HISTORY.txt`。

## 1. 编译（唯一可靠方式：直调 csc）

`build.bat` 在 MSYS / Git-Bash 里**不会执行**——`cmd //c build.bat` 只打印 cmd 版本横幅就退出（`^` 续行在 MSYS 传参下失效）。必须直调 `csc.exe`，工作目录 = `src/`：

```bat
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:app.ico /platform:anycpu /optimize+ /codepage:65001 /warn:0 ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /resource:avatars\04-normal.png,DDBOTManager.Avatars.04-normal.png ^
  /resource:avatars\04-night.png,DDBOTManager.Avatars.04-night.png ^
  /resource:avatars\06-normal.png,DDBOTManager.Avatars.06-normal.png ^
  /resource:avatars\06-night.png,DDBOTManager.Avatars.06-night.png ^
  /out:DDBOTManager.exe Util.cs Net.cs Versions.cs Main.cs ConfigForm.cs BotConfig.cs SubsPage.cs Templates.cs Onboarding.cs CommandsPage.cs CommandsPageUI.cs SelfUpdate.cs
```

bash 里写成一行（去掉所有 `^`，`\` 改 `/`），效果相同：

```bash
CSC=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
"$CSC" /nologo /target:winexe /win32icon:app.ico /platform:anycpu /optimize+ /codepage:65001 /warn:0 \
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll \
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll \
  /resource:avatars/04-normal.png,DDBOTManager.Avatars.04-normal.png \
  /resource:avatars/04-night.png,DDBOTManager.Avatars.04-night.png \
  /resource:avatars/06-normal.png,DDBOTManager.Avatars.06-normal.png \
  /resource:avatars/06-night.png,DDBOTManager.Avatars.06-night.png \
  /out:DDBOTManager.exe Util.cs Net.cs Versions.cs Main.cs ConfigForm.cs BotConfig.cs SubsPage.cs Templates.cs Onboarding.cs CommandsPage.cs CommandsPageUI.cs SelfUpdate.cs
```

参考产物：**6385152 B**（R66.2 树，含 R62 + R63/R64 NapCat 修复 + R66/R66.1/R66.2 自更新与改名去噪；`DDBOTManager.exe` 带图标）。`csc` 产物字节不可复现（同源码两次编译 sha 不同、大小相同），校验只能看「大小 + 关键符号 + 行为」。

## 2. 回归

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/run-tests.ps1 -OutputDirectory <全新目录>
```

- `-OutputDirectory` **必须是不存在的目录**（已存在直接 throw，evidence 永不覆盖）。
- 整轮时间预算 `$timeoutSec = 300`（不是单例预算）。
- 干净树（向上 6 级找不到 `.workbuddy/p0-baseline/results-baseline.json`）会输出 `GATE SKIP: 未找到基线文件`，这是预期行为，不是失败。
- `AUTO-R35-020` 依赖外部官方用例清单 `docs/evidence/20261026-r35/docs/expected-command-cases.json`，该文件**不在本仓库内**，因此在干净树里恒为 FAIL，属已知项，不代表回归劣化。

## 3. 两个编码坑

1. **`run-tests.ps1` 必须带 UTF-8 BOM**。任何工具把它改写成无 BOM 之后，PowerShell 5.1 会按 GBK 解析，中文字符串里的字节会破坏引号配对，报 `Missing closing '}' in statement block` 或 `Unexpected token`。恢复办法：按 UTF-8(no BOM) 读、按 UTF-8(with BOM) 写回。
2. 自己临时写的 `.ps1` 同样加 BOM，或直接写成纯 ASCII（注释也用英文），否则中文注释会连锁破坏语法。
