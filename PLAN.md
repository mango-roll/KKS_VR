# PLAN — Salon / esthetic scene VR support (issue #18)

Goal: make the KKS oil-massage ("salon" / esthetic) scene usable in VR (look around, touch, apply/rub oil, pose change, finish/exit).

## Constraints

- KKS-only content: all new code under `#if KKS`; KK build must stay green.
- Follow `AGENTS.md` conventions (explicit `.projitems` registration, append-only `SceneType`, `CurrentScene` audit).
- No automated tests: verify each slice from `BepInEx\LogOutput.log` plus in-headset check.

## Known facts (recon starting point)

- KKS-only content. KKS `Assembly-CSharp` has:
  - `EstheticScene` (global namespace, the persistent root in the main/action scene: `player`, `data`, `cameras`, `finishADV`, `ResultTalk`, `LoadADVInfo`). `Start` is the entry coroutine: load additive `"EstheticProc"` scene (`Scene.LoadReserveAsyncForget("EstheticProc", isAdd: true)`) → wait `EstheticManager.EndKind == End.end` and exit dialog closed → read `FinishADV` → fade → `_proc.ResetScene()` → disable proc → unload scene → `ResultTalk()` result ADV → `EstheticADVCameraSetting(false)` → unload again. `Awake`/`OnDestroy` are private `void` and are the best lifecycle hooks.
  - `EstheticProc` (global namespace, in the additive scene): per-girl state machine (`MainProc`, `OilingProc`, `OilingCamera`, `Oiling`, `DrippingProc`, `PoseChange`, `SetIcon`, `SetShortcutKey`, `EndAsync`). `Start` is `async UniTask` and waits for `EstheticManager.isStart`; it also locates its root via `Scene.GetRootGameObjects("EstheticScene")[0]`. So `EstheticProc` is not present at the instant `EstheticScene` starts — the interpreter must resolve it lazily with null guards.
  - `Manager.EstheticManager` (namespace `Manager`, `Singleton<EstheticManager>`): central state with nested enums `EstheticManager.Mode`, `ModeOil`, `Pose`, `End`; fields/properties `EstheticMode`, `EstheticModeOil`, `TouchKind`, `IsTouch`, `OilRemainings`, `OilShoot`, `EstheticGauge`, `Points`, `Icons`, `IsBodyAction`, `PoseChange`, `EndKind`, `FinishADV`, `CamCtrl`; static `isStart` readiness flag; methods `GetOilIcon`, `InitOil`, `IsNowOilShoot`, `SetPoint`.
  - `Esthetic.EstheticHandCtrl`: `GetOnMouseCollider` calls `Physics.RaycastAll(EstheticManager.CamCtrl.thisCmaera.ScreenPointToRay(Input.mousePosition))`, early-returns if `EventSystem.current.IsPointerOverGameObject()`, picks the nearest collider tagged `esthetic/*`, maps tags to `ColliderKind` (`mune/hara/haraUnder` × `F/B` × `L/R`, `none = -1`); returns `HitColliderInfo { kind, hit }`. Also handles oil effects.
  - `Esthetic.EstheticCameraBase` / `Esthetic.EstheticCamera`: mouse-driven camera (`InputMouseProc`, `InputMouseWheelZoomProc`, `InputKeyProc`, `InputTouchProc`, `isControlNow`, `thisCmaera`, `NoCtrlCondition`/`KeyCondition`/`ZoomCondition`). `EstheticCamera` sits on `Camera.main` (tag `MainCamera`), `LateUpdate` always calls `CameraUpdate()` which overwrites the transform from `CamDat`/`transBase` and calls the `Input*Proc` methods. `EstheticProc.Start` sets `Sound.Listener = em.CamCtrl.thisCmaera.transform` and builds `NoCtrlCondition`/`KeyCondition` from `IsCameraMove()` (which blocks control while `EndKind != none`, clothes window open, `EstheticModeOil != camera`, shortcut/tutorial active). `ResultTalk` destroys `EstheticCamera` on `Camera.main` before the result ADV.
  - `Esthetic.EstheticSpriteCtrl`: uGUI body UI, oil drops, pose-change UI; pose-change/exit/config/clothes are uGUI `Button`s wired in `Start` (`btnPoseChanges` → `poseChangeAction`, `btnExit` → `endAction`/`EndAsync`, `btnClothes` → `clothesCtrl`, config button) plus F2/Escape shortcuts via `SetShortcutKey`.
  - Other: `Esthetic.EstheticReaction`, `EstheticVoiceCtrl`, `EstheticEyeNeck`, `EstheticSeCtrl`, `EstheticHitCollisionEnableCtrl`, `Esthetic.OilShoot`. KK has **zero** `Esthetic*` types.
