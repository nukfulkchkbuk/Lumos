"""Single-bulb Tuya LAN connection and optional, one-time QR authorisation."""
import ctypes as c
import ipaddress
import json
import os
import re
import time
from dataclasses import dataclass
from pathlib import Path

import qrcode
import tinytuya
import tinytuya.scanner
from tuya_sharing import LoginControl, Manager
from tuya_sharing.exceptions import ApiRequestException

# Public application identifier for Tuya's Home Assistant QR flow.
# It cannot authorise a device without the account owner's phone approval.
CLIENT = "HA_3y9q4ak7g4ephrvke"
DATA = Path(os.environ["LOCALAPPDATA"]) / "Lumos" / "profile"


class Problem(Exception):
    """A safe message for the UI. Never forward upstream errors with keys."""


class Blob(c.Structure):
    _fields_ = [('size', c.c_ulong), ('ptr', c.c_void_p)]


def dpapi(data, encrypt):
    buf = c.create_string_buffer(data)
    source = Blob(len(data), c.addressof(buf))
    dest = Blob()
    crypt = c.windll.crypt32
    fn = crypt.CryptProtectData if encrypt else crypt.CryptUnprotectData
    if not fn(c.byref(source), None, None, None, None, 1, c.byref(dest)):
        raise Problem("Windows could not access the pairing. Pair again under your own Windows account.")
    try:
        return c.string_at(dest.ptr, dest.size)
    finally:
        c.windll.kernel32.LocalFree(c.c_void_p(dest.ptr))


def save(name, value):
    DATA.mkdir(exist_ok=True, parents=True)
    temp = DATA / (name + ".tmp")
    temp.write_bytes(dpapi(json.dumps(value).encode(), True))
    temp.replace(DATA / name)


def load(name):
    path = DATA / name
    return json.loads(dpapi(path.read_bytes(), False)) if path.exists() else {}


def candidates():
    """Listen for local Tuya announcements without polling devices or reading key files."""
    # An empty list causes TinyTuya to import devices.json from the working folder.
    found = tinytuya.scanner.devices(scantime=8, poll=False, forcescan=False,
                                    verbose=False, tuyadevices=[{}], byID=True)
    results = []
    networks = [ipaddress.ip_network(s) for s in ("10.0.0.0/8","172.16.0.0/12","192.168.0.0/16")]
    for device_id, record in found.items():
        try:
            ip = ipaddress.IPv4Address(record["ip"])
            version = float(record["version"])
        except (ValueError, KeyError, TypeError):
            continue
        if (not any(ip in network for network in networks) or version not in (3.1,3.2,3.3,3.4,3.5)
                or not re.fullmatch(r"[a-zA-Z0-9_-]{6,64}", str(device_id))):
            continue
        results.append(dict(ip=str(ip),id=device_id,version=version))
    return sorted(results,key=lambda d:ipaddress.IPv4Address(d["ip"]))


def discover(device_id):
    for candidate in candidates():
        if candidate["id"] == device_id:
            return candidate
    raise Problem("No matching announcement. Check power, Wi-Fi and firewall permissions, then try again.")


class Pairing:
    def __init__(self):
        self.pending = None

    def qr(self, code):
        if not re.fullmatch(r'[a-zA-Z0-9_-]{4,48}', code):
            raise Problem("Enter the User Code shown in Account and Security.")
        self.pending = None
        login = LoginControl()
        response = login.qr_code(CLIENT, "haauthorize", code)
        if not response.get('success'):
            raise Problem("Tuya rejected this User Code. Check the code and the account in your phone app.")
        token = response["result"]["qrcode"]
        self.pending = (time.monotonic() + 180, login, token, code)
        qr = qrcode.QRCode(border=4)
        qr.add_data("tuyaSmart--qrLogin?token=" + token)
        qr.make(fit=True)
        return qr.get_matrix()

    def finish(self, device_id):
        if not self.pending or time.monotonic() > self.pending[0]:
            self.pending = None
            raise Problem("Request a fresh QR code and scan it in the phone app.")
        _, login, token, code = self.pending
        ok, info = login.login_result(token, CLIENT, code)
        if not ok:
            raise Problem("No approval yet. Confirm on the phone, then try again or request a new QR code.")
        self.pending = None
        manager = Manager(CLIENT, code, info["terminal_id"], info["endpoint"], info)
        try:
            api = manager.customer_api
            try:
                res = api.get("/v1.0/m/life/ha/devices/detail", {"devIds": device_id})
                devices = (res or {}).get("result") or []
            except ApiRequestException:
                devices = []
            match = next((d for d in devices if d["id"] == device_id), None)
            if not match or not match.get("local_key"):
                for home in manager.home_repository.query_homes():
                    res = api.get("/v1.0/m/life/ha/home/devices", {"homeId": home.id})
                    match = next((d for d in res["result"] if d["id"] == device_id), None)
                    if match:
                        break
            if not match:
                raise Problem("This account doesn’t contain the discovered device. Check the app and home you used to add the bulb.")
            key = match.get("local_key") or match.get("localKey")
            if not key:
                raise Problem("Tuya did not return a LAN key. Use manual pairing if you have the device’s local key.")
            return key, match.get("name") or "My bulb"
        finally:
            try:
                manager.user_repository.unload(info["terminal_id"])
            except Exception:
                pass  # No session tokens are persisted, even if logout is unavailable.
            manager.customer_api.session.close()
            login.session.close()


