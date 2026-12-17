# KKS_VR — repository orientation

BepInEx 5 VR plugin (VRGIN-based) for Koikatsu Sunshine (main game + CharaStudio) and Koikatsu (main game only).
Studio support is **KKS-only**. Upstream repo: `github.com/IllusionMods/KKS_VR` (`origin`), `mosirnik/KK_MainGameVR` (`upstream`).
Last verified against `master` @ `cd8fbf8`.

## Build (working commands)

Prereqs: .NET SDK (tested 10.0.101), git submodules initialised (`git submodule update --init --recursive` → `VRGIN` @ `71fcc21`, `VRGIN_OpenXR` @ `def59f5`), network for NuGet restore.

Run from repo root:

| Target | Command | Output |
|---|---|---|
| KKS main game (primary) | `dotnet build KKS_VR\KKS_Game.csproj` | `bin\KKS\KKS_MainGameVR.dll` |
| KKS CharaStudio | `dotnet build CharaStudioVR\KKS_Studio.csproj` | `bin\KKS\KKS_CharaStudioVR.dll` |
| KK patcher loader | `dotnet build PatcherLoader\PatcherLoader.csproj` | `bin\KK\Patcher\PatcherLoader.dll` |
| KK main game (compile check for `Shared`/`SharedGame`) | `& 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe' KK_VR\KK_Game.csproj -restore -v:m` | `bin\KK\KoikatuVR.dll` |

- `dotnet build KK_VR\KK_Game.csproj` fails in the legacy `VRGIN\VRGIN\VRGIN.csproj` (`ResGen.exe not supported on .NET Core MSBuild`). Use the VS MSBuild above for KK.
- Root `Directory.Build.targets` makes clean builds work: it pins the unversioned `IllusionLibs.KoikatsuSunshine.UnityEngine.*` `PackageReference`s in `VRGIN_OpenXR.csproj` to `2019.4.9` (NuGet 6+ errors NU1015 otherwise) and adds `Microsoft.NETFramework.ReferenceAssemblies` for `net35`/`v3.5` projects (no Developer Pack needed).
- **No tests, no CI.** `release.ps1` (needs PowerShell 7.4+, prompts via `-ErrorAction Inquire`) packages `bin\KK` / `bin\KKS`; version comes from `Shared\Constants.cs` (`Constants.Version`, currently `2.7.1`) via DLL FileVersion.
- `KK_Studio` is dead (added 2025-01-16, never compiled: imports `Shared` without `SharedGame`/Unity refs, assembly name collides with `KK_Game` in `bin\KK`). `native_patcher` is a C++ vcxproj (KK-only) requiring the VS C++ workload. Do not try to build the whole `.sln` with `dotnet build`.

### Project topology

- `Shared\`, `SharedGame\`, `SharedStudio\` are shared projects (`.projitems` with **explicit** `<Compile Include>` entries). Any new `.cs` file must be added to the matching `.projitems` or it is silently not compiled.
- `Shared` → compiled into KKS main game, KKS studio, KK main game (and dead KK_Studio). `SharedGame` → main game only (KKS + KK). `SharedStudio` → studio only.
- `DefineConstants`: `DEBUG` is set **unconditionally** in every csproj, so `#if DEBUG` code ships in Release too. Only `KK` and `KKS` matter in code (`GAME`/`STUDIO`/`CharaStudio` are declared but unused). `LangVersion=Preview`, `DebugType=embedded` (portable PDBs embedded in DLLs).
- `KK_Game.csproj`'s `PostBuildEvent` passes the wrong arguments (`KKS_MainGameVR.dll KKS`); `PostBuild.bat` is gitignored/absent.

## Layout

