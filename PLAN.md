# PLAN — Salon / esthetic scene VR support (issue #18)

Goal: make the KKS oil-massage ("salon" / esthetic) scene usable in VR (look around, touch, apply/rub oil, finish/exit).

## Constraints

- KKS-only content: all new code under `#if KKS`; KK build must stay green.
- Follow `AGENTS.md` conventions (explicit `.projitems` registration, append-only `SceneType`, `CurrentScene` audit).
- No automated tests: verify each slice from `BepInEx\LogOutput.log` plus in-headset check.

## Known facts (recon starting point)

- KKS-only content. Detailed decompilation notes with line references are in
  [`doc/salon-recon.md`](doc/salon-recon.md). Summary:
  - Scenes: additive `"EstheticScene"` (build `level12`) has one root object
    `EstheticScene` (script only). Additive `"EstheticProc"` (build `level13`)
    owns everything else: `Main`/`Component` (systems, `EstheticManager`,
    `EstheticProc`, hand/UI/reaction scripts), `Obi`, `OilObject`, and
    `CameraBase` → `Camera` (name `"Camera"`, tag `MainCamera`, `EstheticCamera`
    component). Two UI cameras/canvases (`Canvas`, `EffectCanvas`,
    ScreenSpaceCamera) also live there. Unloading `"EstheticProc"` destroys
    `EstheticManager`, `EstheticCamera`, UI and `EstheticProc`; the salon female
    clone and `transBase` are parented under the `EstheticScene` root and
    survive until `"EstheticScene"` is unloaded at the very end.
  - Entry: `ActionPoint` type `エステ` optionally runs entry ADV 61/62 (existing
    roaming ADV path) → `ActionScene.ChangeEsthetic` hides Player/NPCs, creates
    `OpenEstheticData` on `commonSpace`, loads `"EstheticScene"` additively,
    deactivates action `nowCamera`, waits for salon end. `EstheticScene.Awake`
    registers ADV param; `EstheticScene.Start` loads `"EstheticProc"` additively,
    waits for `EstheticProc`, waits `EstheticManager.EndKind == End.end` and
    `ExitDialog.active == false`, then `ResetScene`, disables proc, unloads
    `"EstheticProc"`, runs `ResultTalk()` result ADV, restores female state,
    unloads `"EstheticScene"`. `ActionScene.ChangeEsthetic` then restores the
    action scene/camera.
  - `EstheticProc.Start` is `async UniTask`, waits `EstheticManager.isStart`,
    optionally `Map.Change(16)`, creates the female clone under the
    `EstheticScene` root, runs `Init` (positions female/`transBase`, loads camera
    data via `EstheticCamera.CameraDataLoad` → `CameraUpdate`, wires
    `SpriteCtrl.endAction`/`poseChangeAction`/`openConfigAction`), enables itself
    after fade/tutorial. `EstheticManager.Start` (the object created with the
    `EstheticProc` scene) initializes and sets `isStart = true`.
  - State machine: `DrippingProc` (hover body → `TouchKind`; LMB click pours oil
    if `TouchKind != none` → `dripping_wait`; `dripping_wait` waits for
    `OilShoot.IsOilEnable == false` → `oiling`), `OilingProc` →
    `OilingCamera` (LMB down over body while `EstheticModeOil == camera` starts
    oiling) / `Oiling` (`Mouse X/Y` vector magnitude adds gauge only while hit
    area == `TouchKind`; gauge max → reaction/points → `dripping`; LMB up →
    `EstheticModeOil = camera`). `PoseChangeProcAsync` handles pose-switch voice
    wait and `EstheticProc.PoseChange`; `EndAsync` sets `EndKind` and computes
    `FinishADV`; `ResetScene` restores scene state.
  - Exit is reachable only through the uGUI `btnExit` in `EstheticSpriteCtrl`
    (`endAction` → `EndAsync`); `btnPoseChanges[0/1]`, `btnClothes`, `btnConfig`
    are also uGUI buttons wired in `EstheticSpriteCtrl.Start`. Keyboard
    shortcuts in `EstheticProc.SetShortcutKey` (`Illusion.Component.ShortcutKey`,
    Esc/F1/F2/F5/F11/1/2/3/6/7) are not reachable from VR controllers (no
    keyboard injection exists in the plugin). `ExitDialog` in
    `EstheticProcEndWait` is the generic OS-quit confirmation overlap, not a
    salon exit dialog.
  - `Esthetic.EstheticHandCtrl.GetOnMouseCollider` raycasts from the camera
    through `Input.mousePosition` (`Physics.RaycastAll`), early-returns if
    `EventSystem.current.IsPointerOverGameObject()`, picks nearest collider with
    tag containing `"esthetic/"`, maps the 12 tags to `ColliderKind` and returns
    `HitColliderInfo { kind, hit }`.
  - `Esthetic.EstheticCameraBase` / `EstheticCamera`: `LateUpdate` polls mouse
    buttons/`Mouse X/Y`, wheel, touch, keyboard (gated by `NoCtrlCondition` /
    `KeyCondition` / `ZoomCondition`; `IsCameraMove()` blocks while
    `Scene.IsOverlap`, `Shortcut`/`Tutorial` scene, `EndKind != none`, clothes
    window open or `EstheticModeOil != camera`), always calls `CameraUpdate()`
    which writes the transform from `CamDat`/`transBase`, updates cursor lock
    and map-vanish renderers. `EstheticProc.Start` sets `Sound.Listener` to the
    camera transform. Camera object is named `"Camera"`, not `EstheticCamera`.
  - Result ADV does **not** use `EstheticCamera`: `"EstheticProc"` is unloaded
    before `ResultTalk`, so `Camera.main` is null; `ADVScene.Init` instantiates
    the `ActionCamera` prefab named `"FrontCamera"` and the existing
    `ActionCameraControl`/ADV hooks handle it. No custom result-ADV camera
    handoff is needed; `EstheticSceneInterp` still stays active through result
    ADV until `EstheticScene.OnDestroy` and must tolerate destroyed manager/camera
    refs.
  - Other components: `Esthetic.EstheticSpriteCtrl`, `EstheticReaction`,
    `EstheticVoiceCtrl`, `EstheticEyeNeck`, `EstheticSeCtrl`,
    `EstheticHitCollisionEnableCtrl`, `Esthetic.OilShoot`; KK has **zero**
    `Esthetic*` types.
