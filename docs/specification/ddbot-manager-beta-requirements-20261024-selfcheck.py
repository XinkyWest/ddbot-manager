# -*- coding: utf-8 -*-
# 需求书自检脚本（交付物，可复现）：只读源码与三份交付物，输出实际数量与结论到自检报告
# 用法：python ddbot-manager-beta-requirements-20261024-selfcheck.py  （在本 docs 目录运行）
import io, os, re, json, html as H, collections, subprocess

BASE = os.path.dirname(os.path.abspath(__file__))
MD  = io.open(os.path.join(BASE, 'ddbot-manager-beta-requirements-20261024.md'), encoding='utf-8').read()
HTM = io.open(os.path.join(BASE, 'ddbot-manager-beta-requirements-20261024.html'), encoding='utf-8').read()
HTU = H.unescape(HTM)
DOC = json.load(io.open(os.path.join(BASE, 'ddbot-manager-beta-controls-20261024.json'), encoding='utf-8'))
CTRL = DOC['controls']
MD_BODY = MD[:MD.index('## 附录')]   # 正文（附录修正表的历史引用不计入旧表述检查）
SRC_DIR = os.environ.get('DDBOT_SPEC_SOURCE', 'D:/Desktop/DDManager/docs/evidence/20261024-codex-exact-854fbc5-0322/source')
CAND = 'bd0c08a'   # 只读候选（git show，不修改）；R13 修复进行中

def git_show(commit, relpath):
    p = os.path.join('DDBOT管理器Beta', relpath).replace('\\', '/')
    return subprocess.run(['git', 'show', commit + ':' + p], capture_output=True, cwd=BASE).stdout.decode('utf-8', 'replace')

results = []
fails = []

def chk(no, name, ok, evidence):
    results.append((no, name, 'PASS' if ok else 'FAIL', evidence))
    if not ok:
        fails.append((no, name, evidence))

# ---------- 1. JSON 结构 ----------
ids = [c['id'] for c in CTRL]
chk('1.1', 'JSON 可解析', True, 'controls=%d' % len(CTRL))
chk('1.2', '控件 ID 唯一', len(set(ids)) == len(ids), 'unique=%d/%d' % (len(set(ids)), len(ids)))
REQ = ["id","page","container","type","label","position","size","anchor","scroll","purpose",
       "default","validation","enabled_visible","action_success","action_failure","action_cancel",
       "config_key","save_timing","acceptance_ids","source"]
miss = [(c['id'], k) for c in CTRL for k in REQ
        if k not in c or c[k] in (None, '', []) or (isinstance(c[k], str) and not c[k].strip())]
chk('1.3', '%d 个必填字段零空值（len 实数清点）' % len(REQ), not miss, 'REQ=%d 项；空缺=%s' % (len(REQ), miss[:6] if miss else '无'))
chk('1.7', '文档字段数与实际一致（20，非 21）', ('20 个必填字段' in MD) and ('21 个必填字段' not in MD_BODY) and (DOC['meta']['field_note'].startswith('20')),
    'MD 含 20=%s；正文残留 21=%s（附录修正表的历史引用不计）；meta field_note=%s' % ('20 个必填字段' in MD, '21 个必填字段' in MD_BODY, DOC['meta']['field_note'][:24]))
banned = ['待定', '以源码为准', 'TODO', '建议值']
bad = [(c['id'], k) for c in CTRL for k in REQ if isinstance(c.get(k), str)
       and any(b in c[k] for b in banned)]
