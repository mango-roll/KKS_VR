# Salon / esthetic scene recon (issue #18, step 1)

Sources: real KKS `Assembly-CSharp.dll` (BetterRepack R2.1 install, decompiled with
`dnSpy.Console.exe --no-color -t <Type> <dll>`), built-in scenes `level12`
(`EstheticScene`) and `level13` (`EstheticProc`) inspected with UnityPy, and the
plugin sources listed below. Not yet verified in a running headset session (see
[In-game verification status](#in-game-verification-status)).

## Scene lifetime

### Scenes and objects

- `Assets/Illusion/Game/Scene/EstheticScene.unity` (build `level12`) contains only
  one root GameObject `EstheticScene` with the `EstheticScene` script. `Awake`
  registers an `ADVParam` in `ADV.ParameterList`; `OnDestroy` removes it.
  There is no camera, manager or UI in this scene.
- `Assets/Illusion/Game/Scene/EstheticProc.unity` (build `level13`) contains the
  rest: root objects `Main` (with child `Component` holding the system
  MonoBehaviours), `Obi` (`Solver`), `OilObject` (`sp_oil_01_00`) and
  `CameraBase` -> `Camera` (the main camera, tagged `MainCamera`, with
  `EstheticCamera`), plus two separate UI cameras:
  - `Canvas` (ScreenSpaceCamera, worldCamera = UI camera on layer 5), and
  - `EffectCanvas` (ScreenSpaceCamera, worldCamera = effect camera on layer 8).
  `EstheticManager`, `EstheticCamera`, `EstheticHandCtrl`, `EstheticSpriteCtrl`,
  `OilShoot`, `EstheticProc`, etc. all live in this additive scene and are
  destroyed when it is unloaded.
- `EstheticScene` and `EstheticProc` are in the global namespace. Managers and
  most esthetic components are in `Manager` / `Esthetic` namespaces
  (`Manager.EstheticManager` is a `Singleton<EstheticManager>`).

### Entry

1. `ActionPoint` type `エステ` (`ActionGame.Point.ActionPoint`, ~line 584):
   requires a follower (`player.chaser` with relation != 0). On the first visit
   (talkEvent 61) or first lover visit (talkEvent 62) it runs the entry ADV
   `ActionPoint.EventEtheticADVStart(asset, heroine, ...)`, which opens
   `ADV.Program.Open` with `scene = ActionScene.instance`. This is a normal
   roaming ADV, handled by the existing plugin Talk/ADV path.
2. `ActionScene.ChangeEsthetic(ActionPoint point, ...)` (line 1969):
   - deletes hi-poly target clones, re-roots targets to their `Base` objects,
     hides `Player`, all NPCs and `fixChara`, pauses NPCs;
   - gets/creates `ActionGame.Esthetic.OpenEstheticData` on `Scene.commonSpace`,
     fills `OpenEstheticData.Data` (position/rotation from the action point,
     offsets, `isLoadMap = point.IsLoadPeepLoom`, `visibleChange`, `lstFemale`,
     `state = point.HType[0]` if any), `isLoad = false`, `isAsync = true`,
     `isFade = false`, `fadeType = Fade.In`;
   - `OpenEstheticData.Start` loads additive scene `EstheticScene`
     (`Scene.LoadReserveAsyncForget`, stack entry pushed before the async load
     starts);
   - waits until `Scene.NowSceneNames.Contains("EstheticScene")`, sets
     `shortcutKey = true`, `MiniMapAndCameraActive = false`, and deactivates
     `this.nowCamera.gameObject` (action camera);
   - then waits while `Scene.NowSceneNames.Contains("EstheticScene")` (until the
     whole salon plus result ADV finishes), waits `!Scene.IsNowLoading`, and
     restores the action scene (player/NPC roots and active state, map if
     changed, `nowCamera` active, fade, `Sound.Listener = cameraTransform`).
3. `EstheticScene.Awake` (private `void`) adds its `ADVParam` to `ParameterList`.
   `EstheticScene.Start` (private `async UniTask`):
   - takes `OpenEstheticData` from `Scene.commonSpace`, copies
     `data = component.data as OpenEstheticData.Data`, destroys the component;
   - loads additive scene `"EstheticProc"` via `Scene.LoadReserveAsyncForget(new Scene.Data { levelName = "EstheticProc", isAdd = true, onLoad = ... })`;
     the `onLoad` callback runs next frame (`Observable.NextFrame`), fetches
     `Scene.GetRootComponent<EstheticProc>("EstheticProc")` and assigns
     `proc.EData = data`;
   - waits until `proc != null`, then `EstheticProcEndWait(proc)`;
   - then `ResultTalk()`, restores the female's clothes/accessories/look,
     clears `prayedResult == 5`, calls `EstheticADVCameraSetting(false)`, and
     finally `Scene.UnloadAsync(true)` to pop/unload `EstheticScene`.
4. `EstheticManager` is created with the `EstheticProc` scene. Its
   `Start` (`async UniTask`) sets `isStart = false`, waits `Game.initialized`
   and `Game.saveData != null`, uses `SingletonInitializer<ActionScene>.instance`'s
   `ActionMap` (or adds an `ActionMap` to itself if no action scene), waits
   `map.infoDic != null`, sets oil counts (`oilRemainings[1].max = 3`), loads
   ctrl info/body bingos/icons, creates the cancellation token source and sets
   `isStart = true`. `OnDisable` unloads registered asset bundles.
5. `EstheticProc.Start` (`async UniTask`):
   - waits `Game.initialized`, `Game.saveData != null`, then
     `EstheticManager.isStart`, yields a frame;
   - hides cycle timer, `Character.enableCorrectHandSize = false`, starts
     `BGM.Esthetic`, sets `em.IsLover = heroine.isGirlfriend`, adds oil if
     `prayedResult == 5`, disables front oil unless
     `heroine.talkEvent.Contains(62)`;
   - if `isLoadMap` (`point.IsLoadPeepLoom`): `em.Map.Change(16, Fade.None, false)`,
     waits `!em.Map.isMapLoading`, uses map marker `est_start` as `initPos/initRot`
     if present (offset becomes zero);
   - creates the female clone under `Scene.GetRootGameObjects("EstheticScene")[0]`,
     sets its root on `heroine`, loads swim coordinate/clothes/hit object
     `LoadHitObject(1)` (low hit object `p_cf_body_00_hit_low`) and animation
     for `pose`; sets `em.Female`;
   - parents `em.CamCtrl.transBase` under the `EstheticScene` root, yields,
     calls `Init(heroine)`, applies `visibleChange`, yields, sets up voice /
     eye-neck, subscribes `UpdateAsObservable` -> `MainProc` (skipped while
     `Scene.IsFadeNow`) and `LateUpdateAsObservable` -> `DBReferenceCtrl.Proc`;
     yields, `SetShortcutKey()`, hooks `em.ObiSolver.OnCollision`, sets
     `Sound.Listener = em.CamCtrl.thisCmaera.transform`, fades out;
   - `Tutorial.Open(Tutorial.Category.Esthetic, false)` may open the first-time
     tutorial and waits while `Tutorial.active` (returns early if
     `Scene.isReturnTitle || ExitDialog.isGameEnd`);
   - finally `base.enabled = true` (the component starts disabled in the prefab;
     `UpdateAsObservable` only runs `MainProc` once enabled).
6. `EstheticProc.Init`:
   - positions female at `initPos/initRot` + offsets, sets `CamCtrl.transBase`
     to the same pose, builds `MotionIK`, initializes collision/tracking/
     reaction, calls `PoseChange(female, Pose.back, false)`, `SpriteCtrl.Init`;
   - if the pose table has a camera name: `em.CamCtrl.CameraDataLoad("esthetic/list/camera/", param.cameraLists[0], false)`
     (this calls `CameraUpdate()` and places the camera for the first time);
   - sets camera hit object, eye-neck, and the camera gates
     `em.CamCtrl.NoCtrlCondition = () => IsCameraMove()` and
     `em.CamCtrl.KeyCondition = () => IsCameraMove()`;
   - wires `em.SpriteCtrl.endAction` -> `EndAsync().Forget()` and
     `poseChangeAction` -> `PoseChangeProcAsync(em.PoseChange, female, em.CancellationTokenSource.Token)`,
     `openConfigAction` -> `OpenConfig(shortcutkey)`;
   - makes all `MeshCollider`s under `female.objHitBody` convex (`convex = true`).

### State machine (per frame, in `EstheticProc.MainProc`)

`MainProc` returns early when `PoseChange != none || EndKind != none`, otherwise
switches on `em.EstheticMode`:

- `Mode.dripping` -> `DrippingProc`:
  - returns if `em.CamCtrl.isControlNow`;
  - `hit = em.HandCtrl.GetOnMouseCollider()`; `em.TouchKind = hit.kind` (updated
    every frame here); body UI highlight; voice; cursor icon;
  - `Input.GetMouseButtonDown(0) && TouchKind != none`: starts `OilShoot` at
    `hit.point + OilAddPosHeight` oriented from camera transform; sets
    `IsAddPoint = em.IsNowOilShoot()`; increments `OilRemainings[(int)NowPose]`
    count (0 = front, 1 = back); updates oil-drop UI/voice; switches
    `EstheticMode = dripping_wait`; resets cursor texture;
  - `!Input.GetMouseButton(0) && EstheticModeOil == oiling`: resets
    `EstheticModeOil = camera`.
- `Mode.dripping_wait` -> waits until `!em.OilShoot.IsOilEnable` (oil shoot
  animation/emission finished, ~1s), then `EstheticMode = oiling`.
- `Mode.oiling` -> `OilingProc`:
  - `hit = em.HandCtrl.GetOnMouseCollider()`; icon/body UI highlight;
  - `OilingCamera(hit)` (returns true to skip `Oiling`):
    only when `em.EstheticModeOil == camera`; requires `hit.kind != none` and
    `Input.GetMouseButtonDown(0)`; sets `IsTouch = true`, voice breath, and
    `EstheticModeOil = oiling`; returns true (skips oiling that frame);
  - `Oiling(hit)` (only when `EstheticModeOil == oiling`):
    - `vector = (Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"))`;
      nonzero plays rub SE and raises screen effect;
    - if `hit.kind != none && hit.kind == em.TouchKind` (the area must match
      the last `TouchKind` recorded while dripping; `OilingProc` does not update
      `TouchKind`): nonzero vector spawns an oil effect at `hit.point`, adds
      `vector.magnitude * EstheticGaugeRate` to the gauge (default `0.1`,
      gauge max `100`);
    - at >= 50% gauge: reaction + voice, sets `IsHalfPointOver`;
    - at >= 100% gauge: `JudgeBodyBingo(TouchKind)`, reaction/heart/point UI,
      `SetPoint(NowPose, bingo)` when `IsAddPoint`, SE, voice, resets
      `EstheticMode = dripping`, gauge to 0, `IsBodyAction = false`,
      resets oil effect wait time;
    - when `!Input.GetMouseButton(0)`: `EstheticModeOil = camera`, breath 0.

Other state:

- `PoseChangeProcAsync(changePose, ...)`: sets `PoseChange = voicewait`; if
  currently `dripping` plays voice category 1 (front) or 2 (back), waits for
  voice `nowVoice.type == 0`, calls `PoseChange(female, changePose, true)`
  (`setPlay("aomuke"|"utubuse", 0)`), resets pose/UI/gauge/oil mode; otherwise
  sets voice category 3 and skips the pose change; then `PoseChange = none`.
  The UI buttons guard `NowPose == target || PoseChange == voicewait`.
- `EndAsync`: sets `EndKind = endprocess`, voice 14/15, computes `FinishADV`
  (0 if `!IsTouch`; else 1/2/3 from `Points` hit histories), yields, waits
  `voiceInfo.nowVoice.type == 0`, sets `EndKind = end`.
- `ResetScene` (public `UniTask`): resets female transforms/look/dynamic bones,
  map root, visible-change, camera (`Reset(0)`, clears `NoCtrlCondition`/
  `KeyCondition`, `VisibleFroceVanish(true)`, `CleraVanishCollider`, etc.),
  cursor lock/visibility, stops voices/SE, restores
  `Character.enableCorrectHandSize`.
- `IsCameraMove()`: true when `Scene.IsOverlap`, current scene names contain
  `Shortcut`/`Tutorial`, `EndKind != none`, clothes window open, or
  `EstheticModeOil != camera`.

### Exit and result ADV

Only path to exit the salon in-game: click the uGUI `btnExit` in
`EstheticSpriteCtrl.Start`, which cancels `em.CancellationTokenSource`, disables
all scene buttons and invokes `endAction` -> `EstheticProc.EndAsync().Forget()`.
There is no other `EndAsync` caller. (Escape calls `ShortcutKey._GameEnd` ->
`ExitDialog.GameEnd` -> OS quit confirmation; `ExitDialog.active` in
`EstheticProcEndWait` is that generic quit dialog overlap, not a salon dialog.)

`EstheticScene.EstheticProcEndWait(proc)`:

1. waits `em.EndKind == end`, then waits `!ExitDialog.active`;
2. stores `finishADV = em.FinishADV`, fades out (In);
3. `await _proc.ResetScene()`, sets `_proc.enabled = false`;
4. `await Scene.UnloadAsync(true)` -> unloads/pops the top add scene
   `"EstheticProc"`. This destroys `EstheticManager`, `EstheticCamera`, the UI
   canvases/cameras and `EstheticProc` (the female clone is parented under the
   `EstheticScene` root, so it survives).

`EstheticScene.Start` then calls `ResultTalk()`:

- `LoadADVInfo()` loads `esthetic/list/endadv` tables;
- builds transfers (`SceneFadeRegulate`, `Program.SetParam(this.player, heroine, list)`,
  `Program.Transfer.Open(...)` for the end ADV selected by `finishADV`/girlfriend);
- `Camera.main` is null now (action camera deactivated, esthetic camera already
  unloaded), so `main.SafeProcObject(... Destroy EstheticCamera ...)` is a no-op;
  `await Program.Open(new ADV.Data { scene = this, heroineList = data.lstFemale, ... })`;
- `ADV.Program.Open` sets `CommandData.data` on `Scene.commonSpace`, activates
  `ActionScene.AdvScene` and triggers `ADVScene.Init`;
- `ADVScene.Init` takes `Camera.main` if present, otherwise instantiates
  `camera/action.unity3d`'s `ActionCamera` prefab, names it `"FrontCamera"`, sets
  `scenario.AdvCamera`, `Sound.Listener`, `bkCamDat`, etc.; `ParameterList.Init`
  reads `CommandData` and dispatches to `EstheticScene.ADVParam.Init` (sets
  `BackCamera` from heroine bust/`distanceCamera`, `VRCamera` hooks handle the
  rest). The new `FrontCamera` is detected by `KoikGameInterp.HandleMainCameraCo`
  and takes the existing `ActionCamera`/`FrontCamera` -> `ActionCameraControl`
  branch;
- after `Program.Open` returns, `ResultTalk` reads `Camera.main` (the
  `FrontCamera`), sets `clearFlags = Depth`, `cullingMask = Chara`, enables
  `CameraMap` child camera, disables fog, `EstheticADVCameraSetting(true)`, then
  `await Program.Wait("EstheticScene", token)` (waits `ADVProcessingCheck`);
- `ADVScene.Release` destroys `FrontCamera` if its name is `"FrontCamera"`
  (`Debug` result uses the existing ADV camera path; no custom result-ADV camera
  handoff is needed), `EstheticScene.ADVParam.Release` deactivates `advScene`;
- `EstheticScene.Start` restores the female's clothes/accessories/look and
  `EstheticADVCameraSetting(false)`, then finally `await Scene.UnloadAsync(true)`
  unloads/pops `"EstheticScene"` (root + female clone). `EstheticScene.OnDestroy`
  fires here. `ActionScene.ChangeEsthetic` then resumes; it reactivates
  `nowCamera` and restores the action scene.

## Camera

`Esthetic.EstheticCameraBase` / `Esthetic.EstheticCamera`:

- `EstheticCamera` sits on the `Camera` GameObject under `CameraBase` (tag
  `MainCamera`, active; name is `"Camera"`). It is not a `CameraControl_Ver2`,
  so the current plugin would log
  `Unknown kind of main camera was added: Camera` and attach nothing.
- `EstheticCameraBase.Start`: `thisCmaera = GetComponent<Camera>()`, sets
  `fieldOfView = CamReset.Fov` (default 23), `ZoomCondition = () => false`,
  initializes `isDrags`, and if `!isInit` calls `TargetSet(targetObj, true)`.
- `EstheticCamera.Start`: calls base.Start, caches `CameraTarget` child, creates
  `viewCollider` `CapsuleCollider` (trigger, radius .05, direction Z) and
  kinematic `Rigidbody` on the camera object, sets `isOutsideTargetTex = true`,
  `isConfigTargetTex = true`, `isConfigVanish = true`, `isCursorLock = true`,
  `isInit = true`.
- `EstheticCamera.LateUpdate`:
  - returns early if `!SingletonInitializer<Scene>.initialized` or
    `Scene.IsOverlap`;
  - if `!Scene.IsNowLoading && !Scene.IsNowLoadingFade` calls
    `base.LateUpdate()`;
  - updates `targetTex` position/look-at and target renderer visibility using
    `isControlNow`, and calls `GameCursor.SetCursorLock(isControlNow & isOutsideTargetTex)`
    when `isCursorLock`;
  - calls `VanishProc()`.
- `EstheticCameraBase.LateUpdate`:
  - `isControlNow = false`;
  - if `ZoomCondition()` and `InputMouseWheelZoomProc()` -> `isControlNow = true`;
  - if not controlling and `NoCtrlCondition()` is false: `InputTouchProc()`
    (touch count >= 1; touch deltas rotate/move/translate per `cameraType`),
    else `InputMouseProc()` (LMB=rotate, RMB=translate+zoom, MMB=strafe, LMB+RMB=move;
    reads `Input.GetMouseButton(0/1/2)`, `Input.GetAxis("Mouse X"/"Mouse Y")`,
    `transBase`), setting `isControlNow` while any drag is active;
  - if not controlling and `KeyCondition()` is false: `InputKeyProc()`
    (R/Keypad5/Slash/Semicolon, Home/End, arrows, PageUp/Down, `.`/`\`,
    keypad 2/4/6/8, `=`/`]`); sets `isControlNow` when used;
  - computes `calcDir` (ground-hit correction) and always calls `CameraUpdate()`,
    which clamps `CamDat` (`isLimitPos/Dir/Rot`) and sets
    `transform.rotation = transBase.rotation * Quaternion.Euler(CamDat.Rot)`
    and `transform.position = rotation * calcDirDir + transBase.TransformPoint(CamDat.Pos)`
    (or non-transBase variants); also updates `viewCollider`.
- `EstheticProc.Init` sets `NoCtrlCondition = KeyCondition = () => IsCameraMove()`
  (camera input blocked while `Scene.IsOverlap`, `Shortcut`/`Tutorial` scene,
  `EndKind != none`, clothes window open, or `EstheticModeOil != camera`).
- `EstheticProc.ResetScene` calls `camCtrl.Reset(0)`, sets `NoCtrlCondition`/
  `KeyCondition` null, `VisibleFroceVanish(true)`, `CleraVanishCollider()`, etc.
- `Sound.Listener` is set to `em.CamCtrl.thisCmaera.transform` in
  `EstheticProc.Start` (`ADVScene.Init` re-sets it to the ADV camera).
- Initial camera data (`abdata/esthetic/list/camera/00.unity3d` text assets):
  - `ke_f_00`: Pos `(0.08965824, 0.05025704, -0.156586)`, Dir `(0, 0, -1.492498)`,
    Rot `(32.04282, 112.5, 1.024275e-13)`, Fov `23`;
  - `ke_f_01`: Pos `(0.008530183, 0.2283647, -0.1723533)`, Dir `(0, 0, -1.639998)`,
    Rot `(21.29282, 121.75, 1.024275e-13)`, Fov `23`.
  The camera pose is relative to `transBase` (set to female `initPos/initRot` in
  `EstheticProc.Init`). `CameraDataLoad` calls `CameraUpdate()` before returning.
- The esthetic scene also has UI cameras: `Camera` (GO 46, cullingMask layer 5,
  ScreenSpaceCamera for `Canvas`) and `Camera` (GO 6, layer 8, for `EffectCanvas`);
  both are ordinary active cameras; VRGIN/VRGUI sees them as sub-cameras and
  `CameraKiller`s them after `VRGUI.CatchCanvas` redirects canvas worldCamera to
  `_VRGUICamera`.

### Camera collision proxies

- `EstheticProc.SetCameraHitObject` loads `ObjCameraHitBody` from `esthetic/prefabs/00.unity3d` (`ke_f_00` or `ke_f_01` via pose table) and parents it under a female body bone (`parentCameraHitObject`). The prefab has no MonoBehaviours, only `BoxCollider`/`CapsuleCollider`s (non-trigger) on layer 11 (`Map`) tagged `H/Ground`: e.g. `ke_f_00` `Capsule` scale `(0.45, 0.95, 0.45)`, radius 0.5, height 2 → ~0.225 m radius, plus `Cube`/`Cube (1)` boxes (~0.47×0.4×1 and ~0.47×0.3×1). `EstheticCameraHitBodyVisible` listens for `H/Ground` triggers (camera `viewCollider` on the esthetic camera) to hide/show the female. These colliders also collide with the VR hand's dynamic Rigidbody (layer 10) and explain the observed ~25 cm physical wall around the female; hands must `Physics.IgnoreCollision` these colliders (or equivalent) while leaving camera trigger detection intact.

### Camera implications

- `EstheticCameraBase`/`EstheticCamera` should be disabled in VR (`enabled = false`)
  to stop mouse camera movement, `CameraUpdate` transform overwrite and cursor
  lock; `DrippingProc` checks `CamCtrl.isControlNow`, which stays false when the
  component is disabled. `OnDisable` restores vanish renderers.
- Keep the camera transform synced to `VR.Camera.Head` (like
  `CameraControlControl`/`ActionCameraControl`), so characters looking at the
  camera, directional light/eye-neck targets and `Sound.Listener` (camera
  transform) follow the headset.
- Do not trust the camera pose at `HandleMainCameraCo` detection time: the
  `EstheticProc` scene loads camera at prefab pose; the real pose is applied in
  `EstheticProc.Init` -> `EstheticCamera.CameraDataLoad` -> `CameraUpdate`.
  Initial VR rig placement must use that post-`CameraDataLoad` pose (e.g. a
  Harmony postfix on `EstheticCamera.CameraDataLoad` or `EstheticProc.Init`
  calling `CameraMover.Instance.MoveTo(cam.transform.position, cam.transform.rotation)`,
  or compute from `CamDat`/`transBase`). Tune height/placement in headset.
- `HandleMainCameraCo` should branch on `camera.GetComponent<EstheticCamera>() != null`
  (KKS-only) before the `CameraControl_Ver2` check; the object name is
  `"Camera"`, so name checks are unreliable.
- Result ADV does not use the esthetic camera: it is unloaded with the
  `EstheticProc` scene before `ResultTalk`; `ADVScene` creates a `FrontCamera`
  and the existing `ActionCameraControl`/ADV hook path handles it. `EstheticScene`
  remains active until after result ADV, so the `EstheticScene` interpreter stays
  active through result ADV and must tolerate `EstheticManager`/`EstheticCamera`
  being destroyed (null) during that period. At final scene unload `OnDestroy`
  fires; `ActionScene.ChangeEsthetic` reactivates the action camera.
- `EstheticSpriteCtrl` points/heart effects project via the esthetic camera
  transform (`RectTransformUtility.WorldToScreenPoint(CamCtrl.thisCmaera, pos)`)
  and `EstheticSpriteCtrl.uiCamera` (the scene's UI camera); after VRGUI
  reassigns canvas.worldCamera to `_VRGUICamera`, those manually positioned UI
  effects may be offset/misplaced (cosmetic; verify in headset).

## Input reads in esthetic code

All gameplay input is polled; there are no `OnMouse*` Unity messages on esthetic
objects. Direct reads:

| Site | Read | Meaning / gating |
|---|---|---|
| `EstheticHandCtrl.GetOnMouseCollider()` | `Input.mousePosition`, `EventSystem.current.IsPointerOverGameObject()` | screen ray from `EstheticManager.CamCtrl.thisCmaera`; early-return `HitColliderInfo{kind=none}` if pointer over UI; `Physics.RaycastAll`, picks nearest collider whose tag contains `"esthetic/"`; maps tags to `ColliderKind`; sets `hit`; returns `HitColliderInfo{kind, hit}` |
| `EstheticProc.DrippingProc` | `Input.GetMouseButtonDown(0)` | with `TouchKind != none`: pour oil and switch to `dripping_wait` |
| `EstheticProc.DrippingProc` | `Input.GetMouseButton(0)` | if released while `EstheticModeOil == oiling`: reset to camera |
| `EstheticProc.OilingCamera` | `Input.GetMouseButtonDown(0)` | when `EstheticModeOil == camera` and hit != none: start oiling, `IsTouch=true` |
| `EstheticProc.Oiling` | `Input.GetAxis("Mouse X")`, `Input.GetAxis("Mouse Y")` | rub vector (magnitude only; nonzero plays SE/oil effect and adds gauge for matching `TouchKind`) |
| `EstheticProc.Oiling` | `Input.GetMouseButton(0)` | held = keep oiling; released -> `EstheticModeOil = camera` |
| `EstheticProc.ObiOnCollision` | via `GetOnMouseCollider()` | reaction area of current hit when Obi contacts body |
| `EstheticCameraBase.InputMouseProc` | `Input.GetMouseButton(0/1/2)`, `Input.GetAxis("Mouse X"/"Mouse Y")` | desktop camera rotate/translate/zoom (component to disable in VR) |
| `EstheticCameraBase.InputMouseWheelZoomProc` | `Input.GetAxis("Mouse ScrollWheel")` | zoom (gated by `ZoomCondition`, default false) |
| `EstheticCameraBase.InputTouchProc` | `Input.touchCount`, `Input.touches` | mobile touch camera (component to disable in VR) |
| `EstheticCameraBase.InputKeyProc` | `Input.GetKey/GetKeyDown(...)` | desktop camera keys (component to disable in VR) |
| `EstheticProc.SetShortcutKey` (via `Illusion.Component.ShortcutKey.LateUpdate`) | `Input.GetKeyDown` | Esc quit dialog, F1 config, F2 shortcut menu, F5 tutorial, F11 screenshot, 1/2/3/6/7 toggles; not reachable from VR controllers |
| `EstheticSpriteCtrl.Start` | uGUI `Button.OnClickAsObservable` | `btnPoseChanges[0]` front, `[1]` back; `btnClothes` opens clothes window; `btnExit` ends salon (disables buttons, cancels token, invokes `endAction`); `btnConfig` opens config |

`GetOnMouseCollider` tag mapping (`EstheticHandCtrl.ColliderKind`, enum values:
`none=-1`, `mune_F_L=0`, `mune_F_R=1`, `hara_F_L=2`, `hara_F_R=3`,
`haraU_F_L=4`, `haraU_F_R=5`, `mune_B_L=6`, `mune_B_R=7`, `hara_B_L=8`,
`hara_B_R=9`, `haraU_B_L=10`, `haraU_B_R=11`, `total=12`):

- `esthetic/mune/F/L` -> `mune_F_L`, `esthetic/mune/F/R` -> `mune_F_R`
- `esthetic/hara/F/L` -> `hara_F_L`, `esthetic/hara/F/R` -> `hara_F_R`
- `esthetic/haraUnder/F/L` -> `haraU_F_L`, `esthetic/haraUnder/F/R` -> `haraU_F_R`
- `esthetic/mune/B/L` etc. for back (`mune_B_L/R`, `hara_B_L/R`, `haraU_B_L/R`)

`EstheticProc.PoseChange` uses `infoCtrlTable[pose].cameraLists[0]`; `Oiling`
requires `hit.kind == em.TouchKind` (the area recorded while dripping) - to rub
a different area the player must finish the gauge, return to `dripping`, hover the
new area and pour again.

UI path: `EstheticSpriteCtrl` uses a ScreenSpaceCamera `Canvas` (and
`EffectCanvas`) with UI cameras; VRGIN's `VRGUI.CatchCanvas` reassigns captured
canvases to `_VRGUICamera`, and the plugin's main-hand `KoikMenuTool` creates the
`GUIQuad` attached to the controller; `KoikMenuHandler` raycasts the quad and
uses `VR.Input.Mouse` (OS-level mouse move/click) to drive uGUI `EventSystem`
clicks. The esthetic buttons are ordinary uGUI `Button`s, so this path should
click them as in roaming UI. Caveats: the OS cursor position left by UI clicks
can make `EventSystem.current.IsPointerOverGameObject()` true; original
`GetOnMouseCollider` would then return `none` and block body touch. VR gameplay
input must bypass that guard (and use controller state rather than OS mouse).
`GameplayTool` already routes trigger presses to the laser when the ray hits a
GUI quad (`menuInteractable`), otherwise to `SceneInput`.

## Mapping to existing plugin abstractions

| Salon interaction | Existing abstraction / seam | New glue (all `#if KKS`) |
|---|---|---|
| Scene lifecycle | `KoikGameInterp.StartScene`/`EndScene`, append `SceneType.EstheticScene` after `HScene`, `SceneInterpreter`, `SceneInput` | `EstheticPatches` Harmony on private `EstheticScene.Awake` (entry -> `StartScene(EstheticScene, instance)`) and `EstheticScene.OnDestroy` (exit -> `EndScene(EstheticScene)`); `EstheticSceneInterp` with lazy, null-guarded lookup of `EstheticManager.Instance` / `EstheticProc` / camera / UI (they appear in the later `"EstheticProc"` scene load and disappear before result ADV) |
| Hit provider | `EstheticHandCtrl.GetOnMouseCollider()` (single seam used by `DrippingProc`, `OilingProc` and `ObiOnCollision`) | Harmony prefix returning a `HitColliderInfo` with `kind` + `hit` computed from VR hand/controller (e.g. `Physics.RaycastAll` from hand/controller ray, filter `esthetic/` tags, nearest) and the same tag -> `ColliderKind` mapping; do not depend on `Input.mousePosition` or `EventSystem` pointer guard |
| Gameplay buttons | `Input.GetMouseButtonDown(0/1/2)`, `Input.GetMouseButton(0)` in `EstheticProc.DrippingProc`/`OilingCamera`/`Oiling` | Transpiler like `HandCtrlHooks` (`SharedGame/Caress/HandCtrlHooks.cs`): replace `Input.GetMouseButton*` calls in those private methods with static `EstheticInputHooks` methods fed by `EstheticSceneInput` trigger state (latched down because `GameplayTool` and `EstheticProc` Update order is not guaranteed); do not use `VR.Input.Mouse` for gameplay (it would also click UI / be visible to `EventSystem`) |
| Rub movement | `Input.GetAxis("Mouse X"/"Mouse Y")` in `EstheticProc.Oiling` | Same transpiler: synthetic per-frame vector from VR hand/controller movement (magnitude drives gauge; `EstheticGaugeRate=0.1`, gauge max 100; only nonzero/magnitude used, direction unused); cache per frame so both axes match; tune scale in headset |
| Camera | `HandleMainCameraCo` branch; `CameraMover.Instance.MoveTo`; `CameraControlControl`/`ActionCameraControl` patterns | `EstheticCameraControl : ProtectedBehaviour` in `SharedGame/Camera/` (`KK_VR.Camera`): on attach disable `EstheticCamera` (keep it disabled), mirror `VR.Camera.Head` onto camera transform, null-safe after component destruction; initial rig placement from `EstheticCamera.CameraDataLoad` postfix / post-`EstheticProc.Init` pose via `CameraMover.MoveTo`; `Sound.Listener` follows camera transform |
| UI / ADV | `VRGUI` canvas capture + `KoikMenuTool`/`KoikMenuHandler`/`VR.Input.Mouse` for uGUI; existing `TalkSceneInterp`/ADV hooks for entry and result ADV; existing `ActionCameraControl` for result `FrontCamera` | None expected beyond verifying the first-time tutorial and `EstheticSpriteCtrl.uiCamera`-based point effects; pose/clothes/config buttons are on the same confirmed-working `GUIQuad`/laser path and are assumed to work/out of scope for now. Keyboard shortcuts are unreachable (no keyboard injection) and not needed because UI buttons cover them |
| Hands / colliders | `HandHolder` (hand visual/collider item 0, rigidbody, `ItemHandler` base/`TalkSceneHandler` pattern), `ControllerTracker`/`Handler` if physical contact needed | Decide in headset: either compute hit from hand/controller ray (recommended first slice) or use existing hand collider contact via `Handler`; avoid adding a new collision framework; note `EstheticProc.Init` makes `objHitBody` MeshColliders convex and `HandHolder` adds capsule/physics colliders, so check for unwanted physics pushing/jitter and handler cleanup on exit |
| Scene actions/end | `EstheticSpriteCtrl` uGUI buttons / `endAction` / `poseChangeAction` / `openConfigAction`; game's own `EstheticProc`/`EstheticManager` logic | Only bridge controller input into the game's own state machine; no reimplementation of oiling/pose/exit gameplay |

## `CurrentScene` audit (results)

- `GameFixes.SafeToSkipUpdate` (`SharedGame\Fixes\GameFixes.cs:45-51`):
  `OptimizeHInsideRoaming && CurrentScene > ActionScene && chara.objTop != null && !chara.objTop.activeSelf`.
  Appending `SceneType.EstheticScene` after `HScene` makes the condition true,
  but it only skips `ChaControl.UpdateForce/LateUpdateForce` for characters whose
  `objTop` is inactive - the salon hides old Player/NPCs (`ChangeEsthetic`), and
  the active salon female is under the `EstheticScene` root with `objTop` active.
  No behavioral issue; keep as-is.
- `KoikSettings.UpdateIKEnable` (`Shared\Settings\KoikSettings.cs:660-690`):
  switch has cases only for TalkScene/HScene, no default; changing the IK
  setting during esthetic does nothing. No `GraspHelper` is initialized in the
  salon path (entry ADV `AdjustAdvScene` has `GraspController.Init` commented
  out; esthetic never calls it), and `TalkSceneInterp.OnDisable` destroys any
  `GraspHelper` from the entry ADV. Decide later if salon wants grasp IK; not
  needed for the core feature.
- `GraspHelper` (`Shared\Grasp\Helpers\GraspHelper.cs:94,459,562`): only runs if
  `GraspHelper.Instance != null`; none in salon. If ever enabled, lines 459/562
  treat non-Talk scenes like H/other; `BendGoal` line 33 treats non-HScene like
  non-H. No issue while grasp is not initialized.
- `LoadGameVoice` (`Shared\Features\Voice\LoadGameVoice.cs:130,160`): only
  special-cases HScene; esthetic female voice is handled by `EstheticVoiceCtrl`
  and the plugin's voice hooks are not used in salon. No change needed.
- `CrossFader` (`Shared\Features\CrossFader.cs:112`): `Motion.Play` hook sets
  `isCrossFade = true` and transition duration 0.3-0.6s for every non-TalkScene
  (including esthetic); esthetic pose change calls `setPlay("aomuke"/"utubuse", 0)`
  and its own `CrossFade.FadeStart(-1f)`. Likely benign, but verify pose-change
  animation/transition in headset; no `CurrentScene`-specific branch needed
  unless it breaks.
- `TalkScenePatches` (`SharedGame\Interpreters\Patches\TalkScenePatches.cs:20`):
  only triggers on `TalkScene.Awake`; not affected.
- `DetectScene` interaction: `ActionScene` persists during the salon
  (`EstheticProc.ResetScene` uses `ActionScene.instance`), and
  `ActionScene.AdvScene` is active during entry/result ADV. Entry hook must
  replace whatever interpreter is active (Action/Talk) on `EstheticScene.Awake`;
  because `SceneType.EstheticScene` is appended after `TalkScene`, `UpdateScene`
  stops polling `DetectScene()` (`_currentScene < TalkScene` guard) while the
  salon interpreter is active; `OnDestroy` calls `EndScene(EstheticScene)` ->
  `OtherScene`, then normal polling picks up `ActionScene` again after
  `ActionScene.ChangeEsthetic` re-enables the action camera.

## In-game verification status

### Baseline run (old deployed build, 2026-06-04 DLLs)

Captured in `BepInEx\LogOutput.log` (2026-12-16 21:52) using the old deployed
build, not the newer repo `bin\KKS` build. Observations from the headset:

- Loaded save, entered the `エステ` action point at the hotel; entry ADV started
  and then `Esthetic` started.
- Camera was initially positioned above the female; looking around worked
  (VRGIN's rendering camera is head-tracked independently of the game camera).
- Trying to rotate the camera warped the view to a totally empty scene and no
  scene interaction was possible.
- Salon UI was visible on the hand (`GUIQuad`), and clicking the exit button
  worked; the game played the result sequence and returned to the hotel.

Log evidence (line/time approximate):

- Entry ADV: `SceneLoaded:EstheticRoom:Additive` (map 16) at `[0118]`;
  `ActionSceneInterp.OnDisable` at `[0119]` (roaming ADV ran as `TalkScene`).
- `SceneLoaded:EstheticScene:Additive` at `[0135]`, then
  `SceneLoaded:EstheticProc:Additive` at `[0136]`.
- `Detected new camera Camera Action: MainCamera` / `Copying camera: Camera`;
  two further `Camera Action: SubCamera` copies for the UI/effect cameras.
- VRGUI captured both canvases: `Add EffectCanvas` and `Add Canvas`
  (`ScreenSpaceCamera`).
- Expected failure line present:
  `[<HandleMainCameraCo>d__32.MoveNext] Unknown kind of main camera was added: Camera`
  at `[0136]`; no plugin exceptions around the salon entry.
- Exit/result: `CameraMap` copied and `ActionSceneInterp.OnDisable` at `[0185]`
  (result ADV ran as `TalkScene`), then `ActionSceneInterp.ResetCamera` ->
  `ResetCamera succeeded` at `[0192]` and `SceneLoaded:HotelLobby:Additive` at
  `[0193]` (action scene restored successfully).
- No `KKS_VR` exceptions during entry/salon/exit; log noise is from unrelated
  mods (`Mod Bone Implantor`, `AAAPK`, mesh uv2 warnings, etc.).

Interpretation:

- "Looking around worked" is expected: VRGIN renders from the head-tracked VR
  camera; the esthetic `Camera` had no plugin control component attached. The
  initial above-female position came from the prior entry-ADV camera / VR rig
  placement, not from a working esthetic camera.
- The warp to an empty scene on camera rotation matches `CurrentScene` still
  being `ActionScene` during the salon: `ActionSceneInput` handled the
  touchpad/rotation input (`OnDirectionDown` Left/Right -> `SnapRotation` ->
  `CameraToPlayer`) and moved the VR rig to the hidden action `Player`'s eye
  position, while the map had been swapped to `EstheticRoom` (map 16). This
  confirms the interpreter/input must be switched at `EstheticScene.Awake` and
  that stale `ActionSceneInput`/`ActionSceneInterp` must not stay active.
- UI capture and laser clicking work through the existing VRGIN
  `VRGUI`/`GUIQuad` path; `Canvas` and `EffectCanvas` are both captured. Exit via
  `btnExit` / result ADV / return to hotel works in the baseline.

### Step 2 lifecycle checkpoint (research build, 2026-12-16 22:28)

Build: repo build `a200d86` (step 2 scaffold + research diagnostics) deployed to
`BepInEx\plugins\KKS_VR`. Log: `salon-step2.log`.

Headset observations:

- Entered via the same hotel action point; entry ADV completed normally.
- Looking around worked; grip-move worked.
- Thumbstick/touchpad rotate did nothing (no warp to an empty scene anymore).
- Config/clothes GUI worked; exit worked; entered a Talk scene afterwards.
- Hand model appeared. Could not touch the female: physical collision stopped the
  hand roughly 25 cm from the visible skin surface; forcing it made the hand
  appear through on the other side.
- Trigger on the body did nothing (expected: gameplay input bridge not
  implemented yet; trigger is consumed so it does not fall through to GripMove).

Log evidence:

- `[0134]` `ActionSceneInterp.OnDisable` (roaming interpreter was active after
  entry ADV), then `EstheticScene: start (current = EstheticScene, go =
  EstheticScene, scenes = EstheticScene,Action)` from `EstheticScene.Awake`
  postfix; `EstheticScene` already in `NowSceneNames`, `EstheticProc` not yet.
- `[0134]` `EstheticScene: scene loaded EstheticScene (Additive)`,
  `scene loaded EstheticProc (Additive)`, then same frame `EstheticManager ready
  (isStart = False)`, `EstheticProc ready`, `camera ready at (0.0, 1.2, 2.6) /
  (353.5, 180.0, 0.0)` (prefab pose, before `CameraDataLoad`), `sprite ctrl
  ready`. All lazy lookups resolved on the first try; no timeout or mismatch
  warnings from the research diagnostics.
- `[0134]` VRGUI `Add EffectCanvas` / `Add Canvas` (`ScreenSpaceCamera`); three
  `Camera` objects detected (`MainCamera` + two `SubCamera` UI cameras).
- `[0135]` `EstheticManager.Start completed`; `Unknown kind of main camera was
  added: Camera` still present (expected until step 3).
- `[0248]` `EstheticProc unloaded (result ADV)` (expected classification), then
  `result ADV active (0.0s...)`; `[0253]` `result ADV inactive (5.0s...)`.
- `[0253]` `EstheticScene: end (current = OtherScene, procUnloaded = True,
  resultAdvActive = False, scenes = EstheticScene,Action)` from
  `EstheticScene.OnDestroy` -> `EndScene(EstheticScene)`; no `EstheticPatches`
  mismatch warnings.
- `[0253]` `ActionSceneInterp.ResetCamera succeeded`; `[0254]`
  `SceneLoaded:HotelLobby:Additive` + `ResetCamera succeeded`. No `KKS_VR`
  exceptions during salon; no `EstheticScene`/`EstheticPatches` warnings logged.

Interpretation:

- Awake/OnDestroy hook ordering and lazy resolution are confirmed. Appending
  `SceneType.EstheticScene` stops `DetectScene` from switching interpreters
  during the salon: thumbstick rotate no longer reaches `ActionSceneInput`.
- `EstheticProc` scene, manager, camera and UI were all available in the same
  frame as `EstheticScene` load here (still after `EstheticScene.Awake`).
- Initial camera pose at load is `(0, 1.2, 2.6) / (353.5, 180, 0)`; real salon
  placement from `CameraDataLoad` must wait for `EstheticProc.Init` (step 3).
- Physical hand collision ~25 cm from skin needs handling in step 4: likely
  convex `objHitBody` MeshColliders (`p_cf_body_00_hit_low`) vs `HandHolder`
  capsule colliders/Rigidbody, or oversized hit-object proxy geometry; check
  disabling hand item physics colliders / making hands kinematic in the salon
  while bridging touch via raycast.
- Thumbstick rotate currently no-ops; decide whether to add VR rig yaw rotation
  for the salon in step 3/4.

Still to verify in later steps:

1. Step 3: `EstheticCameraControl` (no `Unknown kind of main camera` log, camera
   mirrors VR head, `Sound.Listener`, `CameraDataLoad`-based initial placement
   near the female, result ADV/return camera state).
2. Step 4: touch/pour/oil input bridge and physical hand/collider handling (ray
   hit vs hand physics), thumbstick rotation if added.
3. Step 5: first-time `Tutorial.Category.Esthetic` dialog through the
   laser/quad path; `EstheticSpriteCtrl.uiCamera`-based point/heart effects.
   Pose/clothes/config buttons use the same confirmed-working `GUIQuad`/laser
   path and are assumed working (out of scope for now).

### Earlier baseline "still to verify" notes (superseded by step 2)

- Hook timing/lazy resolution: verified in step 2 above.
- Interpreter `CurrentScene`/lifecycle logging: verified in step 2 above.
- Pose/clothes/config buttons: confirmed working in step 2 (config/clothes); out
  of scope/assumed working (same laser/quad path).

### Step 3-4 checkpoint (research build, 2026-12-16 23:18)

Build: `1c05493` (camera control + yaw + physical hand touch). Log `salon-step4.log`.
Headset: fully playable. Camera control/placement worked (`Adding
EstheticCameraControl`, `disabled EstheticCamera`, `CameraDataLoad pose =
(-0.8, 1.5, -0.4) / (32.0, 22.5, 0.0)`, `VR rig placed`); touchpad yaw worked;
hover, pour, rub, repeat, UI isolation, exit/result ADV all worked. Issues:
hands passed through body (hit-body MeshCollider toggled enabled every
`SkinnedCollisionHelper.LateUpdate`; hand collision with layer 25 also initially
ignored); rubbing completed in ~1s (`RubbingScale=400`, gauge buckets at
~0.3-0.7s/25); front mune hard to hit (contact pick failed when capsule sample
was inside collider); +1/+2/+3 not readable without UI. Next build: freeze hit
body colliders after pose settles (`EstheticProc.enabled`, `UpdateCollisionMesh`
then `forceUpdate=false`), enable layer 10/25 collision, hand Rigidbody
`ContinuousDynamic`, `RubbingScale=100`, `ContactMargin=0.02` with inside-sample
skip, and 3/2/1 haptic pulses on active hand from `JudgeBodyBingo` postfix.

Second headset run (`salon-step4b.log`, `8f40980`): still fully playable
(hover/pour/rub/repeat/UI/exit, pose toggle front/back worked); gauge ~2.1-4.4s
at `RubbingScale=100`; hit body freeze logged (`helpers=23, active updated=6,
enabled active=6, convex=6, triggers=0, layer=25`) but hands still passed
through (contact samples inside colliders) and 1ms haptic pulses felt
weak/indistinct; slower fill needed mid-rub feedback. `6a19fe8` switches salon
hand movement to velocity (`HandHolder.VelocityMove`, zero-friction material,
12 m/s cap) while keeping frozen hit colliders, strengthens completion haptics
to 3000 us pulses spaced 280 ms (2/1/0 for +3/+2/+1) and adds light rub ticks
(1000 us every ~120 ms while gauge increases). That build is deployed and
pending its headset check.

## Reproduce this recon offline

- Type dumps: `dnSpy.Console.exe --no-color -t <Namespace.Type> "<KKS>\KoikatsuSunshine_Data\Managed\Assembly-CSharp.dll"`.
  The NuGet `IllusionLibs.KoikatsuSunshine.Assembly-CSharp` stub has no method
  bodies; use the real install DLL for logic.
- Scenes: `level12` (`EstheticScene`) and `level13` (`EstheticProc`) under
  `<KKS>\KoikatsuSunshine_Data\`; `abdata\esthetic\list\camera\00.unity3d`
  contains the `ke_f_00`/`ke_f_01` camera pose text assets.
