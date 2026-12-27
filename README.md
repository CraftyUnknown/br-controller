<div align="center">

<h1>BR Controller</h1>

**Drive trains in Roblox's British Railway with a real USB train controller.**

[![Build](https://github.com/CraftyUnknown/br-controller/actions/workflows/build.yml/badge.svg)](https://github.com/CraftyUnknown/br-controller/actions/workflows/build.yml)
![Platform](https://img.shields.io/badge/platform-Windows%2064--bit-0078D6)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)

[![Download](https://img.shields.io/badge/Download-for%20Windows-FFC629?style=for-the-badge)](https://github.com/CraftyUnknown/br-controller/releases/latest/download/BRController.exe)
[![Setup guide](https://img.shields.io/badge/Setup-guide-4FC38A?style=for-the-badge)](#setup-guide)
[![Report a problem](https://img.shields.io/badge/Report-a%20problem-F2994A?style=for-the-badge)](https://github.com/CraftyUnknown/br-controller/issues/new)

<img src="docs/drive.png" alt="Drive page showing your lever next to the estimated in-game handle" width="800">

</div>

BR Controller reads a train controller such as the SimWorkshop TSC-X or the Zuiki one-handle mascon and
moves the in-game handle to match your lever. Any controller that Windows sees as a joystick can be set up.

> [!NOTE]
> This is an early version. It has been tested with the built-in simulated controller, but not yet with a
> real TSC-X or inside the game. Screen reading has only been tested on drawn test pictures. [Reports](https://github.com/CraftyUnknown/br-controller/issues) are welcome.

**Contents:** [Features](#features) · [Setup guide](#setup-guide) · [Controllers](#controllers) ·
[Game controls](#game-controls) · [Trains](#trains) · [Troubleshooting](#troubleshooting) ·
[How it works](#how-it-works) · [Building](#building-from-source)

## Features

| | |
| --- | --- |
| **Lever setup** | One combined lever, or separate throttle and brake levers, with calibration and dead zones |
| **Button learning** | Press Learn, then the button on your controller |
| **Train profiles** | Nine built in, and you can add your own |
| **Screen reading** | Optional: reads the handle gauge in the Roblox window and corrects the handle when it does not match your lever |
| **Two outputs** | Keyboard without any driver, or a virtual Xbox 360 pad |
| **Roblox only** | By default, nothing is sent unless the Roblox window has focus |
| **Debug page** | Live inputs, a log of every key press, and a test button for each function |
| **Simulated controller** | Try everything without hardware |

## Setup guide

### 1. Download and start

1. Download [BRController.exe](https://github.com/CraftyUnknown/br-controller/releases/latest/download/BRController.exe)
   from the [latest release](https://github.com/CraftyUnknown/br-controller/releases/latest).
2. Run it. There is nothing to install. The exe is not signed, so Windows may show a warning.

### 2. Set up the levers

<img src="docs/controller.png" alt="Controller page with device, lever and zone settings" width="700">

1. On **Controller**, choose your device.
2. Choose separate levers or one combined lever.
3. Press **Find** next to each lever and move it through its full travel.
4. Hold the lever in each position and press the matching **Set** button. Reversed levers need no extra setting.

| Zone | Default | Meaning |
| --- | --- | --- |
| Dead zone at neutral | 8% | Lever travel that still counts as off |
| Full service brake at | 90% | Where the brake reaches its strongest normal setting |
| Emergency brake from | 97% | Past this point the emergency brake is held. Untick it to turn this off |

### 3. Assign the buttons

<img src="docs/buttons.png" alt="Buttons page listing each game function with its controller button and key" width="700">

On **Buttons**, press **Learn** next to a function, then press the button on your controller. If you changed
a key in the game, change it here too.

### 4. Choose the train and output

<img src="docs/train.png" alt="Train and output page" width="700">

1. On **Train and output**, choose the class you are driving.
2. Set **In-game handle** to match the game's own setting.
3. Leave **Send as** on Keyboard, or pick another output:

| Output | Needs | Notes |
| --- | --- | --- |
| Keyboard | Nothing | Default |
| Virtual Xbox 360 pad | [ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases) | Functions without a pad button still use their key |
| Dry run | Nothing | Sends nothing, for trying out settings |

### 5. Drive

1. Press **Start** and switch to Roblox.
2. Put the throttle in neutral once. The app applies full brake to find out where the in-game handle is.
3. When the app shows **Driving**, the handle follows your lever.

### 6. Let the app check the handle (optional)

<img src="docs/screen.png" alt="Screen reading page showing the position read from the handle gauge" width="700">

The app can read the handle gauge in the game's driving display, which has a red bar at the handle's position.
If the game missed a key press, the app sees it and moves the handle to where it should be. (The gauge in the
picture above is a test drawing.)

1. Sit in the driving seat, then open **Screen reading**.
2. Move the handle in the game with the keyboard. The page should show the same position.
3. If it does, tick **Correct the handle from the screen**.

If the position is wrong or missing, for example because you moved the gauge in the game's *Driver HUD
Designer*:

1. Press **Take picture of Roblox** and drag a box around the gauge. Scroll to zoom. With two handles, do this
   for the brake gauge and the power gauge.
2. Move the handle in the game to each position named on the buttons, and press the matching **Set** button
   each time.

With this on, driving starts without going to full brake first. When the gauge is hidden, for example by the
map, the app carries on with its estimate.

## Controllers

| Controller | Setup |
| --- | --- |
| Zuiki one-handle mascon | Lever and buttons are preset when you select it |
| SimWorkshop TSC-X | Use Find and Learn, as its button numbers are not published |
| Other joystick-type controllers | Use Find and Learn |

**TSC-X tips**

- Close the SimWorkshop Console while driving, so that it does not press keys as well.
- The game has no reverser control. You can use a spare lever for something else, such as the horns: Learn
  accepts a lever pushed to its end.

## Game controls

Default bindings from the game's settings pages:

| Function | Key | Gamepad |
| --- | :---: | :---: |
| Throttle up | <kbd>W</kbd> | R2 |
| Throttle down | <kbd>S</kbd> | R1 |
| Apply brake | <kbd>A</kbd> | L2 |
| Release brake | <kbd>D</kbd> | L1 |
| AWS acknowledge | <kbd>Q</kbd> | B |
| Emergency brake | <kbd>E</kbd> (hold) | R3 |
| Doors, signal bell | <kbd>T</kbd> | X |
| Pantograph | <kbd>P</kbd> | D-pad left |
| Engine start/stop | <kbd>O</kbd> | D-pad right |
| Battery | <kbd>9</kbd> | – |
| Horn (high) | <kbd>H</kbd> | D-pad up |
| Horn (low) | <kbd>B</kbd> | D-pad down |
| Wipers | <kbd>Z</kbd> | – |
| Sanders | <kbd>[</kbd> (the game shows `{`) | – |
| Interact | <kbd>F</kbd> | X |
| Map | <kbd>M</kbd> | – |

## Trains

| Profile | Power | Brake |
| --- | --- | --- |
| Class 90 | 7 notches | Stepless |
| Class 142 / 150 / 153 | 7 notches | 3 notches |
| Class 170 | 7 notches | 4 notches |
| Class 180 / 80x | 4 notches | Stepless |
| Class 220 / 221 | Stepless | 6 notches |
| Class 230 | 6 notches | Stepless |
| Class 231 / 745 / 755 / 756 | Stepless | Stepless |
| Class 321 | 4 notches | 3 notches |
| Class 350 | 5 notches | Stepless |

For any other train, press **Add train** and enter its notches.

## Troubleshooting

<img src="docs/debug.png" alt="Debug page with axes, buttons, output tests and event log" width="700">

The **Debug** page shows what the controller sends and which keys the app presses.

| Problem | What to do |
| --- | --- |
| Controller is not listed | Plug it in directly rather than through a hub, and check that it appears in Windows under `joy.cpl`. New controllers show up within a few seconds |
| Several entries for one controller | Pick the one whose axes move on the Debug page. Entries marked *other device* are not game controllers to Windows |
| "ViGEmBus driver was not found" | Only the virtual pad needs it. Press **Get ViGEmBus**, run the setup, then **Check again**. Restart the PC if it is still not found. Or set **Send as** to Keyboard, which needs no driver |
| "Could not add the virtual Xbox pad" | Restart the PC. Windows Server has no driver for Xbox pads, so use Keyboard there |
| Stuck on "Waiting for lever" | Move the throttle to neutral. If that does not help, repeat the Set steps |
| Stuck on "Waiting for Roblox" | Click into the Roblox window |
| Roblox does not react | If Roblox runs as administrator, start BR Controller as administrator too |
| In-game handle does not match the lever | Move the lever to full brake, or press **Re-sync handle**. You can put this on a controller button |
| Screen reading says "No handle bar found" | Check that the driving display is showing. Then mark the gauge as described in [step 6](#6-let-the-app-check-the-handle-optional) |
| Screen reading is off by a notch | Check that the right train is chosen, then use the **Set** buttons on the Screen reading page |
| It keeps drifting on a stepless train | Turn on Screen reading, or adjust **Key hold from zero to full**: raise it if the handle stops short, lower it if it goes too far |
| Notches are skipped | Raise **Tap / pause** |
| Wrong key on a non-US keyboard | Set **Keys are matched** to *By key letter* |
| Roblox also reacts to the controller itself | Hide it with [HidHide](https://github.com/nefarius/HidHide/releases) and allow `BRController.exe` |
| Something else | Press **Copy report** on the Debug page and paste it into a [problem report](https://github.com/CraftyUnknown/br-controller/issues/new) |
| Start over with default settings | Close the app and delete `%AppData%\BRController\config.json` |

## How it works

The game has no analogue throttle. It only accepts "handle up" and "handle down", so the app turns each lever
position into key presses:

- **Notched handles** move one notch per tap.
- **Stepless handles** move for as long as the key is held.

The game does not report where its handle is, so the app keeps an estimate, which lag can throw off. At full
brake and full power the app pushes slightly past the end of travel, which makes the estimate exact again.

With **Screen reading** on, the app compares the estimate with the gauge once the handle has come to rest. When
two readings in a row disagree with the estimate, it corrects the estimate and moves the handle the rest of the
way. It looks only at the picture of the Roblox window and does not touch the game itself.

## Building from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
git clone https://github.com/CraftyUnknown/br-controller.git
cd br-controller
dotnet test tests/BRController.Tests
dotnet publish src/BRController.App -c Release -r win-x64 -o publish/win-x64
```

| Folder | Contents |
| --- | --- |
| [`src/BRController.Core`](src/BRController.Core) | Lever reading, handle movement, input and output |
| [`src/BRController.App`](src/BRController.App) | The interface, built with [Avalonia](https://avaloniaui.net) |
| [`tests/BRController.Tests`](tests/BRController.Tests) | Automated tests |

**Publishing a release:** [create a release](https://github.com/CraftyUnknown/br-controller/releases/new) with a
new tag such as `v0.2.0`, or push the tag with git. GitHub Actions then tests the app and adds
`BRController.exe` to the release after a few minutes.

## Credits

The control bindings, notch counts, handle timings and Zuiki axis values come from
[BRMascon](https://github.com/lmaodick1239/BRMascon). No code was copied from it.

The standard position and scale of the handle gauge come from
[BRautodrive](https://github.com/Yin4362/BRautodrive). No code was copied from it either.

BR Controller is not affiliated with British Railway, Roblox, SimWorkshop or Zuiki.
