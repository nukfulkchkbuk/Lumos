"""Windows local-only evening light controller for the Lumos desktop app."""
import datetime as dt
import logging
import re
import sys
import threading
import time
import winreg
from pathlib import Path

import light
from light import Problem

ROOT = Path(sys.executable).resolve().parent.parent if getattr(sys, "frozen", False) else Path(__file__).resolve().parent
RUN = r"Software\Microsoft\Windows\CurrentVersion\Run"
DEFAULT = dict(start="17:00", end="22:00", high=100, low=12, temperature=75, off=False, enabled=False,
               mode="mixed", switchAt="", endTemperature=0,
               custom=False, startColour="#FFF9EF", endColour="#FF3018")
# Position, display name, full-intensity RGB, fraction of the brightness drop.
STOPS = [(0,"Daylight","#fff9ef",0), (.28,"Late afternoon","#ffdfad",.10),
         (.55,"Golden hour","#ffac55",.34), (.78,"Sunset","#ff6535",.66),
         (1,"Ember","#ff3018",1)]
# The screen labels each interval by its nearest stop. Switch as Golden hour begins.
WHITE_UNTIL = round((STOPS[1][0]+STOPS[2][0])/2, 4)
logging.disable(logging.CRITICAL)  # Never log upstream account responses.


def switch_fraction(settings):
    if settings["mode"] == "white":
        return 1.0
    if settings["mode"] == "rgb":
        return 0.0
    if not settings["switchAt"]:
        return WHITE_UNTIL
    def minutes(key):
        t = dt.time.fromisoformat(settings[key])
        return 60*t.hour + t.minute
    start = minutes("start")
    return ((minutes("switchAt")-start) % 1440) / ((minutes("end")-start) % 1440)


def sample(p, settings):
    for (a, _, left, l), (b, _, right, r) in zip(STOPS, STOPS[1:]):
        if p <= b:
            f = (p-a)/(b-a)
            level = settings['high'] + (settings['low']-settings['high'])*(l+f*(r-l))
            rgb = tuple(round((x+(y-x)*f)*level/100) for x,y in
                        zip(bytes.fromhex(left[1:]), bytes.fromhex(right[1:])))
            return level, rgb


def colour(p, settings):
    return sample(p, settings)[1]


def light_at(p, settings):
    level, fallback = sample(p, settings)
    split = switch_fraction(settings)
    white_only = settings["mode"] == "white"
    if white_only or p < split:
        temp = settings["temperature"] + (settings["endTemperature"]-settings["temperature"])*p/split
        return light.White(level, temp, None if white_only else fallback)
    # A manually timed switch stretches the colour sequence over the remaining time.
    f = (p-split)/(1-split)
    if settings["mode"] == "rgb" or settings["custom"]:
        a,b = (bytes.fromhex(settings[k][1:]) for k in ("startColour","endColour"))
        return tuple(round((x+(y-x)*f)*level/100) for x,y in zip(a,b))
    if split == WHITE_UNTIL:
        return fallback
    _, rgb = sample(WHITE_UNTIL+f*(1-WHITE_UNTIL), {"high":level,"low":level})
    return rgb


def temperature(data):
    value = data.get("temperature", DEFAULT["temperature"])
    if type(value) is not int or not 0 <= value <= 100:
        raise Problem("Choose a white temperature between 0 and 100.")
    return value


