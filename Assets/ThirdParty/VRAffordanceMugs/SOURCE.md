# Mug models (third party)

`flower_mug_g.glb` and `colorful_mug.glb` were copied on 2026-11-19 from https://github.com/DoubleTrio/VR-Affordance
(`Assets/Resources/OwnershipStudy/Mugs/*.glb` and `Previews/*.png`). `bird_mug_handle.glb` is the team's own model
(Blender export, `VIZA 701 Files/3D Assets_Team Project_VIZA 701/`), added 2026-11-19; it replaces VR-Affordance's
`bird_mug.glb`. The repository has no licence file; confirm the
models' origin/licence with its authors before publishing.

| File | Used as |
|---|---|
| `bird_mug_handle.glb` | P1 – participant's mug (Owned) |
| `flower_mug_g.glb` | N – nobody's mug (Neutral) |
| `colorful_mug.glb` | NPC – Alex's mug (AgentOwned) |

Only the visible model changes per mug. **XR Study → Task 1 → Set Up Mug Models** (also run by Build Study Scene)
normalizes each model (10 cm tall, base at the pivot, centred, handle toward +x) and converts its materials to URP
Simple Lit; every mug keeps the same invisible contact volume, colliders, physics and grab settings (spec FR-04).