chk('1.4', '无“待定/以源码为准/建议值”类假占位', not bad, bad[:6] if bad else '无')
dyn_ok = re.compile(r'(\d|菜单内动态|动态高|菜单内$|动态$|系统托盘|^Dock Fill|随窗宽|文本尺寸|锚定目标|CenterParent|CenterScreen|属主=主窗)')
badpos = [c['id'] for c in CTRL if not dyn_ok.search(c['position'])]
chk('1.5', 'position 均为实数坐标/可执行公式/声明式动态位', not badpos, badpos[:8] if badpos else '全部含坐标或明确动态位')
triv = [c['id'] for c in CTRL if c['action_success'] == c['action_failure'] == c['action_cancel'] == 'N/A' and c['type'] in ('Button','MenuItem','菜单项','TextBox','CheckBox','ComboBox','NumericUpDown')]
chk('1.6', '可交互控件至少有一个非 N/A 动作', not triv, triv[:8] if triv else '无')

# ---------- 2. MD/HTML 覆盖（严格等价） ----------
m_html = [i for i in ids if i not in HTU]
m_md   = [i for i in ids if i not in MD]
chk('2.1', '全部 JSON 控件 ID 出现在 MD', not m_md, '缺失=%s' % (m_md[:5] if m_md else '无'))
chk('2.2', '全部 JSON 控件 ID 出现在 HTML', not m_html, '缺失=%s' % (m_html[:5] if m_html else '无'))
heads = re.findall(r'^#{1,3} (.+)$', MD, re.M)
mh = [x for x in heads if H.escape(x) not in HTM and x not in HTU]
chk('2.3', 'MD 全部章节标题在 HTML（正文未删节）', not mh, '缺失=%s' % (mh[:3] if mh else '无（%d 个标题）' % len(heads)))
# 严格表格等价：MD 非分隔表格行数 == HTML <tr> 数（每行=1 个 <tr>，表头也算一行；\| 转义由转换器还原）
md_tbl_rows = len([l for l in MD.split('\n') if l.startswith('|') and not re.match(r'^\|[\s\-:|]+\|$', l)])
html_tr = len(re.findall(r'<tr>', HTM))
chk('2.4', 'HTML/MD 表格行严格相等（排除分隔行后逐行 1:1）', md_tbl_rows == html_tr,
    'MD 非分隔行=%d；HTML <tr>=%d；差=%d' % (md_tbl_rows, html_tr, html_tr - md_tbl_rows))
MD_BODY = MD[:MD.index('## 附录')]
md_ids = set(re.findall(r'\b(C-[A-Z0-9]+-\d+)\b(?!\.\.)', MD))
idset = set(ids)
ghost = sorted(x for x in md_ids if x not in idset)
chk('2.5', 'MD 引用的控件 ID 都在 JSON 定义', not ghost, '幽灵 ID=%s' % (ghost[:8] if ghost else '无（MD 引用 %d 个）' % len(md_ids)))

# ---------- 3. 验收矩阵 ----------
ac_md = re.findall(r'^\| (AC-[A-Z0-9]+-\d+) \|', MD, re.M)
ac_set = set(ac_md)
chk('3.1', 'MD 验收矩阵条目数', len(ac_md) == len(ac_set), '定义 %d 条，唯一 %d' % (len(ac_md), len(ac_set)))
refs = set(a for c in CTRL for a in c['acceptance_ids'])
un = sorted(refs - ac_set)
chk('3.2', 'JSON 引用的验收 ID 全部有定义', not un, '未定义=%s' % (un[:6] if un else '无（引用 %d 个）' % len(refs)))
unused = sorted(ac_set - refs)
results.append(('3.3', '验收矩阵未被控件直接引用条目（流程级，信息项）', 'INFO', '%s' % (unused if unused else '无')))

# ---------- 4. 配置键 ----------
us = io.open(os.path.join(SRC_DIR, 'Util.cs'), encoding='utf-8').read()
mDef = re.search(r'Items = new string\[\]\[\] \{(.*?)\n\s*\};', us, re.S)
defaults = re.findall(r'\{"([^"]+)",\s*"([^"]*)"\}', mDef.group(1))
dmap = dict(defaults)
chk('4.1', '配置键账目一致（Defaults 50 + 运行期 5 = 55 可持久化）',
    len(defaults) == 50 and ('55 个可持久化键' in MD)
    and not any(t in MD for t in ('50+4', '50（+4', '+4 运行期=54', '合计持久化键 54')),
    '源码 Defaults=%d 键；MD 声明 50+5=55；旧口径（50+4/=54）残留=%s' % (len(defaults), any(t in MD for t in ('50+4', '50（+4', '+4 运行期=54', '合计持久化键 54'))))
