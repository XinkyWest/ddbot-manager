#!/usr/bin/env python3
"""Export committed Beta sources without copying local Git history or runtime data."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
import zipfile


DEFAULT_COMMIT = '5f64bf339cb5781aeec40cd300190d1ec492b38a'
REQUIRED = {
    'Util.cs', 'Net.cs', 'Versions.cs', 'Main.cs', 'ConfigForm.cs',
    'BotConfig.cs', 'SubsPage.cs', 'Templates.cs', 'Onboarding.cs', 'build.bat',
    'tests/RegressionTests.cs', 'tests/run-tests.ps1',
    'avatars/04-normal.png', 'avatars/04-night.png',
    'avatars/06-normal.png', 'avatars/06-night.png',
}
DOCUMENTS = {
    'docs/ddbot-manager-beta-requirements-20261024.md',
    'docs/ddbot-manager-beta-controls-20261024.json',
    'docs/zcode-beta-r17-native-trace-20261024.md',
    'docs/zcode-beta-day-20261024-result.md',
    'docs/beta-remote-handoff-20261024.md',
    'docs/evidence/NativeFullFixture.r17.cs',
}
SECRET_PATTERNS = [
    re.compile(rb'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----'),
    re.compile(rb'\bgh[pousr]_[A-Za-z0-9]{20,}\b'),
    re.compile(rb'\bgithub_pat_[A-Za-z0-9_]{20,}\b'),
    re.compile(rb'\bAKIA[0-9A-Z]{16}\b'),
    re.compile(rb'(?i)(?:SESSDATA|bili_jct|SmtpPass|GithubToken)\s*[=:]\s*["\x27][^"\x27\r\n]{20,}["\x27]'),
]


def git(repo, *args):
    result = subprocess.run(['git', '--no-replace-objects', '-C', str(repo), *args],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if result.returncode:
        # Git diagnostics can contain remote URLs or local runtime details.
        raise ValueError('Git operation failed: ' + args[0])
    return result.stdout


def allowed_source(relative):
    p = PurePosixPath(relative)
    if p.is_absolute() or '\\' in relative or ':' in relative or any(ord(c) < 32 for c in relative):
        return False
    if any(s in ('.', '..', '.git') or s.startswith('.') for s in p.parts):
        return False
    return ((len(p.parts) == 1 and (p.suffix == '.cs' or p.name == 'build.bat'))
            or (len(p.parts) == 2 and p.parts[0] == 'tests'
                and (p.suffix == '.cs' or p.name == 'run-tests.ps1'))
            or (relative in REQUIRED and p.parts[0] == 'avatars'))


def validate_destinations(paths):
    seen = set()
    reserved = {'CON', 'PRN', 'AUX', 'NUL'} | {
        prefix + str(number) for prefix in ('COM', 'LPT') for number in range(1, 10)
    }
    for path in paths:
        if path.casefold() in seen:
            raise ValueError('Windows case-insensitive destination collision: ' + path)
        seen.add(path.casefold())
        for part in PurePosixPath(path).parts:
            if (part.endswith((' ', '.')) or part.split('.')[0].upper() in reserved
                    or any(c in '<>:"\\|?*' or ord(c) < 32 for c in part)):
                raise ValueError('Invalid Windows destination name: ' + path)


def export(repo, commit, output, source_prefix=None):
    repo, output = Path(repo), Path(output)
    if output.exists() or output.is_symlink():
        raise ValueError('Output already exists; choose a new ZIP path')
    if not re.fullmatch(r'[0-9a-fA-F]{40}', commit):
        raise ValueError('Commit must be an exact full 40-character SHA')
    resolved = git(repo, 'rev-parse', '--verify', commit + '^{commit}').decode().strip()
    if resolved.lower() != commit.lower():
        raise ValueError('The resolved commit does not match the requested snapshot')
    entries = {}
    for record in git(repo, 'ls-tree', '-rz', '--full-tree', resolved).split(b'\0'):
        if not record:
            continue
        metadata, raw_path = record.split(b'\t', 1)
        mode, kind, oid = metadata.decode('ascii').split()
        entries[raw_path.decode('utf-8')] = (mode, kind, oid)
    candidates = [source_prefix] if source_prefix else ['DDBOT管理器Beta', 'src']
    matches = [p for p in candidates if p and p + '/build.bat' in entries]
    if len(matches) != 1:
        raise ValueError('Cannot identify one Beta source tree; specify --source-prefix')
    prefix = matches[0].rstrip('/')
    if PurePosixPath(prefix).is_absolute() or '..' in PurePosixPath(prefix).parts:
        raise ValueError('Invalid source prefix')
    selected = {}
    for name, entry in entries.items():
        if name.startswith(prefix + '/'):
            relative = name[len(prefix) + 1:]
            if allowed_source(relative):
                selected['src/' + relative] = (name, entry)
        elif name in DOCUMENTS:
            selected[name] = (name, entry)
    missing = sorted(REQUIRED - {p[4:] for p in selected if p.startswith('src/')})
    if missing:
        raise ValueError('Missing required source files: ' + ', '.join(missing))
    validate_destinations(selected)
    payloads = {}
    for destination, (name, (mode, kind, oid)) in sorted(selected.items()):
        if mode not in ('100644', '100755') or kind != 'blob':
            raise ValueError('Non-regular source file rejected: ' + name)
        payload = git(repo, 'cat-file', 'blob', oid)
        if not destination.endswith('.png') and any(p.search(payload) for p in SECRET_PATTERNS):
            raise ValueError('Potential credential in ' + name + '; value was not printed')
        payloads[destination] = payload
    manifest = {
        'source_commit': resolved, 'source_prefix': prefix,
        'acceptance_passed': False,
        'scope': 'committed source snapshot; no Git history or working-tree files',
        'secret_scan': 'limited pattern checks; human review is still required before publication',
        'missing_optional_documents': sorted(DOCUMENTS - entries.keys()),
        'files': {p: hashlib.sha256(b).hexdigest() for p, b in payloads.items()},
    }
    output.parent.mkdir(parents=True, exist_ok=True)
    created = False
    try:
        with output.open('xb') as stream:
            created = True
            with zipfile.ZipFile(stream, 'w', zipfile.ZIP_DEFLATED) as archive:
                for name, payload in payloads.items():
                    archive.writestr(name, payload)
                archive.writestr('docs/candidate-source.json',
                                 json.dumps(manifest, ensure_ascii=False, indent=2) + '\n')
        with zipfile.ZipFile(output) as archive:
            for name, expected in manifest['files'].items():
                if hashlib.sha256(archive.read(name)).hexdigest() != expected:
                    raise ValueError('ZIP content verification failed: ' + name)
    except BaseException:
        # Remove only the partial output created by this invocation.
        if created:
            output.unlink(missing_ok=True)
        raise
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source-repo', required=True, type=Path)
    parser.add_argument('--commit', default=DEFAULT_COMMIT)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--source-prefix')
    args = parser.parse_args()
    try:
        manifest = export(args.source_repo, args.commit, args.output, args.source_prefix)
    except (ValueError, OSError) as exc:
        print('Export failed: ' + str(exc), file=sys.stderr)
        return 1
    print('Exported %d files from %s to %s' % (
        len(manifest['files']), manifest['source_commit'], args.output))
    print('Candidate remains NOT ACCEPTED; no commit, upload or deployment was performed.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
