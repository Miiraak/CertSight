#!/usr/bin/env python3
import http.cookiejar
import html
import os
import re
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request


base_url = os.environ.get("CERTSIGHT_SMOKE_URL", "http://127.0.0.1:18080")
# The test reaches the HTTP backend directly while forwarding the HTTPS proxy scheme.
jar = http.cookiejar.CookieJar(
    policy=http.cookiejar.DefaultCookiePolicy(secure_protocols=("http", "https", "wss"))
)


class BackendRedirectHandler(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, new_url):
        if urllib.parse.urlsplit(base_url).scheme == "http" and new_url.startswith("https://"):
            new_url = "http://" + new_url[len("https://") :]
        return super().redirect_request(request, response, code, message, headers, new_url)


client = urllib.request.build_opener(BackendRedirectHandler(), urllib.request.HTTPCookieProcessor(jar))


def request(path, fields=None):
    data = urllib.parse.urlencode(fields).encode() if fields is not None else None
    req = urllib.request.Request(base_url + path, data=data, headers={"X-Forwarded-Proto": "https"})
    try:
        return client.open(req, timeout=5)
    except urllib.error.HTTPError as error:
        return error


def form_token(path):
    with request(path) as response:
        page = response.read().decode()
    match = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
    if not match:
        raise RuntimeError(f"No antiforgery token found on {path}")
    return match.group(1)


def wait_for_health(path):
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        try:
            with request(path) as response:
                if response.status == 204:
                    return
        except (OSError, urllib.error.URLError):
            pass
        time.sleep(2)
    raise RuntimeError(f"{path} did not become healthy")


wait_for_health("/healthz")
wait_for_health("/healthz/ready")

register = {
    "_handler": "register",
    "__RequestVerificationToken": form_token("/Account/Register"),
    "Input.MspName": "Compose smoke test",
    "Input.Email": "compose-smoke@example.invalid",
    "Input.Password": "Compose-Smoke-Password-123!",
    "Input.ConfirmPassword": "Compose-Smoke-Password-123!",
}
with request("/Account/Register", register) as response:
    if response.status not in (200, 302):
        raise RuntimeError("Initial MSP registration failed")

smtp = {
    "_handler": "save-smtp",
    "__RequestVerificationToken": form_token("/settings/smtp"),
    "Input.Host": "localhost",
    "Input.Port": "25",
    "Input.Security": "None",
    "Input.Sender": "certsight@example.invalid",
    "Input.SenderName": "Compose smoke test",
    "Input.Username": "compose-smoke",
    "Input.Password": "Compose-Smoke-SMTP-Password",
}
with request("/settings/smtp", smtp) as response:
    body = html.unescape(response.read().decode())
    if response.status != 200 or "Paramètres SMTP enregistrés." not in body:
        raise RuntimeError(
            f"SMTP settings were not saved (HTTP {response.status} at {response.geturl()}; "
            f"success message present: {'Paramètres SMTP enregistrés.' in body})"
        )

query = (
    "SELECT \"ProtectedPassword\" FROM \"SmtpSettings\" "
    "WHERE \"Username\" = 'compose-smoke' AND \"ProtectedPassword\" IS NOT NULL"
)
password = subprocess.run(
    ["docker", "compose", "exec", "-T", "db", "psql", "-U", "certsight", "-d", "certsight", "-Atc", query],
    check=True,
    capture_output=True,
    text=True,
).stdout.strip()
if not password or password == "Compose-Smoke-SMTP-Password":
    raise RuntimeError("SMTP password was not protected before it was stored")

deadline = time.monotonic() + 120
while time.monotonic() < deadline:
    with request("/status/worker?running=true") as response:
        if response.status == 200 and "Worker actif" in response.read().decode():
            break
    time.sleep(2)
else:
    raise RuntimeError("The Web application did not observe a live Worker heartbeat")

print("Compose smoke test passed: readiness, first MSP, protected SMTP password, Worker heartbeat.")
