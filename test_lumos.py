"""Offline tests use temporary storage, fake approvals and simulated bulbs."""
import datetime as dt
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch, Mock

import light
import lumos

KEY = "offline-example!"
BULB = {"20": True, "21": "white", "24": "0000000003e8"}
FAKE = dict(id='simulated', ip='127.0.0.1', version=3.3, key=KEY, name='Test')


class Tests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        folder = patch.object(light, "DATA", Path(temp.name))
        folder.start()
        self.addCleanup(folder.stop)
        light.save("device", FAKE)
        self.c = lumos.Controller()
        self.c.schedule(enabled=True)

    def step(self, stamp):
        self.c.next_try = 0
        self.c.tick(dt.datetime.fromisoformat('2026-12-'+stamp))

    @patch("light.connect")
    def test_dance_restore(self, connect):
        bulb = connect.return_value
        bulb.set_multiple_values.side_effect = lambda p: {"dps": p}
        for original in (BULB, BULB | {"20": False}, {"1": True, "2": "colour", "5": "ff00000000ffff"}):
            bulb.status.return_value = {"dps": original | {"26": 100}}
            self.c.command("dance_start", {"rgb": [23, 45, 255]})
            bulb.set_multiple_values.assert_called_with(light.rgb_payload(original, (23, 45, 255)))
            count = bulb.set_multiple_values.call_count
            self.c.command("dance_frame", {"rgb": [23, 45, 255]})
            self.assertEqual(count, bulb.set_multiple_values.call_count)
            with self.assertRaises(light.Problem):
                self.c.command("preview_start", {})
            with patch("light.apply") as scheduled:
                self.step("17 19:00")
                scheduled.assert_not_called()
                self.c.command("dance_end", {})
                bulb.set_multiple_values.assert_called_with(original)
                self.step("17 19:01")
                scheduled.assert_called_once()

    @patch("light.connect")
    def test_dance_interrupt(self, connect):
        bulb = connect.return_value
        bulb.status.return_value = {"dps": BULB}
        bulb.set_multiple_values.side_effect = lambda p: {"dps": p}
        self.c.command("dance_start", {"rgb": [255, 30, 10]})
        self.c.preview_deadline = 0
        self.step("17 20:00")
        bulb.set_multiple_values.assert_called_with(BULB)
        with self.assertRaises(light.Problem):
            self.c.command("dance_frame", {"rgb": [12, 12, 12]})
        self.c.command("dance_start", {"rgb": [15, 25, 10]})
        with self.assertRaises(light.Problem):
            self.c.command("dance_frame", {"rgb": [256, -1, False]})
        bulb.set_multiple_values.assert_called_with(BULB)
        self.assertIsNone(self.c.preview)
        self.c.command("forget", {})
        with self.assertRaises(light.Problem):
            self.c.command("dance_start", {"rgb": [15, 25, 10]})

    def test_private_storage(self):
        self.assertNotIn(KEY.encode(), (light.DATA/'device').read_bytes())
        self.assertNotIn(KEY, str(self.c.state()))
        self.assertEqual(self.c.device, FAKE)
        self.c.command('forget',{})
        self.assertNotIn('key',light.load("device"))
        self.assertFalse(lumos.Controller().cfg['enabled'])

    @patch("light.connect")
    @patch("tinytuya.scanner.devices")
    def test_fresh_install(self, devices, connect):
        with tempfile.TemporaryDirectory() as fresh, patch.object(light,"DATA",Path(fresh)):
            c=lumos.Controller()
            self.assertFalse(c.state()['paired'])
            self.assertIsNone(c.state()['ip'])
            self.assertFalse(c.state()['config']['enabled'])
            for cmd in ('manual','off','check','preview_start','qr'):
                with self.assertRaises(light.Problem):
                    c.command(cmd,{})
            devices.assert_not_called()
            devices.return_value={
                'sample-a':dict(ip='10.20.30.1',version='3.3',key='ignore'),
                'sample-b':dict(ip='10.20.30.2',version='3.4'),
                'outside':dict(ip='203.0.113.1',version='3.3')}
            result=c.command('find',{})
            self.assertEqual(len(result['choices']),2)
            self.assertFalse(devices.call_args.kwargs['poll'])
            self.assertIsNone(result['ip'])
            self.assertEqual(c.command('select',dict(index=1))['ip'],'10.20.30.2')
            with self.assertRaises(light.Problem):
                c.command('off',{})
            self.assertFalse(c.state()['paired'])
            connect.assert_not_called()

    def test_curve(self):
        values = [lumos.colour(i/1000,lumos.DEFAULT) for i in range(1001)]
        self.assertEqual(values[0], (255,249,239))
        self.assertEqual(values[-1], (31,6,3))
        self.assertTrue(all(all(x>=y for x,y in zip(a,b)) for a,b in zip(values,values[1:])))

    @patch("light.connect")
    def test_live_preview(self, connect):
        bulb=connect.return_value
        bulb.set_multiple_values.side_effect=lambda values: {"dps": values}
        for original in (BULB, BULB | {"20":False,"21":"colour"},
                         {"1":True,"2":"colour","5":"ff00000000ffff"}):
            bulb.status.return_value={"dps":original}
            self.c.command("preview_start",dict(high=85,low=9))
            bulb.set_multiple_values.assert_called_with(light.rgb_payload(original,lumos.colour(0,{"high":85,"low":9})))
            self.c.command("preview_frame",{"position":1})
            bulb.set_multiple_values.assert_called_with(light.rgb_payload(original,lumos.colour(1,{"high":85,"low":9})))
            with patch("light.apply") as scheduled:
                self.step("17 19:00")
                scheduled.assert_not_called()
            self.c.command("preview_end",{})
            bulb.set_multiple_values.assert_called_with(original)
            self.assertEqual(light.load("schedule"),lumos.DEFAULT|{"enabled":True})
            self.assertIsNone(self.c.preview)

    @patch("light.connect")
    def test_preview_timeout_and_failure(self,connect):
        bulb=connect.return_value
        bulb.status.return_value={"dps":BULB}
        bulb.set_multiple_values.side_effect=lambda values: {"dps":values}
        self.c.command("preview_start",dict(high=70,low=5))
        self.c.preview_deadline=0
        self.step("17 20:00")
        bulb.set_multiple_values.assert_called_with(BULB)
        self.c.command("preview_start",dict(high=70,low=5))
        bulb.set_multiple_values.side_effect=[light.Problem("offline"),{"dps":BULB}]
        with self.assertRaises(light.Problem):
            self.c.command("preview_frame",dict(position=.6))
        bulb.set_multiple_values.assert_called_with(BULB)
        self.assertIsNone(self.c.preview)

    @patch("light.apply", return_value=True)
    def test_day_and_end_once(self, apply):
        self.step('17 16:59')
        apply.assert_not_called()
        self.step('17 17:00')
        apply.assert_called_once_with(FAKE, light.White(100,75,(255,249,239)), respect_off=False)
        self.step('17 19:30')
        apply.assert_called_with(FAKE,lumos.colour(.5,lumos.DEFAULT),respect_off=True)
        self.step('17 22:00')
        apply.assert_called_with(FAKE,(31,6,3),respect_off=True)
        self.step('17 22:01')
        self.assertEqual(apply.call_count,3)

    @patch("light.apply", return_value=True)
    def test_overnight_and_auto_off(self, apply):
        self.c.schedule(start="23:00",end="01:00",off=True)
        self.step('17 23:00')
        self.step('18 00:00')
        apply.assert_called_with(FAKE,lumos.colour(.5,lumos.DEFAULT),respect_off=True)
        self.step('18 01:00')
        apply.assert_called_with(FAKE,None,respect_off=True)
        self.assertFalse(self.c.cfg["running"])

    @patch("light.apply", return_value=True)
    def test_restart_does_not_relight(self, apply):
        self.step('17 19:00')
        self.c=lumos.Controller()
        apply.return_value=False
        self.step('17 20:00')
        self.assertTrue(apply.call_args.kwargs['respect_off'])
        self.step('17 20:15')
        self.step('17 22:00')
        self.assertEqual(apply.call_count,2)
        self.step('18 17:01')
        self.assertFalse(apply.call_args.kwargs['respect_off'])

    @patch("light.apply",return_value=True)
    def test_sleep(self, apply):
        self.step('17 17:10')
        self.step('18 07:30')
        self.assertEqual(apply.call_count,1)
        self.assertIsNone(self.c.cfg['running'])

    def test_dps(self):
        rgb = (255,0,0)
        self.assertEqual(light.rgb_payload(BULB,rgb),{'20':True,'21':'colour','24':'000003e803e8'})
        self.assertEqual(light.rgb_payload({'1':False,'2':'white','5':'0'*14},rgb),
                         {'1':True,'2':'colour','5':'ff00000000ffff'})
        for state in ({'1':True}, {'1':True,'2':20,'5':100}, {'20':True,'21':'colour','24':'xx'}):
            with self.assertRaises(light.Problem):
                light.rgb_payload(state,rgb)

    @patch("light.connect")
    def test_white_only_never_writes_rgb(self, connect):
        bulb=connect.return_value
        bulb.status.return_value={"dps":BULB | {"22":10,"23":0}}
        writes=[]
        def record(values):
            writes.append(values)
            return {"dps":values}
        bulb.set_multiple_values.side_effect=record
        cfg=lumos.DEFAULT|dict(enabled=True,mode="white",temperature=90,endTemperature=10)
        self.c.command("save",cfg)
        self.c.command("preview_start",cfg)
        for p in [.25,.5,.8,1]:
            self.c.command("preview_frame",dict(position=p))
        self.assertEqual(writes[-1],{"20":True,"21":"white","22":120,"23":100})
        self.c.command("preview_end",{})
        self.step("17 17:00")
        self.step("17 19:30")
        self.step("17 22:00")
        for write in writes:
            self.assertNotIn("24",write)
            self.assertEqual(write["21"],"white")
        with self.assertRaises(light.Problem):
            light.setting_payload(BULB,lumos.light_at(.5,cfg))

    def test_custom_fade(self):
        cfg=lumos.DEFAULT|dict(mode="rgb",startColour="#FF0000",endColour="#0000FF",low=100)
        self.assertEqual(lumos.light_at(0,cfg),(255,0,0))
        self.assertEqual(lumos.light_at(.5,cfg),(128,0,128))
        self.assertEqual(lumos.light_at(1,cfg),(0,0,255))
        self.c.command("save",cfg)
        self.assertEqual(lumos.Controller().cfg["endColour"],"#0000FF")
        for bad in [dict(startColour="bad"),dict(mode="invalid"),dict(endTemperature=105)]:
            with self.assertRaises(light.Problem):
                lumos.validate(cfg|bad)

    def test_switch_time(self):
        cfg=lumos.DEFAULT|dict(start="22:00",end="02:00",switchAt="01:00",custom=True,low=100)
        self.assertEqual(lumos.switch_fraction(lumos.validate(cfg)),.75)
        self.assertIsInstance(lumos.light_at(.749,cfg),light.White)
        self.assertEqual(lumos.light_at(.75,cfg),(255,249,239))
        self.assertEqual(lumos.light_at(1,cfg),(255,48,24))
        self.assertIsInstance(lumos.light_at(.75,cfg|{"custom":False}),tuple)
        for bad in ["22:00","02:00","19:00","1:00"]:
            with self.assertRaises(light.Problem):
                lumos.validate(cfg|{"switchAt":bad})

    def test_native_daylight(self):
        before = BULB | {"22":10,"23":0}
        cfg = lumos.DEFAULT | {"temperature":82,"high":90}
        start = lumos.light_at(0,cfg)
        self.assertEqual(light.setting_payload(before,start),
                         {"20":True,"21":"white","22":900,"23":820})
        self.assertEqual(light.setting_payload(BULB,start), light.rgb_payload(BULB,start.fallback))
        half = lumos.light_at(lumos.WHITE_UNTIL/2,cfg)
        self.assertAlmostEqual(half.temperature,41)
        self.assertLess(half.level,start.level)
        for p in [lumos.WHITE_UNTIL,.55,.78,1]:
            self.assertEqual(light.setting_payload(before,lumos.light_at(p,cfg))["21"],"colour")
        self.assertEqual(lumos.validate({k:v for k,v in cfg.items() if k!="temperature"})["temperature"],75)
        with self.assertRaises(light.Problem):
            lumos.validate(cfg|{"temperature":101})

    @patch("light.connect")
    def test_restore_white_and_rgb(self, connect):
        bulb=connect.return_value
        bulb.set_multiple_values.side_effect=lambda values: {"dps":values}
        for power,mode in [(True,"white"),(True,"colour"),(False,"white")]:
            before = BULB | {"20":power,"21":mode,"22":445,"23":84}
            bulb.status.return_value={"dps":before|{"25":"scene","26":45}}
            self.c.command("preview_start",dict(high=37,low=1,temperature=91))
            bulb.set_multiple_values.assert_called_with({"20":True,"21":"white","22":370,"23":910})
            self.c.command("preview_frame",dict(position=.66))
            self.assertEqual(bulb.set_multiple_values.call_args.args[0]["21"],"colour")
            self.c.command("preview_end",{})
            bulb.set_multiple_values.assert_called_with(before)

    @patch("light.apply")
    def test_manual_white(self, apply):
        args=dict(level=42,temperature=50,hex="#fff9ef")
        self.c.command("manual",args|{"white":True})
        apply.assert_called_with(FAKE, light.White(42,50,(107,105,100)))
        self.c.command("manual",args|{"white":False})
        apply.assert_called_with(FAKE,(107,105,100))

    @patch("light.connect")
    def test_confirm_commands(self, connect):
        device=connect.return_value
        device.status.return_value={'dps':BULB}
        device.set_multiple_values.return_value={'dps':{'20':False}}
        self.assertTrue(light.apply(FAKE,None))
        device.set_multiple_values.return_value=None
        with self.assertRaises(light.Problem):
            light.apply(FAKE,None)
        device.status.return_value={'dps':BULB | {'20':False}}
        self.assertFalse(light.apply(FAKE,(1,1,1),respect_off=True))
        self.assertEqual(device.set_multiple_values.call_count,2)

    def test_validation(self):
        for invalid in [dict(high=101),dict(end='26:00'),dict(low=0),dict(end='17:00')]:
            with self.assertRaises(light.Problem):
                self.c.command("save",lumos.DEFAULT|invalid)
        self.c.command("forget",{})
        with self.assertRaises(light.Problem):
            self.c.command("save",lumos.DEFAULT|dict(enabled=True))

    @patch("light.connect")
    @patch("light.Manager")
    @patch("light.LoginControl")
    def test_approval(self, login, manager, connect):
        self.c.command("forget",{})
        self.c.device={k:FAKE[k] for k in ('id','ip','version')}
        login.return_value.qr_code.return_value=dict(success=True,result=dict(qrcode='stub'))
        login.return_value.login_result.return_value=(True,dict(terminal_id='fake',endpoint='fake'))
        manager.return_value.customer_api.get.return_value=dict(result=[dict(id='simulated',local_key=KEY,name='Test')])
        connect.return_value.status.return_value={'dps':BULB}
        matrix=self.c.command("qr",dict(code="stub"))["matrix"]
        self.assertTrue(matrix)
        result=self.c.command("finish",{})
        self.assertTrue(result['paired'])
        self.assertEqual(light.load('device'),FAKE)
        manager.return_value.user_repository.unload.assert_called_once()
        connect.return_value.set_multiple_values.assert_not_called()

    @patch("light.apply",side_effect=light.Problem("offline"))
    def test_failed_start_is_retryable(self, apply):
        with self.assertRaises(light.Problem):
            self.step('17 17:00')
        self.assertFalse(self.c.cfg.get('running'))
        apply.side_effect=None
        apply.return_value=True
        self.step('17 17:01')
        self.assertTrue(self.c.cfg.get('running'))


if __name__=='__main__':
    unittest.main()
