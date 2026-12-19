<p align="center">
  <img src="docs/wordmark.png" width="322" alt="PadRelay">
</p>

<p align="center">A small Windows tray app that turns your gamepad's extra buttons into keyboard shortcuts.</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-b4f03c?style=flat-square&amp;labelColor=42206f" alt="Platform: Windows 10 and 11">
  <img src="https://img.shields.io/badge/runtime-.NET%204.8-72dd55?style=flat-square&amp;labelColor=42206f" alt="Runtime: .NET 4.8">
  <img src="https://img.shields.io/badge/license-MIT-2fcb84?style=flat-square&amp;labelColor=42206f" alt="License: MIT">
  <img src="https://img.shields.io/badge/release-v1.0-0ebaa8?style=flat-square&amp;labelColor=42206f" alt="Release: v1.0">
</p>

Plenty of gamepads have buttons that Windows and most games never use: back paddles, extra bumpers, the odd button on a cheap or unusual pad. PadRelay runs in the tray, reads the controller and sends the shortcut you assigned to each button, so those buttons work in any game, emulator or launcher and on the desktop.

<p align="center">
  <img src="docs/setup.png" width="640" alt="PadRelay setup window">
</p>

## What it does

- Each button gets a tap shortcut and a hold shortcut (a hold is half a second). A back button could switch windows on tap and take a screenshot on hold.
- Combos fire when you hold two buttons together for a few seconds. Holding two back buttons for 10 seconds could send Alt+F4, for example.
- It works in any game or app, whatever launcher the game came from.
- A shortcut is any mix of Ctrl, Alt, Shift and Win plus one key, so media keys, F13 to F24 and your NVIDIA or Discord hotkeys all work.
- You teach it a button by pressing that button twice in the setup window. You never have to edit a config file by hand.
- It uses about 15 MB of RAM and no CPU you'd notice, and it goes quiet while the controller is off.
- The setup window follows Windows dark or light mode.
- It's one small exe that runs on the .NET built into Windows, so it needs no admin rights and nothing else installed.

## Controllers

PadRelay works with controllers that Windows lists as a game controller (a joystick or gamepad), which covers most generic, budget and unusual USB and Bluetooth pads. A button can be used if it reaches Windows as a button of its own.

To check a controller before installing, press Win+R, run `joy.cpl`, open your controller's Properties and press the extra buttons. If a button lights up as its own number there, PadRelay can most likely use it.

| Controller | Status |
|---|---|
| 8BitDo Ultimate 2C Wireless, 2.4 GHz dongle | Tested, L4 and R4 work |
| 8BitDo Ultimate 2C, USB cable | Doesn't work. On the cable the 2C acts as an Xbox 360 controller and never sends L4 or R4. Use the dongle. |
| Xbox controllers, including Elite paddles | Doesn't work. Windows hides the paddles from normal apps; tools that read them install their own driver. |
| DualSense Edge | Untested. The back buttons are in the controller's data, but it's unconfirmed whether Windows passes them on. |
| Other gamepads | Untested, but likely if the buttons show up in `joy.cpl`. Reports in [Issues](../../issues) are welcome. |

Some buttons never reach the PC at all, for example buttons the controller handles itself (profile or turbo keys, like the star and square buttons on the 2C). Buttons the controller maps to other buttons in its own settings arrive as those other buttons.

## Install

1. Download `PadRelay.zip` from [Releases](../../releases) and unzip it anywhere.
2. Run `Install.cmd`. The setup window opens.
3. Click Detect and press any button on the controller.
4. Click "+ Add button" and press the extra button twice. Repeat for each button.
5. Pick a tap and a hold shortcut for each one and click Save.

The tray icon is green while the macros are on, orange when they're paused and grey when the controller is off. Right-click it to pause, check your shortcuts or open setup again. `Uninstall.cmd` removes everything.

The exe isn't signed, so Windows may warn you the first time you run it. Click "More info" and then "Run anyway".

<p align="center">
  <img src="docs/shortcut-editor.png" width="420" alt="Shortcut editor">
</p>

## Good to know

- PadRelay reads the controller and presses keys, the same way a keyboard does. It doesn't change games, settings or drivers.
- Give each button the shortcut your app actually listens for, for example the hotkey you set for screenshots or clips in your capture app.
- Windows blocks normal apps from sending keys to programs running as administrator, so macros won't reach those.
- If something acts up, look in `padrelay.log` in `%LOCALAPPDATA%\PadRelay`.

## Settings file

Setup saves `padrelay.ini` next to the exe. It's plain text with one block per button or combo:

```ini
device=vid_2dc8&pid_301c

[button]
name=L4
input=1:1:0x04
tap=Alt+Shift+Tab
hold=F12

[combo]
buttons=L4+R4
hold_seconds=10
do=Alt+F4
```

## Building

You don't need Visual Studio, because Windows already ships a C# compiler:

```
build.cmd
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1 -Script .\PadRelay.exe
```

## Maybe later

- Import and export setups so people can share them.
- Tested support for more controllers.

<sub>Not affiliated with 8BitDo, Microsoft, Sony or any other controller maker. MIT license.</sub>
