# 最大化测试轮 — 主智能体部分结果（2026-10-10）

状态：进行中（3 个后台智能体：白盒审计 / 红队对抗 / 文档一致性审计，完成后补入本报告）

## 主智能体（协调者）执行结果

| 组 | 内容 | 结果 |
|---|---|---|
| 隔离回归 | 57 项（日志/ZIP/配置/网络/模板/IO/安全/安装/作业/授权/WS/下载） | **57/57 PASS** → `max-test-20261010-regression/results.json` |
| 安装落盘探针 | 18 项（变体选择/备份文件夹/目录清空/回滚还原/Hold） | **18/18 PASS（FAIL=0）** → `max-test-20261010-landing/probe-result.txt` |
| 下拉行为探针 | DDBOT 11 条 / NapCat 100 条 / QQ 6 条；弹窗 540×288 / 540×1280 / 540×158；与设计一致 | **PASS**（硬数据，未用截图）→ `max-test-20261010-ui/sandbox` |
| 五页签几何 | 146 控件逐页比对，无溢出；工作集 36.7MB | **PASS** |
| 资源 | 合成 UI 工作集 36.7~44.4MB（低配服务器友好区间） | 记录 |

## 备份确认（用户要求，先于一切测试）

用户真实配置已备份至 `D:\Desktop\DDManager\config-backup-20261010-231029\`：
- ddbot-manager.ini（1315B）、application.yaml（15160B）、.lsp.db
- NapCat config 四件（napcat.json / napcat_1073536257.json / onebot11_1073536257.json / webui.json）
- build-manifest.txt
- 清单与 SHA-256：`backup-manifest.json`；MISSING 1 项 = DDBOT/notify.conf（本就不存在，非丢失）
- DDBOT/template 下无 .tmpl 文件（模板尚未安装到该目录，属现状记录非备份失败）

## 执行纪律

- 全程未删除/未修改用户真实配置与组件目录（备份仅只读复制）
- 回归与探针全部在 docs/evidence/* 新目录沙箱内；UI fixture 窗口存在 <10 秒即关闭
- 未动外网（回归/探针不联网）

## 后台智能体结果（全部完成）

- **白盒审计**（audit-whitebox-20261010.md）：5 缺陷（D1/D2 致命、D3 中高、D4 中低、D5 低）+ 10 项核实无问题。D1=DDBOT 无缓存安装失效（上轮引入）、D2=NapCat 目录备份不可见导致回滚失效+磁盘累积。**全部修复**。
- **文档一致性审计**（audit-docs-consistency-20261010.md）：全部硬数字与证据吻合、manifest 哈希=当前源码、243 TC 全字段、230 REQ 100% 追溯、隐私零命中；12 条措辞级不一致（U1~U12）已全修。
- **红队对抗**（redteam-20261010/report.md，47 断言）：**R1~R6 全 PASS、0 FAIL**；另抓 5 真实问题（F2 中危：毒化 ini 乱码路径建到盘根；F3/F4 引号主目录英文异常/吞错；F1' 备份正则过松；F5 同名备份合并）——**全部修复**。
- 修复后最终回归：**62/62**（新增 AUTO-INS-011~014、AUTO-CFG-006）→ `final-max-20261010/results.json`；落盘探针 18/18 → `auditfix-20261010-landing/sandbox/`。
- 遗留：R6 的 TEMP 满/UNC 场景 SKIPPED（需管理员配额/沙箱纪律），已在红队报告注明等价覆盖方式。
