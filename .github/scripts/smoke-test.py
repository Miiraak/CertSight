"""Validate extracted self-contained artifacts; docs/deployment.md and ROADMAP.md S06-06."""

import argparse
import html
import http.cookiejar
import os
from pathlib import Path
import re
import socket
import ssl
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("certificate", type=Path)
    args = parser.parse_args()
    connection = os.environ["ConnectionStrings__CertSight"]
    # Only disposable databases are permitted; never migrate a pilot's database.
    require(
        re.search(r"(?:^|;)Database=certsight_smoke_[a-z0-9_]+(?:;|$)", connection),
        "ConnectionStrings__CertSight must target a disposable certsight_smoke_* database.",
    )
    with tempfile.TemporaryDirectory(prefix="certsight-smoke-") as directory:
        root = Path(directory)
        if args.archive.suffix == ".zip":
            with zipfile.ZipFile(args.archive) as archive:
                archive.extractall(root)
        else:
            import tarfile
            with tarfile.open(args.archive) as archive:
                archive.extractall(root, filter="data")
        require((root / "docs/deployment.md").is_file(), "Deployment guide missing from archive.")
        keys = root / "keys"
        keys.mkdir(mode=0o700)
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        env = dict(os.environ)
        env.update({
            "DOTNET_ENVIRONMENT": "Production",
            "ASPNETCORE_ENVIRONMENT": "Production",
            "DataProtection__KeysPath": str(keys),
            "ASPNETCORE_URLS": f"https://127.0.0.1:{port}",
            "Kestrel__Certificates__Default__Path": str(args.certificate.resolve()),
            "Kestrel__Certificates__Default__Password": "certsight-smoke",
            "Monitoring__PollInterval": "00:00:01",
            "Monitoring__HeartbeatInterval": "00:00:01",
        })
        suffix = ".exe" if os.name == "nt" else ""
        migrate = root / "migrate" / f"certsight-migrate{suffix}"
        for _ in range(2):
            subprocess.run([str(migrate), "--connection", connection], cwd=migrate.parent,
                           env=env, check=True, timeout=120)

        # The self-signed test certificate is used only on loopback.
        context = ssl.create_default_context()
        context.check_hostname = False
        context.verify_mode = ssl.CERT_NONE
        client = urllib.request.build_opener(
            urllib.request.HTTPSHandler(context=context),
            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),
        )
        base = f"https://127.0.0.1:{port}"

        def request(path, fields=None):
            data = urllib.parse.urlencode(fields).encode() if fields is not None else None
            with client.open(base + path, data=data, timeout=10) as response:
                return html.unescape(response.read().decode())

        def submit(path, handler, fields):
            page = request(path)
            token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
            require(token, f"No antiforgery token on {path}.")
            return request(path, dict(fields, _handler=handler, __RequestVerificationToken=token[1]))

        processes = []
        logs = []
        try:
            for app in ("Web", "Worker"):
                app_dir = root / app.lower()
                log = open(root / f"{app}.log", "w+", encoding="utf-8")
                logs.append(log)
                processes.append(subprocess.Popen(
                    [str(app_dir / f"CertSight.{app}{suffix}")], cwd=app_dir, env=env,
                    stdout=log, stderr=subprocess.STDOUT,
                ))
            deadline = time.monotonic() + 60
            while True:
                require(all(p.poll() is None for p in processes), "Web or Worker exited during startup.")
                try:
                    page = request("/Account/Register")
                    break
                except (urllib.error.URLError, TimeoutError):
                    require(time.monotonic() < deadline, "Web did not become ready.")
                    time.sleep(1)
            require("Input.MspName" in page, "First MSP registration is unavailable.")
            submit("/Account/Register", "register", {
                "Input.MspName": "Smoke MSP", "Input.Email": "admin@example.com",
                "Input.Password": "Smoke-Test-Password1!", "Input.ConfirmPassword": "Smoke-Test-Password1!",
            })
            page = submit("/settings/smtp", "save-smtp", {
                "Input.Host": "smtp.example.com", "Input.Port": "587",
                "Input.Security": "StartTls", "Input.Sender": "sender@example.com",
                "Input.Username": "smoke", "Input.Password": "smoke-smtp-password",
            })
            require("Paramètres SMTP enregistrés" in page, "SMTP settings were not saved.")
            require("smoke-smtp-password" not in page, "SMTP password was redisplayed.")
            require(list(keys.glob("key-*.xml")), "Persistent Data Protection keys were not created.")
            deadline = time.monotonic() + 30
            while True:
                status = request("/status/worker?running=true")
                if "Worker actif" in status and "dernier passage" in status:
                    break
                require(all(p.poll() is None for p in processes), "Web or Worker exited.")
                require(time.monotonic() < deadline, "Worker did not complete a cycle.")
                time.sleep(1)
            require("a échoué" not in status, "Worker cycle failed.")
            print("Migration, repeated migration, HTTPS registration, SMTP persistence and Worker cycle passed.")
        except Exception:
            for log in logs:
                log.flush()
                log.seek(0)
                print(log.read())
            raise
        finally:
            for process in processes:
                if process.poll() is None:
                    process.terminate()
            for process in processes:
                try:
                    process.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
            for log in logs:
                log.close()


if __name__ == "__main__":
    main()