- Repo has zero references to any of it. Issue #18 ("Cannot apply massage oil") is therefore a missing scene integration, not a broken handler.
- Why it fails:
  - KKAPI 1.41.0 exposes no salon/esthetic hook — only generic `GameCustomFunctionController` (`OnStartH`/`OnEndH` are H-scene-specific) — so `InterpreterHooks` cannot detect the salon. Scene entry must be hooked via Harmony on `EstheticScene.Awake` (and exit via `EstheticScene.OnDestroy`); confirm `Awake` covers entry including the result ADV.
  - `DetectScene` knows only Talk/Action; `ActionScene` persists during the salon (`EstheticProc.ResetScene` uses `SingletonInitializer<ActionScene>.instance`), so `DetectScene` would report `ActionScene` (or `TalkScene` while `ActionScene.instance.AdvScene.isActiveAndEnabled` during entry/exit ADV), reusing the wrong interpreter/input. Appending `SceneType.EstheticScene` after `HScene` also stops `UpdateScene` polling while active (it polls only while `CurrentScene < TalkScene`).
  - Gameplay input is not only `GetOnMouseCollider`: clicks and rubbing are read directly from `Input` in several places — `EstheticProc.DrippingProc` (`Input.GetMouseButtonDown(0)` / `GetMouseButton(0)`), `OilingCamera` (`GetMouseButtonDown(0)`), `Oiling` (`Input.GetAxis("Mouse X"/"Mouse Y")`, `GetMouseButton(0)`) — and the camera polls `Input*Proc`. Patching only `GetOnMouseCollider` will not make pour/rub/clicks work.
  - The esthetic camera is not `CameraControl_Ver2`, so `HandleMainCameraCo` logs `Unknown kind of main camera was added: EstheticCamera` (or similar) and attaches no camera component.
- Entering the salon for tests: get a follower and use the bed behind the hotel (per issue comments). Commenters also call it "Salon".
- Offline API inspection (dnSpyEx, NuGet `Assembly-CSharp.dll`, `PEReader`): see `AGENTS.md` "Dev / deploy / debug loop". The NuGet stub has empty method bodies; use the real game `Assembly-CSharp.dll` under the KKS install for logic/IL.

## Integration approach — extend the existing framework, don't reimplement

Scene handling stays isolated in the existing interpreter pattern; everything else reuses what the plugin already has.

