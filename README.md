# Helmet Defect Inspection — Module 1

A room-scale Meta Quest 3 training application for visually comparing a reference helmet scan (A1) with a defective scan (A2), locating ten measured surface deviations, and reviewing the required disposition for each defect.

## Open and run

- Open this folder with Unity `6000.5.7f1`.
- The editor startup repair opens `Assets/HelmetInspection/Scenes/HelmetDefectInspection.unity` and also makes it the Play Mode start scene. If Unity restores an old temporary backup, use **Helmet Inspection > Repair Project and Open Training Scene**.
- Put on the Quest 3 through Quest Link for Play Mode, or use **Helmet Inspection > Narration > Build Narrated Quest APK** for a headset build.
- Without a headset, press Play to use the editor-only XR Interaction Simulator. Press `Tab` to cycle control modes; use `[` for the left controller, `]` for the right controller, or both keys for both controllers. The simulator shows its remaining mouse/keyboard controls on screen and is excluded from Android builds.
- Squeeze grip to pick up either helmet. The left wrist carries the inspection scanner; if you grab it with the other hand, the trigger follows that hand. Aim at A2 and squeeze the scanner hand's trigger. You can hold the trigger while settling your aim; release before confirming the next defect. Use the right stick for 30-degree snap turns. Press the right controller secondary button to recenter.
- Aim at the green **START** button beneath the two instrument displays and squeeze the controller grip. Follow the spoken prompts and log any **10 of the 12 defects**. Both instruction screens follow the narration. The red **RESTART** button clears the session and returns both helmets and the scanner to their homes, including held items. The Blender-built controls depress, click, play distinct confirmation tones, and provide controller feedback. See [ArtSource/SESSION_CONTROLS.md](ArtSource/SESSION_CONTROLS.md) for their editable source and verification commands.

## Current artwork: Workshop (December 2026)

The room is now a modelled, textured helmet-inspection workshop with fully baked lighting, built around the unchanged gameplay layout (same bench collider, helmets, defects, scanner, START/RESET, instruction screens and narration). The two instrument displays and the station/control labels were kept from the Metrology Studio. Materials are deliberately satin rather than glossy to avoid specular shimmer in the headset, and the helmets use the same red lacquer texture with a satin clear-coat instead of mirror chrome. See [ArtSource/Workshop/README.md](ArtSource/Workshop/README.md).

Use **Helmet Inspection > Workshop Art Pass > Install, Bake and Preview** to rebuild it, and **Helmet Inspection > Metrology Studio > Verify Metrology Studio and Gameplay** for the full regression suite (its art checks now cover the workshop).

### Confirmed-defect markers

A confirmed defect is outlined by a ring painted on a patch cut from the A2 shell itself (`HelmetInspection/DefectSurfaceMarker` shader), so it follows the curvature, never clips into or floats above the helmet, and traces the rim of a hole. It draws in clockwise with one soft ripple, then stays still. A numbered tag (for example **D07**, matching the defect ID on the findings screen) rises on a short leader line for a few seconds after confirmation and reappears when you look at that defect; tags on the far side of the helmet stay hidden. The existing hidden-until-found rim renderer, its green colour and all scan logic are unchanged. Rebuild with **Helmet Inspection > Defect Markers > Install Surface Markers and Preview** (previews in `Assets/HelmetInspection/DefectMarkers/Previews`).

## Previous artwork: Metrology Studio

Module 1 now includes offline Jenny Neural narration at normal speed and pitch. The existing instruction screens show the current spoken sentence. Each accepted scan says only **Defect logged.**; duplicate scans are silent. A scan briefly pauses the instructions, and completion waits for the final confirmation. RESTART cancels pending speech and resets the lesson.

Use **Helmet Inspection > Narration > Build Narrated Quest APK** for the narrated build. This preserves the current twelve authored defects and ten-finding target. Run **Helmet Inspection > Narration > Verify Live Narration** for the narration lifecycle checks. See [headset installation instructions](INSTALL_APK.md) and [voice generation source](Tools/Narration/README.md).

The saved scene contains the Blender-built lab and precision scanner, metallic-red helmet finish, and scanner reliability fixes. Original helmet geometry and measured defect data are unchanged. See [ArtSource/ART_REFRESH.md](ArtSource/ART_REFRESH.md) for editable source files, verification, and review images.

Use **Helmet Inspection > Metrology Studio > Verify Metrology Studio and Gameplay** for the complete current regression suite. It writes `Builds/ArtRefreshValidation.txt`. Normal APK builds also run the core project validation.

## Rebuild generated content

**Do not use Build Complete Module or the legacy Environment Art Pass/Polish installers during normal editing.** Those are full-generation tools for older layouts and can replace authored scene work. Make a backup before intentionally regenerating anything.

For an intentional art-only rebuild, run `Tools/ArtRefresh/build_lab_assets.py` using Blender, then **Helmet Inspection > Metrology Studio > Install Blender Art Refresh**. This replaces generated presentation, fits the existing scanner collider to the new prop, and checks that all other collider configurations, helmet meshes, and defect data remain unchanged. It is not needed to open, play, or build the saved scene.

Use **Helmet Inspection > Validate Quest Module** before a build. The same validation automatically runs before APK/AAB builds and writes `Builds/ValidationReport.txt`.

## Release boundary

The project is configured for Android ARM64, IL2CPP, OpenGLES3, OpenXR, Meta Quest, and Touch Plus controllers. A production store upload still requires the publisher's private Android keystore, final store identity, privacy/support URLs, comfort classification, screenshots, and Meta dashboard submission. Keystore secrets must never be committed.

## Saved learning progress

The lesson autosaves and resumes local progress. Reset starts a separate attempt. Until middleware sign-in is integrated, all users of this app installation share the `local-preview` test profile. No Moodle connection is enabled. See [the integration contract](Docs/LearningProgress/INTEGRATION.md) for per-student identity, progress percentages, checkpoint APIs, offline limitations and validation. Build/install through the existing module menu.


## Focused learning practice

After ten findings, the same scanner starts a short capture practice: twelve connected sample areas at 25-35 cm, deliberate tracking loss, recovery on recorded surface, and return to the first area. Distance and return distance appear on the existing progress panel. This is a focused capture-skills exercise, not full-surface reconstruction or measured loop-closure drift. Samples follow helmet-local coordinates and survive resume. No scene, movement or grab physics changes.