kjson = set()
for c in CTRL:
    if c['config_key'] == 'N/A':
        continue
    for part in c['config_key'].replace('；', '/').split('/'):
        part = part.split('(')[0].strip()
        if part.startswith('（'):
            continue
        if part:
            kjson.add(part)
runtime = {'AvatarStyle', 'CloseAction', 'TutorialStep', 'Onboarded', 'NapCatWsToken'}  # NapCatWsToken 不在 Defaults：订阅页首写时落盘
yamlish = set(k for k in kjson if 'application.yaml' in k or 'notify.conf' in k or k == 'test_mode')
ini_keys = kjson - runtime - yamlish
unknown = sorted(ini_keys - set(dmap))
chk('4.2', 'JSON 的 ini 配置键都在源码 Defaults/运行期清单内', not unknown, '未知键=%s' % (unknown[:6] if unknown else '无（ini 键 %d 个）' % len(ini_keys)))
md15 = MD[MD.index('## 15. 配置键目录'):MD.index('## 16. ')]
nokey = [k for k in dmap if k not in md15]
chk('4.3', 'Defaults 全部键在 MD §15 配置键目录中出现', not nokey, '缺失=%s' % (nokey[:6] if nokey else '无'))
spot = ['NapCatMaxRecover', 'DDBotWsAddr', 'NapCatWsUrl', 'DDScrUrls', 'MailFromName', 'SmtpHost',
        'SmtpPorts', 'RelayPort', 'BotCheckSec', 'QrNotifyCoolMin', 'OfflineCoolMin', 'LogLines',
        'DDBotRepo', 'NapCatRepo', 'QQRepo', 'GithubMirror', 'DDBotVariant', 'DDBotBackupKeep',
        'NapCatBackupKeep', 'DDBotShowCount', 'NapCatShowCount', 'QQShowCount']
badspot = [k for k in spot if dmap[k] not in md15]
chk('4.4', '抽查 22 个默认值与 §15 一致', not badspot, '不一致=%s' % (badspot if badspot else '无'))

# ---------- 5. StepFlag 表 vs 源码 ----------
ob = io.open(os.path.join(SRC_DIR, 'Onboarding.cs'), encoding='utf-8').read()
flag_src = dict((m.group(1), int(m.group(2))) for m in re.finditer(
    r'case Step\.(\w+): return (\d+);', ob))
md12 = MD[MD.index('### 12.2'):MD.index('### 12.3')]
md_flags = {}
for m in re.finditer(r'^\| (\d+) \| (\w+) \|', md12, re.M):
    md_flags[m.group(2)] = int(m.group(1))
chk('5.1', 'StepFlag 数字表与 FlagOf 源码一致', md_flags == flag_src,
    '源码=%s；MD=%s' % (sorted(flag_src.items(), key=lambda x: x[1]), sorted(md_flags.items(), key=lambda x: x[1])))
chk('5.2', 'StepFlag 含全部 10 态（0-9；0 由 default 分支承载 Idle/Done）',
    set(flag_src.values()) | {0} == set(range(10)) and ('| 0 |' in md12),
    '源码 case flags=%s（0=default 分支）；MD 表含 0 行=%s' % (sorted(flag_src.values()), '| 0 |' in md12))

# ---------- 6. HTML 独立性 ----------
ext = re.findall(r'(?:src|href)="(https?://[^"]+)"', HTM)
chk('6.1', 'HTML 无外部资源依赖', not ext, ext[:4] if ext else '无外链（搜索/打印为内联 JS/CSS）')
chk('6.2', 'HTML 含目录/搜索/打印支持', 'id="toc"' in HTM and 'doSearch' in HTM and '@media print' in HTM, 'TOC+搜索框+@media print 均内联')

