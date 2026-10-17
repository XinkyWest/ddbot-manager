# 执行者首次接入任务

1. 查同目录 agent-workspaces.json，使用自己 Tool 对应的绝对工作目录打开项目。不要继续编辑 D:/Desktop/DDManager 主目录。
2. 阅读新目录 AGENTS.md、docs/agent-collaboration.md，以及主目录 AGENTS.md 的最新项目约束；主目录只读。
3. 回报 git rev-parse --show-toplevel、git branch --show-current、git rev-parse HEAD 和实际界面显示的模型。核实剩余额度/请求可用性；不能只凭用户提供的活动信息宣称有额度。
4. 当前任务仅为接入确认：不改产品、不运行真实组件、不复制用户配置、不杀进程、不购买、不推送。可以在自己的 docs/ 下写工具接入确认，使用 Tool/Model/Task/Evidence 提交，再把提交哈希交给 Codex。实际模型无法核实时写 unknown。
5. Codex 审查确认后再接实施任务；每个新任务从 Codex 指定的已验收基线分出自己的任务分支。未经审查不得自行合并 main。

若 GLM 额度不足，用户已允许尝试配置好的 MiniMax；WorkBuddy 可使用实际可用的 DeepSeek。两者不足再检查 D:/FreeLLMAPI，但外部模型和隐私边界必须先核实。失败时保存接续说明，不无限重试。
