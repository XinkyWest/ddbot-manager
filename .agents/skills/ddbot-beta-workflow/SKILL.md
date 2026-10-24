---
name: ddbot-beta-workflow
description: Build and test DDManager Beta, synchronize sanitized exact source snapshots, and preserve acceptance evidence across Windows and Codex cloud tasks.
---

# DDManager Beta development and handoff

Read `docs/CLOUD-WORKFLOW.md` for commands and the current platform baseline.
For local-to-cloud continuation, read `docs/LOCAL-CONTINUATION.md`.
These are repository skills and scripts, not an installation of Windows or Zcode.

## Source identity

1. Inspect the current `AGENTS.md`, `git status`, branch, and full HEAD.
2. Distinguish the initial `ca3daaa` source from local candidate `5f64bf3`.
   A new sanitized commit can preserve candidate identity in
   `docs/candidate-source.json` without importing the original Git history.
3. Before candidate-specific debugging, obtain that exact source and review its
   standard build and test manifests. A screenshot or historical transcript does
   not supply the local source files or native Windows execution capability.
4. Use the existing isolated checkout. Do not create a Git worktree unless asked.

## Build and checks

On Debian 13 x86_64 run `bash tools/cloud/install.sh`; refresh builds with
`bash tools/cloud/build.sh`. Dependencies and output stay in
`/workspace/.ddbot-cloud`. Preserve package signatures, checksums and TLS checks.
Run `bash tools/cloud/check.sh regression`, `landing`, `download-guard`, and `ui`
independently. The full regression returns its real nonzero status on failures;
do not stop running independent probes solely because that command failed.
The input hash check rejects stale builds after source changes.

On Windows run `src/build.bat` from `src`, the existing
`src/tests/run-tests.ps1` with a new output directory, and
`tools/windows-probes.ps1` with another new output directory.
The GitHub workflow runs these checks on hosted Windows and uploads evidence.
Check the actual workflow result; a push or workflow file alone is not a pass.

Report Linux compatibility failures explicitly. Do not remove assertions, skip
tests, change path guards to suit Linux, or use deprecated MONO_IOMAP to force a
green result. UI-only fixtures cannot establish full `MainForm(false)` acceptance.
Real tutorial/modal recovery, DeviceFlow generations, and QR flows require the
native controlled fixtures and the requirements for the selected candidate.

## Source synchronization

`tools/export_candidate.py` reads Git blobs from an exact full SHA and exports
only selected source/test/resource files and named documents. It never falls
back to HEAD, exports working-tree changes, or copies local Git history.
Review its limited credential scan and the resulting files before upload. Keep
local runtime settings, logs, private credentials and DPAPI material on the
original machine. Preserve optional missing documents as missing, not verified.

Use a clean, separate clone of the sanitized GitHub repository when importing a
snapshot. Remove its old tracked `src` before placing the verified replacement
so deleted source files do not survive. Preserve this workflow, skill and CI.
Record the source SHA, per-file SHA256, build results and NOT ACCEPTED status.
Commit and push the requested debug branch; do not push the original local repo.
Keep local/cloud commit IDs and original source identity distinct.

## Delivery

Make relevant commits with Tool/Model/Task/Evidence trailers and synchronize the
branch when authorized. Inspect CI evidence where available; attach any created
pull request to the current task. Never invent PRs, test results or publication.
Do not silently merge, replace the installed program, or upload business data.
If local disk/Windows execution is unavailable, state that exact blocker and
provide `docs/LOCAL-CONTINUATION.md` as the ready-to-use local continuation.

Environment draft saves do not execute scripts or publish a snapshot. Only the
product's publication flow does that. Keep startup instructions saved, including
commands for processes that must restart; do not assume Xvfb survives a task.
