# 执行者 CLI 接入（2026-10-17）

无需模拟客户端输入框。CLI 是独立会话，不等于向原桌面聊天发消息。

## Zcode：已验证文本、附件、工具执行与提交

- Node：C:/Program Files/nodejs/node.exe
- CLI：D:/Program Files (x86)/ZCode/resources/glm/zcode.cjs（0.16.9）
- 需要同时设置进程级 ZCODE_BUILTIN_PROVIDER_CONFIG_FILE 指向 resources/config/provider/zcode-builtin.json，以及 ZCODE_PERSONAL_PROVIDER_CONFIG_FILE 指向 ~/.zcode/v2/provider_config.json。仅设置一个不是完整接入；不需要修改账号或购买额度。
- --cwd 固定执行目录，--prompt 直接接任务，--attach 可重复传本地附件。权限模式显式指定，适配器默认 plan；实施任务可明确选择 edit/yolo。
- 本次最小调用返回 ZCODE_CLI_OK；随后在 zcode/workspace 完成接入确认，提交 02c5af23262ebae175906c5085ec1878f344aa2e，只增加 docs/zcode-onboarding-ack.md，工作区干净。
- 图像附件使用现有合成配置截图，识别导航指示色 #7A77BB，具备实际文件与像素读取证据。不能据此保证所有模型都有原生视觉能力。
- 实际模型 MiniMax-M3.1-Flash-Preview，运行元数据与执行者记录一致。只能证明本次请求可用；没有验证剩余额度、免费属性和重置时间。

## WorkBuddy：内置 CLI 已定位，模型调用仍需登录

- 有效入口：D:/Program Files (x86)/WorkBuddyAI/resources/app.asar.unpacked/cli/dist/codebuddy-lite-wb.mjs
- 不使用 cli/bin/codebuddy：该通用入口引用 ../dist/codebuddy，在当前桌面打包中不存在。
- 有效入口 --help 成功，支持 --print、--model、--input-format、--output-format、--permission-mode 等。官方参考：https://www.codebuddy.cn/docs/cli/cli-reference
- 以 deepseek-v4.1-flash、无工具、无 MCP 的最小请求实测，返回 Authentication required。桌面已登录不代表这个 CLI 有可用认证；没有提取桌面凭据、绕过登录或购买。
- 需通过官方 CLI 登录或产品支持的账号接入完成认证。尚未验证 WorkBuddy CLI 的业务执行、额度和图片输入；适配器明确拒绝其附件，避免假称支持。

## 适配器用法

```text
node tools/invoke-executor.mjs zcode TASK.md --mode plan
node tools/invoke-executor.mjs zcode TASK.md --mode edit screenshot.png
node tools/invoke-executor.mjs workbuddy TASK.md --mode plan
```

适配器从 docs/agent-workspaces.json 获取隔离目录，不经 shell 拼接命令；不保存密钥，不改全局模型设置。单次五分钟截止，只终止自己启动的直接子进程；不按名称停止进程。WorkBuddy 即使错误地以退出码0返回“需要登录”，适配器也会改为退出码3。进程可能启动的后台任务不在此超时清理保证内，任务书仍须禁止无限后台运行。

具体任务仍要限制修改范围、证据和完成条件，不能把能调用 CLI 当作任务验收通过。UI 自动输入路线尚未恢复，本轮未改客户端数据库或注入窗口。

适配器端到端测试：node tools/invoke-executor.mjs zcode 临时任务文件 --mode plan，实际返回 ZCODE_ADAPTER_OK，退出码0；node --check 语法检查通过。图片与提交链路另由02c5af2验证，未将WorkBuddy认证失败记为成功。

## 官方完整CLI登录准备（2026-10-17）
WorkBuddy内置精简CLI实测 /login 仍返回Authentication required，不能把通用文档的登录流程直接套到它。已按腾讯官方quickstart的npm包安装独立 @tencent-ai/codebuddy-code@2.168.2 到 C:/Users/Xinky/.codex/tools/codebuddy-cli，--version通过。tools/login-codebuddy.cmd 打开交互登录，认证保存在独立 C:/Users/Xinky/.codex/executors/codebuddy-auth，避免覆盖WorkBuddy配置。已启动用户可操作的登录窗口，等待用户完成授权；不采集密码或验证码。完整CLI属于CodeBuddy，不据此宣称WorkBuddy活动额度共享；授权后先验证实际模型、免费属性/额度与调用，再决定是否切换适配器。当前适配器仍使用原WorkBuddy精简入口，没有偷偷改账号路由。

## 用户完成登录后的验证
官方完整CodeBuddy CLI使用独立profile请求成功，返回CODEBUDDY_AUTH_OK，模型deepseek-v4.1-flash，session 01a14939-a252-79cd-a6bf-028a3f0975bc。返回total_cost_usd=0，但实际usage.credit=0.13；不能据美元字段断言免费。WorkBuddy内置精简CLI用该profile仍返回Authentication required，说明登录未复用于它。适配器新增codebuddy选项指向已验证的完整CLI，WorkBuddy原路由保持未认证；CodeBuddy借用执行目录作为串行替代槽，实施前必须分任务分支，不能与WorkBuddy同时写。未购买、未修改桌面账号、未提取凭据。

## WorkBuddy桌面会话已完成接入（2026-10-17）
用户提供桌面回执导出，Codex独立核实workbuddy/workspace提交4bf96fa存在、只新增执行协议和接入回执、工作区干净，已审查合入main为4b4b2d2。WorkBuddy桌面会话能执行自己worktree任务，不依赖CLI认证。默认采用主目录docs/<slug>-task.md计划→任务分支提交+docs/workbuddy-<slug>-result.md→Codex审查。不能自动收到桌面完成通知；CLI失效/端口强制要求等断言尚缺原因证据，已在docs/workbuddy-handoff-confirmation-task.md要求限定表述。没有新建桥接或后台轮询。
