#!/usr/bin/env python3
"""Start the repository's existing synthetic UI fixture and inspect its output."""
import json
import os
from pathlib import Path
import signal
import subprocess
import tempfile
import time

root = Path(os.environ.get('DDBOT_CLOUD_ROOT', '/workspace/.ddbot-cloud'))
run = Path(tempfile.mkdtemp(prefix='ui-smoke-', dir=root))
(root / 'latest-ui-smoke').write_text(str(run) + '\n')
with (run / 'execution.txt').open('w') as log:
    proc = subprocess.Popen([
        'xvfb-run', '-a', '-s', '-screen 0 1440x1000x24 -nolisten tcp',
        'mono', str(root / 'build/UiSmokeFixture.exe'), str(run / 'sandbox')
    ], cwd=run, stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
    try:
        deadline = time.monotonic() + 25
        geometry = run / 'geometry-shown.json'
        while True:
            if proc.poll() is not None:
                raise RuntimeError('UI fixture exited before writing shown geometry')
            if time.monotonic() > deadline:
                raise RuntimeError('UI did not become ready within 25 seconds')
            try:
                data = json.loads(geometry.read_text(encoding='utf-8-sig'))
                break
            except (OSError, json.JSONDecodeError):
                # File.WriteAllText can expose the file before its JSON is complete.
                pass
            time.sleep(0.1)
        if data['phase'] != 'shown' or data['clientWidth'] <= 0 or data['clientHeight'] <= 0:
            raise RuntimeError('UI did not produce a visible client area')
        if len(data['controls']) < 20:
            raise RuntimeError('UI control tree was not populated')
        errors = run / 'ui-errors.txt'
        if errors.exists() and errors.stat().st_size:
            raise RuntimeError('UI reported an exception; see ui-errors.txt')
        print('UI shown: %dx%d, %d controls; evidence: %s' % (
            data['clientWidth'], data['clientHeight'], len(data['controls']), run))
    finally:
        # The interactive fixture has no automatic exit. Stop only our process group.
        if proc.poll() is None:
            os.killpg(proc.pid, signal.SIGTERM)
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            os.killpg(proc.pid, signal.SIGKILL)
            proc.wait(timeout=10)
        (run / 'cleanup.txt').write_text(
            'The interactive fixture was intentionally stopped after the readiness check.\n'
            'Process exit code: %s\n' % proc.returncode)
