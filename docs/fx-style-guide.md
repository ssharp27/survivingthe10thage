# FX art-rail style guide (art/fx)

Grounded 2026-12-03 by a census of every approved `art/fx` PNG then in the repo
(sizes, alpha histograms, connected-component counts) — the rules below are what the
approved rail actually obeys, not wishes. Keep new FX consistent with this file.

## 1. Form factor: small, rail-native, drawn ~1:1..3x
Approved FX sprites are TINY, authored at (or near) their on-screen game scale:

| sprite | size px | on-screen use |
|---|---|---|
| arrow / dart / sweep | 20x8 / 64x11 / 102x128 | weapon arcs, stretched lanes |
| dustpuff / firebolt / vial | 17x9 / 32x15 / 13x36 | motes, projectiles |
| hew_gear / hew_flash / hew_splash | 31x32 / 36x36 / 32x31 | blast blobs, scaled to the ring |
| bee / stump / shield | 48x41 / 39x59 / 27x48 | minis, shells |
| hew_cannon | 146x36 | muzzle lane (stretches along the beam) |
| necro_pillar / ice_spike | 95x176 / 88x53 | tall standing FX |

LAW: pick the canvas from the ON-SCREEN span (e.g. blast radius r -> canvas ~2r at
rank-3 display), NOT a fixed "1024 art resolution". Big canvases read as photographic
smudges once NEAREST-drawn; e.g. kill-blast blob 32 px for a 30-90 px ring, spirit
burst 96 px for a ~48-90 px blast.

## 2. Silhouette discipline: ONE clean chunk, no floating debris
Census (downsampled component pass): every approved FX sprite is 1-3 components with
ZERO chips. The assistant-authored JPEG-sourced cut failed at 17 components / 16 chips
— the user-visible symptom was exactly "lots of artifacts".
LAW: final PNG = one main silhouette (+ at most a couple of intentional detached bits,
each a real design element, never grain). bee and hew_splash carry detached DESIGN
chunks (~0.1-0.4% of canvas); JPEG grain specks hundreds of px are dropped. Threshold
for the converter: keep chunks >= ~0.3% of canvas area; drop the rest.

## 3. Alpha: hard edges on hand sprites; soft AA allowed ONLY if clean
Hand/user sprites (bee, ice_spike, vial, tree, axe...): alpha strictly {0,255}.
Generated-lane sprites (hew_gear/flash/splash, martha_bite): soft-alpha fraction 0.4-0.9 —
smooth AA from LANCZOS is fine. WHAT IS NOT FINE: speckled AA, stair-stepped rim
halos, or JPEG grain left as semi-transparent fuzz.

## 4. Converter law (JPEG/PNG candidate -> rail sprite) — the pipeline that matches the rail
1. EDGE-SEEDED near-white flood knockout (`min(r,g,b) >= ~205 && spread <= 40`) from the
   border only. NEVER whole-image "near-white = background" classification: it eats
   enclosed hot-core highlights and interior detail.
2. Drop floating components smaller than ~0.04% of canvas (JPEG grain chips).
3. Halo-rim kill: erode 3 / dilate 2 rank-filter pass on the mask — removes the 1-3 px
   pale rim the threshold leaves welded to the silhouette; net silhouette ~1 px tighter.
4. Crop opaque bbox, pad square centered, LANCZOS down to the rail-native canvas (rule 1).
5. Composite color over (255,255,255,0) for the resize so edge averaging fringes PALE,
   never black; final alpha = resized mask. Save RGBA PNG.
6. VERIFY before review: corners alpha 0; component census 1-3 chunks, 0 chips;
   soft/visible fraction sane. A failing census = do not show it as "clean".

## 5. Filter + scaling lanes in code
- Pools set `Set("texture_filter", 0)` (NEAREST) — hard edges like the painted minis.
- Ring/scaled FX carry a (reference half-extent, Scale=ratio) pair as named constants:
  `Scale = blast radius / REF_R` with REF_R the art's NATIVE half-extent
  (hew blob 130-px ref, spirit 48 = 96-canvas/2). Never pin Y-scale or fudge axes.
- Art lane always keeps a greybox fallback (`artOrNull(...)` + flag): the ColorRect lane
  rides byte-for-byte when the rail PNG is absent.

## 6. Approval + staging law (unchanged discipline)
- New art is GENERATED AS CANDIDATES for review first; the user picks/approves BEFORE
  any wiring or commit. B/C/D scratch stays off-rail until picked.
- Rail pair = `<name>.png` + `<name>.png.import` sidecar, committed together, tracked.
- A fresh PNG must be reimported with `--headless --import` rc=0 in BOTH the project
  tree and every seat mirror (a mirror without the entry throws
  System.IO.FileNotFoundException on load); PNG bytes byte-identical across lanes so
  both mint one uid.
- `.godot/imported/*.ctex` cache stays UNtracked.

## 7. Z-order + lane bookkeeping (seat census)
- Body z 5; muzzle 4; flash 5; band 3; chips 6-8; kill-blast blob slot sits default 0
  (a candidate explanation for invisible-blast bugs — bump above body z when art never
  paints, only after a probe verdict, never by guess).
- Pools are fixed-capacity; per-slot state lives in parallel arrays; burst flags must be
  reset on EVERY spawn path, not just the first.