| Need | Reuse | New glue only |
|---|---|---|
| Lifecycle | `KoikGameInterp.StartScene`/`EndScene` + `SceneType` (append after `HScene`), `SceneInterpreter` | `EstheticSceneInterp` `#if KKS`; Harmony `EstheticPatches` on `EstheticScene.Awake`/`OnDestroy` (no KKAPI hook exists) with lazy, null-guarded lookup of `EstheticProc`/`EstheticManager`; resolve/clear stale Action/Talk interp (`DetectScene` interaction) |
| Controller input | `GameplayTool` → `SceneInput` (button routing, `InputState`, wait/timing list, `OnTrigger`/`OnGrip`/`OnGripMove`) | `EstheticSceneInput : SceneInput` mapping trigger/hand to the scene's touch/oil actions and bridging mouse button/axis state (pour, rub, clicks) to the game's direct `Input` reads |
| Hands & body contact | `HandHolder` (visuals, rigidbody, item colliders), `Handler`/`ItemHandler`/`ControllerTracker` touch-detection pattern, `SceneExtras` body colliders, `VRBoop` | Esthetic-specific handler/tracker only if body hits must come from physical contact; otherwise no new collision system |
| Camera | `CameraMover.Instance.MoveTo`, `CameraControlControl` (disable mouse camera, mirror VR head onto its transform), `ActionCameraControl` for scripted moves, `SmoothMover` | `EstheticCameraControl` analogue attached at the `HandleMainCameraCo` branch for the esthetic camera; handle `EstheticCamera.LateUpdate` overwrite, `Sound.Listener`, and the result-ADV camera handoff (`ResultTalk` destroys `EstheticCamera`) |
| UI / ADV | Existing `KoikMenuHandler` laser + `VR.Input.Mouse` for uGUI, VRGIN GUI quad handling, `GameplayTool` menu arbitration | None unless a scene element isn't reachable through the existing UI path; verify `EstheticSpriteCtrl` buttons (pose/clothes/exit/config) and F2/Escape shortcuts are reachable and not blocked by `NoCtrlCondition`/`EventSystem` pointer guard |
| Scene actions / state | Game's own `EstheticManager`/`EstheticProc`/`OilShoot` methods and `ColliderKind`/hit data; plugin precedent of synthetic input/direct state (`HSceneInput`, `HScenePatches`, `HandCtrlHooks`) | Patches that feed VR hit/button/axis data into the scene's own input reads or trigger its own transitions (`PoseChange`, `EndAsync` via `EstheticSpriteCtrl` actions) |
| Settings | `KoikSettings` + `GameSettings.Create` pattern (only if settings are needed) | — |

