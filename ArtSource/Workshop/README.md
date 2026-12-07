# Workshop art pass (December 2026)

Replaces the primitive-built "Automotive Helmet Inspection Bay" with a modelled, textured
helmet-inspection workshop and a baked lighting setup for Meta Quest 3. Presentation only:
no colliders were added, and helmets, defect data, scanner, XR rig, locomotion, UI canvases,
START/RESET controls and narration are unchanged.

## What is in it

- Room: sealed concrete floor with saw-cut joints, painted block walls, graphite wainscot with an
  orange safety band, rubber cove base, yellow corner guards, corrugated ceiling deck, I-beams,
  galvanised duct and cable tray.
- Inspection bench: maple butcher-block top built exactly over the existing (previously invisible)
  bench collider, steel frame, drawer unit, lower shelf, rubber station mats with A1/A2 border tape.
- Left wall: PPE cabinet over the existing hidden cabinet collider, orange roll-cab tool chest,
  pegboard with tools, QA-queue wall monitor, extinguisher, PPE signs.
- Right wall: shell-stock pallet rack with helmet shells and cartons, side bench over the existing
  side-table collider with labelled QA bins, procedure whiteboard.
- Front wall: roller shutter door with hazard band and bollards, exit door with lit EXIT sign.
- Back wall: monitor bezels framing the two instruction canvases and the header, hazard frame
  around START/RESET, training-centre banner, bay plate, clock, first-aid box, electrical board.
- Floor: anti-fatigue mat at the bench, painted inspection-zone boundary (same 2.8 m x 2.2 m area
  as before), floor stencil, walkway lines, drain.
- Lighting: everything static is lightmapped (Progressive GPU, 24 texels/m, AO, 3 bounces).
  One overhead Mixed directional light (Subtractive) gives the helmets, scanner and hands
  real-time light and a contact shadow; two baked area lights under the LED fixtures; two baked
  inspection spots; 400+ light probes; two box-projected baked reflection probes.
- Helmets: the shared triplanar shader keeps its red lacquer texture, now painted clear-coat
  (metallic 0.1, smoothness 0.88) instead of mirror chrome.

Budget: ~18k triangles, 27 static meshes (merged per material), 20 materials, 6 lights total.

## Regenerate

```
pip install bpy==5.3.0 numpy pillow
python Tools/WorkshopArt/make_textures.py Assets/UPRAISEModule1/WorkshopArt/Textures
python Tools/WorkshopArt/make_signs.py    Assets/UPRAISEModule1/WorkshopArt/Textures   # writes signs_atlas.json next to the folder
python Tools/WorkshopArt/build_workshop.py --out ArtSource/Workshop/Export --blend ArtSource/Workshop/Workshop.blend
```
(`build_workshop.py` reads `signs_atlas.json` from its own folder.)

Then in Unity: **UPRAISE Module 1 > Workshop Art Pass > Install, Bake and Preview**.
Report: `Assets/UPRAISEModule1/WorkshopArt/WorkshopArtPassReport.txt`.
Previews: `Assets/UPRAISEModule1/Previews/Workshop_*.png`.

**UPRAISE Module 1 > Validate and Preview** and **Build Quest APK** now install this workshop
instead of the retired primitive bay.
