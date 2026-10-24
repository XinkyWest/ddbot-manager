import importlib.util
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile


spec = importlib.util.spec_from_file_location('export_candidate', Path(__file__).parents[1] / 'export_candidate.py')
exporter = importlib.util.module_from_spec(spec)
spec.loader.exec_module(exporter)


class ExportTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.repo = self.root / 'repo'
        self.repo.mkdir()
        self.git('init', '-q')
        self.git('config', 'user.name', 'Fixture')
        self.git('config', 'user.email', 'fixture@example.invalid')
        for name in exporter.REQUIRED:
            path = self.repo / 'src' / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b'committed fixture\r\n')
        (self.repo / 'src/application.yaml').write_text('private runtime config')
        (self.repo / 'src/unused.ini').write_text('private runtime config')
        self.commit()
        self.sha = self.git('rev-parse', 'HEAD').decode().strip()
        self.output = self.root / 'snapshot.zip'

    def git(self, *args):
        return subprocess.check_output(['git', '-C', str(self.repo), *args], stderr=subprocess.PIPE)

    def commit(self):
        self.git('add', '.')
        self.git('commit', '-qm', 'fixture')

    def test_exports_exact_commit_and_excludes_runtime_and_untracked_files(self):
        (self.repo / 'src/Main.cs').write_text('uncommitted changes')
        (self.repo / 'src/tests/UntrackedFixture.cs').write_text('untracked')
        result = exporter.export(self.repo, self.sha, self.output)
        with zipfile.ZipFile(self.output) as archive:
            self.assertEqual(archive.read('src/Main.cs'), b'committed fixture\r\n')
            self.assertNotIn('src/application.yaml', archive.namelist())
            self.assertNotIn('src/unused.ini', archive.namelist())
            self.assertNotIn('src/tests/UntrackedFixture.cs', archive.namelist())
            self.assertFalse(any('.git' in n.split('/') for n in archive.namelist()))
        self.assertEqual(result['source_commit'], self.sha)
        self.assertFalse(result['acceptance_passed'])

    def test_missing_commit_never_falls_back_to_head(self):
        with self.assertRaises(ValueError):
            exporter.export(self.repo, '0' * 40, self.output)
        self.assertFalse(self.output.exists())

    def test_replace_refs_cannot_change_the_recorded_snapshot(self):
        (self.repo / 'src/Main.cs').write_text('replacement commit content')
        self.commit()
        replacement = self.git('rev-parse', 'HEAD').decode().strip()
        self.git('replace', self.sha, replacement)
        exporter.export(self.repo, self.sha, self.output)
        with zipfile.ZipFile(self.output) as archive:
            self.assertEqual(archive.read('src/Main.cs'), b'committed fixture\r\n')

    def test_existing_output_is_preserved(self):
        self.output.write_bytes(b'preserve-existing')
        with self.assertRaises(ValueError):
            exporter.export(self.repo, self.sha, self.output)
        self.assertEqual(self.output.read_bytes(), b'preserve-existing')

    def test_symlink_source_is_rejected(self):
        # Set a symlink entry directly in Git's index, including on Windows.
        blob = subprocess.check_output(
            ['git', '-C', str(self.repo), 'hash-object', '-w', '--stdin'], input=b'../application.yaml').decode().strip()
        self.git('update-index', '--cacheinfo', '120000,' + blob + ',src/Util.cs')
        self.git('commit', '-qm', 'symlink fixture')
        sha = self.git('rev-parse', 'HEAD').decode().strip()
        with self.assertRaisesRegex(ValueError, 'Non-regular'):
            exporter.export(self.repo, sha, self.output)
        self.assertFalse(self.output.exists())

    def test_credential_pattern_is_rejected_without_printing_value(self):
        token = 'ghp_' + 'A' * 36
        (self.repo / 'src/Main.cs').write_text('var token = "' + token + '";')
        self.commit()
        sha = self.git('rev-parse', 'HEAD').decode().strip()
        with self.assertRaises(ValueError) as raised:
            exporter.export(self.repo, sha, self.output)
        self.assertNotIn(token, str(raised.exception))
        self.assertFalse(self.output.exists())

    def test_windows_path_escapes_are_not_exported(self):
        for name in ('../secret.cs', '..\\secret.cs', 'C:secret.cs', '/absolute.cs', 'bad\nname.cs'):
            self.assertFalse(exporter.allowed_source(name), name)

    def test_windows_case_collisions_are_rejected(self):
        blob = self.git('rev-parse', self.sha + ':src/Util.cs').decode().strip()
        self.git('update-index', '--add', '--cacheinfo', '100644,' + blob + ',src/UTIL.cs')
        self.git('commit', '-qm', 'case collision fixture')
        sha = self.git('rev-parse', 'HEAD').decode().strip()
        with self.assertRaisesRegex(ValueError, 'collision'):
            exporter.export(self.repo, sha, self.output)
        self.assertFalse(self.output.exists())

    def test_windows_device_names_and_invalid_names_are_rejected(self):
        for name in ('CON.cs', 'nul.cs', 'COM1.cs', 'LPT9.cs', 'bad?.cs', 'bad.cs.'):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, 'Invalid Windows'):
                exporter.validate_destinations(['src/' + name])


if __name__ == '__main__':
    unittest.main()
