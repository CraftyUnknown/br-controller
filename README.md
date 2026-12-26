# BR Controller

A Windows app that lets you drive trains in the Roblox game **British Railway** with a USB train
controller such as the SimWorkshop TSC-X or the Zuiki one-handle mascon. Any controller Windows sees as
a joystick works.

![Drive page](docs/drive.png)

## Quick start

1. Run `BRController.exe`. Nothing needs installing.
2. **Controller:** pick your device. Press **Find** next to each lever and move it, then hold the lever
   in each position and press the matching **Set** button.
3. **Buttons:** press **Learn** next to a function, then the button on your controller.
4. **Train and output:** choose the train class you are driving.
5. Press **Start**, switch to Roblox, and put the throttle in neutral once. The app applies full brake to
   find out where the in-game handle is, then follows your lever.

No controller at hand? Choose *Simulated controller* and the *Dry run* output, and use the Debug page.

### TSC-X

The TSC-X is a joystick to Windows, with levers on the X, Y and Z axes and a key panel. Its button numbers
are not published, so nothing is preset: use Find and Learn. The game has no reverser control, so a spare
lever can be used for something else, for example the horns (Learn accepts a lever pushed to its end).
Close the SimWorkshop Console while driving, so that it does not press keys as well.

## How the game is controlled

From the in-game settings pages:

| Function | Key | Gamepad |
| --- | --- | --- |
| Throttle up | W | R2 |
| Throttle down | S | R1 |
| Apply brake | A | L2 |
| Release brake | D | L1 |
| AWS acknowledge | Q | B |
| Emergency brake | E (hold) | R3 |
| Open doors, close doors, signal bell | T | X |
| Pantograph | P | D-pad left |
| Engine start/stop | O | D-pad right |
| Battery | 9 | none |
| Horn high / low | H / B | D-pad up / down |
| Wipers | Z | none |
| Sanders | shown as `{`, sent as the `[` key | none |
| Interact | F | X |
| Map | M | none |

If you changed a key in the game, change it on the Buttons page too.

**The game has no analogue throttle.** It only accepts "handle up" and "handle down", so a lever position
has to be turned into key presses:

- **Notched handles** move one notch per tap.
- **Stepless handles** move for as long as the key is held, about a second from end to end.
- **One handle or two:** W/S can work both power and brake, or A/D can work the brake separately. The
  *In-game handle* setting must match the game.

The game does not report where its handle is, so the app keeps an estimate. Lag can make the two drift
apart. Every move to full brake or full power corrects this, and so does **Re-sync handle**, which you can
also put on a controller button.

| Train profile | Power | Brake |
| --- | --- | --- |
| Class 180 / 80x | 4 notches | stepless |
| Class 90 | 7 notches | stepless |
| Class 142 / 150 / 153 | 7 notches | 3 notches |
| Class 170 | 7 notches | 4 notches |
| Class 220 / 221 | stepless | 6 notches |
| Class 230 | 6 notches | stepless |
| Class 231 / 745 / 755 / 756 | stepless | stepless |
| Class 321 | 4 notches | 3 notches |
| Class 350 | 5 notches | stepless |

Add other trains on the *Train and output* page.

## Output

- **Keyboard** (default) needs no driver. Keys are only sent while the Roblox window has focus.
- **Virtual Xbox 360 pad** needs the [ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases).
  Functions without a gamepad button still use their key.

If a key does something else on a non-US keyboard, switch *Keys are matched* to *By key letter*. If
Roblox reacts to the physical controller as well, hide it with
[HidHide](https://github.com/nefarius/HidHide/releases) and allow `BRController.exe`.

Settings are stored in `%AppData%\BRController\config.json`.

## Debug page

Live axes, buttons and D-pad, lever position against estimated in-game position, a log of every key press,
and a test button for each function.

![Debug page](docs/debug.png)

## Building

Needs the .NET 10 SDK.

```
dotnet test tests/BRController.Tests
dotnet publish src/BRController.App -c Release -r win-x64 -o publish/win-x64
```

`src/BRController.Core` holds the logic (lever reading, handle driving, input and output) and
`src/BRController.App` the Avalonia interface. GitHub Actions builds the exe on every push.

## Credits

The control bindings, train notch counts, handle timings and Zuiki axis values come from
[BRMascon](https://github.com/lmaodick1239/BRMascon). No code was copied from it. This project is not
affiliated with British Railway, Roblox, SimWorkshop or Zuiki.
