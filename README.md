# Lumos

Lumos is a free, open-source Windows app designed to support your circadian rhythm by gradually warming and dimming the light in your room as evening falls.

Choose when your evening starts and ends. Preview the whole fade in 12 seconds, then let Lumos run in the system tray. Use only the white LEDs, switch to colour at a time you choose, or fade between two colours. After pairing, Lumos controls a compatible Tuya Wi-Fi bulb over your home network.

**[Download Lumos for Windows x64](https://github.com/nukfulkchkbuk/Lumos/releases/latest/download/Lumos-win-x64.zip)** · [Release notes and SHA-256](https://github.com/nukfulkchkbuk/Lumos/releases/latest) · [MIT licence](LICENSE)

![Lumos preview with a simulated reading lamp, an evening timeline and a daily lighting schedule](images/lumos.png)

## Get started

1. On a 64-bit Windows PC, download **Lumos-win-x64.zip** from Releases. Choose **Extract All** and keep the entire folder together. The app includes its own runtimes. No Python installation, web server or administrator access is required.
2. Run **Lumos.exe**. The build is unsigned. You can verify its SHA-256 against the release or build from source below.
3. Try **Play preview** on screen. For physical control, connect your PC and your own compatible bulb to the same trusted home network and click **Find devices**. Allow local discovery on your private network if Windows asks. If you see multiple addresses, choose your bulb using the address in your router or phone app. Other Tuya devices can appear in this list.
4. Pair using one of the methods below. Check the name and use **Check bulb** before sending a command. Start with low brightness. **On bulb** is enabled after pairing and can turn the light on.
5. Set the start and end times, select a fade mode and test a preview. Switch **Daily schedule** on and click **Save schedule**. Saving during an active time window can immediately start the fade.

Lumos controls one bulb at a time. It was tested on a Tuya 3.3 Wi-Fi RGB bulb with tunable white. It expects standard Tuya RGB data points (1, 2, 5 or 20, 21, 24). Support varies by model. Discovery alone does not guarantee compatibility. Bridge-only, Bluetooth, Zigbee and Matter devices are out of scope.

## Pair your own light

- **Local key**. If you already have the device's 16-byte Tuya local key, select **Use a local key instead**. This path needs no cloud login.
- **Phone approval**. In Smart Life or Tuya Smart, go to **Me → Settings → Account and Security → User Code**. Enter the code in Lumos and click **Get QR code**. Use the app scanner to review and approve the request, close the mobile light controls, then click **I’ve approved it** within three minutes. A guest account may lack this option.

The optional QR flow uses Tuya's internet service and the public Home Assistant integration identifier. The phone prompt can say **Home Assistant**. The authorisation can cover other devices in your account. Lumos requests the selected device, may check the home's device list to find a match, attempts to end the session and does not save account tokens. Only approve requests you initiated and understand. This is an independent project, unaffiliated with Tuya or Home Assistant.

## Design an evening

During an active fade, **Live schedule** follows the current time and scheduled brightness. Drag the timeline to preview another time on screen. **Back to live** or Escape resumes tracking. The bulb panel keeps showing the scheduled brightness during a timeline preview. Unsaved edits appear as a separate preview until saved.

| Mode | Behaviour |
| --- | --- |
| White only | Adjust the start and end white temperatures independently. Sends no RGB colour commands. |
| White → RGB | Warm the white LEDs until the chosen switch time. Auto switches about 42% through the evening. Use the sunset preset or choose Custom RGB. |
| RGB only | Fade directly from the start colour to the end colour. Use the wheel, hex or RGB inputs. Brightness scales the colours. |

The preview uses unsaved settings. **Stop & restore** ends it early. Lumos attempts to return the previous light state, including if you close the window mid-preview. Check the bulb if the network drops. Changing colour manually in Lumos pauses that evening's active schedule. Schedules can cross midnight and use the PC's local clock. Leave the PC awake and the bulb powered. Select **Switch off at the end** if you don't want the last colour to stay on.

Closing the window leaves Lumos in the tray. Click the sunset icon to reopen it, or right-click and choose **Quit Lumos**. **Settings → Run in the tray at Windows sign-in** is optional. Disable that setting before moving or removing the folder.

## Dance mode

![Dance mode in standby with audio, lighting and palette controls](images/dance.png)

With a paired bulb, open **Settings → Dance mode audio** or **Dance mode** to choose a microphone or the speakers or headphones playing your music. Click the refresh arrow after connecting a device. **Auto** follows the louder side of a stereo microphone interface. Pick **Input 1** or **Input 2** to isolate a channel. Lumos remembers the source, device choices and channel in your Windows profile.

**Start dancing** begins local audio analysis and can turn the bulb on. The light switches to RGB even if your evening schedule uses white only. Try **Chill** first. Choose a style, edit the four colours, set minimum and maximum brightness, then tune sensitivity, speed and smoothing. **Bass only** follows low frequencies. Silence fades towards the minimum. A busy network or slow bulb can delay colour changes.

Use **Stop & restore**, return to **Evening light**, or close the window to stop audio and restore the previous bulb setting. The schedule can then continue. Check the bulb if the connection drops. Minimising keeps the session running. Dance mode never starts at sign-in. Audio is analysed in memory using NAudio. Lumos saves no audio and passes only colour values to the controller during playback. If the microphone fails to open, try Auto and check desktop microphone permissions in Windows.

## Privacy and troubleshooting

- Every install starts unpaired on a fresh Windows profile. The app does not provide a remote-control server. Pairing data and preferences are protected with Windows DPAPI under `%LOCALAPPDATA%\Lumos\profile`. The WPF interface and local helper communicate over private process streams. Bulb commands travel on the LAN. Your bulb or its vendor app may independently contact cloud services.
- If discovery comes up empty, allow the Controller helper on your private home network and click **Find devices** again. If the bulb stops responding later, check power and Wi-Fi, close other light controllers and click **Find again**. Re-pairing a bulb in its vendor app can rotate the local key. **Forget bulb** disables the schedule and removes the saved pairing from Lumos.
- Never post local keys, private addresses, QR or user codes, account information or device IDs in issues. For a bug report, include the Windows version, bulb model, app version and what happened.

## Build and contribute

Use Windows x64, Python 3.12, .NET 10 SDK and PowerShell 7. Native sources are under `native/`. The controller is in `lumos.py`, the device adapter in `light.py` and the private pipe protocol in `desktop.py`.

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-build.txt
.\.venv\Scripts\python.exe -m unittest -v
.\build.ps1
```

The script runs offline tests with simulated devices and builds `dist\Lumos-win-x64.zip` and its SHA-256 file. Python application dependencies are pinned in `requirements-lock.txt`. The build uses PyInstaller and a self-contained .NET desktop publish. Share improvements through issues and pull requests. For device support, include a simulated example with identifying details removed.

[MIT licensed](LICENSE). Third-party packages retain their own licences, provided in the download's Licenses folder.
