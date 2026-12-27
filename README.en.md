# KKModKit

[中文](README.md) · [Download](https://github.com/lavaluv/KKModKit/releases/latest) · [MIT license](LICENSE)

Build Koikatu BepInEx plugins and Sideloader zipmods on Windows. Test them in a separate game directory with optional scene controls, hot patches and camera capture.

## Get started

Extract the release ZIP into a writable directory outside the game. No password is required. Use Windows 10 or 11 x64, Windows PowerShell 5.1, a local NTFS drive, .NET 8 SDK and your own Koikatu installation with BepInEx 5.4.x and Harmony. The first build needs network access for NuGet packages.

If you use a coding assistant with terminal access, open the extracted directory and ask it to read [AGENTS.md](AGENTS.md) and [README.md](README.md). Provide the game root and a testable goal. For example, ask it to log a message when Maker opens, verify the message in the sandbox, and package the plugin without changing the game installation.

## Build a plugin

In PowerShell, enter the game root when prompted. Replace the example GUID with your own unique identifier.

~~~powershell
$env:KK_GAME_DIR = Read-Host 'Game root'
.\setup.cmd
.\new-plugin.cmd MyMod -Guid org.example.mymod
.\build.cmd -Project MyMod
.\test.cmd MyMod -SkipBuild
~~~

Close the sandbox, then run `.\package.cmd MyMod`. Extract `dist/MyMod.zip` into the target game root to install. Remove the corresponding plugin directory to uninstall. The package contains only the main DLL.

## Test interactively

~~~powershell
.\live.cmd MyMod start
.\live.cmd MyMod wait_title
.\live.cmd MyMod enter_maker
.\live.cmd MyMod new Probe
.\live.cmd MyMod reload Probe
.\live.cmd MyMod unload Probe
.\live.cmd MyMod exit_maker
.\live.cmd MyMod quit
~~~

Create the probe once. Edit its source under `hot/Probe` and reload it as needed. Only load trusted code. To enable the optional camera, add `-Camera` to start. Supply `BepInEx/plugins/LitJSON.dll` in your game. In an H scene, press left Ctrl + left Shift + K to manage views and screenshots. Video recording also needs your own H.264-capable FFmpeg at `.tools/ffmpeg/ffmpeg.exe`.

The sandbox reads the original **abdata through a directory junction**. Never write to that junction. Use a complete disposable copy for tests that modify game assets. Run one game instance at a time.

## Create a zipmod

Install 7-Zip or put 7z.exe and 7z.dll under `.tools/`. Use the same terminal and game path as above.

~~~powershell
.\zipmod.cmd Demo new -Guid org.example.demo -Author DemoTeam
# Add compatible .png, .csv or .unity3d files under zipmods/Demo/abdata
.\zipmod.cmd Demo check
.\zipmod.cmd Demo build
.\zipmod.cmd Demo start
.\live.cmd Demo wait_title -Zipmod
.\live.cmd Demo quit -Zipmod
.\zipmod.cmd Demo remove
~~~

To build a bundle from source, put assets in `zipmods/Demo/Assets`, set `KK_UNITY_EXE` to your licensed Unity 5.6.2f1 executable, and run `.\zipmod.cmd Demo bundle` before checking. Testing uses Framework mode with KKAPI, ExtensibleSaveFormat, Sideloader and their dependencies. Check the reported GUID and version, then verify the asset in its intended scene.

Install `dist/Demo.zipmod` directly under the game’s `mods/` directory with the game closed. Remove older versions with the same GUID. Do not extract the zipmod.

The MIT license covers this framework. Games, third-party tools, libraries and user-provided assets retain their own licenses.
