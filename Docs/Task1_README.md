# Task 1 – Mug ownership study (Quest 3 mixed reality)

The study task is **pick & place** (Product Spec Task 1, cued reach–grab–place): pick up the named mug with the
designated hand and put it down on the white square straight in front of you. The former touch task has been removed.
Scene: `Task1_MugStudy_MR`. On setup **step 2 "Session plan"** the experimenter chooses **Alex**: **With & without
Alex** (counterbalanced) / **Without Alex only** / **With Alex only**. The step-4 summary shows the counterbalancing
row and the run order, e.g. *Practice (shapes) → without Alex (12) → with Alex (12)*. Alex is always introduced during
the ownership explanation (so participants learn which mug is his), even in a "Without Alex only" session.
Practice (cube, ball, cylinder) always runs **without Alex**, in every session; its trials are logged with
`agentPresent = 0` (training rows only - experimental rows and the data workbook are unaffected). Alex first appears
in the ownership explanation and stays for the Quick check, then follows the block conditions as before.

**Response time = first grab − cue onset (s, cue-to-grab).** Also logged: initiation time, reach-to-grasp, placement
duration (release − grab) and confirmation latency (stable − release).

Participants sit at a **real table** and see it through **colour passthrough**. Only the three mugs (or practice
shapes), the hand-rest oval, the white square, the agent (Layout 2) and the panels are virtual.

## Counterbalancing between participants

Assigned automatically from the participant number, starting at **P1 = row 1** of a 12-row table that then repeats
(P13 = row 1 again). Alex order alternates every participant; the left-to-right mug order changes every two
participants. So **every 2 consecutive participants balance the Alex order**, and **every 12 cross all 6 mug orders
with both Alex orders exactly once**. Recruit in multiples of 12 for full balance (at least multiples of 2).