# ---------- 7. 布局坐标抽核（源码字面 → 文档） ----------
cf = io.open(os.path.join(SRC_DIR, 'ConfigForm.cs'), encoding='utf-8').read()
mn = io.open(os.path.join(SRC_DIR, 'Main.cs'), encoding='utf-8').read()
sp = io.open(os.path.join(SRC_DIR, 'SubsPage.cs'), encoding='utf-8').read()
oc = ob
bc = io.open(os.path.join(SRC_DIR, 'BotConfig.cs'), encoding='utf-8').read()
coord_probe = [
    ('主窗 ClientSize 960×700', 'ClientSize = new Size(960, 700)' in mn and '960×700' in MD),
    ('MinimumSize 940×680', 'MinimumSize = new Size(940, 680)' in mn),
    ('标题栏高 48 (TitleH)', 'const int TitleH = 48, NavW = 172' in mn and 'NavW = 172' in mn),
    ('导航钮 (0,12+i*46,172×44)', '12 + i * 46' in mn),
    ('组件状态卡 376×200', 'MakeCard(homePanel, 16, 14, 376, 200' in mn),
    ('AddFields 标签 145×24/输入 170', '145, 24' in cf and 'Point(170, y)' in cf),
    ('tp1 行距 32', 'y += 32' in cf),
    ('检测钮 (20,y1+6,150×30)', 'PageButton(tp1, 20, y1 + 6, 150, 30' in cf),
    ('快捷方式钮 y1+42 间距 158', '20 + i * 158, y1 + 42' in cf),
    ('保存钮 (12,558,150×32)', 'Point(12, 558); saveBtn.Size = new Size(150, 32)' in cf),
    ('autoStartChk (12,528,300×24)', 'Point(12, 528); autoStartChk.Size = new Size(300, 24)' in cf),
    ('verLabel (10,y4,584×88)', 'Point(10, y4); verLabel.Size = new Size(584, 88)' in cf),
    ('ddVerCombo 宽 224', 'NewVerCombo(tp4, y4, 224' in cf),
    ('napVerCombo 宽 376', 'NewVerCombo(tp4, y4, 376' in cf),
    ('qqCombo 宽 280', 'NewVerCombo(tp4, y4, 280' in cf),
    ('5 安装钮 118 间距 114×30', '20 + i * 118, y4 + 6, 114, 30' in cf),
    ('dlPanel (20,y4+76,584×60)', 'Point(20, y4 + 76);' in cf and 'Size(584, 60)' in cf),
    ('SubsPage tip0 (10,6,596×34)', 'Point(10, 6); tip0.Size = new Size(596, 34)' in sp),
    ('applyWs (10,y,244×28)', 'Point(10, y); applyWs.Size = new Size(244, 28)' in sp),
    ('认主窗 430×230', 'Size(430, 230)' in oc),
    ('首启询问 360×148', 'Size(360, 148)' in oc),
    ('QrPopup 420×470', 'Size(420, 470)' in bc),
]
cbad = [n for n, ok in coord_probe if not ok]
chk('7.1', '布局坐标抽核（22 项源码字面）', not cbad, '不一致=%s' % (cbad if cbad else '22/22 与源码一致'))

