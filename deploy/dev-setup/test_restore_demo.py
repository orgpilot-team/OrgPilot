import importlib.util
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


spec = importlib.util.spec_from_file_location("restore_demo", Path(__file__).with_name("restore-demo.py"))
demo = importlib.util.module_from_spec(spec)
spec.loader.exec_module(demo)


class RestoreDemoTests(unittest.TestCase):
    def test_modified_package_is_rejected_before_decryption(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "demo.zip"
            path.write_bytes(b"other package")
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                demo.read_package(path)

    def test_existing_installation_is_not_overwritten(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for name in (".env.arka", "compose.override.yaml", "compose.override.yml"):
                path = root / name
                path.write_text("existing")
                with self.assertRaises(ValueError):
                    demo.check_checkout(root)
                self.assertEqual(path.read_text(), "existing")
                path.unlink()

    def test_existing_project_stops_restore(self):
        with patch.object(demo, "docker", return_value=b"orgpilot-postgresql-1\n"):
            with self.assertRaisesRegex(ValueError, "orgpilot"):
                demo.check_project()

    def test_start_excludes_migrations_replay_and_workers(self):
        with patch.object(demo, "docker") as docker, patch.object(demo, "wait_http"), patch("builtins.print"):
            demo.start()
        services = []
        for call in docker.call_args_list:
            self.assertIn("--no-deps", call.args)
            services.extend(call.args[call.args.index("--no-build") + 1:])
        self.assertEqual(services, ["postgresql", "identity-database", "identity-provider", "backend-api",
                                    "agent-runtime", "keycloak-loopback", "web-app"])

    def test_archive_rejects_mismatched_git_inputs(self):
        with patch.object(demo.subprocess, "check_output", return_value=b"changed"):
            with self.assertRaisesRegex(ValueError, "units.csv"):
                demo.archive_inputs()

    def test_volume_settings_are_independent_and_model_key_stays_empty(self):
        source = "".join(f"ORGPILOT_{key}_VOLUME=previous\n" for key in demo.VOLUMES) + "LLM_API_KEY=\n"
        first = demo.settings(source)
        self.assertNotEqual(first, demo.settings(source))
        self.assertNotIn("previous", first)
        self.assertIn("LLM_API_KEY=\n", first)
        self.assertEqual(len(set(line.split("=")[1] for line in first.splitlines() if "_VOLUME=" in line)), 4)