def validate(data):
    data = {k:DEFAULT[k] for k in ("temperature","endTemperature","mode","switchAt","custom","startColour","endColour")} | data
    for name in ('start','end'):
        if not re.fullmatch(r'(?:[01]\d|2[0-3]):[0-5]\d', str(data.get(name))):
            raise Problem("Choose a valid start and end time.")
    if data['end'] == data['start']:
        raise Problem("Choose different start and end times.")
    if data["mode"] not in ("mixed","white","rgb"):
        raise Problem("Choose a light mode.")
    if data["mode"]!="mixed":
        data["switchAt"]=""
    if data["switchAt"]:
        if (not re.fullmatch(r'(?:[01]\d|2[0-3]):[0-5]\d',data["switchAt"])
                or not 0 < switch_fraction(data) < 1):
            raise Problem("Choose a switch time between start and end, or use Auto.")
    if type(data["endTemperature"]) is not int or not 0 <= data["endTemperature"] <= 100:
        raise Problem("Choose an end temperature between 0 and 100.")
    if any(type(data.get(k)) is not int for k in ('high','low')) or not 1 <= data['low'] <= data['high'] <= 100:
        raise Problem("Choose a final brightness between 1% and the starting brightness.")
    if any(type(data.get(k)) is not bool for k in ('off','enabled','custom')):
        raise Problem("Check your schedule options.")
    for k in ("startColour", "endColour"):
        if not isinstance(data[k],str) or not re.fullmatch("#[0-9a-fA-F]{6}",data[k]):
            raise Problem("Choose valid start and end colours.")
    temperature(data)
    return {k:data[k] for k in DEFAULT}


def window(now, cfg):
    start, end = [dt.datetime.combine(now.date(), dt.time.fromisoformat(cfg[k])) for k in ('start','end')]
    if end < start:
        if now < end:
            start -= dt.timedelta(days=1)
        else:
            end += dt.timedelta(days=1)
    return start, end


def startup(enable=None):
    try:
        return startup_entry(enable)
    except OSError:
        if enable is not None:
            raise Problem("Windows did not allow changes to login apps.")
        return False


def startup_entry(enable):
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN, 0,
                        winreg.KEY_READ if enable is None else winreg.KEY_SET_VALUE) as key:
        if enable is True:
            exe = ROOT / "Lumos.exe"
            winreg.SetValueEx(key,"LumosEvening",0,winreg.REG_SZ,f'"{exe}" --silent')
        elif enable is False:
            try:
                winreg.DeleteValue(key,"LumosEvening")
            except FileNotFoundError:
                pass
        else:
            try:
                return str(ROOT / "Lumos.exe") in winreg.QueryValueEx(key,"LumosEvening")[0]
            except FileNotFoundError:
                return False