- Repo has zero references to any of it. Issue #18 ("Cannot apply massage oil") is therefore a missing scene integration, not a broken handler.
- Why it fails:
  - KKAPI 1.41.0 exposes no salon/esthetic hook — only generic `GameCustomFunctionController` (`OnStartH`/`OnEndH` are H-scene-specific) — so `InterpreterHooks` cannot detect the salon. Scene entry/exit hooks are Harmony patches on private `EstheticScene.Awake` (entry) and `EstheticScene.OnDestroy` (exit); `EstheticScene` scene stack entry is pushed before `Awake`, so hook ordering is safe.
  - `DetectScene` knows only Talk/Action; `ActionScene` persists during the salon (`EstheticProc.ResetScene`/`EstheticManager.Start` use `ActionScene`), and `ActionScene.AdvScene` is active during entry/result ADV, so `DetectScene` would report `ActionScene`/`TalkScene` and reuse the wrong interpreter/input. Appending `SceneType.EstheticScene` after `HScene` also stops `UpdateScene` polling while active (`UpdateScene` polls only while `CurrentScene < TalkScene`). Baseline showed this concretely: while `CurrentScene` stayed `ActionScene`, controller rotation went through `ActionSceneInput.SnapRotation`/`CameraToPlayer` and warped the VR rig to the hidden action player's position (empty view over the `EstheticRoom` map).
  - Gameplay input is not only `GetOnMouseCollider`: `EstheticProc.DrippingProc` reads `Input.GetMouseButtonDown(0)` / `GetMouseButton(0)`, `OilingCamera` reads `GetMouseButtonDown(0)`, `Oiling` reads `Input.GetAxis("Mouse X"/"Mouse Y")` and `GetMouseButton(0)`, and `EstheticCameraBase` polls mouse/wheel/touch/keyboard. Patching only `GetOnMouseCollider` will not make pour/rub/clicks work. `EventSystem.current.IsPointerOverGameObject()` (used by `GetOnMouseCollider`) can also stay true after UI laser clicks and would block body touch if kept.
  - The esthetic camera is not `CameraControl_Ver2` and is named `"Camera"`; current `HandleMainCameraCo` logs `Unknown kind of main camera was added: Camera` and attaches no camera component.
  - The salon's controls are uGUI `Button`s (pose/clothes/exit/config) rendered through VRGIN's `VRGUI`/`GUIQuad` + existing laser/`VR.Input.Mouse` path; exit is only reachable via `btnExit`, so UI reachability is required (first-time `Tutorial.Category.Esthetic` dialog also needs to be dismissible).
