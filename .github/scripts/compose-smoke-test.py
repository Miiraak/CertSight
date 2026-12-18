#!/usr/bin/env python3
import base64
import http.cookiejar
import http.client
import html
import json
import os
import re
import ssl
import time
import urllib.error
import urllib.parse
import urllib.request


base_url = "https://certsight-ci.local"
ssl_context = ssl.create_default_context(cafile="/tls/root.pem")
jar = http.cookiejar.LWPCookieJar("/cookies")
client = urllib.request.build_opener(
    urllib.request.HTTPSHandler(context=ssl_context),
    urllib.request.HTTPCookieProcessor(jar),
)


def request(path, fields=None):
    data = urllib.parse.urlencode(fields).encode() if fields is not None else None
    req = urllib.request.Request(base_url + path, data=data)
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

with client.open("http://certsight-ci.local/healthz", timeout=5) as response:
    if response.geturl() != base_url + "/healthz" or not response.headers.get("Strict-Transport-Security"):
        raise RuntimeError("HTTPS redirect or HSTS header is missing")

persistent_check = os.environ.get("CERTSIGHT_VERIFY_RESTORE") == "true"
register = {
    "Input.Email": "compose-smoke@example.invalid",
    "Input.Password": "Compose-Smoke-Password-123!",
}
if persistent_check:
    jar.load(ignore_discard=True)
    with request("/settings/smtp") as response:
        if response.status != 200 or response.geturl() != base_url + "/settings/smtp":
            raise RuntimeError("The session created before backup could not be decrypted")
    jar.clear()
    account_path = "/Account/Login"
    register["_handler"] = "login"
else:
    account_path = "/Account/Register"
    register.update({
        "_handler": "register",
        "Input.MspName": "Compose smoke test",
        "Input.ConfirmPassword": register["Input.Password"],
    })
register["__RequestVerificationToken"] = form_token(account_path)
with request(account_path, register) as response:
    if response.status != 200 or not any(cookie.secure and cookie.name.endswith(".Application") for cookie in jar):
        raise RuntimeError("MSP sign-in failed or the authentication cookie is not Secure")

negotiate = urllib.request.Request(base_url + "/_blazor/negotiate?negotiateVersion=1", data=b"")
with client.open(negotiate, timeout=5) as response:
    connection_id = json.load(response)["connectionToken"]
websocket = urllib.request.Request(base_url + "/_blazor?id=" + urllib.parse.quote(connection_id, safe=""))
jar.add_cookie_header(websocket)
connection = http.client.HTTPSConnection("certsight-ci.local", context=ssl_context, timeout=5)
try:
    connection.request("GET", urllib.parse.urlsplit(websocket.full_url).path + "?" + urllib.parse.urlsplit(websocket.full_url).query, headers={
        "Cookie": websocket.get_header("Cookie", ""),
        "Connection": "Upgrade",
        "Upgrade": "websocket",
        "Sec-WebSocket-Version": "13",
        "Sec-WebSocket-Key": base64.b64encode(os.urandom(16)).decode("ascii"),
        "Origin": base_url,
    })
    with connection.getresponse() as response:
        if response.status != 101:
            raise RuntimeError(f"Blazor WebSocket upgrade failed: HTTP {response.status}")
finally:
    connection.close()

if persistent_check:
    with request("/settings/smtp") as response:
        if response.status != 200 or 'value="compose-smoke"' not in response.read().decode():
            raise RuntimeError("SMTP configuration did not survive the restore")
else:
    jar.save(ignore_discard=True)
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
            raise RuntimeError(f"SMTP settings were not saved (HTTP {response.status} at {response.geturl()})")

deadline = time.monotonic() + 120
while time.monotonic() < deadline:
    with request("/status/worker?running=true") as response:
        if response.status == 200 and "Worker actif" in response.read().decode():
            break
    time.sleep(2)
else:
    raise RuntimeError("The Web application did not observe a live Worker heartbeat")

print("Compose smoke test passed: HTTPS, HSTS, Secure cookie, Blazor WebSocket, SMTP and Worker heartbeat.")
