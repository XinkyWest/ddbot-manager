#!/bin/bash
set -euo pipefail
repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
source /workspace/.ddbot-cloud/env.sh
export DDBOT_REPO_ROOT="$repo_root"
check=${1:-regression}
python3 - <<'VERIFY_INPUTS'
import hashlib,json,os,pathlib
source=pathlib.Path(os.environ['DDBOT_REPO_ROOT'])
paths=sorted((source/'src').rglob('*.cs'))+sorted((source/'src/avatars').glob('*.png'))
actual={str(p.relative_to(source)):hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}
build=pathlib.Path(os.environ['DDBOT_CLOUD_ROOT'])/'build'
expected=json.loads((build/'source-hashes.json').read_text())
if actual != expected:
 raise SystemExit('Source inputs changed after compilation; run tools/cloud/build.sh first')
VERIFY_INPUTS
if [[ "$check" == ui ]]; then exec python3 "$repo_root/tools/cloud/ui_smoke.py"; fi
case "$check" in
 regression) executable=RegressionTests; limit=180 ;;
 landing) executable=InstallLandingProbe; limit=90 ;;
 download-guard) executable=DlGuardProbe; limit=45 ;;
 *) echo 'Usage: run-check.sh {regression|landing|download-guard|ui}' >&2; exit 2 ;;
esac
run_dir=$(mktemp -d "$DDBOT_CLOUD_ROOT/$check-XXXXXX")
printf '%s\n' "$run_dir" > "$DDBOT_CLOUD_ROOT/latest-$check"
cd "$run_dir"
ulimit -c 0
python3 - <<'PY'
import hashlib,json,pathlib,subprocess,os
source=pathlib.Path(os.environ['DDBOT_REPO_ROOT'])
paths=sorted((source/'src').rglob('*.cs'))+sorted((source/'src/avatars').glob('*.png'))
build=pathlib.Path(os.environ['DDBOT_CLOUD_ROOT'])/'build'
paths+=sorted(build.glob('*.exe'))
doc={'commit':subprocess.check_output(['git','-C',str(source),'rev-parse','HEAD'],text=True).strip(),
     'files':{str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}}
pathlib.Path('manifest.json').write_text(json.dumps(doc,indent=2)+'\n')
PY
args=()
case "$check" in
 regression) args=("$run_dir/sandbox" "$run_dir/results.json") ;;
 landing) args=("$run_dir/sandbox") ;;
 download-guard) args=("$DDBOT_CLOUD_ROOT/build/DDBOTManagerBeta.exe") ;;
esac
set +e
timeout "$limit" xvfb-run -a -s '-screen 0 1440x1000x24 -nolisten tcp' mono \
 "$DDBOT_CLOUD_ROOT/build/$executable.exe" "${args[@]}" > execution.txt 2>&1
run_exit=$?
set -e
printf '%s\n' "$run_exit" > exit-code.txt
cat execution.txt
printf 'Evidence directory: %s\n' "$run_dir"
exit "$run_exit"
