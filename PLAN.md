# PLAN — Salon / esthetic scene VR support (issue #18)

Goal: make the KKS oil-massage ("salon" / esthetic) scene usable in VR (look around, touch, apply/rub oil, pose change, finish/exit).

## Constraints

- KKS-only content: all new code under `#if KKS` (no `Esthetic*` types exist in KK). KK build must stay green.
- New files must be registered in `SharedGame\SharedGame.projitems` (explicit `<Compile Include>` list).
- Do not reorder `KoikGameInterp.SceneType`; append new values and audit `CurrentScene` consumers.
- No automated tests: verify each slice from `BepInEx\LogOutput.log` plus in-headset check.

## Tooling

- [x] dnSpyEx installed (winget `dnSpyEx.dnSpy` 6.6.0)
- [x] Runtime test environment available: KKS + BepInEx/KKSAPI, SteamVR via Virtual Desktop → Quest 3 headset for in-game repro, log checks and headset testing

## Steps

- [ ] **1. Recon.** Decompile KKS `Assembly-CSharp` with dnSpyEx 6.6.0 (installed via winget: `%LOCALAPPDATA%\Microsoft\WinGet\Packages\dnSpyEx.dnSpy_Microsoft.Winget.Source_8wekyb3d8bbwe\dnSpy.exe`). Open `<KKS>\KoikatsuSunshine_Data\Managed\Assembly-CSharp.dll` (or NuGet `IllusionLibs.KoikatsuSunshine.Assembly-CSharp\2021.9.17\lib\net46\Assembly-CSharp.dll` for browsing). Trace `EstheticScene.Start` → `EstheticManager.Start` → `EstheticProc.Start`, exit (`EndAsync`/`ResultTalk`), all mouse/`OnMouse*` input sites, and the state machine (`EstheticMode`, `EstheticModeOil`, `OilingProc`/`DrippingProc`, `IsTouch`, `TouchKind`, `OilRemainings`, `EstheticGauge`, `PoseChange`, `EndKind`). Reproduce in-game once and note `CurrentScene` + camera log line.
- [ ] **2. Lifecycle scaffold.** Add `SceneType.EstheticScene`; `EstheticPatches` (entry/exit hooks); `EstheticSceneInterp : SceneInterpreter` (refs via `Traverse`, state logging, cleanup); `EstheticSceneInput : SceneInput`; wire both in `KoikGameInterp` (`GetSceneInput`, `CreateSceneInterpreter`). Checkpoint: enter/exit logged, no exceptions, other scenes unaffected.
- [ ] **3. Camera handoff.** Adopt the esthetic camera into VR (`CameraMover`), neutralise its mouse camera input (`EstheticCameraBase.InputMouseProc/InputKeyProc`), handle scripted camera moves. Checkpoint: no "Unknown kind of main camera" warning, stable view, ActionScene camera restored on exit.
- [ ] **4. Input bridge.** Controller/hand ray → salon hit colliders and/or `EstheticManager` state (synthetic input or Harmony gate like `HandCtrlHooks`/`HScenePatches`). Checkpoint: touch registers, then full oil flow (pour → rub → gauge/points) works from VR controllers.
- [ ] **5. Remaining gameplay.** Pose change, UI points/icons, finish + result ADV; decide salon semantics for shared `CurrentScene` checks (`UpdateIKEnable`, `GameFixes.SafeToSkipUpdate`, `LoadGameVoice`, `CrossFader`, `GraspHelper`, `BendGoal`).
- [ ] **6. Polish & verification.** Settings entries if needed (`KoikSettings` + `GameSettings.Create`), README note; manual matrix: enter fresh, every oil stage, interrupt mid-oil, pose change, finish/exit, re-enter, exit mid-session; KK build still compiles; Action/Talk/H regression check.

## Out of scope

- KK support (no salon exists there), CharaStudio, refactoring unrelated scenes.