def rgb_payload(dps, rgb):
    if '20' in dps and '1' not in dps:
        switch, mode, colour, fmt, width = '20', '21', '24', 'hsv16', 12
    else:
        switch, mode, colour, fmt, width = '1', '2', '5', 'rgb8', 14
    if (type(dps.get(switch)) is not bool or not isinstance(dps.get(mode), str)
            or not re.fullmatch('[0-9a-fA-F]{%d}' % width, str(dps.get(colour, '')))):
        raise Problem("This device didn’t report a supported RGB bulb layout. No changes sent.")
    if rgb is None:
        return {switch: False}
    return {switch: True, mode: 'colour',
            colour: tinytuya.BulbDevice.rgb_to_hexvalue(*rgb, fmt)}


@dataclass(frozen=True)
class White:
    level: float  # percent
    temperature: float  # 0 = warmest, 100 = coolest
    fallback: tuple[int, int, int] | None


def setting_payload(dps, setting):
    if not isinstance(setting, White):
        return rgb_payload(dps, setting)
    # Only issue white-specific writes for a recognised bulb layout.
    rgb_payload(dps, None)
    if "20" in dps:
        power, mode, brightness, temp, minimum, scale = "20","21","22","23",10,1000
    else:
        power, mode, brightness, temp, minimum, scale = "1","2","3","4",25,255
    if type(dps.get(brightness)) is not int:
        if setting.fallback is None:
            raise Problem("White light is unavailable. No RGB command was sent.")
        return rgb_payload(dps, setting.fallback)
    values = {power: True, mode: "white",
              brightness: max(minimum, round(setting.level * scale / 100))}
    if type(dps.get(temp)) is int:
        values[temp] = round(setting.temperature * scale / 100)
    return values


def connect(device):
    return tinytuya.Device(device["id"], device["ip"], device["key"],
                           version=device["version"], connection_timeout=3,
                           connection_retry_limit=1, send_retry_limit=0)


def read(bulb):
    state = bulb.status()
    if not state or not state.get('dps'):
        raise Problem("No valid reply. Close the phone’s bulb controls, check power and the local key, then retry.")
    dps = state['dps']
    rgb_payload(dps, None)
    return dps


def write_confirmed(bulb, payload):
    reply = bulb.set_multiple_values(payload)
    observed = (reply or {}).get('dps', {})
    if any(observed.get(k) != v for k, v in payload.items()):
        time.sleep(.15)
        observed = read(bulb)
        if any(str(observed.get(k)).lower() != str(v).lower() for k, v in payload.items()):
            raise Problem("The bulb didn’t confirm the requested setting. Check its power and retry.")


def apply(device, setting, respect_off=False):
    bulb = connect(device)
    before = read(bulb)
    payload = setting_payload(before, setting)
    switch = next(iter(payload))
    if respect_off and before[switch] is False:
        return False
    if any(before.get(k) != v for k, v in payload.items()):
        write_confirmed(bulb, payload)
    return True


class LivePreview:
    """Save only the properties touched by the fade, never timers or other DPs."""
    def __init__(self, device):
        self.bulb = connect(device)
        # This model sends unsolicited partial changes on persistent connections.
        # Request confirmations with a fresh socket to get the full bulb state.
        self.before = read(self.bulb)
        self.previous = None
        self.original = {}

    def show(self, setting):
        payload = setting_payload(self.before, setting)
        if self.previous != payload:
            # A write can reach the bulb even when the reply is lost.
            for key in payload:
                self.original[key] = self.before[key]
            write_confirmed(self.bulb, payload)
            self.previous = payload

    def restore(self):
        try:
            if self.original:
                write_confirmed(self.bulb, self.original)
        finally:
            self.bulb.close()
