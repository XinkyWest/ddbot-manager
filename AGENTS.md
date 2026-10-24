# DDBOT Manager Beta

For setup, build, test, candidate transfer, and delivery work, read
`.agents/skills/ddbot-beta-workflow/SKILL.md` and follow the relevant steps.
Each cloud task is already isolated: use the existing checkout; create a Git
worktree only if the user explicitly requests one.

The application targets Windows .NET Framework 4.x WinForms. Keep native Windows
acceptance separate from Linux/Mono development checks. Never change application
behavior or weaken tests simply to hide platform differences.

Verify source identity first. The initial sanitized import is `ca3daaaf795a3c95b35381112f5a3ecd9c492ca5`.
The local handoff identifies candidate `5f64bf339cb5781aeec40cd300190d1ec492b38a`;
that candidate is not included in the initial import. A sanitized snapshot has a
new Git commit: check `docs/candidate-source.json` for its original source identity.
Do not use results from one source version as acceptance evidence for another.

Use new evidence directories, preserve command exit status, and keep failures,
unrun checks, and historical results distinct. Keep runtime configuration,
credentials, private DPAPI files, and original local Git history out of commits.

The user authorized necessary commits and synchronization. Use a separate branch
for review and retain the NOT ACCEPTED status of unfinished product candidates.
Do not merge, deploy, or replace the installed Beta until its required acceptance
checks pass. Preserve existing user files and executor worktrees.

Commit messages include `Tool`, `Model`, `Task`, and `Evidence` trailers. Record
an unavailable runtime model identifier as `unknown`; do not guess one.
