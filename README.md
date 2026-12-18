# VSUnrealHelper

A small Visual Studio 2022 extension for Unreal Engine C++ projects.

When you save a header that uses reflection macros, it runs Unreal Header Tool (UHT) only, so `*.generated.h` stays current and IntelliSense stops flagging new `GENERATED_BODY()`, `UPROPERTY` or `UFUNCTION` until the next full build. Rider does this out of the box; Visual Studio does not.

## What it does

1. Watches document saves in Visual Studio.
2. Acts only on `.h` files that contain one of `UCLASS`, `USTRUCT`, `UENUM`, `UINTERFACE`, `GENERATED_BODY`, `GENERATED_UCLASS_BODY`, `UPROPERTY`, `UFUNCTION`.
3. Waits 1.5 s so several quick saves trigger one run. A save during a run queues one more run after it.
4. Skips the run while a Visual Studio build is in progress (UBT instances would collide).
5. Finds the project and engine on its own:
   - the nearest `*.uproject` above the saved header,
   - the engine from the project's `EngineAssociation`: a GUID is looked up in `HKCU\Software\Epic Games\Unreal Engine\Builds` (source builds), a version such as `5.4` in `HKLM\SOFTWARE\EpicGames\Unreal Engine\<version>` (launcher installs), and an empty value means the engine folder above the project,
   - the target from the first `Source/*Editor.Target.cs`.
6. Runs:
   ```
   <Engine>\Build\BatchFiles\Build.bat <Project>Editor Win64 Development -Project="<uproject>" -SkipBuild
   ```
   `-SkipBuild` makes UBT set up the makefile and run UHT, then stop before compiling. It works with the Unreal Editor open. A run takes a few seconds.

Progress shows in the status bar (`UHT running...`, `UHT done (7s)`, `UHT failed`), and the full UBT log in **Output > Show output from: VSUnrealHelper**.

## Requirements

- Visual Studio 2022 (17.x), Community, Professional or Enterprise
- An Unreal Engine 5 C++ project (tested with UE 5.9)
- Win64 Development editor target

## Build

No "Visual Studio extension development" workload is needed; the VSSDK comes from NuGet. Build with Visual Studio's MSBuild (not `dotnet build`):

```powershell
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' VSUnrealHelper.csproj -restore -p:Configuration=Release
```

Output: `bin\Release\net472\VSUnrealHelper.vsix`

## Install

1. Close Visual Studio.
2. Double-click `VSUnrealHelper.vsix`.
3. Start Visual Studio and open the Unreal solution. The extension loads in the background once a solution is open.

To turn it off, disable or uninstall it in **Extensions > Manage Extensions**.

## Files

| File | Purpose |
|------|---------|
| `VSUnrealHelperPackage.cs` | Package entry: loads with a solution, listens to saves, filters headers, owns the output pane and status bar |
| `UhtRunner.cs` | Debounce, project/engine/target discovery, runs UBT with `-SkipBuild` |
| `source.extension.vsixmanifest` | Extension identity and supported Visual Studio versions |
| `VSUnrealHelper.csproj` | SDK-style project that imports the VSSDK packaging targets by hand |

## Limitations

- Always uses `Win64 Development` and the first `*Editor.Target.cs`; no settings page yet.
- If Live Coding is active in the editor, UBT may refuse to run; the reason appears in the output pane.
- Only headers saved inside Visual Studio trigger a run; edits made by other tools do not.
