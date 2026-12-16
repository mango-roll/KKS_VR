# PLAN — Salon / esthetic scene VR support (issue #18)

Goal: make the KKS oil-massage ("salon" / esthetic) scene usable in VR (look around, touch, apply/rub oil, pose change, finish/exit).

## Constraints

- KKS-only content: all new code under `#if KKS` (no `Esthetic*` types exist in KK). KK build must stay green.
- New files must be registered in `SharedGame\SharedGame.projitems` (explicit `<Compile Include>` list).
- Do not reorder `KoikGameInterp.SceneType`; append new values and audit `CurrentScene` consumers.
- No automated tests: verify each slice from `BepInEx\LogOutput.log` plus in-headset check.

## Integration approach — extend the existing framework, don't reimplement

Scene handling stays isolated in the existing interpreter pattern; everything else reuses what the plugin already has.

| Need | Reuse | New glue only |
|---|---|---|
| Lifecycle | `KoikGameInterp.StartScene`/`EndScene` + `SceneType` (append), `SceneInterpreter` | `EstheticSceneInterp` `#if KKS`; entry/exit hook (`EstheticPatches` Harmony like `TalkScenePatches`, or `InterpreterHooks` if KKAPI exposes it) |
| Controller input | `GameplayTool` → `SceneInput` (button routing, `InputState`, wait/timing list, `OnTrigger`/`OnGrip`/`OnGripMove`) | `EstheticSceneInput : SceneInput` mapping trigger/hand to the scene's touch/oil actions |
| Hands & body contact | `HandHolder` (visuals, rigidbody, item colliders), `Handler`/`ItemHandler`/`ControllerTracker` touch-detection pattern, `SceneExtras` body colliders, `VRBoop` | Esthetic-specific handler/tracker only if body hits must come from physical contact; otherwise no new collision system |
| Camera | `CameraMover.Instance.MoveTo`, `CameraControlControl` (disable mouse camera, mirror VR head onto its transform), `ActionCameraControl` for scripted moves, `SmoothMover` | `EstheticCameraControl` analogue attached at the `HandleMainCameraCo` branch for the esthetic camera |
| UI / ADV | Existing `KoikMenuHandler` laser + `VR.Input.Mouse` for uGUI, VRGIN GUI quad handling, `GameplayTool` menu arbitration | None unless a scene element isn't reachable through the existing UI path |
| Scene actions / state | Game's own `EstheticManager`/`EstheticProc`/`OilShoot` methods and `ColliderKind`/hit data; plugin precedent of synthetic input/direct state (`HSceneInput`, `HScenePatches`, `HandCtrlHooks`) | Patches that feed VR hit data into the scene's own hit provider or trigger its own transitions |
| Settings | `KoikSettings` + `GameSettings.Create` pattern (only if settings are needed) | — |

- Preferred strategy: intercept the game's input seam (`HitColliderInfo`/`GetOnMouseCollider` or equivalent found in recon) and supply a hit computed from the VR hand, letting the original state machine run unchanged. Only escalate to triggering scene methods directly if no usable seam exists.
- No new pointer/laser/raycaster/camera/input framework, and no reimplementation of esthetic gameplay logic.
- Keep new files distinct (`EstheticSceneInterp`, `EstheticSceneInput`, `EstheticPatches`, optional camera component) and registered in `SharedGame.projitems`; no esthetic-specific edits scattered through shared code beyond the `KoikGameInterp` wiring and the `CurrentScene` audit.

## Tooling

- [x] dnSpyEx installed (winget `dnSpyEx.dnSpy` 6.6.0)
- [x] Runtime test environment available: KKS + BepInEx/KKSAPI, SteamVR via Virtual Desktop → Quest 3 headset for in-game repro, log checks and headset testing

## Steps

- [ ] **1. Recon.** Decompile KKS `Assembly-CSharp` with dnSpyEx 6.6.0 (installed via winget: `%LOCALAPPDATA%\Microsoft\WinGet\Packages\dnSpyEx.dnSpy_Microsoft.Winget.Source_8wekyb3d8bbwe\dnSpy.exe`). Open `<KKS>\KoikatsuSunshine_Data\Managed\Assembly-CSharp.dll` (or NuGet `IllusionLibs.KoikatsuSunshine.Assembly-CSharp\2021.9.17\lib\net46\Assembly-CSharp.dll` for browsing). Trace `EstheticScene.Start` → `EstheticManager.Start` → `EstheticProc.Start`, exit (`EndAsync`/`ResultTalk`), all mouse/`OnMouse*` input sites, and the state machine (`EstheticMode`, `EstheticModeOil`, `OilingProc`/`DrippingProc`, `IsTouch`, `TouchKind`, `OilRemainings`, `EstheticGauge`, `PoseChange`, `EndKind`). Reproduce in-game once and note `CurrentScene` + camera log line.
- [ ] **2. Lifecycle scaffold.** Add `SceneType.EstheticScene`; `EstheticPatches` (entry/exit hooks); `EstheticSceneInterp : SceneInterpreter` (refs via `Traverse`, state logging, cleanup); `EstheticSceneInput : SceneInput`; wire both in `KoikGameInterp` (`GetSceneInput`, `CreateSceneInterpreter`). For each salon interaction, record in recon which existing plugin abstraction it maps to before writing new code. Checkpoint: enter/exit logged, no exceptions, other scenes unaffected.
- [ ] **3. Camera handoff.** Adopt the esthetic camera into VR using `CameraMover` + a `CameraControlControl`-style component that neutralises the mouse camera (`EstheticCameraBase.InputMouseProc/InputKeyProc`) and mirrors VR head onto the camera transform; handle scripted moves like `ActionCameraControl`. Checkpoint: no "Unknown kind of main camera" warning, stable view, ActionScene camera restored on exit.
- [ ] **4. Input bridge.** Replace the scene's mouse hit source with a VR-hand hit via Harmony on its hit provider (`HitColliderInfo`/`GetOnMouseCollider` or actual seam), fed from `EstheticSceneInput`/`HandHolder`; prefer patching the seam over reimplementing or dispatching events. If body contact needs physical proximity, follow the existing `Handler`/`ControllerTracker` pattern rather than a new collision system. Checkpoint: touch registers, then full oil flow (pour → rub → gauge/points) works from VR controllers.
- [ ] **5. Remaining gameplay.** Pose change, UI points/icons, finish + result ADV using existing UI/laser and game methods; decide salon semantics for shared `CurrentScene` checks (`UpdateIKEnable`, `GameFixes.SafeToSkipUpdate`, `LoadGameVoice`, `CrossFader`, `GraspHelper`, `BendGoal`).
- [ ] **6. Polish & verification.** Settings entries if needed (`KoikSettings` + `GameSettings.Create`), README note; manual matrix: enter fresh, every oil stage, interrupt mid-oil, pose change, finish/exit, re-enter, exit mid-session; KK build still compiles; Action/Talk/H regression check.

## Out of scope

- KK support (no salon exists there), CharaStudio, refactoring unrelated scenes.
- Reimplementing the scene's gameplay logic or building a parallel pointer/camera/input framework; extend the existing plugin abstractions instead.