- `KKS_VR\` — KKS main-game plugin entry (`VRPlugin.cs`), project file.
- `KK_VR\` — KK main-game plugin entry.
- `CharaStudioVR\` — KKS CharaStudio plugin entry + studio-only tools/settings/interpreter.
- `Shared\` — game-agnostic: camera, grasp/IK, holders, input base (`SceneInput`, `GameplayTool`), settings (`KoikSettings`), fixes, controls, features.
- `SharedGame\` — main-game only: `Interpreters\KoikGameInterp.cs`, `Scenes\*SceneInterp.cs`, `Input\*SceneInput.cs`, `Patches\*`, handlers, caress hooks, fixes.
- `SharedStudio\` — studio-only shared bits.
- `PatcherLoader\` / `native_patcher\` — KK-only preloader patcher.
- `Libs\` (`KK_FinalIK.dll`), `Images\`, `doc\`, `release.ps1`, `README.md`.
- `VRGIN\` (net35 legacy, used by KK), `VRGIN_OpenXR\` (net462, used by KKS) — git submodules, do not edit unless necessary; prefer root `Directory.Build.targets` for build fixes.

## Runtime architecture

- **Entry / activation**: `KKS_VR\VRPlugin.cs` activates on `--vr` or `SteamVRDetector.IsRunning` (`--novr` is commented out — quit SteamVR instead). `CharaStudioVR\VRPlugin.cs` accepts `--vr`/`--studiovr`. Plugin only boots after `Manager.Scene.initialized`.
- **Settings**: KKS main game binds `KoikSettings` in `GameSettings.Create`. Studio calls its own static `StudioSettings.Create` and **never binds `KoikSettings`** → any `Shared` code reading `KoikSettings.X.Value` inside studio throws NRE (gate it or use `StudioSettings`). Settings use numbered sections `0. General` … `7. Performance` and `ConfigurationManagerAttributes { Order = n }`.
- **Scene hub** (`SharedGame\Interpreters\KoikGameInterp.cs`): `SceneType { None, OtherScene, ActionScene, TalkScene, HScene }`. Enum order is load-bearing: `UpdateScene()` only polls `DetectScene()` while `_currentScene < TalkScene`; `GameFixes.SafeToSkipUpdate` tests `CurrentScene > ActionScene`. H/Talk are entered from hooks (`InterpreterHooks.OnStartH` via KKAPI `GameCustomFunctionController`; `TalkScenePatches` postfix on `TalkScene.Awake`) and exited with `EndScene`. `StartScene(type, behaviour)` swaps `SceneInterpreter` (`CreateSceneInterpreter`) and `SceneInput` (`GetSceneInput`). `OnUpdate` = `UpdateScene` → `interpreter.OnUpdate` → `input.HandleInput`.
- **Input**: `Shared\Controls\GameplayTool.cs` routes controller events to `KoikGameInterp.SceneInput`; `SceneInput` virtuals: `OnTrigger/OnGrip/OnTouchpad/OnMenu/OnDirectionDown/OnGripMove/PickButtonAction/PickDirectionAction`; returning `false` means "not consumed" → GripMove/menu/laser fallback. `AddInputState(InputState.Move|Grasp|Caress|Busy)` marks input as busy.
- **Interpreter pattern**: `HSceneInterp` grabs private fields from `HSceneProc` with `Traverse.Create(proc).Field("...").GetValue<T>()`. `HandCtrlHooks` injects synthetic button input into `HandCtrl`; `HScenePatches` does direct state edits and Harmony transpilers.
- **Camera**: `KoikGameInterp.HandleMainCameraCo` reacts to cameras tagged `MainCamera`: `ActionCamera`/`FrontCamera` → adds `ActionCameraControl`; has `CameraControl_Ver2` → `CameraMover.Instance.MoveTo(...)` + `CameraControlControl`; otherwise logs `Unknown kind of main camera was added: <name>`. See `SharedGame\Camera\*` and `Shared\Camera\*`.
- **Hands/grasp**: `Shared\Holders\HandHolder.cs` / `Holder.cs` (hand visuals + colliders, item index 2 is a "massager"), `Shared\Grasp\*` (`GraspHelper`, `GraspController`, `IKCaress`), `Shared\Controls\GameplayTool.cs`.
- **`CurrentScene` consumers to audit when adding a scene**: `Shared\Features\CrossFader.cs:112`, `Shared\Features\Voice\LoadGameVoice.cs:130,160`, `Shared\Grasp\Helpers\GraspHelper.cs:94,459,562`, `Shared\Grasp\Parts\BendGoal.cs:33`, `Shared\Settings\KoikSettings.cs:662` (`UpdateIKEnable`), `SharedGame\Fixes\GameFixes.cs:48`.
- **Debug helpers**: `Shared\Utils\DebugHooks.cs` (3 Harmony patches: Transform rotation setters, ADV scenario dump, ADV command log) behind `#if false`.