- Preferred strategy: intercept the game's input seams — the hit provider (`EstheticHandCtrl.GetOnMouseCollider`/`HitColliderInfo`) and the direct `Input` reads (mouse buttons/axes in `Oiling`/`OilingCamera`/`DrippingProc` and `EstheticCameraBase.Input*Proc`) — and feed VR hand/controller state into them, letting the original state machine run unchanged. Only escalate to triggering scene methods directly if no usable seam exists.
- `SharedGame` compiles into KK too, so every new esthetic file and wire-up in `KoikGameInterp` must be fully `#if KKS`-guarded (precedent: `SharedGame\Camera\ActionCameraControl.cs` has `#if KKS` blocks).
- Target paths verified: `SharedGame\Interpreters\Scenes\EstheticSceneInterp.cs` + `SharedGame\Interpreters\Input\EstheticSceneInput.cs` (`KK_VR.Interpreters`), `SharedGame\Interpreters\Patches\EstheticPatches.cs` (`KK_VR.Patches`), optional camera component in `SharedGame\Camera\` (`KK_VR.Camera`); all require `SharedGame.projitems` entries.
- No new pointer/laser/raycaster/camera/input framework, and no reimplementation of esthetic gameplay logic.
- Keep new files distinct (`EstheticSceneInterp`, `EstheticSceneInput`, `EstheticPatches`, optional camera component) and registered in `SharedGame.projitems`; no esthetic-specific edits scattered through shared code beyond the `KoikGameInterp` wiring and the `CurrentScene` audit.

## Tooling

- [x] dnSpyEx 6.6.0 installed: `%LOCALAPPDATA%\Microsoft\WinGet\Packages\dnSpyEx.dnSpy_Microsoft.Winget.Source_8wekyb3d8bbwe\dnSpy.exe`
- [x] Runtime test environment: KKS + BepInEx/KKSAPI, SteamVR via Virtual Desktop → Quest 3 headset (details in `AGENTS.md`)

## Steps

- [ ] **1. Recon.** Decompile KKS `Assembly-CSharp` with dnSpyEx (DLL paths in `AGENTS.md`; use the real game DLL) and trace:
  - entry order: `EstheticScene.Awake`/`Start` → `EstheticManager.Start` (`isStart`) → additive `"EstheticProc"` scene load → `EstheticProc.Start`; confirm whether `Awake` fires before/after the action scene's ADV transitions and whether it covers the result ADV.
  - exit: `EndAsync` → `EndKind == End.end` → `EstheticScene.Start` unload → `ResultTalk()` ADV (destroys `EstheticCamera` on `Camera.main`) → `EstheticADVCameraSetting(false)` → final unload; confirm what camera is active during entry/exit ADV and after the salon.
  - every `Input`/`OnMouse*` read (mouse position, buttons, wheel, `Mouse X/Y`, keyboard shortcuts) and which state gates each (`NoCtrlCondition`/`KeyCondition`, `IsCameraMove`, `EventSystem` pointer, `EstheticMode`/`EstheticModeOil`, `EndKind`, `PoseChange`, `TouchKind`, clothes/config windows).
  - the `EstheticSpriteCtrl` UI buttons and shortcuts, and how `PoseChange`/`EndAsync` are invoked; how the game exposes/consumes `HitColliderInfo`/`ColliderKind` and `EstheticHandCtrl`.
  - `DetectScene` result throughout entry/salon/exit (Action vs Talk interp engagement, `AdvScene.isActiveAndEnabled`).
  - `CurrentScene` consumers (see audit below).
  Record findings in this plan; keep detailed decompilation notes in a linked recon note (e.g. `doc/salon-recon.md`) if they outgrow a short section. Reproduce in-game once and note `CurrentScene` + camera log line.
- [ ] **2. Lifecycle scaffold.** Add `SceneType.EstheticScene` (append after `HScene`; `UpdateScene` polling stops once active). `EstheticPatches` (`SharedGame\Interpreters\Patches\EstheticPatches.cs`, `KK_VR.Patches`) with Harmony on `EstheticScene.Awake` (entry → `KoikGameInterp.StartScene`) and `EstheticScene.OnDestroy` (exit → `EndScene`), plus `OnStart`/`OnDestroy` of `EstheticProc` once it appears if needed. `EstheticSceneInterp : SceneInterpreter` (`SharedGame\Interpreters\Scenes\EstheticSceneInterp.cs`, `KK_VR.Interpreters`) with lazy, null-guarded refs resolved after the async load (`EstheticManager`, `EstheticProc`, cameras, `EstheticSpriteCtrl`), state logging, cleanup; handle stale `ActionScene`/`TalkScene` interpreter when `DetectScene` returns Action/Talk during ADV. `EstheticSceneInput : SceneInput` (`SharedGame\Interpreters\Input\EstheticSceneInput.cs`, `KK_VR.Interpreters`); register all in `SharedGame\SharedGame.projitems` and wire both in `KoikGameInterp` (`GetSceneInput`, `CreateSceneInterpreter`). For each salon interaction, record in recon which existing plugin abstraction it maps to before writing new code. Checkpoint: enter/exit logged, no exceptions, other scenes unaffected.
- [ ] **3. Camera handoff.** Adopt the esthetic camera into VR using `CameraMover` + a `CameraControlControl`-style component (in `SharedGame\Camera\`, `KK_VR.Camera`) that neutralises the mouse camera and stops `EstheticCamera.LateUpdate` (`CameraUpdate`) from overwriting the VR transform, mirrors VR head onto the camera, re-points `Sound.Listener` (`EstheticProc.Start` sets it to `thisCmaera.transform`), and respects `NoCtrlCondition`/`KeyCondition`/`ZoomCondition`. Handle the result-ADV handoff: `ResultTalk` destroys `EstheticCamera` on `Camera.main`, so the VR camera must survive/restore across result ADV and back to `ActionScene` (not just ActionScene restore on exit). Checkpoint: no "Unknown kind of main camera" warning, stable view, result ADV and ActionScene camera restored on exit.
- [ ] **4. Input bridge.** Feed VR hand/controller state into the scene's actual input seams: the hit provider (`EstheticHandCtrl.GetOnMouseCollider`/`HitColliderInfo`, respecting the `EventSystem.current.IsPointerOverGameObject()` guard and `esthetic/*` tag/ColliderKind mapping) and the direct `Input` reads (mouse buttons in `DrippingProc`/`OilingCamera`/`Oiling`, mouse axes in `Oiling`, and `EstheticCameraBase.InputMouseProc/InputMouseWheelZoomProc/InputKeyProc/InputTouchProc`). Prefer patching the seams over reimplementing or dispatching events. If body contact needs physical proximity, follow the existing `Handler`/`ControllerTracker` pattern rather than a new collision system. Checkpoint: touch registers, then full oil flow (pour → rub → gauge/points) works from VR controllers.
- [ ] **5. Remaining gameplay.** Pose change, clothes/config windows, UI points/icons, finish + result ADV using existing UI/laser and game methods (`EstheticSpriteCtrl` buttons / `poseChangeAction` / `endAction` / `EndAsync`); verify `NoCtrlCondition`/`KeyCondition` don't block VR control where it's needed and the pointer guard doesn't block touch. Decide salon semantics for the shared `CurrentScene` checks (audit below).
- [ ] **6. Polish & verification.** Settings entries if needed (`KoikSettings` + `GameSettings.Create`), README note; manual matrix: enter fresh, every oil stage, interrupt mid-oil, pose change, finish/exit, re-enter, exit mid-session; KK build still compiles; Action/Talk/H regression check.

## `CurrentScene` audit notes

- `GameFixes.SafeToSkipUpdate` tests `CurrentScene > ActionScene`; an appended `EstheticScene` makes it true, so inactive-character updates are skipped when `OptimizeHInsideRoaming` is enabled — decide whether the salon needs those updates.
- `KoikSettings.UpdateIKEnable` switch has no `default`; `EstheticScene` leaves the existing `GraspHelper` state alone. Decide whether salon wants grasp/IK enabled, disabled or untouched.
- `GraspHelper` and `BendGoal` treat any non-`HScene` like non-H; verify the salon doesn't want or accidentally get grasp/IK behavior.
- `LoadGameVoice`, `CrossFader`: check their `CurrentScene` conditions for H/Talk assumptions and whether the salon should take a different branch.

## Open recon questions

- Exact entry/exit lifecycle and ordering relative to `ActionScene`/ADV transitions; whether `EstheticScene.Awake` fires before `EstheticProc` exists and whether `OnDestroy` fires only after result ADV.
- Which seam(s) to bridge for mouse buttons/axes and camera input (Harmony on `Input`-reading methods vs synthetic `Input` injection); whether the game's own `Input` polling can be overridden cleanly without a parallel framework.
- Camera handoff timing during entry/result ADV and what camera/transform is correct after `EstheticADVCameraSetting(false)`.
- Whether `EstheticSpriteCtrl` uGUI (pose/clothes/exit/config) and `SetShortcutKey` shortcuts are usable with the existing laser/`VR.Input.Mouse` path, and how `EventSystem.current.IsPointerOverGameObject()` interacts with VR pointing.
- Whether physical VR-hand contact should drive hits via the existing `Handler`/`ControllerTracker` pattern or whether the input bridge should compute hits directly.

## Out of scope

- KK support (no salon exists there), CharaStudio, refactoring unrelated scenes.
- Reimplementing the scene's gameplay logic or building a parallel pointer/camera/input framework; extend the existing plugin abstractions instead.