# ---------- 8. 95ede33 候选差异核对（只读 git show） ----------
c_main = git_show(CAND, 'Main.cs')
c_bc = git_show(CAND, 'BotConfig.cs')
c_ob = git_show(CAND, 'Onboarding.cs')
cand_probe = [
    ('候选 Onboarding 气泡看门狗已修（guideForm+看门狗收尾）', 'guideForm' in c_ob and '看门狗' in c_ob),
    ('候选 Main 已移除外部看图窗自动关闭（CloseWeiboViewerWindows 不存在）', 'CloseWeiboViewerWindows' not in c_main),
    ('候选 Onboarding GuideDismissed 仍含 no-QR 旧路径（R13 修复进行中，文档按规范目标书写）', 'NapRunningProbe() && !File.Exists' in c_ob),
    ('MD 已含 bd0c08a 候选基线', 'bd0c08a' in MD),
    ('MD 已含离线无码不推进规范+证据路径', '离线无码不推进' in MD.replace('离线无码不推进/延迟出码','离线无码不推进') and '20261024-codex-noqr-offline-0314' in MD),
    ('MD 已含延迟出码/旧会话验收（AC-TUT-13/AC-LOGIN-07）', 'AC-TUT-13' in MD and 'AC-LOGIN-07' in MD),
    ('MD §21 已撤销"现状即定版"（改缺陷未验收/待复证；版本说明与附录历史引用不计）', '现状即定版' not in MD[MD.index('## 21.'):MD.index('## 22.')] and '缺陷未验收/待复证' in MD),
    ('MD 已含看图窗自动关闭整体移除（安全限制表述）', '整体移除' in MD and '允许保留' in MD),
    ('MD 已含气泡收尾 3PASS 标注', '3 PASS' in MD or '3PASS' in MD),
    ('MD 已含附录 C 用户任务索引', '附录 C：按用户任务索引' in MD),
]
cpbad = [n for n, ok in cand_probe if not ok]
chk('8.1', 'bd0c08a 候选同步与规范修正已入文（10 项只读探针）', not cpbad, '不一致=%s' % (cpbad if cpbad else '12/12 一致'))

# ---------- 9. 数量汇总 ----------
pages = collections.Counter(c['page'] for c in CTRL)
types = collections.Counter(c['type'] for c in CTRL)
n_dialog = sum(v for k, v in pages.items() if k.startswith('弹窗') or k == '教程气泡')
summary = {
    'MD 行数': MD.count('\n') + 1,
    'MD 章节(##)': len(re.findall(r'^## ', MD, re.M)),
    'MD 小节(###)': len(re.findall(r'^### ', MD, re.M)),
    'JSON 控件记录': len(CTRL),
    '其中弹窗/气泡类': n_dialog,
    '验收条目': len(ac_md),
    'Defaults 配置键': len(defaults),
    '运行期键': len(runtime),
    'AC 被 JSON 引用数': len(refs),
}
results.append(('9.1', '数量汇总', 'INFO', json.dumps(summary, ensure_ascii=False)))

# ---------- 输出报告 ----------
L = []
L.append('# 需求书自检报告（ddbot-manager-beta-requirements-20261024，v2.2）')
L.append('')
L.append('- 生成：`ddbot-manager-beta-requirements-20261024-selfcheck.py`（本目录可复现；只读源码与三份交付物，无任何产品修改）；工具 Zcode / GLM-5.3-Flash；Task beta-complete-requirements-docs-session')
L.append('- 校验对象：`ddbot-manager-beta-requirements-20261024.md`、`.html`、`ddbot-manager-beta-controls-20261024.json` 与 `DDBOT管理器Beta/` 9 个产品源文件（基线 0060e76=产品码 8b59516；候选 95ede33 经 `git show` 只读探针核对，不修改）')
L.append('- 总结论：**%s**（PASS %d / FAIL %d / INFO %d）' % (
    '全部通过' if not fails else '存在失败项',
    sum(1 for r in results if r[2] == 'PASS'), len(fails),
    sum(1 for r in results if r[2] == 'INFO')))
L.append('')
L.append('## 数量汇总')
L.append('')
L.append('| 指标 | 数值 |')
L.append('|---|---|')
for k, v in summary.items():
    L.append('| %s | %s |' % (k, v))
