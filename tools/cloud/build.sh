#!/bin/bash
set -euo pipefail
repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
source /workspace/.ddbot-cloud/env.sh
export DDBOT_REPO_ROOT="$repo_root"
cd "$repo_root/src"
mkdir -p "$DDBOT_CLOUD_ROOT/build"
rm -f "$DDBOT_CLOUD_ROOT/build/source-hashes.json"
common=(-platform:anycpu -optimize+ -codepage:65001 -warn:4
 -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Management.dll
 -r:System.Web.Extensions.dll -r:Microsoft.CSharp.dll
 -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll)
for avatar in avatars/*.png; do
 common+=("-resource:$avatar,DDBOTManager.Avatars.${avatar##*/}")
done
sources=(*.cs)
mcs "${common[@]}" -target:winexe "-out:$DDBOT_CLOUD_ROOT/build/DDBOTManagerBeta.exe" "${sources[@]}"
for entry in RegressionTests InstallLandingProbe UiSmokeFixture; do
 mcs "${common[@]}" -target:exe "-main:DDBOTManagerTests.$entry" "-out:$DDBOT_CLOUD_ROOT/build/$entry.exe" "${sources[@]}" tests/*.cs
done
mcs -target:exe "-out:$DDBOT_CLOUD_ROOT/build/DlGuardProbe.exe" tests/DlGuardProbe.cs
python3 - <<'HASH_INPUTS'
import hashlib,json,os,pathlib
source=pathlib.Path(os.environ['DDBOT_REPO_ROOT'])
paths=sorted((source/'src').rglob('*.cs'))+sorted((source/'src/avatars').glob('*.png'))
doc={str(p.relative_to(source)):hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}
build=pathlib.Path(os.environ['DDBOT_CLOUD_ROOT'])/'build'
(build/'source-hashes.json').write_text(json.dumps(doc,indent=2)+'\n')
HASH_INPUTS