## Dev / deploy / debug loop

- No hot reload: BepInEx keeps the DLL loaded, every code change is a full game restart.
- Runtime test environment available: KKS + BepInEx/KKSAPI, SteamVR via Virtual Desktop → Quest 3 headset.
- Deploy KKS: copy both DLLs to `<KKS>\BepInEx\plugins\KKS_VR\`; copy `bin\KKS\Libs\_Data\*` to `<KKS>\KoikatsuSunshine_Data\` and `<KKS>\CharaStudio_Data\` (provides `Plugins\openvr_api.dll`). Both KKS DLLs live in the same plugin folder.
- Logs: BepInEx `LogOutput.log` (`[Logging] LogLevels = Debug`, `WriteUnityLog = true`); VRGIN `VRLog` funnels into it via `BepInExVrLogBackend`. Tail with `Get-Content <KKS>\BepInEx\LogOutput.log -Wait -Tail 50`.
- Debugger (second resort): attach VS/dnSpyEx to `KoikatsuSunshine.exe` / `CharaStudio.exe`; our embedded PDBs work, `Assembly-CSharp` has no symbols, Harmony-patched methods breakpoint unreliably, breakpoints freeze VR.
- Inspecting game APIs offline: NuGet cache has `IllusionLibs.KoikatsuSunshine.Assembly-CSharp\2021.9.17\lib\net46\Assembly-CSharp.dll` (KK: `IllusionLibs.Koikatu.Assembly-CSharp\2019.4.27.4\lib\net35\Assembly-CSharp.dll`). dnSpyEx is practical for IL/body analysis; metadata can also be read from pwsh via `System.Reflection.Metadata.PEReader` (use `MetadataTokens.EntityHandle` when resolving `BaseType`).
- Studio is a fast sandbox for `Shared`-only features (camera/grasp/holders) but never exercises `KoikGameInterp`, scene interpreters or `HSceneInput`. FreeH for H scenes, saves for Talk. `PostBuild.bat` hook (gitignored) is the intended auto-deploy seam.
- README: line 2 says "(Sunshine only)" but the CharaStudio section (line ~210) is outdated; README edits were proposed earlier but not applied.

## Code style

- 4 spaces, Allman braces, LF line endings; most files carry a UTF-8 BOM. No `.editorconfig` or analyzer setup (`.editorconfig` is gitignored) — match the surrounding file.
- Implementation types/members default to `internal`; private fields `_camelCase`; PascalCase properties/methods/types; `var` for locals; expression-bodied one-liners; `using static` for game/VRGIN enums (`HandCtrl`, `HFlag`, `Controller`) common.
- Nullable reference types are off — use early-return null guards. `LangVersion=Preview`: collection expressions `[]`, switch expressions, target-typed `new`, `??=` are already in use.
- `Shared`/`SharedGame` compile for KK (`net35`) too, so shared code must stay net35-API-safe; KKS-only blocks may use net472 APIs.
- MonoBehaviours prefer VRGIN `ProtectedBehaviour` and override `OnAwake`/`OnStart`/`OnUpdate`/`OnLateUpdate`. Namespaces are consolidated, not folder-mirrored: `SharedGame\Interpreters\Input` + `Scenes` → `KK_VR.Interpreters`, `Interpreters\Patches` → `KK_VR.Patches`, cameras → `KK_VR.Camera`, holders/handlers → `KK_VR.Holders`/`KK_VR.Handlers`.
- Logging: `VRPlugin.Logger.Log*` in main-game code, `VRLog.*` in `Shared`/VRGIN layer/camera code; prefix messages with scene/context; verbose logs behind `#if DEBUG` or commented out.
- Comments: XML `<summary>` on types and non-obvious methods; inline comments explain why/game quirks (often informal). Commented-out legacy code is left in place — don't clean unrelated code.

## Gotchas

- Wrap all KKS-only code in `#if KKS` (files like `TalkScenePatches.cs` wrap the entire file in `#if KK`) and keep `KK_Game` compiling after touching shared code.
- Version bump only at release time (`Shared\Constants.cs` feeds `release.ps1` zip names).