| Row (P#) | Alex order | Mugs L→R | | Row (P#) | Alex order | Mugs L→R |
|---|---|---|---|---|---|---|
| 1 | without first | P1-N-NPC | | 7 | without first | N-NPC-P1 |
| 2 | with first | P1-N-NPC | | 8 | with first | N-NPC-P1 |
| 3 | without first | P1-NPC-N | | 9 | without first | NPC-P1-N |
| 4 | with first | P1-NPC-N | | 10 | with first | NPC-P1-N |
| 5 | without first | N-P1-NPC | | 11 | without first | NPC-N-P1 |
| 6 | with first | N-P1-NPC | | 12 | with first | NPC-N-P1 |

The row is shown on setup step 4 and saved as `counterbalanceRow` in `session_metadata.json` and `schedule.json`.
The mug order can be forced to *Fixed* and the Alex order to *Without/With Alex first* on the setup screen.
Previously the scheme started at P0 (so P1 began mid-table), which is what was corrected here.

Design (from the slides in `Docs/Reference/`): within-subject. Agent absent (Layout 1) vs present (Layout 2) ×
mug ownership: Owned, Neutral, AgentOwned.

**Mugs vs roles.** The "Mugs L→R" column above is the arrangement of the three *physical* mugs, written with each mug's
short key (P1 = blue mug with the birds, N = flowered mug, NPC = striped red and blue mug). It no longer says who owns
which mug: **the participant chooses their own mug** after practice (see "Mug choice" below), and the other two get the
Neutral / AgentOwned roles at random. Ownership is a property of each mug object (`StudyMug.Owner`), so a role follows its
mug to whatever slot it stands in; nothing assumes a role-to-slot layout.

## Mug choice (before the ownership introduction and the Quick check)

After practice (Alex still hidden) the panel says *"Pick the mug you'd like to be yours. Touch and hold it."*
* Touch and hold a mug (0.6 s, designated hand, same detection as the Quick check): it lights up and the panel asks
  *"This is your mug. Keep it?"*. To confirm, take the hand away and touch and hold the same mug again (0.8 s); touching
  and holding another mug switches the choice. A brush or a hand still resting on a mug never counts. The mugs are locked
  in their slots during the choice, so they cannot be grabbed or knocked over.
* Then the chosen mug becomes **Owned** and the other two (taken in slot order) get **Neutral / AgentOwned** from a
  dedicated RNG: `assignmentSeed = MugAssigner.SeedFor(session seed)` (a separate SplitMix stream; the trial-order RNG is
  not touched, so the trial order and counts are exactly as before). The experimental trials' target slots are then
  pointed at where each role's mug stands (`schedule.json/csv` rewritten); the target-role order is unchanged.
* The assignment is fixed for the rest of the session: ownership introduction, Quick check and both conditions.
* **Restart recovery**: the assignment is also saved as `Task1Sessions/<participant>_mug_assignment.json`. If that
  participant's last session is **unfinished** (the app was closed or crashed: manifest *InProgress* / *Interrupted*),
  starting the same participant number shows the experimenter **"Resume session for P<n>?"** with **Resume** (keep the
  choice, skip the mug choice; `participant_metadata.json` gets `restored = true` and `restoredFromSession`) or
  **Start new** (the saved choice is deleted and the participant chooses again). Nothing is ever restored without that
  confirmation. A completed, aborted or faulted session is never offered, and its saved choice is deleted when it ends,
  so reusing a participant number (e.g. P0 for test runs) never carries a choice forward.
* **No default mug**: until the choice no mug has a role (`StudyMug.RoleAssigned` is false; before the choice the mugs'
  ownership field only serves as the practice-shape position key, never shown or logged as ownership). The ownership
  briefing, the Quick check and the experimental blocks check that the choice exists (`RequireAssignment`); if not,
  the session stops with an `OwnershipGuard` event and a console error - there is no fallback mug.
* **Test hooks** (`DebugChooseMug`, `DebugQuizTouch`, the simulator's mug choice) are compiled only in the Unity
  Editor (`#if UNITY_EDITOR`), so no build can auto-choose a mug.

## Decisions applied (defaults you approved)

| Question | Implemented |
|---|---|
| Trial task / timer | Rest hand → random foreperiod (0.8–1.5 s) → cue → **first grab of any mug** stops the timer → place it on the square; mug grabbed + correct logged |
| Dark-blue oval | Hand rest. The cue only appears after the hand has rested on it for 0.5 s |
| IRI | Outside the app; the app records only the participant ID |
| Mug order | Each physical mug keeps its look and name; the **left-to-right arrangement of the mugs rotates across participants** (6 orders, from the participant number). "Fixed" (P1-N-NPC) is selectable on the setup screen. Roles come from the participant's choice + the seeded draw |
| Practice | 6 pick & place trials with **plain shapes** (yellow cube, purple ball, orange cylinder) in the mugs' places, cued "Pick up the cube" etc. No ownership is involved |
| Ownership | Taught after practice (each mug highlighted with its owner), then checked by **touching** "your mug / Alex's mug / the mug that belongs to no one". During the introduction and check the mugs are **locked in place** (not grabbable, no physics) and the hover glow shows which mug the hand is on. An answer counts only when the **designated hand's fingertips stay on one mug for 0.25 s** after having been off all mugs; brushes and the other hand are ignored. There are no answer buttons (touch only; footer "Question X of 3 · touch the mug to answer"). A wrong answer lights up the right mug once and the check moves on (no repeat) |
| Input | Hand tracking primary; controllers work too (logged as `hand_used`). Hover highlight on, identical for all mugs |
| Agent | Realistic **virtual human** from the team's virtual-humans project (Reallusion `Young_kev` male by default, `Young_cami` female optional) seated on that project's black chair, playing its seated-idle loop, with head gaze toward the participant. The primitive mannequin remains as a fallback |
| Pick & place | Re-implemented for MR from the Product Spec (sections 5, 7–10): designated hand only, near grab only (no rays), common pad with no snapping, release + full stability hold, distinct outcome codes, safe reset |

## What's in the project

| What | Path |
|---|---|
| Scene (build index 0) | `Assets/Scenes/Task1_MugStudy_MR.unity` |
| Protocol (timing, counts, visuals, table size) | `Assets/Settings/Task1/Task1ProtocolConfig.asset` |
| Layouts | `Assets/Settings/Task1/Layouts/Layout1_AgentAbsent`, `Layout2_AgentPresent`, `FutureLayout_DepthZones` |
| Mug prefab | `Assets/Prefabs/Task1/StudyMug.prefab` |
| Runtime code | `Assets/Scripts/Task1/Runtime/` (Core = pure logic, Components = scene scripts) |
| Scene builder, build stamp | `Assets/Scripts/Task1/Editor/` |
| Tests (59) | `Assets/Scripts/Task1/Tests/Editor/` |

Rebuild the scene with **XR Study → Task 1 → Build Study Scene**. Protocol and layout assets are never overwritten.

### Scripts (one job each)

| Script | Job |
|---|---|
| `StudyFlowController` | Setup → Calibration → Training → Block → Break → Block → End; session files; experimenter actions |
| `TrialManager` | Runs a block: instructions, feedback, inter-trial interval, idle prompt, auto-resume (each planned trial runs once) |
| `TrialStateMachine` (pure C#) | Sole owner of trial state, cue timing and outcomes |
| `ScheduleGenerator` | Balanced, seeded target order per block; counterbalancing from the participant ID |
| `StudyLayout` (ScriptableObject) | Mug slots (x, z, yaw), hand-rest, agent, panel positions, all table-relative |
| `LayoutController` | Places everything from a layout; reset-to-slot; Editor gizmos |
| `TableCalibration` / `ARTableDetector` | Table origin (saved across restarts) / optional auto-detection from room setup |
| `TableOccluder` | Invisible depth-only box for the real table, so the agent's legs are hidden behind it |
| `EffectorTracker` | Fingertips + palm (XR Hands) or controller tip points, once per frame |
| `ContactDetector` | First-contact events against mug volume + 1 cm padding; hover |
| `HandRestMarker` | Oval measurement and idle / ready visuals |
| `StudyMug`, `OwnershipTag` | Mug visuals, cue, hover, flash, contact distance; ownership field |
| `AgentPresenceController` | Agent placement, show/hide, idle and gaze |
| `StudyPanel`, `ExperimenterControls`, `FeedbackPlayer` | World-space UI, hidden experimenter panel, audio/haptics |
| `DataLogger`, `SessionWriter` | Incremental CSV/JSON writing, manifest |
| `TrialSimulator` | Debug mode: plays participant + experimenter without a headset |
| `PlacementPad`, `PlacementEvaluator` | Pick & place pad marker; containment (bounds + vertical tolerance), tilt and speed for the stability check |
| `DesignatedHandSelectFilter` | Only the designated hand (hand or controller) can grab; poke never grabs; identical on every mug |
| `GrabEventBridge` | Forwards XRI grab/release with interactor identity and duplicate-proof keys |

### Adding the Future Layout

The asset already exists (`FutureLayout_DepthZones`: P1 near-left, N middle-centre, NPC far-right; order fixed
because ownership is tied to depth). To use it, assign it to the protocol's **Agent Present Layout** (and/or make an
agent-absent twin by duplicating it and unticking *Show Agent*). No code changes are needed.

## Settings changed

* **Scene**: the old reach-grab-place scene was removed from `Assets/` (backed up). `Task1_MugStudy_MR` is build
  index 0; `SampleScene` stays in the list, disabled.
* **Protocol asset** recreated with the new defaults. The old one is backed up next to the old code.
* **Rig**: XRI *XR Origin Hands* (hands + controllers, poke + ray UI). Locomotion, turning, teleport, climb and gaze
  removed. Floor tracking. Camera background solid black, alpha 0. AR Camera Manager (passthrough), AR Session,
  AR Plane Manager (off until auto-detect), EventSystem + XR UI Input Module, world-space canvases with Tracked
  Device Graphic Raycasters.
* **Rendering**: no skybox or environment, no shadows, unlit/simple-lit materials, post-processing off on the
  camera. The URP asset already had HDR off and no post-processing, and Android uses Vulkan, as Meta recommends
  for passthrough.
* **Unchanged (already correct)**: Android, IL2CPP, ARM64, min/target API 34, OpenXR with the Meta Quest feature
  group (Quest 3 enabled), Camera (Passthrough), Hand Tracking, Display Utilities (90 Hz request).

### Set by hand (Editor)

1. **Measure the real table** and enter `Real Table Width/Depth` in the protocol (default 1.2 × 0.8 m). This sizes
   the occluder that hides the agent's legs. The depth is only the default: the far-edge line on the calibration check screen sets the measured depth.
2. *(Only if the mugs float or sink after fingertip calibration)* adjust `Fingertip On Table Height` (the tracked
   index-tip joint above the table when the fingertip pad touches it, default 8 mm) or use the ±2 mm buttons.
3. *(Optional)* **Package name**: still `com.DefaultCompany.MixedRealityTemplate` (Player Settings).
4. *(Optional)* **Agent avatar**: pick `VirtualHumanMale` / `VirtualHumanFemale` / `Placeholder` in the protocol.
   To use another rigged humanoid, add it like the two in `VirtualHumanSetup` (seated idle + `AgentLookAt` + `SeatedAvatarAligner`).
5. On the **headset**: Settings → Movement tracking → Hand tracking **on**, with automatic switching between hands
   and controllers. For auto-detect, the table must be part of the room setup (Space Setup).

## Cue: owner commands (no highlighting)

At cue onset a command naming the owner appears just above the mugs: **"Pick up your mug"**, **"Pick up Alex's
mug"**, **"Pick up no one's mug"** (practice: "Pick up the cube / ball / cylinder"), with a smaller second line **"and put
it on the white square"** (protocol `Cue Second Line`; the square itself is labelled **PLACE HERE**, `Pad Label`). It disappears at the grab; its frame is the
logged cue onset. No mug glows, lights up or flashes during any trial – practice or study – and practice feedback is
text + sound only. The only mug highlight left is in the ownership introduction, where each mug is lit while its owner
is explained. Protocol settings: `Cue Style` (OwnerCommand / Highlight), `Highlight Target In Practice/Study`,
`Hover Highlight` (intro and quiz pages), `Hover Highlight In Practice`, `Hover Highlight In Study Blocks`, and the
wording (`Pick Place Command`, `Practice Command`, `Owned/Agent Owned/Neutral Phrase`).

Research note: the original Task 1 spec used a highlight so that ownership stayed *incidental*. Naming the owner makes
ownership task-relevant (participants must process whose mug it is on every trial), which changes what the response
times measure; `Cue Style = Highlight` restores the original design.

## Mug models

The participant's mug is the team's own **bird mug** (`bird_mug_handle.glb`, from `VIZA 701 Files/3D Assets_Team
Project_VIZA 701/`); the other two come from the team's **VR-Affordance** project (github.com/DoubleTrio/VR-Affordance).
All three are in `Assets/ThirdParty/VRAffordanceMugs/` (see `SOURCE.md`; VR-Affordance has no licence file, so confirm usage rights):

| Owner | Model | Participants hear |
|---|---|---|
| P1 – Owned | `bird_mug_handle` | "blue mug with the birds" |
| N – Neutral | `flower_mug_g` | "flowered mug" |
| NPC – AgentOwned (Alex) | `colorful_mug` | "striped red and blue mug" |

* **Matched mugs (FR-04)**: only the look differs. **XR Study → Task 1 → Set Up Mug Models** (run by Build Study Scene)
  normalizes each model to an 8 cm body diameter (= the shared contact/collider volume; heights 8.3–10.1 cm), puts its
  base on the pivot and turns its handle toward the participant's right. Every mug keeps the identical invisible
  contact volume, colliders, physics, grab settings, cue ring and hover glow.
* The models keep their own glTF (URP Shader Graph) materials so the vertex-coloured handles stay correct; the P1/N/NPC
  stickers are hidden on model mugs (`Show Sticker` per ownership visual re-enables them).
* To change which model belongs to whom, or the wording, edit *Ownership Visuals* in the protocol (`Model`,
  `Display Name`). Clearing `Model` returns to the plain coloured mug.

## Virtual human (agent "Alex")

* **Choice**: protocol → *Agent Avatar* = `VirtualHumanMale` (default), `VirtualHumanFemale` or `Placeholder`. The same body is
  used for every participant and is saved in `session_metadata.json` (`agentAvatar`).
* **Behaviour** - `AgentIdleBehaviour` (new; `AgentLookAt` is now a thin wrapper that forwards to it):
  * **Between trials** (instructions, ownership introduction, Quick check, the 1 s inter-trial pause, breaks) the
    gaze cycles freely; shares are shares of *time*: participant's face 35 % (looks 1-4 s), a neutral spot in the middle
    distance 30 % (1.5-4 s), its own hands 20 % (1-3 s), brief side glances 15 % (0.6-1.4 s). Measured over 2 min:
    30 / 35 / 21 / 14 %. Eyes lead with quick saccades and micro-saccades, the head follows (Animator look-at, clamped,
    smoothed). Irregular blinks (130 ms; measured 16 / min), breathing in chest and shoulders, posture shifts every
    10-30 s, a small finger flex every 8-20 s, a relaxed expression (slight smile, soft brows). Gaze targets never come
    near a mug, the square or the oval (closest measured: 21.6°).
  * **Response window** (identical in every trial): when the hand has rested on the oval (`TrialManager.TrialReady`,
    0.8-1.5 s before the cue) Alex eases into one fixed state - soft gaze at the neutral middle-distance spot
    (`neutralSpot`), neutral posture, still fingers, no blinks, the seated-idle clip held at a fixed frame. From the cue
    (`TrialManager.CueOnset`) to the end of the trial (`TrialManager.TrialEnded`) he plays the same scripted segment:
    breathing from phase 0 and blinks at 1.3 s, 4.9 s, 8.6 s, then every 3.9 s after the cue. Measured over 5 trials
    with different waits and foreperiods: identical blink times, head and chest within 0.1°. No reactions to anything the
    participant does, to the target role, the chosen mug, the slot or the condition.
  * **Seeds**: the free behaviour uses one System.Random seeded with `Hash(seed 7031, participant number, number of
    finished trials)` when Alex appears and after every trial, so blink timing, gaze targets and look lengths, posture
    shifts and finger movements are reproducible per participant and trial. The response window has no randomness.
  * **Settings** (on the avatar prefab, `AgentIdleBehaviour`): `participantShare` 0.35 / `participantLook_s` 1-4,
    `middleDistanceShare` 0.30 / 1.5-4, `ownHandsShare` 0.20 / 1-3, `sideGlanceShare` 0.15 / 0.6-1.4, `headWeight` 0.7,
    `bodyWeight` 0.1, `clampWeight` 0.6, `headFollow` 2.6 (window 9), `eyeFollow` 45, `microSaccade_deg` 0.7,
    `neutralSpot` (-0.4, 0, 1.8), `blinkInterval_s` 3.2-5.6, `blinkDuration_s` 0.13, `windowBlinks_s` 1.3/4.9/8.6 +
    every 3.9, `breathing_deg` 0.7 at 0.22 Hz, `postureInterval_s` 10-30 (±2°), `fingerInterval_s` 8-20 (7°),
    expression `smile` 12 / `cheekRaise` 6 / `browRaiseInner` 4 / `eyeSquint` 4, hands `handInset_m` 0.07 /
    `handSpread_m` 0.16 / `handAboveTable_m` 0.03, `plantFeet` on (ankles 8 cm above the floor), `windowClipTime_s` 0.5.
* **Seated pose and grounding**: full body. The chair stands on the tracked floor 16 cm behind the real table's far edge
  (relative to the calibrated table only; never the camera). `SeatedAvatarAligner` puts the hips on the seat and sizes
  him so the feet reach the floor (0.95 × the model, realistic adult size); `AgentIdleBehaviour` plants the feet flat
  under the knees (Animator foot IK, knees ~97°) and rests the forearms on the real table top 7 cm inside its far edge
  (hand IK).
* **Eyes**: the CC eyeball texture has a small, light iris made for Reallusion's refracting eye shader; with the mobile
  shader the eyes read as white on the Quest. `VirtualHumanSetup` now writes `Std_Eye_L/R_StudyDiffuse.png` (iris 1.65 ×
  larger, darker, with a limbal ring; off-white sclera) and the eye material uses it with a small specular catchlight.
* **Table occluder**: `TableOccluder` is now a 4 cm slab matching the real table top, so Alex's legs and feet show under
  an open table. `farPanelHeight_m` adds a panel under the far edge (tables with a modesty panel); `occludeToFloor`
  restores the old solid box. **The real table must stand at least 70 cm from the wall**, and the far-edge line on the
  calibration check screen must sit on its real far edge; otherwise Alex is placed inside the wall.
* **What was taken from the attached project** (`Assets/ThirdParty/VirtualHumans/`, see `SOURCE.md` there): the two rigged
  character FBX files with their diffuse/normal/opacity textures, `SittingIdle.fbx` and `black_chair.fbx`, about 190 MB.
  Not taken: its CC Unity Tools shaders/materials, prefabs, scripts, speech (Whisper/Chatterbox), OpenAI/LLM and
  lipsync components. The original project was not modified.
* **Quest-friendly conversion** (**XR Study → Task 1 → Set Up Virtual Humans**, run automatically by Build Study
  Scene): humanoid import; textures ≤ 1024 px ASTC; URP Simple Lit materials (alpha-clipped hair, brows and lashes);
  no shadows; facial blend shapes dropped and meshes compressed (APK 138 MB). Reallusion's cornea, eye-occlusion and
  tear-line overlays need Reallusion's shaders, so they are hidden, and the eyeballs are drawn matte with sharp irises.
  The eye and jaw bones are left out of the humanoid mapping so the eyes look forward and the mouth stays closed
  (Unity's humanoid retargeting otherwise rolls CC eyes back and opens the jaw).
* **Licence**: the characters are Reallusion Character Creator content from the attached project; make sure your
  team may use them for this study.

## Pick & place details

* **Trial**: hand on the oval → foreperiod → cue (yellow ring + halo, stays on until the grab) → hand leaves the oval →
  first grab → carry → release inside the white square → mug must stay inside, upright (≤ 15°), and still
  (< 0.03 m/s, < 10 °/s) for 0.3 s → confirmed.
* **Grabbing**: hands (pinch/grab) or the controller grip, designated hand only. Far casting (ray grabs) is switched
  off on all interactors during pick & place blocks and switched back on for the UI between blocks.
* **Physics**: mugs are physical only in pick & place (same rigidbody, colliders, friction and attach settings for
  all three) and rest on an invisible table-top collider at the calibrated height. They are fixed only while calibrating.
* **Outcomes**: Success, WrongTarget (grabbed another mug), PrematureContact (grab before the cue),
  NonDesignatedSelection, TimeoutBeforeMovement / TimeoutBeforeGrab / TimeoutBeforePlacement (only if a time
  limit is set: `cueToContactTimeout_s` / `grabToPlacementTimeout_s`; both are 0 = **no time limit** by default, so a
  trial waits for the participant), ReleaseOutsidePad, PlacementLeftPad, PlacementUnstableTimeout (3 s settle), OutOfBoundsDrop, plus the
  technical codes. Placement failures and timeouts are logged as invalid (valid = 0) and **not repeated**; a wrong grab is a valid response (correct = 0).
* **Reset**: after each trial the app waits for the participant to let go (asks "Please put the mug down"), cancels
  any remaining grab through XRI after 4 s, then freezes, zeroes velocities and moves every mug back to its slot.
* **Pad position**: straight in front of the participant, centred, between the hand-rest oval and the mugs (14 × 14 cm,
  centre 20 cm in from the near edge: 1.5 cm past the oval, 4 cm short of the mugs). Each layout's validation rejects a
  pad that covers the oval or sits under a mug. Note that the centre mug is now ~16 cm from the pad and the side mugs
  ~30 cm, so carry distance differs by slot; the slot rotates across participants with the mug order.
* **Practice shapes**: during practice the mugs are swapped for a cube, ball and cylinder (protocol → *Practice Shapes*;
  `Practice With Shapes` off = practise with the mugs). They use the mug's own grab collider, contact volume and physics
  (the invisible handle collider is switched off) and sit in the mugs' slots. `events.csv` logs `PracticeObjects`.
* **Settings**: pad position/size are in each `StudyLayout`; timing and
  tolerances in the protocol under *Pick & place*. Pilot these from the real mug/table, as the spec requires.

## Running a session

1. **Setup (experimenter)**: step 1 participant number (P + digits); step 2 **session plan** – Alex condition(s),
   plus the condition order when both conditions run; step 3 trials per block (multiple of 3, default 12) and mug
   order (Auto/Fixed); step 4 summary with the counterbalancing row and run order → *Start session*.
2. **Calibration (fingertip, default)**: put the controllers down. With the RIGHT index fingertip, touch the table top
   right at its **front edge** about 25 cm left of the seat centre and hold still for 1 s (a click confirms), lift,
   then do the same about 25 cm right of the seat centre. The two touches define the edge line (so the mugs line up
   parallel to it), the seat centre (their midpoint) and the table height (their mean height minus 8 mm for the
   fingertip joint). A touch more than 1.5 cm higher/lower than the other, or closer than 25 cm, is rejected with a
   message. Check the result, use ±2 mm if needed, then *Looks right*. The calibration is saved; on the next launch
   choose *Use saved* or *Recalibrate* (recalibrate whenever the headset was recentred or the boundary redrawn,
   because saved positions are in the headset's tracking space).
   Alternatives on the same screen: **Use room-setup table** (Space Setup table; aligned square to its nearest edge,
   but the room-setup edge can be a few cm off) and **Controller on table** (lay the right controller flat, buttons up,
   centred on the near edge, pointing across; wait until the panel says it lies still, then press its **A button**).
   **Why the mugs floated (2026-11-20 sessions):** once a controller is put down, Quest switches to hand tracking; the
   "right controller" pose and the trigger then come from the **hand** (a pinch counts as a trigger press), so the
   calibration captured a hand in mid-air (table placed 12-18 cm too high; one bad calibration, 1.09 m, was then reused
   via *Use saved*). The controller method now reads only a real, still controller (hand devices are skipped) and
   captures only on its A button, which a hand cannot press.
   **Height check (required for every method, including *Use saved*):** on the *Check the calibration* screen, touch the
   table top beside a mug with the right index fingertip and hold still for 1 s - the table height snaps to the real
   surface. *Looks right* stays disabled until then. A touch is rejected if it is less than 15 cm or more than 90 cm
   below the eyes (a finger in the air) or more than 30 cm from the mugs (a hand on the lap). The panel shows the table
   height above the floor and below the eyes as a sanity check (a seated table top is usually 45-65 cm below the
   eyes). *Accept without touch* exists for emergencies and is logged (`CalibrationHeightUnverified`).
   **Far edge (agent placement):** the check screen also shows an orange line where the app thinks the real table's far
   edge is. Use *Far edge +2 cm / -2 cm* until it lies on the real far edge; the depth is saved with the calibration
   (`depth_m`, kept on recalibration) and replaces `Real Table Depth` for the occluder. The agent's chair is placed
   22 cm behind that edge (`LayoutController.agentSeatBehindFarEdge_m`), so its torso is right at the edge and the
   real table hides everything below the table top - only the upper body shows. If the line is too far back, the
   agent appears to float with a gap of wall below it.
3. **Training**: welcome → "Your task" (pick one object up, put it on the PLACE HERE square) → 5-step how-it-works → 6 practice trials with the **cube, ball and cylinder** (correct/incorrect
   feedback) → the shapes become the mugs → **mug choice** (touch and hold, then confirm) → ownership introduction (each mug lights up) → quiz → "Ready".
4. **Block 1 → break → Block 2**: neutral "Next" feedback only. Identical wording in both conditions.
5. **End**: files are closed and the manifest is marked `Completed`.

The participant continues every page by **resting the hand on the oval for 1 s** (always in reach) or by pressing
the button with a hand or controller ray.

**Experimenter panel** (hidden): left-controller **menu button**, the left-hand **menu pinch gesture**, or **F2/M**
in the Editor. Pause / Resume / Skip trial / Recalibrate / Abort (with confirmation).

**Robustness**: hand-tracking loss or app focus loss mid-trial invalidates the trial. The app resumes by itself when the
hand is back and the block continues with the next trial. **Nothing is repeated**: every planned trial runs exactly once,
and an invalid attempt (tracking/focus loss, early movement, grab before the cue, timeouts, placement failures) is logged
with its outcome and valid = 0. A wrong mug is a valid response (correct = 0). If the hand
doesn't reach the oval for 6 s, a fuller instruction is shown.

## Timing

Hand and controller poses update once per rendered frame, so contact is checked once per frame against the mug
volume (+1 cm). The cue onset is the frame the cue is requested. Response-time resolution is **one frame: ~11 ms at
90 Hz** (requested) or ~14 ms at 72 Hz, plus a tracking latency that is the same in every condition. A `Stopwatch`
or physics callbacks can't do better: physics runs at 50 Hz here, and poses don't change between frames. Slow frames
are counted per trial (`slow_frames`). The clock is `Time.realtimeSinceStartupAsDouble`.

## Data (CSV schema)

Saved under `Application.persistentDataPath/Task1Sessions/<sessionId>/`, written as each trial ends (a crash loses at
most the current trial). Copy everything off the headset with:

```bash
adb pull /sdcard/Android/data/com.DefaultCompany.MixedRealityTemplate/files/Task1Sessions/
```

### `<participant>_<yyyyMMdd_HHmmss>.csv`: one row per trial attempt (requested schema)

| Column | Meaning |
|---|---|
| participant_id | e.g. `P12` |
| session_timestamp | UTC start time (ISO 8601) |
| condition_order | `AbsentFirst` / `PresentFirst` |
| block | `Training`, `B1`, `B2` |
| agent_present | 1 / 0 |
| trial_index | position in the block's planned order (1-based) |
| is_training | 1 / 0 |
| target_ownership | `Owned` / `Neutral` / `AgentOwned` |
| target_slot | slot name in the layout (`Left` / `Center` / `Right`) |
| mug_touched | label of the first mug touched (`P1`/`N`/`NPC`), blank if none |
| correct | 1 / 0; blank when there was no response |
| cue_onset_time | s, monotonic clock |
| response_time_s | first grab − cue onset; blank when there was no response |
| hand_used | `RightHand`, `LeftHand`, `RightController`, `LeftController` |
| rng_seed | schedule seed (the schedule is reproducible from it) |
| layout_name | `Layout1` / `Layout2` |
| *extra:* mug_order, planned_trial_id, outcome, valid, movement_onset_time, initiation_time_s, movement_time_s (touch: contact − onset; pick & place: reach-to-grasp), contact_time, foreperiod_s, slow_frames, session_id | |
| *pick & place:* task (always `PickPlace`), release_time, confirmation_time, placement_duration_s, confirmation_latency_s | |

`mug_touched` is the mug that was **grabbed** and `response_time_s` is **cue-to-grab**. In practice rows
(`is_training = 1`) `target_ownership` names the slot whose mug the shape stands in for (cube = Owned slot, ball =
Neutral, cylinder = AgentOwned). `correct`
is filled whenever a mug was touched/grabbed after the cue (so a correct grab that was then dropped shows correct = 1
with outcome ReleaseOutsidePad / OutOfBoundsDrop and valid = 0).

`outcome` is one of: Success, WrongTarget, PrematureDeparture, PrematureContact, TimeoutBeforeMovement,
TimeoutBeforeContact, TimeoutBeforeGrab, TimeoutBeforePlacement, ReleaseOutsidePad, PlacementLeftPad,
PlacementUnstableTimeout, OutOfBoundsDrop, NonDesignatedSelection, TrackingLoss, FocusLoss, ResearcherPause,
OperatorSkip, OperatorAbort, LoggingFailure.
Analyse rows with `valid = 1` and `is_training = 0`.

### Data workbook (`Task1_PickAndPlace_Data_Workbook_v2.xlsx`)

The team's workbook (original in `Docs/DataWorkbook/`, bundled as `Assets/Scripts/Task1/Resources/Task1_PickAndPlace_Data_Workbook_v2.bytes`)
is filled by the app. Every session folder gets:

* `individual_measurements.csv` – the **trial file**: exactly the **Individual Measurements** sheet, columns A..AH with
  the workbook's header names and order, one row per experimental trial (practice, mug choice and Quick check
  excluded). Its data rows paste straight into the sheet from row 2. Written as each trial ends.
* `participant_metadata.json` – session information that is not a workbook column: `participantId`, `pid`,
  `chosenMugName`, `chosenMugSlot`, the `assignment` table (role → mug name → slot), `assignmentSeed`,
  `selectionTimestampUtc` (+ `selectionTime_s` on the session clock), `restored` / `restoredFromSession`,
  `buildVersion` + `buildInfo`, and `trials` (per row: `trials_num`, `planned_trial_id`, `outcome`, `valid` - the three
  traceability columns that used to follow AH). Rewritten after the choice and after every trial.
* `summary.csv` – the **Summary** sheet's columns, one row per agent condition; rewritten after every trial.
* `P<id>_Task1_PickAndPlace_Data_Workbook.xlsx` – the workbook itself with this participant's rows in *Individual
  Measurements*. Styles, comments, dropdowns and every formula are kept; `response_time_sec`, `error_rate` and all
  *Summary* cells also carry the computed results, so they show in any viewer and Excel recalculates on open.
  Written after each block and when the session ends.
* End screen → **Data summary (experimenter)** shows the Summary rows on the headset.

**Combining participants**: copy the sessions off the headset (`adb pull …/Task1Sessions/`), then in Unity
**XR Study → Task 1 → Combine Sessions Into Data Workbook…**, pick that folder and a file name. All participants go
into one workbook (latest session per participant if one was restarted); Summary rows are filled by the workbook's own
formulas. More than 30 participants / 720 rows are added with the same formulas.

How each column is measured (the workbook marked several as "assumed; confirm"):

| Column | Measured as |
|---|---|
| PID | participant number (P7 → 7) |
| trials_num | 1..N over the session's experimental trials, in run order |
| agent_condition | 0 = without Alex, 1 = with Alex |
| handedness | the designated response hand (`left`/`right`) |
| task_type | `pick_and_place` |
| miss_num | **grab misses**: times the designated hand entered a mug's contact volume after the cue without that entry ending in a grab |
| retry_count | re-grabs of the target after letting go of it within the trial |
| initiation_time_sec | cue → hand leaves the oval |
| execution_time_sec | movement onset → **grab** |
| response_time_sec | initiation + execution (= cue → grab), as the workbook formula |
| target_mug / current_mug | cued mug / first mug grabbed (`Owned`, `Neutral`, `AgentOwned`; blank if none) |
| wrong_pick_num | grabs of a non-cued mug (a wrong grab ends the trial, so 0 or 1) |
| time_duration | cue → end of the trial (placement confirmed, or the failure/timeout) |
| controller_* | the grabbing hand or controller (XRI interactor) at the **release** |
| mug_* | the grabbed mug at the **end of the trial** (settled on the square for successes); blank if it was never put down |
| destination_* | the placement square |
| error_rate | horizontal (x, z) distance mug centre → square centre, **metres**, as the workbook formula |
| user_owned_mug | (column AH) the name of the mug the participant chose (e.g. *blue mug with the birds*), the same on every row of the session. Sessions recorded before this column existed leave it blank when combined |

Positions are in **table coordinates** (metres; origin = centre of the table's near edge on its surface; x right,
y up, z across the table), rotations are Euler angles in degrees relative to the table, so values are comparable
across sessions and rooms.

### Other files

`trials.csv` (full per-attempt timing with frame numbers, calibration snapshot, flags), `events.csv` (every event),
`poses.csv` (head, controllers, hand rest points, mugs per frame), `recall_checks.csv` (quiz answers),
`schedule.csv/json`, `session_metadata.json` (versions, layouts, counterbalancing, refresh rate),
`protocol_config.json`, `calibration_N.json`, `manifest.json` (status Completed / Aborted / Interrupted).

## Testing without a headset

* **Tests**: Window → General → Test Runner → EditMode → `XRStudy.Task1.Tests` (59 tests).
* **Debug mode**: select *Task 1 Study* → `TrialSimulator` → tick **Simulate On Start** (and pick its **Conditions**) → Play. It fills in setup,
  calibrates in front of the camera, answers the quiz and does every trial with a virtual hand (90 % accuracy),
  writing real data files. Untick it before building for participants.
* `AgentScripts/Robustness.cs`: optional Pipeline script that tests tracking loss, pause and skip in Play Mode.

## On-headset test checklist (experimenter)

1. Build and Run to the Quest 3 (File → Build Profiles → Android → Run Device: Quest 3).
2. On launch: you see your **real room in colour**, with only the panel (and later the mugs and oval) virtual.
   No black background or skybox.
3. Setup: type a test ID (e.g. 901) with **controller ray** and again with **hand poke/pinch**. Every button reacts on
   the first press with a click sound.
4. Calibration: controllers down; touch the front edge with your right index fingertip 25 cm left of centre, hold 1 s,
   lift, then 25 cm right of centre. Check that the mugs stand **on** the table (touch the table beside a mug to
   compare; ±2 mm if needed), the oval sits just inside the near edge, and the mugs are in one straight line parallel
   to the edge (P1-N-NPC, or the rotated order shown on the setup screen).
5. Put the controllers down. Your hands should be tracked. Rest your right hand on the oval: it turns **green**, and
   the panel says "Hold still…".
6. Practice: a yellow cube, purple ball and orange cylinder stand where the mugs will be, and a white square lies
   centred between the oval and them. After 0.8–1.5 s the instruction "Pick up the cube" (etc.) appears; nothing
   glows. Grab it with the right hand, put it inside the square, let go: "Correct!". Lift your hand before the
   instruction: "Too early".
7. After practice the shapes turn into the three mugs (the **new bird mug** on the P1 slot). Ownership intro: each
   mug lights up in turn. Answer the quiz by **touching** the mugs.
8. Hide your hand (behind your back) during a trial: the panel shows "We lost track of your hand", and the session
   resumes when the hand is visible again.
9. Open the experimenter panel (left menu button or left-hand menu pinch): test Pause → Resume, Skip trial, and
   Recalibrate (the study continues afterwards).
10. Block with the agent: the **virtual human** sits on a black chair across the table facing you, idles naturally
    and turns his head toward you as you move. Check that his hands/lap are hidden behind the real table edge and
    that eyes look forward with irises visible. **Nothing else changes**. Agent-absent block: no agent, same mugs.
11. Watch for stutter. If needed, check frame timing with OVR Metrics Tool (target ≥ 72 fps; 90 Hz requested).
12. After the end screen: `adb pull` the folder. Open the `P901_*.csv`: one row per attempt, training flagged,
    `response_time_s` filled for every Success/WrongTarget row, and a manifest status of `Completed`.
13. Restart the app: it should offer **Use saved** calibration, with the mugs in the same place on the table.

**Pick & place checks**:

13b. On setup step 2, try each Alex plan; step 4 must list the matching run order (e.g. *Without Alex only* shows no
    "with Alex" block) and the counterbalancing row (P1 → 1, P13 → 1).
14. The white square is **straight in front of you, centred**, between the oval and the mugs.
15. Pointing a ray at a mug and pinching does nothing; grabbing it directly with the **right** hand works. The left
    hand (or left controller) can't pick a mug up.
16. Study trial: "Pick up your mug" / "Pick up Alex's mug" / "Pick up no one's mug" appears; nothing lights up. Drop a
    mug outside the square: "Put the mug down inside the white square…".
17. After each trial all objects jump back to their slots; while you still hold one the panel says "Please put the mug down".
18. CSV: `task = PickPlace` on every row, and every Success row has release_time, confirmation_time,
    placement_duration_s and confirmation_latency_s.

## Checking the data files

`Tools/Task1DataCheck/` (Python 3; `paste_into_workbook.py` also needs openpyxl):

* `python3 verify_task1_data.py <session folder> [...]` – checks each session's trial file against the workbook format
  (34 columns A..AH in order, 24 rows, 12 per condition and 4 per role, role labels, `response_time_sec` and
  `error_rate` formulas, wrong picks, constant `user_owned_mug`, '.' decimals) and `participant_metadata.json` (chosen
  mug is Owned, three roles on three mugs and slots, traceability rows). Exit code 1 if anything fails.
* `python3 paste_into_workbook.py <workbook.xlsx> <individual_measurements.csv> <out.xlsx>` – pastes a session's rows into
  a copy of the workbook from row 2 (values only, like a manual paste); open the copy in Excel or Numbers to see the
  Summary compute.
* `sim/run_sim_session.sh <participant number> [1]` – runs a simulated session in the open Unity Editor (Play mode)
  and prints the session folder (`1` = stop after the mug choice, for the restart test).
  `sim/alex_check.cs.txt` (copy to a `.cs` file and run with `unity command script eval --file` in Play mode) measures
  Alex's pose, free gaze shares, blink rate, closest gaze to a mug, and response-window consistency over 5 trials.


## Alex placement, task area, room fit, panels and tempo

* **Protected task area** (`LayoutController.TaskArea`, orange gizmo): the oval, the three mug slots, the square and the
  reach path from the participant's edge, + 10 cm margin, up to 40 cm above the table top. With the current layout:
  x -0.395..+0.395 m, z 0..0.495 m (table coordinates). **No part of Alex or his chair comes within a further 10 cm**
  (z >= 0.595 m, red gizmo). Task objects did not move.
* **Seat**: the chair (anchor) stands 30 cm behind the far edge (`agentSeatBehindFarEdge_m`), and always at least 25 cm
  beyond the clearance line (`agentMinSeatBeyondClearance_m`, so z >= 0.845 m). Realistic size (0.95 x), feet on the floor.
* **Hands**: rest on the table top 5 cm inside the far edge only if even the fingertips (14 cm beyond the wrist) stay
  beyond the clearance line - a table about 77 cm deep or more; otherwise in his lap. Hand IK holds them, so the idle
  clip cannot push them forward.
* **Room fit**: the calibration check screen has *Space behind +/-5 cm* (measured floor space from the far edge to the
  wall or furniture, saved with the calibration). Alex needs (seat distance behind the far edge) + 25 cm chair + 10 cm
  clearance - 65 cm for a normal table. If it is not entered or too small the screen warns ("Not enough space behind
  the table for Alex. Move the table about X cm from the wall.") and *Looks right* waits for *Continue anyway*
  (logged, `RoomFitOverride`). The warning is stored in `participant_metadata.json` as `roomFitWarning` ("" = fine).
* **Panels**: the cue ("Pick up ... / and put it on the white square") now sits above Alex's head, directly under the
  "Study / Block / Trial" header (`cueTextPosition_m` (0, 0.78, 0.95); header moved up to (0, 0.97, 0.95)), tilted toward
  the seated eye point, with a 96 % opaque background drawn on top of everything (no part of Alex can cut through it).
  Same in both conditions. Checked: no overlap with Alex, mugs, square or header from eye heights 1.1-1.3 m for table
  depths 0.40-0.90 m.
* **Interaction safety**: Alex and his chair have no colliders and are on the `Agent` layer, which ignores physics with
  every layer and is removed from every XR interactor's masks.
* **Tempo** (`AgentIdleBehaviour.tempo` = 1.4, range 1-1.5): head turns are eased (critically damped) and capped at
  75 deg/s (measured: median 0.89 s, peak 76-78 deg/s); gaze holds 2-5 s (side glances 1-1.8 s); posture shifts every
  15-40 s, each eased over 1.5-3 s; clip crossfade 0.6 s; micro-saccades every 0.6-1.6 s. Saccades and blinks stay fast
  (blinks measured 14.8 / min).
* **During a block** Alex holds one neutral state from the block's first trial to its end (no free gaze between trials,
  nothing triggered by the hand on the oval or by placements); free behaviour runs on pages, briefing, Quick check and
  breaks. Behaviour after each cue is identical (blinks at 1.30 / 4.90 s, head within 0.04 deg across trials).
* Checks: `Tools/Task1DataCheck/sim/alex_layout_check.cs.txt` and `alex_motion_check.cs.txt` (copy to `.cs`, run with
  `unity command script eval --file` in Play mode).

## Instruction cards beside Alex (1 Dec)

* The header (Study / Block / Trial, and the instruction pages, same panel) and the trial cue card form **one stack on
  the participant's right of Alex** (`LayoutController.cardsOnRight`). The cue card sits directly under the header; the
  header panel grows upward from its bottom edge, so pages never cover the cue.
* **Placement is computed, not hard-coded** (`LayoutController.PlaceCards`), from:
  * the participant's seated eye position, measured as the median head position at every practice trial's hand rest
    (`CardPlacement` event), fixed for the session;
  * Alex's **rendered silhouette** (baked meshes + chair, above the table top), measured once he first appears in the
    ownership briefing and stored relative to his chair, so it stays right after a recalibration;
  * the protected task area and the mugs.
  The stack stands in a plane 10 cm beyond the task area's far side, 10 cm outside Alex's silhouette (as seen from the
  eye), above the table top, and above the mugs where it lines up with them on screen; sizes scale with distance so the
  text keeps its angular size. Computed before the first block, so it is **identical in both conditions**.
* Rendering: header 92 % opaque, cue 96 % opaque and drawn on top of everything.
* Checked (`Tools/Task1DataCheck/sim/card_layout_check.cs.txt`): table heights 0.60-0.80 m x depths 0.40-0.90 m x eye
  heights 0.95-1.30 m x 5 head positions = 135 checks, 0 failures: no overlap with Alex, the mugs, the square or each other;
  highest point 29.7 deg above the gaze toward the task area, widest 48 deg to the side (inside the Quest 3 view,
  ~+-55 deg; reading the far end needs a small eye/head turn to the right).
* Settings: `cardReferenceDistance_m` 1.3, `cardBeyondTaskArea_m` 0.10, `cardAgentClearance_m` 0.10,
  `cardMaxAboveGaze_deg` 28, `cardMugClearance_deg` 3, card sizes 0.6 x (0.11 header + 0.128 cue) m at 1.3 m.

## Alex's reaction to his mug being picked (1 Dec, deliberate manipulation)

* `AgentMugReaction` (new, on the avatar). Trigger: the trial's pick (`TrialManager.MugPicked`, the grab that sets
  `contactTime` / `current_mug`) of the mug whose role is AgentOwned, in experimental trials with Alex present - target
  or not (a wrong pick of his mug also triggers it). It only listens; nothing measured changes (EditMode test
  `AgentReactionTimingTests`: every logged value identical with and without it).
* Fixed timeline after the grab: eyes to the mug +0.40 s, head follows +0.55 s (eased, at most 25 deg from the neutral
  gaze), following the mug with 0.3 s lag; look at the participant's face +1.20 s for 1.0 s with a slight brow raise
  (inner +14, outer +10, in 0.3 s / out 0.5 s); eased return to the neutral block state over 0.7 s, complete at +2.90 s -
  before the earliest next cue (about 3.1 s). No speech, mouth, gestures or reaching; hands and body do not move.
  Measured in simulated sessions: start +0.40, look-up +1.20, return +2.20, end +2.90 s in every reaction; 0.44-1.16 s
  before the next cue.
* Before the pick Alex keeps the response-window behaviour; picks of Owned/Neutral mugs get the ambient movement below;
  trials without Alex are unchanged.
* **Agent event log** `P<id>_agent_events.csv` (session folder, next to `participant_metadata.json`), one row per
  pick in an agent-present experimental trial: `sessionId, participantId, trials_num, planned_trial_id, target_mug,
  picked_mug, picked_mug_name, grab_time_s, reaction_start_s, look_participant_s, return_start_s, reaction_end_s,
  ended_by, behavior_type` (session clock, s; `ended_by` = completed, or cue / hidden if it had to blend out;
  `behavior_type` = `agent_mug_reaction` or `ambient_<variant>`; `look_participant_s` is blank for ambient rows).

## Alex's ambient movement and the "alive" neutral state (4 Dec)

* `AgentAmbientMovement` (new, on the avatar). Trigger: the same pick event, when the picked mug is the participant's
  own (Owned) or the Neutral mug, in experimental trials with Alex present (wrong picks included). Exactly one behaviour
  per pick: his mug -> the reaction above (unchanged); any other mug -> one ambient variant. Not a reaction to the mug:
  no look at any mug, the square, the oval or the hand; no expression change, speech, gestures or reaching.
* Three variants, chosen per pick by a dedicated `System.Random` seeded from the participant number
  (`AgentAmbientMovement.SeedFor(pid)`, saved as `ambientSeed` in `participant_metadata.json`; separate from the
  trial-order and role RNGs):
  * `glance_left_weight_shift` - glance to the participant's left (slightly above eye level) + weight shift (2 deg
    twist, 1.5 deg lean);
  * `glance_right_shoulder_adjust` - glance to the participant's right + shoulder adjust (3 deg, 1 deg twist);
  * `look_up_hand_shift` - brief look up/past the participant + small hand shift (2 cm, finger flex 0.8).
* Timeline after the grab (same in every play): eyes +0.40 s, head follows +0.15 s later (at most 18 deg), body shift
  eases in 0.5-1.2 s and out 1.8-2.6 s, gaze returns +1.60 s, done +2.90 s (before the earliest next cue). Safety
  blend-out of 0.4 s only if still running at the next cue (`ended_by = cue`).
* **Response window (cue -> pick), identical in every trial and role:** breathing (phase from the cue), blinks at
  +0.9 s and +3.6 s (repeat 3.9 s), scripted micro-saccades at +0.5/1.3/2.2/3.0 s (0.5/0.4/0.3 deg, repeat 3.4 s),
  slight head/gaze drift (1.0 deg yaw, period 6 s; 0.5 deg pitch, period 4.5 s; zero at the cue), gaze on the neutral
  target - never toward a mug.
* **Between trials in a block:** the same alive loop continues (blinks every 4.2 s); when the hand rests on the oval it
  eases back to the baseline within 0.6 s so every cue starts from the same state.
* Checked (Play mode, `Tools/Task1DataCheck/sim/alex_ambient_check.cs.txt`): 1 behaviour per pick, none before the
  grab, none with Alex absent; ambient gaze targets at least 35 deg from every mug, the square and the oval; response
  window gaze targets identical across trials (0.00 deg), head within 0.5 deg, first blink at 0.93 s in every trial.
