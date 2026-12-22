# Ticksy

A small to-do drawer for Windows. Tap **Ctrl** on its own and it slides in from the right; tap again and it's gone. It never sits on your taskbar.

<p>
  <img src="docs/screenshot.png" alt="The Ticksy drawer showing a list of tasks with a due date, priorities, subtasks and a note" width="340">
  &nbsp;&nbsp;
  <img src="docs/editing.png" alt="Editing a task in Ticksy: subtasks, priority, due date and reminder time" width="340">
</p>

## Download

### With Scoop

If you use [Scoop](https://scoop.sh), run this in PowerShell:

```powershell
scoop install https://raw.githubusercontent.com/CarenYsf/ticksy/main/bucket/ticksy.json
```

Then open **Ticksy** from the Start menu once and tap Ctrl. To update later, quit Ticksy from its green button and run `scoop update ticksy`.

### From Command Prompt

Open **Command Prompt** (press Start and type `cmd`), then paste this:

```bat
mkdir "%LOCALAPPDATA%\Programs\Ticksy"
cd /d "%LOCALAPPDATA%\Programs\Ticksy"
curl -fL -o Ticksy.zip https://github.com/CarenYsf/ticksy/releases/latest/download/Ticksy.zip
tar -xf Ticksy.zip
start "" Ticksy.exe
```

Ticksy opens. From then on, tap Ctrl.

### From your browser

1. Download **Ticksy.zip** from the [latest release](https://github.com/CarenYsf/ticksy/releases/latest).
2. Extract it to a folder you'll keep.
3. Open `Ticksy.exe`, then tap Ctrl.

### Before you start

There is nothing to install. Ticksy needs Windows 11, or Windows 10 with .NET Framework 4.8.

**Windows may show "Windows protected your PC".** That's because the app isn't signed. If you're happy to run it, choose **More info**, then **Run anyway**. You can also read the code and [build it yourself](#build-it-yourself).

## What it does

- Several lists, each with its own note
- Subtasks, priorities, due dates and Windows reminders
- Closes when you click elsewhere, or stays open if you pin it
- Undo for anything you delete
- Solid white or see-through background

The three round buttons at the top close it, pin it and open the options. Reminders and the Ctrl tap only work while Ticksy is running, so you may want to turn on **Start with Windows** in the options.

## Privacy

- **Keyboard:** to notice a Ctrl tap, Ticksy watches for Ctrl being pressed and released with nothing in between. It doesn't store, log or send any key. The code is in the `CtrlTap` class in [`source/System.cs`](source/System.cs).
- **Your tasks** stay on your PC, in `%APPDATA%\Ticksy`.
- **Internet:** once a day it asks GitHub for the latest version number. It never downloads or installs anything by itself, and you can turn the check off in the options.

## Updating

Ticksy tells you when a new version is out. Quit it from the green button, replace `Ticksy.exe` with the new one and open it again. Your tasks stay.

If you installed it from Command Prompt, paste this instead:

```bat
cd /d "%LOCALAPPDATA%\Programs\Ticksy"
Ticksy.exe --quit
timeout /t 3 /nobreak >nul
curl -fL -o Ticksy.zip https://github.com/CarenYsf/ticksy/releases/latest/download/Ticksy.zip
tar -xf Ticksy.zip
start "" Ticksy.exe
```

## Removing it

Turn off **Start with Windows** and quit Ticksy from the green button. Then delete its folder, and `%APPDATA%\Ticksy` if you also want to delete your tasks.

## Good to know

- Ctrl does nothing during full-screen games and presentations, or while a program running as administrator is in front.
- So far it has only been tested on one Windows 11 laptop with an ARM processor.

## Build it yourself

Double-click `source/Build.cmd`. It uses the compiler that comes with Windows, so there's nothing to install. It creates `Ticksy.exe` and `release/Ticksy.zip`.

### Publishing a new version

1. Raise the number in `AssemblyVersion` near the top of `source/Drawer.cs`, for example to `1.1.0.0`.
2. Run `source/Build.cmd`.
3. Upload the changed files, then create a release with the matching tag, for example `v1.1`, and attach `release/Ticksy.zip`.

4. For Scoop, change `version`, `url` and `hash` in `bucket/ticksy.json`. To get the hash, run `certutil -hashfile release\Ticksy.zip SHA256`.

Ticksy compares the release tag with its own number, so the two must match.

## Licence

Ticksy is free to use. The code is here for you to read, but not to reuse or redistribute. See [LICENSE](LICENSE).
