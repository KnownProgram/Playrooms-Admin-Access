# Playrooms Trainer 2.6.8

Source for the Windows x64 Steam trainer packaged as PlayroomsTrainer-2.6.8-Share.zip.
The trainer runs inside Playrooms as a BepInEx IL2CPP plugin. This repository
contains the C# project, runner icon data, distribution scripts and user guides.
It excludes the compiled trainer, game binaries, loader, saves and personal settings.

## Build on Windows

1. Install the Steam edition of Playrooms and a .NET SDK capable of targeting
   net6.0. The .NET 8 SDK with the .NET 6 targeting pack is one option.
   Run `dotnet --list-sdks` in PowerShell to check for an SDK.
2. Obtain [BepInEx build 794](https://builds.bepinex.dev/projects/bepinex_be)
   for Unity IL2CPP win-x64, version 6.0.0-be.794+54792c7. Extract it in
   the game directory beside Playrooms.exe on a clean installation.
3. Launch through Steam once. Wait for the main menu, then exit completely.
   Verify that BepInEx\\interop\\Assembly-CSharp.dll and
   BepInEx\\core\\BepInEx.Unity.IL2CPP.dll exist. Keep the matching game
   installation available. The project resolves dependencies from BepInEx
   core and interop as listed in the project file. Game updates may change APIs.
4. Open PowerShell at the repository root containing this README. Adjust the
   game folder if Steam uses another library. Run the following commands.

```powershell
$game = 'C:\Steam\steamapps\common\Playrooms'
dotnet build .\src\PlayroomsTrainer.csproj -c Release "-p:GameRoot=$game" -p:DebugType=None -p:DebugSymbols=false
```

The output is `src\bin\Release\net6.0\PlayroomsTrainer.dll`. The build
does not install the plugin. To test it, close Playrooms and place that DLL
in BepInEx\\plugins on a test installation with no other trainer copy.
Launch from Steam, look for "Trainer 2.6.8 ready" in BepInEx\\LogOutput.log
and press Insert. Back up saves before testing progression changes.

## Review notes

- Class1.cs loads the plugin and manages collection and configuration.
  Desktop.cs and Extras.cs use Harmony to modify game behaviour at runtime.
  The Windows user32 MessageBeep import provides audible feedback.
  RoomHelpers.cs, Tools.cs and World.cs cover gameplay tools. The remaining
  source files implement the UI and shortcut. Runner.rgba is raw pixel data
  embedded as Trainer.Runner.
- The distribution folder preserves the release scripts and documentation.
  Install.cmd and Uninstall.cmd run PowerShell with a process-specific
  execution policy. Trainer.ps1 looks up Steam paths, checks for a closed
  game, and can download BepInEx from builds.bepinex.dev over HTTPS when
  needed. It checks the loader layout. The embedded SHA-256 check applies
  to the trainer DLL only. Uninstall retains the loader and save files.
- The distributed DLL was edited after compilation to remove local debug
  path information and debug records, clear the PE timestamp and replace
  the original author-specific plugin and Harmony IDs. This source uses the
  final addon.playrooms.trainer IDs directly. No binary editing is needed
  to build from this source. The compiler, references and metadata may differ.
  A byte-identical rebuild has not been established.
- The included installer expects the specific distributed binary checksum.
  Use the direct build and test instructions above for independent review.
  The scripts are not required for compilation.

## Reference SHA-256 values

| File | SHA-256 |
| --- | --- |
| PlayroomsTrainer-2.6.8-Share.zip | 4343a2771c3e4f3a5b7ac29f027cc084206036e52784a23bcc227df05c93cc37 |
| Setup/PlayroomsTrainer.dll | 3b372c6a1d9466852fe16beb853962bfca94ffe64d1d544540d52001d20216a7 |
