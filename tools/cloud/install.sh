#!/bin/bash
# Reproduce the Linux developer tools in the workspace, without system writes.
set -euo pipefail
[[ $(uname -m) == x86_64 ]] || { echo 'This setup requires x86_64.' >&2; exit 2; }
grep -q '^VERSION_ID="13"$' /etc/os-release || { echo 'This setup requires Debian 13.' >&2; exit 2; }
repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
test -f "$repo_root/src/build.bat"
cloud_root=/workspace/.ddbot-cloud
mkdir -p "$cloud_root"/{apt/lists/partial,apt/archives/partial,apt/empty-parts,mono,bin,build,cache}
cat > "$cloud_root/apt/sources.list" <<'APT_SOURCES'
deb [signed-by=/usr/share/keyrings/debian-archive-keyring.gpg] https://deb.debian.org/debian trixie main
deb [signed-by=/usr/share/keyrings/debian-archive-keyring.gpg] https://deb.debian.org/debian-security trixie-security main
APT_SOURCES
cat > "$cloud_root/apt/apt.conf" <<'APT_CONFIG_CONTENT'
Dir::Etc::parts "/workspace/.ddbot-cloud/apt/empty-parts";
Dir::Etc::main "/dev/null";
Dir::Etc::sourcelist "/workspace/.ddbot-cloud/apt/sources.list";
Dir::Etc::sourceparts "/workspace/.ddbot-cloud/apt/empty-parts";
Dir::State::lists "/workspace/.ddbot-cloud/apt/lists";
Dir::Cache::archives "/workspace/.ddbot-cloud/apt/archives";
APT::Sandbox::User "agent";
APT::Install-Recommends "false";
Debug::NoLocking "true";
APT_CONFIG_CONTENT
# APT retains signed-index, TLS and package checksum verification.
# Download-only operation does not acquire dpkg locks or install system packages.
export APT_CONFIG="$cloud_root/apt/apt.conf"
/usr/bin/apt-get update
archives_dir=$(mktemp -d "$cloud_root/apt/archives-run-XXXXXX")
trap 'rm -rf -- "$archives_dir"' EXIT
mkdir -p "$archives_dir/partial"
/usr/bin/apt-get -o "Dir::Cache::archives=$archives_dir" --download-only -y install mono-mcs mono-runtime \
 libmono-system-windows-forms4.0-cil libmono-system-management4.0-cil \
 libmono-system-web-extensions4.0-cil libmono-microsoft-csharp4.0-cil \
 libmono-system-io-compression-filesystem4.0-cil libgdiplus xvfb xauth fonts-wqy-zenhei
# Use only this invocation's APT-selected and verified archives, not old cache files.
for archive in "$archives_dir"/*.deb; do
 dpkg-deb -x "$archive" "$cloud_root/mono"
done
cat > "$cloud_root/env.sh" <<'ENV_CONTENT'
export DDBOT_CLOUD_ROOT=/workspace/.ddbot-cloud
export PATH="$DDBOT_CLOUD_ROOT/bin:$DDBOT_CLOUD_ROOT/mono/usr/bin:$PATH"
export MONO_PATH="$DDBOT_CLOUD_ROOT/mono/usr/lib/mono/4.5"
export MONO_CFG_DIR="$DDBOT_CLOUD_ROOT/mono/etc"
export MONO_GAC_PREFIX="$DDBOT_CLOUD_ROOT/mono/usr"
export LD_LIBRARY_PATH="$DDBOT_CLOUD_ROOT/mono/usr/lib:$DDBOT_CLOUD_ROOT/mono/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export XDG_CACHE_HOME="$DDBOT_CLOUD_ROOT/cache"
ENV_CONTENT
cat > "$cloud_root/bin/mcs" <<'MCS_CONTENT'
#!/bin/bash
set -e
source /workspace/.ddbot-cloud/env.sh
exec "$DDBOT_CLOUD_ROOT/mono/usr/bin/mono-sgen" "$DDBOT_CLOUD_ROOT/mono/usr/lib/mono/4.5/mcs.exe" "$@"
MCS_CONTENT
chmod +x "$cloud_root/bin/mcs"
source "$cloud_root/env.sh"
mono --version
mcs --version
if ! bash "$repo_root/tools/cloud/build.sh" > "$cloud_root/build/compile.log" 2>&1; then
 cat "$cloud_root/build/compile.log"
 exit 1
fi
printf 'Built application and existing test entries; compiler log: %s/build/compile.log\n' "$cloud_root"
