// Local, shell-free adapter for installed agent CLIs. No credentials are stored here.
import { spawn } from 'node:child_process';
import { readFileSync, existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const args = process.argv.slice(2);
const tool = args.shift();
const task = args.shift();
if (!['zcode', 'workbuddy', 'codebuddy'].includes(tool) || !task || args.includes('--help')) {
  console.error('Usage: node tools/invoke-executor.mjs zcode|workbuddy|codebuddy TASK.md [--mode plan|edit|yolo] [IMAGE ...]');
  process.exit(2);
}
let mode = 'plan';
const modeAt = args.indexOf('--mode');
if (modeAt >= 0) mode = args.splice(modeAt, 2)[1];
if (!['plan', 'edit', 'yolo'].includes(mode)) throw Error('Invalid mode');
const repository = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const map = JSON.parse(readFileSync(path.join(repository, 'docs/agent-workspaces.json'), 'utf8').replace(/^\uFEFF/, ''));
const cwd = map[tool === 'zcode' ? 'Zcode' : 'WorkBuddy'].path;
const prompt = readFileSync(path.resolve(task), 'utf8').replace(/^\uFEFF/, '');
const env = { ...process.env };
let cli;
let commandArgs;
if (tool === 'zcode') {
  cli = 'D:/Program Files (x86)/ZCode/resources/glm/zcode.cjs';
  env.ZCODE_BUILTIN_PROVIDER_CONFIG_FILE = 'D:/Program Files (x86)/ZCode/resources/config/provider/zcode-builtin.json';
  env.ZCODE_PERSONAL_PROVIDER_CONFIG_FILE = path.join(process.env.USERPROFILE, '.zcode/v2/provider_config.json');
  commandArgs = [cli, '--cwd', cwd, '--mode', mode, '--prompt', prompt];
  for (const attachment of args) {
    const file = path.resolve(attachment);
    if (!existsSync(file)) throw Error('Attachment missing: ' + file);
    commandArgs.push('--attach', file);
  }
} else {
  if (args.length) throw Error('WorkBuddy attachment transport is not verified. Use Zcode for image tasks.');
  cli = tool === 'codebuddy'
    ? path.join(process.env.USERPROFILE, '.codex/tools/codebuddy-cli/node_modules/@tencent-ai/codebuddy-code/bin/codebuddy')
    : 'D:/Program Files (x86)/WorkBuddyAI/resources/app.asar.unpacked/cli/dist/codebuddy-lite-wb.mjs';
  env.CODEBUDDY_CONFIG_DIR = path.join(process.env.USERPROFILE, tool === 'codebuddy' ? '.codex/executors/codebuddy-auth' : '.workbuddy-ai');
  commandArgs = [cli, '--model', 'deepseek-v4.1-flash', '--print', '--permission-mode', mode === 'plan' ? 'plan' : 'dontAsk', '--strict-mcp-config', '--mcp-config', '{"mcpServers":{}}', '--max-turns', '12', prompt];
}
if (!existsSync(cli) || !existsSync(cwd)) throw Error('Installed CLI or isolated workspace missing');
const child = spawn(process.execPath, commandArgs, { cwd, env, shell: false, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
let authRequired = false;
let tail = '';
child.stdout.on('data', chunk => {
  const text = chunk.toString();
  tail = (tail + text).slice(-1024);
  if (/Authentication required|Authentication failed/i.test(tail)) authRequired = true;
  process.stdout.write(chunk);
});
child.stderr.pipe(process.stderr);
let timedOut = false;
const timer = setTimeout(() => { timedOut = true; child.kill(); }, 300000);
child.on('error', error => { clearTimeout(timer); console.error(error.message); process.exitCode = 1; });
child.on('exit', code => { clearTimeout(timer); process.exitCode = timedOut ? 124 : authRequired ? 3 : code ?? 1; });