class Controller:
    def __init__(self):
        self.lock = threading.Lock()
        self.pairing = light.Pairing()
        self.device = light.load("device")
        self.choices = []
        self.cfg = DEFAULT | light.load("schedule")
        self.message = ""
        self.last = ""
        self.error = ""
        self.next_try = 0
        self.failures = 0
        self.preview = None
        self.preview_deadline = 0
        self.dancing = False
        self.restore_failures = 0

    def state(self):
        return dict(ip=self.device.get("ip"), version=self.device.get("version"),
                    name=self.device.get("name","Selected device" if self.device else "Find your bulb"),
                    paired=bool(self.device.get("key")),
                    choices=[f'{d["ip"]}   ·   Tuya {d["version"]}' for d in self.choices],
                    config={k:self.cfg[k] for k in DEFAULT}, stops=STOPS, whiteUntil=WHITE_UNTIL,
                    startup=startup(), message=self.message, error=self.error, last=self.last,
                    paused=self.cfg.get('paused'), running=self.cfg.get('running'))

    def schedule(self, **values):
        cfg = self.cfg | values
        light.save("schedule", cfg)
        self.cfg = cfg

    def remember(self, device):
        light.save("device", device)
        self.device = device

    def tick(self, now):
        if self.preview is not None:
            if time.monotonic() >= self.preview_deadline:
                try:
                    self.end_preview()
                except Problem:
                    # Preview retries must not alter normal schedule retry state.
                    pass
            return
        if self.pairing.pending and time.monotonic() > self.pairing.pending[0]:
            self.pairing.pending = None
        if not self.cfg["enabled"] or not self.device.get("key") or time.monotonic() < self.next_try:
            return
        start, end = window(now, self.cfg)
        run = start.isoformat()
        running = self.cfg.get("running")
        active = start <= now < end
        if active and self.cfg.get("paused") == run:
            return
        if not active and not running:
            return
        # A sleeping computer can wake after the window. Never turn on a bulb
        # hours later, and only finish a session we actually started.
        if not active:
            previous = dt.datetime.fromisoformat(running)
            finish = window(previous, self.cfg)[1]
            if not finish <= now < finish + dt.timedelta(minutes=10):
                self.schedule(running=None)
                self.message = "Waiting for the next evening."
                self.error = ""
                return
        p = (now-start)/(end-start) if active else 1
        setting = None if not active and self.cfg["off"] else light_at(p, self.cfg)
        if self.failures and self.failures % 3 == 0:
            self.remember(self.device | light.discover(self.device["id"]))
        ok = light.apply(self.device, setting, respect_off=(running == run or not active))
        self.failures = 0
        self.error = ""
        if not ok:
            self.schedule(paused=running, running=None)
            self.message = "Light switched off. Waiting for the next evening."
            return
        self.last = now.strftime("%H:%M:%S")
        if active:
            if running != run:
                self.schedule(running=run, paused=None)
            self.message = "Evening fade in progress."
            self.next_try = time.monotonic() + min(15, (end-now).total_seconds(), (end-start).total_seconds()/100)
        else:
            self.schedule(running=None)
            self.message = "Finished for tonight."

    def worker(self):
        while True:
            with self.lock:
                try:
                    self.tick(dt.datetime.now())
                except Exception as exc:
                    self.failures += 1
                    self.error = (str(exc) if isinstance(exc, Problem) else "Bulb unavailable.") + " Retrying in 30 seconds."
                    self.next_try = time.monotonic()+30
            time.sleep(1)

    def end_preview(self):
        if self.preview is None:
            return
        try:
            self.preview.restore()
        except Exception as exc:
            self.restore_failures += 1
            if self.restore_failures >= 3:
                self.preview = None
                self.dancing = False
                self.error = "Couldn’t confirm restoration. Check the bulb and set it manually."
                raise Problem(self.error) from exc
            self.preview_deadline = time.monotonic() + 5
            self.error = "Couldn’t restore the light. Check power and Wi-Fi. Retrying…"
            raise Problem(self.error) from exc
        self.preview = None
        self.error = ""
        self.message = ("Dance mode stopped." if self.dancing else "Preview ended.") + " Previous light setting restored."
        self.dancing = False

    def dance_command(self, path, data):
        # Share preview's exclusive access, watchdog, restore retries and EOF cleanup.
        if path == "dance_start":
            if not self.device.get("key"):
                raise Problem("Pair the bulb first.")
            if self.preview is not None:
                raise Problem("Wait for the previous light setting to be restored.")
            self.preview = light.LivePreview(self.device)
            self.dancing = True
            self.restore_failures = 0
        elif not self.dancing or self.preview is None:
            raise Problem("Dance mode ended. Check the bulb before restarting.")
        if path == "dance_end":
            self.end_preview()
            return self.state()
        try:
            rgb = data.get("rgb")
            if not isinstance(rgb, list) or len(rgb) != 3 or not all(
                    type(c) is int and 0 <= c <= 255 for c in rgb):
                raise Problem("Invalid dance colour.")
            if path == "dance_start":
                self.preview.bulb.set_sendWait(0.025)
            self.preview.show(tuple(rgb))
            self.preview_deadline = time.monotonic() + 5
        except Exception:
            self.end_preview()
            raise
        return {"ok": True}

    def preview_command(self, path, data):
        if path == "preview_end":
            self.end_preview()
            return self.state()
        if path == "preview_start":
            if not self.device.get("key"):
                raise Problem("Pair the bulb first.")
            if self.preview is not None:
                self.end_preview()
            self.preview_settings = validate(DEFAULT | data)
            self.preview = light.LivePreview(self.device)
            self.restore_failures = 0
            p = 0
        else:
            if self.preview is None:
                raise Problem("The live preview timed out. Press Play to restart.")
            p = data["position"]
        try:
            if not 0 <= p <= 1:
                raise Problem("Invalid preview position.")
            self.preview.show(light_at(p, self.preview_settings))
            self.preview_deadline = time.monotonic() + 5
        except Exception:
            self.end_preview()
            raise
        return {"ok": True}

    def command(self, path, data):
        if path in ("dance_start", "dance_frame", "dance_end"):
            return self.dance_command(path, data)
        if self.dancing and self.preview is not None:
            raise Problem("Stop Dance mode first.")
        if path in ("preview_start", "preview_frame", "preview_end"):
            return self.preview_command(path, data)
        if self.preview is not None:
            raise Problem("Waiting for the previous bulb setting to be restored.")
        if path == "find":
            if self.device.get("key"):
                self.remember(self.device | light.discover(self.device["id"]))
                self.message = "Found your paired bulb."
            else:
                self.pairing.pending = None
                self.choices = light.candidates()
                if not self.choices:
                    raise Problem("No devices found. Check Wi-Fi and firewall access, then try again.")
                self.device = self.choices[0] if len(self.choices)==1 else {}
                self.message = ("One device found. Pair to check RGB support." if self.device
                                else "Select the bulb by its local address.")
        elif path == "select":
            index=data.get("index")
            if self.device.get("key") or type(index) is not int or not 0 <= index < len(self.choices):
                raise Problem("Find devices and select your bulb first.")
            self.pairing.pending=None
            self.device=self.choices[index]
            self.message="Pair this device to check RGB support."
        elif path == "qr":
            if not self.device:
                raise Problem("Find the bulb first.")
            return {"matrix":self.pairing.qr(data["code"].strip())}
        elif path in ("finish","key"):
            if not self.device:
                raise Problem("Find the bulb first.")
            key, name = (self.pairing.finish(self.device['id']) if path == 'finish'
                         else (data["key"], "My bulb"))
            if len(key.encode()) != 16:
                raise Problem("A Tuya local key must be 16 bytes.")
            candidate = self.device | dict(key=key, name=name)
            light.read(light.connect(candidate))
            self.remember(candidate)
            self.choices=[]
            self.pairing.pending=None
            self.message = "RGB controls verified. Ready for local control."
        elif path == "forget":
            self.schedule(enabled=False, running=None, paused=None)
            self.remember({})
            self.choices=[]
            self.message = "Local key removed."
            self.pairing.pending = None
        elif path == "save":
            config = validate(data)
            if config["enabled"] and not self.device.get("key"):
                raise Problem("Pair the bulb before enabling automation.")
            self.schedule(**config, paused=None, running=None)
            self.message = "Schedule enabled." if config["enabled"] else "Schedule saved. Automation is off."
            self.next_try = self.failures = 0
        elif path == "startup":
            startup(data.get('enable') is True)
        elif path in ("manual","off","check"):
            if not self.device.get("key"):
                raise Problem("Pair the bulb first.")
            if path == "check":
                dps = light.read(light.connect(self.device))
                mode = dps.get('21', dps.get('2'))
                self.message = f"Bulb is on in {mode} mode." if dps.get('20',dps.get('1')) else "Bulb is off."
            else:
                setting = None
                if path == "manual":
                    if not re.fullmatch('#[0-9a-fA-F]{6}',data['hex']) or not 1 <= data['level'] <= 100:
                        raise Problem("Choose a colour and brightness.")
                    rgb = tuple(round(n*data["level"]/100) for n in bytes.fromhex(data['hex'][1:]))
                    if not any(rgb):
                        raise Problem("Choose a brighter colour or use Off.")
                    setting = light.White(data["level"],temperature(data),rgb) if data.get("white") is True else rgb
                light.apply(self.device, setting)
                start, end = window(dt.datetime.now(),self.cfg)
                pause = self.cfg['enabled'] and start <= dt.datetime.now() < end
                self.schedule(paused=start.isoformat() if pause else None, running=None)
                self.message = ("Manual control. Paused until next start." if pause else "Manual setting applied.")
            self.last = dt.datetime.now().strftime("%H:%M:%S")
        else:
            raise Problem("Unknown action.")
        self.error = ""
        return self.state()
