# -*- coding: utf-8 -*-
"""2026-10-11 清理：过时构建/日志删除，历史文档归档到 docs/archive/。
白名单驱动——只动清单内路径，其余一律不碰（尤其 ddbot-manager.ini / DDBOT / NapCat / config-backup）。"""
import shutil, hashlib, json, pathlib, time

root = pathlib.Path(r'D:\Desktop\DDManager')
archive = root / 'docs' / 'archive'
archive.mkdir(parents=True, exist_ok=True)

DELETE = [
    r'DDbot管理器\DDBOTManager_prev-20261011-005857.exe',
    r'DDbot管理器\DDBOTManager_prev-20261011-010943.exe',
    r'DDbot管理器\DDBOTManager_prev-20261011-012111.exe',
    r'DDbot管理器\manager.log',
    r'ui-assert-results.txt',
    r'docs\evidence\legacy-build-20261010.exe',
    r'DDBOT\DDBOT-WSa.exe.bak',   # 42MB 旧式备份，已被 DDMbackup\DDBOT 两份新式备份取代
]
ARCHIVE = [
    r'DDbot管理器\测试执行-轮1-A.md',
    r'DDbot管理器\测试执行-轮1-B.md',
    r'DDbot管理器\测试执行-轮2-T.md',
    r'DDbot管理器\测试报告.md',
    r'DDbot管理器\测试用例-轮2.md',
    r'DDbot管理器\测试用例.md',
    r'DDbot管理器\轮次记录.md',
    r'测试用例.md',
    r'notify.bot.offline.tmpl',
    r'notify.bot.online.tmpl',
]

report = {'deleted': [], 'archived': [], 'missing': [], 'errors': []}

def sha(p):
    return hashlib.sha256(pathlib.Path(p).read_bytes()).hexdigest()[:12]

# 删除前记录哈希（可追溯）
for rel in DELETE:
    p = root / rel
    if not p.exists():
        report['missing'].append(rel); continue
    entry = {'path': rel, 'sha256_12': sha(p), 'bytes': p.stat().st_size}
    try:
        p.unlink()
        report['deleted'].append(entry)
    except Exception as e:
        report['errors'].append({'path': rel, 'err': str(e)})

# 归档（移动，保留全部内容；重名加前缀）
for rel in ARCHIVE:
    p = root / rel
    if not p.exists():
        report['missing'].append(rel); continue
    d = archive / p.name
    if d.exists():
        d = archive / (p.parent.name.replace(' ', '_') + '__' + p.name)
    try:
        shutil.move(str(p), str(d))
        report['archived'].append({'from': rel, 'to': str(d.relative_to(root))})
    except Exception as e:
        report['errors'].append({'path': rel, 'err': str(e)})

out = root / 'docs' / 'evidence' / 'cleanup-20261011.json'
out.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print('deleted:', len(report['deleted']), '| archived:', len(report['archived']),
      '| missing:', len(report['missing']), '| errors:', len(report['errors']))
for e in report['deleted']: print('  DEL %6d B  %s (%s)' % (e['bytes'], e['path'], e['sha256_12']))
for e in report['archived']: print('  ARC %s -> %s' % (e['from'], e['to']))
for e in report['missing']: print('  MISS %s' % e)
for e in report['errors']: print('  ERR %s: %s' % (e['path'], e['err']))