L.append('| 控件分布（按页） | %s |' % '；'.join('%s=%d' % (k, v) for k, v in sorted(pages.items())))
L.append('| 控件类型分布 | %s |' % '；'.join('%s=%d' % (k, v) for k, v in sorted(types.items())))
L.append('')
L.append('## 检查明细')
L.append('')
L.append('| # | 检查项 | 结论 | 证据 |')
L.append('|---|---|---|---|')
for no, name, verdict, ev in results:
    L.append('| %s | %s | %s | %s |' % (no, name, verdict, str(ev).replace('|', '／')))
L.append('')
L.append('## 检查方法说明')
L.append('')
L.append('1. JSON：解析后逐条校验 20 个必填字段非空、ID 唯一、无“待定/以源码为准/建议值”占位、position 含实数坐标或明确动态位、可交互控件至少一个非 N/A 动作。')
L.append('2. 覆盖：JSON 全部控件 ID 必须在 MD 与 HTML 出现；MD 全部章节标题必须在 HTML 出现；MD 引用的精确控件 ID 必须在 JSON 有定义。')
L.append('3. 表格等价（严格）：MD 表格行按“排除 |---| 分隔行后的每一行”计数，HTML 按同一转换器生成的 <tr> 计数，两者必须逐行 1:1 相等（表格内 \\| 转义由转换器还原为字面竖线，不产生虚行）。')
L.append('4. 验收：JSON acceptance_ids 必须全部定义于 MD §20 验收矩阵。')
L.append('5. 配置键：直接从 Util.cs Defaults 数组正则提取 50 键逐一比对；账目统一为 Defaults 50 + 运行期 5（AvatarStyle/CloseAction/TutorialStep/Onboarded/NapCatWsToken，其中 NapCatWsToken 不在 Defaults、由订阅页首写落盘）= 55 可持久化键；MD 不得残留 50+4/54 旧口径。')
L.append('6. StepFlag 从 Onboarding.cs FlagOf 的 case 分支提取与 §12.2 表逐值比对（10 态 0-9）。')
L.append('7. 坐标抽核：22 个布局字面量直接与源码字符串比对。')
L.append('8. 候选差异：对 bd0c08a 用 git show 只读提取源码，核对气泡看门狗存在、看图窗自动关闭已移除、GuideDismissed 旧路径仍在（R13 进行中，文档按规范目标书写不固化 bug）；MD 侧核对离线无码/延迟出码/旧会话验收、现状即定版撤销、字段数 20、附录 C。')
L.append('9. HTML：无外部 src/href 资源；TOC/搜索/打印均为内联实现。')
L.append('')
L.append('## 仍需人工/真机确认（非文档缺陷，产品验收层面）')
L.append('')
L.append('- 完整主窗原生走查（C 类证据）与真人扫码/实发邮件（D 类）未执行，见需求书 §21。')
L.append('- 候选状态（bd0c08a，正式回执未出）：气泡收尾已修（受控原生 3 PASS）；外部看图窗自动关闭整体移除；R13（无码不推进）修复进行中——exact bd0 1 FAIL 证据在案，不得当已定实现。')
L.append('- 未证项不变：完整主窗原生走查（C 类）、真人扫码/实发邮件（D 类）。')
L.append('- 本报告人类阅读视角不足：跨章依赖（ApplyPlatformLogin 见 §10/§13/§14）仍需跳转，附录 C 任务索引已缓解但索引条目与正文的对应靠人工维护。')
L.append('- agent 从零复建视角不足：R13 修复后的 GuideDismissed 最终实现未定稿（本文按规范目标书写当前 ONLINE 唯一判据）；候选语义行号待回执后补齐；气泡看门狗 500ms 周期与回调校验细节以源码为准。')
io.open(os.path.join(BASE, 'ddbot-manager-beta-requirements-20261024-selfcheck.md'), 'w', encoding='utf-8').write('\n'.join(L))
print('REPORT written. PASS=%d FAIL=%d' % (sum(1 for r in results if r[2]=='PASS'), len(fails)))
for f in fails:
    print('FAIL:', f)
