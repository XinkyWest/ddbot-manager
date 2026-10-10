---
name: ddbot-eyes
description: 无视觉模型的"眼睛"——验证 DDBOT 管理器 WinForms UI 时，用 windows-computer-use MCP 的 OCR/UIA + 项目像素判定探针，把截图变成结构化文字结论。适用于 DeepSeek 等无视觉模型。
---

# DDBOT 管理器无视觉 UI 验收（ddbot-eyes）

无视觉模型看不了截图。本 skill 把"看"拆成三种**可读结论**，全部输出文字/JSON。

## 前置

- `windows-computer-use` MCP 已连接（用户级配置，uv 运行 `~/.zcode/mcp/windows-computer-use-mcp`）。
  核心工具：`automation_windows`（枚举窗口）、`automation_elements`（UIA 树+文本）、截图+OCR 类工具。
- 项目探针脚本：`D:\Desktop\DDManager\DDbot管理器\tests\`（经 windows-cli MCP 的 PowerShell 调用）。

## 三种"看"法（按优先级）

### 1. UIA 结构化文本（首选，最快最准）
用 MCP 的 `automation_elements` 读目标窗口：按钮/文本框/状态行的文字与坐标直接可读。
WinForms 控件文本（状态行版本号、日志框内容、Label）UIA 全部可读——**验证"版本号是否显示正确"
这类文本需求，UIA 就是标准答案**，不需要截图。

### 2. 控件自报指标（下拉/布局专用，项目探针）
- `tests/probe-combobox.ps1 -ProcessId <pid> -ComboOccurrence <n>` → 条目数、每条高度、弹窗宽高
  （判断"列表只剩1条"/"高度是否3行"不用截图）。
- `tests/build-ui-fixture.ps1` → 合成数据窗口 + geometry JSON（控件越界检测）。

### 3. 截图 + OCR + 像素判定（UIA 看不到的自绘内容）
版本下拉是 OwnerDraw 自绘——UIA 树里没有绘制的文字。此时：
1. 用 MCP 截图工具或 `tests/capture-dropdown-by-send.ps1`（CB_SHOWDROPDOWN 展开后抓原生像素 PNG）。
2. MCP 的 OCR 工具提取 PNG 文字（含中文）→ 得到"OCR 认为画面上有什么字"。
3. **像素级裁切判定**（OCR 不做这个）：光栅化 PNG，找每条目区域内"最下方文字像素行"，
   判据 = 文字底边 ≤ 条目边界 - 3px（bug74 定版判据）。此判定脚本的输出是 PASS/FAIL JSON。

## 无视觉验收语义（硬规矩）

- OCR/像素判定/控件指标是**结论来源**；模型不得声称"我看到了"，要说"OCR 提取到…/像素判定为…"。
- OCR 对自绘小字号可能错字——**文本内容以 UIA/控件指标为准，OCR 只证明"有字且可见"**。
- 三维下拉判据不变：①条目内文字不裁（像素判定）②右侧日期列有内容（OCR/像素）③弹窗高 ≥ 内容总高
  （probe-combobox）。
- 视觉类改动最终验收必须抓**真实弹出窗口**原生像素（ComboLBox 独立 HWND），离屏桩不作数（bug71~76）。
- 结论模板："已定位/已修复/已回归（自动化）/待用户目检"——OCR 无法替代用户对美观度的最终确认。

## 已知边界

- MCP 能控制整个桌面（点击/输入）——只用于只读验证与明确授权的操作；杀进程只许按 PID 杀自己启动的。
- 修复 UI 后让用户重启管理器目检一次（美观度/字体渲染的最终裁量在人）。
