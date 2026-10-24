# 需求书自检报告（ddbot-manager-beta-requirements-20261024，v2.2）

- 生成：`ddbot-manager-beta-requirements-20261024-selfcheck.py`（本目录可复现；只读源码与三份交付物，无任何产品修改）；工具 Zcode / GLM-5.3-Flash；Task beta-complete-requirements-docs-session
- 校验对象：`ddbot-manager-beta-requirements-20261024.md`、`.html`、`ddbot-manager-beta-controls-20261024.json` 与 `DDBOT管理器Beta/` 9 个产品源文件（基线 0060e76=产品码 8b59516；候选 95ede33 经 `git show` 只读探针核对，不修改）
- 总结论：**全部通过**（PASS 24 / FAIL 0 / INFO 2）

## 数量汇总

| 指标 | 数值 |
|---|---|
| MD 行数 | 999 |
| MD 章节(##) | 25 |
| MD 小节(###) | 46 |
| JSON 控件记录 | 260 |
| 其中弹窗/气泡类 | 100 |
| 验收条目 | 97 |
| Defaults 配置键 | 50 |
| 运行期键 | 5 |
| AC 被 JSON 引用数 | 84 |
| 控件分布（按页） | 主窗标题栏=13；主页=19；侧栏=9；备用通道与模板页=8；弹窗：Client ID 向导=7；弹窗：Device Flow=5；弹窗：Device Flow 保存失败=1；弹窗：QQ 下载失败=1；弹窗：WS 已配置=1；弹窗：YAML 中止提示=1；弹窗：YAML 修复询问=1；弹窗：一键重启确认=1；弹窗：停用/恢复配置=1；弹窗：命令速查=5；弹窗：命令速查（最终指令窗附加）=2；弹窗：安装前置提示=1；弹窗：安装确认=1；弹窗：平台登录管理=6；弹窗：恢复默认 WS=1；弹窗：手动配置提示=1；弹窗：扫码窗=8；弹窗：推特系配置=20；弹窗：教程完成=1；弹窗：教程引导=5；弹窗：教程提示=1；弹窗：教程询问=1；弹窗：模板覆盖确认=1；弹窗：注入成功=1；弹窗：注入未确认=1；弹窗：清缓存确认=1；弹窗：认主=4；弹窗：退出确认=5；弹窗：部署教程=5；弹窗：配置不完整=1；弹窗：重启归属前置=1；弹窗：首启询问=5；托盘=7；教程气泡=3；机器人订阅页=41；版本更新页=30；组件路径页=20；设置窗公共（嵌入 cfgPanel）=5；邮件凭据页=8 |
| 控件类型分布 | Button=90；CheckBox=4；ComboBox(OwnerDrawFixed)=1；ComboBox(OwnerDrawVariable)=3；Form=13；Form(嵌入,TopLevel=false)=1；GroupBox=3；Label=49；Label(Name=LoginState)=1；Label(Toast)=1；Label(多行)=2；Label(状态圆点)=1；Label+TextBox=30；ListBox=2；MessageBox=20；NumericUpDown=3；Panel(卡片)=3；Panel(状态灯)=1；Panel(状态灯,Name=PlatformIndicator_B站)=1；Panel(状态灯,Name=PlatformIndicator_YouTube)=1；Panel(状态灯,Name=PlatformIndicator_acfun)=1；Panel(状态灯,Name=PlatformIndicator_微博)=1；Panel(状态灯,Name=PlatformIndicator_推特(Twitter))=1；Panel(状态灯,Name=PlatformIndicator_斗鱼)=1；Panel(状态灯,Name=PlatformIndicator_虎牙)=1；Panel(自绘 DlPanel)=1；PictureBox=2；TabControl(页签头隐藏)=1；TextBox=4；TextBox(多行只读)=2；托盘图标=1；自绘控件=1；自绘链接=2；菜单项=10；行为区(命中拖动)=1 |

## 检查明细

| # | 检查项 | 结论 | 证据 |
|---|---|---|---|
| 1.1 | JSON 可解析 | PASS | controls=260 |
| 1.2 | 控件 ID 唯一 | PASS | unique=260/260 |
| 1.3 | 20 个必填字段零空值（len 实数清点） | PASS | REQ=20 项；空缺=无 |
| 1.7 | 文档字段数与实际一致（20，非 21） | PASS | MD 含 20=True；正文残留 21=False（附录修正表的历史引用不计）；meta field_note=20 个必填字段（len 实数清点）；不适用写  |
| 1.4 | 无“待定/以源码为准/建议值”类假占位 | PASS | 无 |
| 1.5 | position 均为实数坐标/可执行公式/声明式动态位 | PASS | 全部含坐标或明确动态位 |
| 1.6 | 可交互控件至少有一个非 N/A 动作 | PASS | 无 |
| 2.1 | 全部 JSON 控件 ID 出现在 MD | PASS | 缺失=无 |
| 2.2 | 全部 JSON 控件 ID 出现在 HTML | PASS | 缺失=无 |
| 2.3 | MD 全部章节标题在 HTML（正文未删节） | PASS | 缺失=无（72 个标题） |
| 2.4 | HTML/MD 表格行严格相等（排除分隔行后逐行 1:1） | PASS | MD 非分隔行=469；HTML <tr>=469；差=0 |
| 2.5 | MD 引用的控件 ID 都在 JSON 定义 | PASS | 幽灵 ID=无（MD 引用 260 个） |
| 3.1 | MD 验收矩阵条目数 | PASS | 定义 97 条，唯一 97 |
| 3.2 | JSON 引用的验收 ID 全部有定义 | PASS | 未定义=无（引用 84 个） |
| 3.3 | 验收矩阵未被控件直接引用条目（流程级，信息项） | INFO | ['AC-CFG-02', 'AC-LOGIN-01', 'AC-NAV-04', 'AC-NFR-01', 'AC-NFR-03', 'AC-NFR-05', 'AC-NFY-02', 'AC-NFY-04', 'AC-OWN-01', 'AC-OWN-03', 'AC-TUT-04', 'AC-UI-08', 'AC-YML-03'] |
| 4.1 | 配置键账目一致（Defaults 50 + 运行期 5 = 55 可持久化） | PASS | 源码 Defaults=50 键；MD 声明 50+5=55；旧口径（50+4/=54）残留=False |
| 4.2 | JSON 的 ini 配置键都在源码 Defaults/运行期清单内 | PASS | 未知键=无（ini 键 43 个） |
| 4.3 | Defaults 全部键在 MD §15 配置键目录中出现 | PASS | 缺失=无 |
| 4.4 | 抽查 22 个默认值与 §15 一致 | PASS | 不一致=无 |
| 5.1 | StepFlag 数字表与 FlagOf 源码一致 | PASS | 源码=[('AskHave', 1), ('N_Check', 2), ('N_InstallDD', 3), ('N_InstallNap', 4), ('N_Qr', 5), ('Connect', 6), ('V_Detect', 7), ('Owner', 8), ('N_Login', 9)]；MD=[('AskHave', 1), ('N_Check', 2), ('N_InstallDD', 3), ('N_InstallNap', 4), ('N_Qr', 5), ('Connect', 6), ('V_Detect', 7), ('Owner', 8), ('N_Login', 9)] |
| 5.2 | StepFlag 含全部 10 态（0-9；0 由 default 分支承载 Idle/Done） | PASS | 源码 case flags=[1, 2, 3, 4, 5, 6, 7, 8, 9]（0=default 分支）；MD 表含 0 行=True |
| 6.1 | HTML 无外部资源依赖 | PASS | 无外链（搜索/打印为内联 JS/CSS） |
| 6.2 | HTML 含目录/搜索/打印支持 | PASS | TOC+搜索框+@media print 均内联 |
| 7.1 | 布局坐标抽核（22 项源码字面） | PASS | 不一致=22/22 与源码一致 |
| 8.1 | bd0c08a 候选同步与规范修正已入文（10 项只读探针） | PASS | 不一致=12/12 一致 |
| 9.1 | 数量汇总 | INFO | {"MD 行数": 999, "MD 章节(##)": 25, "MD 小节(###)": 46, "JSON 控件记录": 260, "其中弹窗/气泡类": 100, "验收条目": 97, "Defaults 配置键": 50, "运行期键": 5, "AC 被 JSON 引用数": 84} |

## 检查方法说明

1. JSON：解析后逐条校验 20 个必填字段非空、ID 唯一、无“待定/以源码为准/建议值”占位、position 含实数坐标或明确动态位、可交互控件至少一个非 N/A 动作。
2. 覆盖：JSON 全部控件 ID 必须在 MD 与 HTML 出现；MD 全部章节标题必须在 HTML 出现；MD 引用的精确控件 ID 必须在 JSON 有定义。
3. 表格等价（严格）：MD 表格行按“排除 |---| 分隔行后的每一行”计数，HTML 按同一转换器生成的 <tr> 计数，两者必须逐行 1:1 相等（表格内 \| 转义由转换器还原为字面竖线，不产生虚行）。
4. 验收：JSON acceptance_ids 必须全部定义于 MD §20 验收矩阵。
5. 配置键：直接从 Util.cs Defaults 数组正则提取 50 键逐一比对；账目统一为 Defaults 50 + 运行期 5（AvatarStyle/CloseAction/TutorialStep/Onboarded/NapCatWsToken，其中 NapCatWsToken 不在 Defaults、由订阅页首写落盘）= 55 可持久化键；MD 不得残留 50+4/54 旧口径。
6. StepFlag 从 Onboarding.cs FlagOf 的 case 分支提取与 §12.2 表逐值比对（10 态 0-9）。
7. 坐标抽核：22 个布局字面量直接与源码字符串比对。
8. 候选差异：对 bd0c08a 用 git show 只读提取源码，核对气泡看门狗存在、看图窗自动关闭已移除、GuideDismissed 旧路径仍在（R13 进行中，文档按规范目标书写不固化 bug）；MD 侧核对离线无码/延迟出码/旧会话验收、现状即定版撤销、字段数 20、附录 C。
9. HTML：无外部 src/href 资源；TOC/搜索/打印均为内联实现。

## 仍需人工/真机确认（非文档缺陷，产品验收层面）

- 完整主窗原生走查（C 类证据）与真人扫码/实发邮件（D 类）未执行，见需求书 §21。
- 候选状态（bd0c08a，正式回执未出）：气泡收尾已修（受控原生 3 PASS）；外部看图窗自动关闭整体移除；R13（无码不推进）修复进行中——exact bd0 1 FAIL 证据在案，不得当已定实现。
- 未证项不变：完整主窗原生走查（C 类）、真人扫码/实发邮件（D 类）。
- 本报告人类阅读视角不足：跨章依赖（ApplyPlatformLogin 见 §10/§13/§14）仍需跳转，附录 C 任务索引已缓解但索引条目与正文的对应靠人工维护。
- agent 从零复建视角不足：R13 修复后的 GuideDismissed 最终实现未定稿（本文按规范目标书写当前 ONLINE 唯一判据）；候选语义行号待回执后补齐；气泡看门狗 500ms 周期与回调校验细节以源码为准。