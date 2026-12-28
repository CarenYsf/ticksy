<div align="center">

<img src="source/icon.png" alt="Ticksy icon: a white tick on a blue tile" width="140">

# Ticksy

**Your to-do list and sticky notes, one Ctrl tap away.**

Tap Ctrl on its own and a small drawer slides in with your tasks, calendar and sticky notes. Tap again and it's gone.

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-11678F)
[![Licence: free to use](https://img.shields.io/badge/licence-free%20to%20use-5BBB5C)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/CarenYsf/ticksy?label=release&color=E9B340)](https://github.com/CarenYsf/ticksy/releases/latest)

<img src="docs/hero.png" alt="Two views of the Ticksy drawer: colourful sticky notes, and a to-do list for the day" width="100%">

</div>

## Download

### With Scoop

[Scoop](https://scoop.sh) is an app installer for Windows, a bit like Homebrew on a Mac.

**1. Install Scoop**, if you don't have it yet. Open PowerShell normally, not as administrator, and run:

```powershell
Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope CurrentUser
Invoke-RestMethod -Uri https://get.scoop.sh | Invoke-Expression
```

**2. Install Ticksy:**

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

- A calendar: pick a day to see its tasks or add new ones, and press **Today** to come back
- Sticky notes in five colours, in a view of their own
- Opens on the to-do list or on sticky notes, whichever you choose in the options
- Several lists, for example one for uni and one for home
- Subtasks, priorities, due dates and Windows reminders
- Closes when you click elsewhere, or stays open if you pin it
- Undo for anything you delete
- Solid white or see-through background

The three round buttons at the top close it, pin it and open the options. Reminders and the Ctrl tap only work while Ticksy is running, so you may want to turn on **Start with Windows** in the options.

<p align="center">
  <img src="docs/screenshot.png" alt="Today's tasks, with completed ones below" width="340">
  &nbsp;&nbsp;
  <img src="docs/calendar.png" alt="The calendar, with a dot under each day that has tasks" width="340">
</p>
<p align="center">
  <img src="docs/sticky.png" alt="Sticky notes in five colours" width="340">
  &nbsp;&nbsp;
  <img src="docs/editing.png" alt="Editing a task: subtasks, priority, due date and reminder time" width="340">
</p>

## Privacy

- **Keyboard:** to notice a Ctrl tap, Ticksy watches for Ctrl being pressed and released with nothing in between. It doesn't store, log or send any key. The code is in the `CtrlTap` class in [`source/System.cs`](source/System.cs).
- **Your tasks and notes** stay on your PC, in `%APPDATA%\Ticksy`.
- **Internet:** once a day it asks GitHub for the latest version number. It never downloads or installs anything by itself, and you can turn the check off in the options.

## Updating

Ticksy tells you when a new version is out. Quit it from the green button, replace `Ticksy.exe` with the new one and open it again. Your tasks and notes stay.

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

Turn off **Start with Windows** and quit Ticksy from the green button. Then delete its folder, and `%APPDATA%\Ticksy` if you also want to delete your tasks and notes.

## Good to know

- Ctrl does nothing during full-screen games and presentations, or while a program running as administrator is in front.
- So far it has only been tested on one Windows 11 laptop with an ARM processor.

## Build it yourself

Double-click `source/Build.cmd`. It uses the compiler that comes with Windows, so there's nothing to install. It creates `Ticksy.exe` and `release/Ticksy.zip`.

### Publishing a new version

1. Raise the number in `AssemblyVersion` near the top of `source/Drawer.cs`, for example to `1.3.0.0`.
2. Run `source/Build.cmd`.
3. Upload the changed files, then create a release with the matching tag, for example `v1.3`, and attach `release/Ticksy.zip`.

4. For Scoop, change `version`, `url` and `hash` in `bucket/ticksy.json`. To get the hash, run `certutil -hashfile release\Ticksy.zip SHA256`.

Ticksy compares the release tag with its own number, so the two must match.

## Licence

Ticksy is free to use. The code is here for you to read, but not to reuse or redistribute. See [LICENSE](LICENSE).