- Entering the salon for tests: get a follower and use the bed behind the hotel (per issue comments). Commenters also call it "Salon".
- Offline API inspection (dnSpyEx, NuGet `Assembly-CSharp.dll`, `PEReader`): see `AGENTS.md` "Dev / deploy / debug loop". The NuGet stub has empty method bodies; use the real game `Assembly-CSharp.dll` under the KKS install for logic/IL. Scene hierarchy/poses can be read with UnityPy from `KoikatsuSunshine_Data\level12` / `level13`; camera list text assets are in `abdata\esthetic\list\camera\00.unity3d`.

## Integration approach — extend the existing framework, don't reimplement

Scene handling stays isolated in the existing interpreter pattern; everything else reuses what the plugin already has.

| Need | Reuse | New glue only |
|---|---|---|
| Lifecycle | `KoikGameInterp.StartScene`/`EndScene` + `SceneType` (append after `HScene`), `SceneInterpreter` | `EstheticSceneInterp` `#if KKS`; Harmony `EstheticPatches` on private `EstheticScene.Awake`/`OnDestroy` (no KKAPI hook exists) with lazy, null-guarded lookup of `EstheticManager`/`EstheticProc`/camera (in later `EstheticProc` scene, gone before result ADV); replaces stale Action/Talk interp (`DetectScene` interaction) |
| Controller input | `GameplayTool` → `SceneInput` (button routing, `InputState`, wait/timing list, `OnTrigger`/`OnGrip`/`OnGripMove`) | `EstheticSceneInput : SceneInput` tracking trigger press/hold (consume trigger so it doesn't fall through to `GripMove`), plus static `EstheticInputHooks` feeding synthetic mouse buttons/axes from controller/hand state |
| Hands & body contact | `HandHolder` (hand visual/collider item 0, rigidbody, `ItemHandler` base/`TalkSceneHandler` pattern), `ControllerTracker`/`Handler` if physical contact needed | Physical touch: keep `HandHolder` dynamic/kinematic=false in salon; ignore collisions between hand colliders and `ObjCameraHitBody` Box/Capsule colliders (layer 11, ~0.225 m capsule around female — the observed ~25 cm wall); enable layer 10 vs hit-body layer 25 collisions if ignored; `GetOnMouseCollider` prefix computes contact hit via `Physics.OverlapCapsule` around hand physical capsule against active `esthetic/*` hit colliders + closest point/raycast for `hit.point`; check convex hulls vs visible skin, hand collider vs visible hand alignment, jitter |
| Camera | `CameraMover.Instance.MoveTo`, `CameraControlControl` (disable mouse camera, mirror VR head onto its transform), `ActionCameraControl` for scripted moves, `SmoothMover` | `EstheticCameraControl` attached in the `HandleMainCameraCo` branch: disable `EstheticCamera` (stops `CameraUpdate` overwrite/mouse camera/cursor lock; `isControlNow` stays false), mirror VR head; initial placement from `EstheticCamera.CameraDataLoad` postfix / post-`EstheticProc.Init` pose; `Sound.Listener` follows camera transform. Result ADV uses existing `FrontCamera` + `ActionCameraControl` path (no custom handoff) |
| UI / ADV | Existing `KoikMenuHandler` laser + `VR.Input.Mouse` for uGUI, VRGIN `VRGUI` canvas capture/`GUIQuad`, `GameplayTool` menu arbitration | None expected; baseline + step 2 checkpoint confirmed `Add Canvas`/`Add EffectCanvas` capture, UI visible on hand quad, exit/config/clothes buttons clickable, and Talk entry afterwards. Pose/clothes/config buttons are on the same working `GUIQuad` path and are assumed to work (out of scope for now); keyboard shortcuts are unreachable (no keyboard injection) and not needed |
| Scene actions / state | Game's own `EstheticManager`/`EstheticProc`/`OilShoot` methods and `ColliderKind`/hit data; plugin precedent of synthetic input/direct state (`HSceneInput`, `HScenePatches`, `HandCtrlHooks`) | Harmony prefix on `EstheticHandCtrl.GetOnMouseCollider` (return VR hit; bypass stale `EventSystem` pointer guard); transpiler like `HandCtrlHooks` for `Input.GetMouseButton*`/`GetAxis` calls inside `DrippingProc`/`OilingCamera`/`Oiling`; keep game state machine/transitions (`PoseChange`, `EndAsync`) unchanged |
| Settings | `KoikSettings` + `GameSettings.Create` pattern (only if settings are needed) | — |

- Preferred strategy: intercept the game's input seams — the hit provider (`EstheticHandCtrl.GetOnMouseCollider`/`HitColliderInfo`) and the direct `Input` reads (mouse buttons/axes in `Oiling`/`OilingCamera`/`DrippingProc`; camera `Input*Proc` handled by disabling `EstheticCamera`) — and feed VR hand/controller state into them, letting the original state machine run unchanged. Only escalate to triggering scene methods directly if no usable seam exists.
- Use per-frame latched state in `EstheticInputHooks` (like `HandCtrlHooks.ButtonHandler`): `GameplayTool` and `EstheticProc.Update` ordering is not guaranteed, so a trigger-down event must remain observable as a "down" on the next `EstheticProc` query and be consumed once. `Oiling` only uses the magnitude of `(Mouse X, Mouse Y)`, so a synthetic hand/controller movement vector is sufficient (tune scale: `EstheticGaugeRate=0.1`, gauge max 100).
- `SharedGame` compiles into KK too, so every new esthetic file and wire-up in `KoikGameInterp` must be fully `#if KKS`-guarded (precedent: `SharedGame\Camera\ActionCameraControl.cs` has `#if KKS` blocks).
- Target paths verified: `SharedGame\Interpreters\Scenes\EstheticSceneInterp.cs` + `SharedGame\Interpreters\Input\EstheticSceneInput.cs` (`KK_VR.Interpreters`), `SharedGame\Interpreters\Patches\EstheticPatches.cs` (`KK_VR.Patches`), camera component in `SharedGame\Camera\EstheticCameraControl.cs` (`KK_VR.Camera`); all require `SharedGame.projitems` entries.
- No new pointer/laser/raycaster/camera/input framework, and no reimplementation of esthetic gameplay logic.
- Keep new files distinct (`EstheticSceneInterp`, `EstheticSceneInput`, `EstheticPatches`, `EstheticCameraControl`/input-hooks) and registered in `SharedGame.projitems`; no esthetic-specific edits scattered through shared code beyond the `KoikGameInterp` wiring (`SceneType`, `GetSceneInput`, `CreateSceneInterpreter`, `HandleMainCameraCo` branch) and the `CurrentScene` audit.

## Tooling

- [x] dnSpyEx 6.6.0 installed: `%LOCALAPPDATA%\Microsoft\WinGet\Packages\dnSpyEx.dnSpy_Microsoft.Winget.Source_8wekyb3d8bbwe\dnSpy.exe`
- [x] Runtime test environment: KKS + BepInEx/KKSAPI, SteamVR via Virtual Desktop → Quest 3 headset (details in `AGENTS.md`)

## Steps

- [x] **1. Recon (offline).** Decompiled KKS `Assembly-CSharp` (dnSpyEx, real game DLL), inspected `level12`/`level13` (UnityPy), camera list assets and plugin camera/input/UI code; findings recorded in [`doc/salon-recon.md`](doc/salon-recon.md) and summarized above. Resolved: entry/exit/result-ADV camera flow, all `Input`/`OnMouse*` reads and state gates, `EstheticSpriteCtrl` button map and shortcut limits, `GetOnMouseCollider`/`ColliderKind` tag mapping, `DetectScene` interaction and `CurrentScene` audit, UI canvas/VRGUI path.
- [x] **1b. In-game baseline reproduction (old deployed build).** Entered via the hotel action point after the entry ADV; camera was initially above the female and head-looking worked, rotating with the controller warped to an empty scene (stale `ActionSceneInput` `SnapRotation`/`CameraToPlayer` moved the rig to the hidden action player while the map was `EstheticRoom`), UI was visible on the hand quad and exit worked through the result ADV back to the hotel. Log confirmed `Unknown kind of main camera was added: Camera` [0136], `Copying camera: Camera`, existing VRGUI `Add Canvas`/`Add EffectCanvas`, result `CameraMap`/`ActionSceneInterp.OnDisable` [0185], `ResetCamera succeeded` [0192], `SceneLoaded:HotelLobby:Additive` [0193]. Details in `doc/salon-recon.md`.
- [x] **2. Lifecycle scaffold (checkpoint passed on research build, `salon-step2.log`).** Add `SceneType.EstheticScene` (append after `HScene`; `UpdateScene` polling stops once active). Add Harmony entry/exit hooks in `SharedGame\Interpreters\Patches\EstheticPatches.cs` (`KK_VR.Patches`) on private `EstheticScene.Awake` (entry → `KoikGameInterp.StartScene(SceneType.EstheticScene, __instance)`) and `EstheticScene.OnDestroy` (exit → `EndScene(SceneType.EstheticScene)`); add `OnStart`/`OnDestroy` hooks of `EstheticProc` only if lazy polling is insufficient. `EstheticSceneInterp : SceneInterpreter` (`SharedGame\Interpreters\Scenes\EstheticSceneInterp.cs`, `KK_VR.Interpreters`) with lazy, null-guarded refs resolved after the later `"EstheticProc"` scene load (`EstheticManager.Instance`, `EstheticProc` root, camera, `EstheticSpriteCtrl`), state logging, cleanup, and tolerance for manager/camera disappearing before result ADV; replaces stale Action/Talk interp (`DetectScene`). `EstheticSceneInput : SceneInput` (`SharedGame\Interpreters\Input\EstheticSceneInput.cs`, `KK_VR.Interpreters`) with latched trigger state; register all files in `SharedGame\SharedGame.projitems` and wire both in `KoikGameInterp` (`SceneType`, `GetSceneInput`, `CreateSceneInterpreter`). All new code/files `#if KKS`. Checkpoint: enter/exit logged, no exceptions, other scenes unaffected. Result: `EstheticScene: start` logged from `Awake` with `scenes = EstheticScene,Action`; `EstheticProc` scene/manager/camera/spriteCtrl resolved same frame (prefab camera pose `(0, 1.2, 2.6) / (353.5, 180, 0)`); `EstheticManager.Start completed` next frame; exit classified as expected `EstheticProc unloaded (result ADV)`, result ADV active→inactive over 5s, `EstheticScene: end (current = OtherScene)` → `ResetCamera succeeded`/`HotelLobby`; no research warnings or exceptions. Headset: looking around, grip-move, config/clothes UI, exit, Talk entry worked; thumbstick rotate no-op (no warp); trigger does nothing yet; hand blocked ~25 cm from female skin by physical collision (see open questions).
- [x] **3. Camera handoff (checkpoint passed; `salon-step4.log`).** Add `EstheticCameraControl : ProtectedBehaviour` (`SharedGame\Camera\EstheticCameraControl.cs`, `KK_VR.Camera`), attached in a new `#if KKS` branch of `HandleMainCameraCo` when `camera.GetComponent<EstheticCamera>() != null` (object name is `"Camera"`). It disables `EstheticCamera` (stop mouse camera, `CameraUpdate` transform write, cursor lock; `isControlNow` remains false so `DrippingProc` works), mirrors `VR.Camera.Head` onto the camera transform (null-safe if `EstheticCamera` is destroyed during result-ADV unload), and keeps `Sound.Listener` pointing at that transform. Initial rig placement via `CameraMover.Instance.MoveTo` using the pose applied by `EstheticCamera.CameraDataLoad` (Harmony postfix during `EstheticProc.Init` or equivalent post-`Init` detection), not the scene-load prefab pose. Result ADV reuses existing `FrontCamera`/`ActionCameraControl` handling (no custom result camera). Checkpoint: log no longer says `Unknown kind of main camera ...: Camera`; stable view; initial placement near the salon; result ADV and ActionScene camera restored on exit. Also added touchpad Left/Right yaw rotation in `EstheticSceneInput` (`RotateOrigin` around `VR.Camera.Head`, reuses `RotationAngle`/`ContinuousRotation` settings). Result: `Adding EstheticCameraControl`, `disabled EstheticCamera`, `CameraDataLoad pose = (-0.8, 1.5, -0.4) / (32.0, 22.5, 0.0)`, `VR rig placed`, no `Unknown kind of main camera`; head tracking/camera stable, result ADV + `ResetCamera succeeded`/`HotelLobby` OK; yaw works.
- [ ] **4. Physical touch input bridge (research build implemented; first headset run fully playable, polish fixes deployed awaiting recheck).** Kept hands as dynamic physical bodies (`HandHolder.SetKinematic(false)`) so they collide with the female's hit body instead of ghosting through. Added `EstheticInputHooks` (`SharedGame\Interpreters\Input\EstheticInputHooks.cs`, `KK_VR.Interpreters`): Harmony prefix on `EstheticHandCtrl.GetOnMouseCollider` returns a physical contact `HitColliderInfo` computed from `Physics.OverlapCapsule` around the hand's physical capsule against `esthetic/*` tagged colliders (both hands; trigger-held hand takes priority; nearest contact wins; contact point via `Collider.ClosestPoint` plus short raycast for a valid `RaycastHit`; bypasses `EventSystem` pointer guard). Harmony transpiler (`SharedGame\Interpreters\Patches\EstheticInputPatches.cs`) replaces `Input.GetMouseButtonDown(0)`/`GetMouseButton(0)`/`GetAxis("Mouse X"/"Mouse Y")` in `EstheticProc.DrippingProc`/`OilingCamera`/`Oiling` with latched trigger edges from `EstheticSceneInput.OnTrigger`, held state (raw controller sync to clear release when UI laser steals it), and synthetic rub movement from hand anchor travel (`RubbingScale = 400`). `EstheticSceneInput` forwards trigger, resets hooks, suppresses touchpad-trigger item swap (keeps grip-move touchpad behavior otherwise), and keeps touchpad Left/Right yaw rotation. `EstheticSceneInterp` logs gameplay state transitions (`mode`/`modeOil`/`TouchKind`/`pose`/`gauge` 25-point buckets/oil remaining counts) and applies `Physics.IgnoreCollision` between all hand colliders and `ObjCameraHitBody` colliders (the `ke_f_00`/`ke_f_01` prefab has non-trigger Box/Capsule colliders ~0.225 m radius on layer 11 around the female — the likely ~25 cm wall); enables hand layer 10 vs hit-body layer 25 collision if the layer matrix ignores them (restores on exit). Checkpoint: hand reaches skin and stops at body surface, body highlight follows physical hand, trigger click pours on touched sextant, wait, press+hold + physical rubbing fills gauge on same sextant to heart/point, repeat per pose oil count; trigger/UI isolation and exit still work. First headset result (`salon-step4.log`): hover/pour/rub/repeat/UI isolation/yaw all worked (fully playable); issues observed — hands phase through body, rub extremely quick (~1s per gauge from logs at `RubbingScale=400`), front mune hard to hit (contact pick failed when hand capsule sample was inside collider), +1/+2/+3 result hard to read without UI. Polish iteration: `RubbingScale` 400→100; `ContactMargin` 0.012→0.02 and skip inside/on-surface samples when building `RaycastHit` (log showed `contact collider ... but no raycast hit`); freeze `SkinnedCollisionHelper` updates after pose settles (`EstheticProc.enabled`, `UpdateCollisionMesh(true)` then `forceUpdate=false`) so hit-body MeshColliders stop toggling `enabled` every LateUpdate, set hand Rigidbody `collisionDetectionMode = ContinuousDynamic` (restored on exit), log hand/collider/layer state after enabling layer 10/25 collision (still pending headset verification); haptic result feedback on `EstheticManager.JudgeBodyBingo` postfix → 3/2/1 points mapped to 2/1/0 rumble pulses (`HapticPattern : IRumbleSession`, 160 ms spacing; no pulses for +1/none) on active hand.
- [ ] **5. Remaining gameplay.** Finish/exit via uGUI `btnExit`/`endAction`/`EndAsync` (baseline confirmed the click path; re-check with new interpreter), UI points/icons and heart effects (game's own, verify acceptable), first-time `Tutorial.Category.Esthetic` dialog. Pose/clothes/config buttons are out of scope for now (assumed working on the existing `GUIQuad` path). Apply `CurrentScene` audit conclusions (no changes currently required for `SafeToSkipUpdate`/`GraspHelper`/`LoadGameVoice`; IK settings stay untouched).
- [ ] **6. Polish & verification.** Settings entries: make the rubbing scale configurable (`RubbingScale` currently const 100 in `EstheticInputHooks`; add a `ConfigEntry<float>` in `GameSettings.Create` (e.g. under a new `#region Esthetic` / section or `SectionEventScenes`, default 100, sensible range) and read it instead of the constant; consider exposing haptic/rub-tick toggle or intensity too), README note; manual matrix: enter fresh (with talkEvent 61/62 entry ADV), every oil stage, interrupt mid-oil, finish + result ADV, re-enter, exit mid-session, UI laser click; KK build still compiles; Action/Talk/H regression check.

## `CurrentScene` audit notes

- `GameFixes.SafeToSkipUpdate` tests `CurrentScene > ActionScene`; an appended `EstheticScene` makes it true, but it only skips `UpdateForce`/`LateUpdateForce` on `ChaControl`s with `!objTop.activeSelf` (the hidden roaming Player/NPCs; the active salon female is under the esthetic root). No change needed.
- `KoikSettings.UpdateIKEnable` has no `default`; changing IK settings during salon does nothing. No `GraspHelper` is initialized in the salon path; decide later whether grasp/IK is wanted (not required for core feature).
- `GraspHelper`/`BendGoal` only matter if a `GraspHelper` exists; none in salon. No change needed.
- `LoadGameVoice` only special-cases HScene; esthetic voices use `EstheticVoiceCtrl`. No change needed.
- `CrossFader.Motion.Play` patch applies 0.3-0.6s crossfade in non-Talk scenes including esthetic pose change; pose change is out of scope for now, no `CurrentScene` branch planned unless exercised later.
- `TalkScenePatches` only handles `TalkScene.Awake`; not affected.

## Remaining open questions (need headset/runtime)

- Initial VR rig placement/height relative to the salon female using `ke_f_00`/`ke_f_01` pose from `CameraDataLoad`; baseline (old build, entry-ADV rig left in place) started above the female and step 2 logged the prefab pose `(0, 1.2, 2.6) / (353.5, 180, 0)` at load, so check that the explicit `CameraMover.MoveTo` pose is comfortable near the bed/map `est_start` and whether the view direction/height needs tuning.
- Touchpad Left/Right yaw rotation added to `EstheticSceneInput` (implemented, builds green; verify in headset along with step 3: direction, continuous vs snap via `RotationAngle`/`ContinuousRotation`, and whether salon should have its own settings later).
- Physical touch gesture/gauge tuning in headset: trigger click while touching body pours; after wait, press+hold + rub hand along surface on same sextant fills gauge; `RubbingScale` reduced 400→100 after ~1s incidence (target ~4s); verify collision now stops hands at body surface (hit-body collider freeze after pose settled + continuous dynamic hand RB), front mune contact leniency (`ContactMargin = 0.02`, skip inside samples), and reduce +1/+2/+3 result haptics to 2/1/0 pulses on active hand from `JudgeBodyBingo` (bingo +3 → 2 pulses, almost +2 → 1 pulse, none +1 → 0 pulses; note last oil drop with `IsAddPoint=false` still gives bingo pulses though no points are awarded). Second headset run (`salon-step4b.log`): playable at ~2.1–4.4s/drop at `RubbingScale=100`; hit-body freeze logged (`helpers = 23, active updated = 6, enabled active = 6, convex = 6, triggers = 0, layer = 25, layerIgnoreNow = False`) but hands still passed through (contact still sampled inside colliders), 1ms haptic pulses were weak/indistinct, and slower fill gave less feedback. Next iteration: `HandHolder.VelocityMove` uses Rigidbody velocity instead of MovePosition in the salon (12 m/s cap) so contacts are resolved by the solver, with zero-friction hand PhysicMaterial (restored on exit) and `ContinuousDynamic` already on; stronger completion pulses (`MicroDuration=3000µs`, 280 ms spacing) plus periodic light rub ticks (`RumbleImpulse(1000)` every ~120 ms while gauge is increasing). Trigger click on UI laser remains isolated via `GameplayTool` menuInteractable branch. That iteration is committed/deployed as `6a19fe8` and awaits a headset run (`salon-step4c.log`); verify hand stops/slides on body surface (or read penetration warning fields kinematic/velocity/layerIgnore + freeze `layerIgnoreNow = False`), rub tick feedback, completion pulse strength/count distinction, front mune reachability, and fill-time feel.
- Hands/colliders: step 2 checkpoint showed the hand model appears, but physical hand collision stops it ~25 cm from the visible skin surface; forcing it through makes the hand appear on the other side. Offline recon found `ObjCameraHitBody` prefabs (`esthetic/prefabs/00.unity3d` `ke_f_00`/`ke_f_01`) contain non-trigger `BoxCollider`/`CapsuleCollider`s on layer 11 tagged `H/Ground` wrapped around the female (e.g. capsule radius 0.5×scale 0.45 ≈ 0.225 m) for camera occlusion/hiding — likely the ~25 cm wall. Step 4 research build ignores hand collider pairs against `ObjCameraHitBody` and ensures layer 10/25 collision; verify in headset that hand reaches skin, stops at the game's hit-body surface instead of passing through, and does not jitter from per-frame `SkinnedCollisionHelper` updates; check hand collider vs visible hand model alignment. If hit-body convex hulls (`EstheticProc.Init` sets `convex = true`) sit too far outside visible skin, test non-convex active hit colliders / update-frequency tradeoff.
- First-time `Tutorial.Category.Esthetic` dialog through the existing `GUIQuad`/laser/`VR.Input.Mouse` path (baseline + step 2 confirmed capture + UI visible + exit/config/clothes buttons clickable); whether point/heart UI effects positioned via `EstheticSpriteCtrl.uiCamera` are misaligned after VRGUI reassigns canvas worldCamera to `_VRGUICamera`.
- Re-entry/mid-oil exit behavior: UI `btnExit` disables buttons and cancels the token; confirm `EndAsync`/`ResetScene`/unload/result ADV/re-entry all work, and `EstheticManager.isStart`/bundle unload reset cleanly across repeated entries. Baseline exit -> result ADV -> hotel worked and log showed `ResetCamera succeeded`/`HotelLobby:Additive`.
- Entry ADV (talkEvent 61/62) and result ADV regression in VR with existing Talk/ADV/ActionCameraControl hooks; baseline + step 2 entry ADV and result ADV completed cleanly; first-time `Tutorial.Open` flow still to observe.

## Current stop point (2026-12-16)

- Branch `feature/esthetic-scene`; working code/build `6a19fe8`. Deployed `bin\KKS\KKS_MainGameVR.dll` to `BepInEx\plugins\KKS_VR`; original June 2026 plugin folder backed up at `<KKS>\BepInEx\plugins_KKS_VR_backup_20260604`.
- **Passed:** step 1 recon, step 1b baseline, step 2 lifecycle scaffold (`salon-step2.log`), step 3 camera control + touchpad yaw (verified in step 4 run), step 4 research playable (`salon-step4.log`: hover/pour/rub/repeat/UI isolation/exit all work). Step 4b/4c iterations changed physical collision approach (froze hit body colliders, then switched hands to velocity-driven movement + zero-friction material in `HandHolder.VelocityMove`), rub `RubbingScale` 400→100, contact margin 0.02/inside-sample skip, haptics 2/1/0 pulses (3000 µs, 280 ms) + light rub ticks while gauge increases. 4b still phase-through + weak haptics; **4c deployed, awaiting headset verification** (`salon-step4c.log`).
- **Still open:** 4c verification (collision stops/slides, haptic feel/count, front mune ease, fill time), whether last no-point drop should haptic/pulse differently, pose-change hit-collider refresh behavior (out of scope), first-time `Tutorial.Category.Esthetic` dialog, `EstheticSpriteCtrl.uiCamera` point/heart effect alignment, mid-oil exit/re-entry matrix, Action/Talk/H regression.
- **Before final:** strip research-build diagnostics/timeout warnings/one-shot probes from `EstheticSceneInterp`, `EstheticInputHooks`, `EstheticPatches`, `EstheticCameraControl` (keep real lifecycle guards only), make `RubbingScale` configurable via settings (required; plus consider haptic/rub-tick toggles), README note, remove scratch temp assets only if desired.

## Out of scope

- KK support (no salon exists there), CharaStudio, refactoring unrelated scenes.
- Pose/clothes/config button verification and handling for now — they use the same `GUIQuad`/laser uGUI path as the confirmed-working exit button and are assumed to work.
- Reimplementing the scene's gameplay logic or building a parallel pointer/camera/input framework; extend the existing plugin abstractions instead.
