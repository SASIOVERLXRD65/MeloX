"""Exercise the app's QR transaction in-memory without contacting any service."""
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class IOSLogin(unittest.TestCase):
    def test_login_transaction(self):
        with tempfile.TemporaryDirectory() as temp:
            source = Path(temp) / "Login.swift"
            # Never target the service, even if URLProtocol dispatch changes on a future OS.
            transaction = (ROOT / "MeloXShared/Account/NeteaseLoginSession.swift").read_text()
            transaction = transaction.replace("https://music.163.com", "https://login.fixture.invalid")
            self.assertIn("https://login.fixture.invalid", transaction)
            self.assertNotIn("163.com", transaction)
            source.write_text(
                "#if canImport(FoundationNetworking)\nimport FoundationNetworking\n#endif\n"
                + transaction
            )
            executable = Path(temp) / "qr"
            subprocess.run([
                "swiftc", "-parse-as-library", "-swift-version", "5",
                "-default-isolation", "MainActor", "-module-cache-path", temp,
                str(source), "Tests/Networking/LoginTests.swift", "-o", str(executable),
            ], cwd=ROOT, check=True, timeout=120)
            subprocess.run([str(executable)], check=True, timeout=20)


if __name__ == "__main__":
    unittest.main()
