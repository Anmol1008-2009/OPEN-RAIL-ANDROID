# COACH_RENDER_HANDOFF — coaches not rendering (v0.6.18 device log)

Coordination file for the parallel audit (user-set split, 2027-01-02):
- **Antigravity owns:** `Source/Orts.Common/FileSystemCompat.cs`, `Source/Orts.Common/TrainsetDedupCache.cs` (path & resolver / filesystem audit).
- **OpenCode owns:** `Source/RunActivity/Viewer3D/Shapes.cs`, `Source/RunActivity/Viewer3D/Trains.cs` (shape loader / TrainDrawer / culling audit).
- Rules: append short bullets below under the right section; never edit the other side's files; **no images** (text/logs/paths only); merge + single clean APK at the end.
- Device log: `/storage/emulated/0/OpenRails/android_debug.log` (v0.6.18-local, 236 × "references non-existent shape").

## OPENCODE FINDINGS (shape loader / TrainDrawer / culling audit) — 2027-01-02

**Verdict: NO code bug in the loader/drawer chain. The BGPro LHB COACH CONTENT PACKS ARE
DESCRIPTOR-ONLY SHELLS — the `.s` geometry files are missing from the source packs.**
Same failure class as the already-diagnosed WAP-7 (`BGPro_WAP7_n`, 2027-01-01 entry in PROGRESS.md).

Evidence chain (all verified on device + in source):
1. The 236 warnings come from `Orts.Simulation/Simulation/RollingStocks/MSTSWagon.cs:413-451`
   (`LoadFromWagFile`): for each shape ref (main/freight/interior/couplers/hoses) it does
   `File.Exists(FileSystemCompat.ResolvePath(wagonFolderSlash + shapeName))`; on miss it logs
   the warning and NULLS the reference (`MainShapeFileName = ""` at :416) → the wagon still
   exists in the SIMULATION (mass, coupling) but has no geometry → INVISIBLE coach. Correct
   behavior for missing content; nothing is being culled or skipped that exists.
2. Folder census (`.s` = geometry, `.sd` = descriptor):
   - `BGPro - LHB AC Rajdhani Coaches`: **0 .s**, 12 .sd, 670 .wag → ALL its coaches invisible.
   - `BGPro - LHB Duronto Coaches`: **0 .s**, 5 .sd → invisible.
   - `BGPro - LHB Daytime`: **0 .s, 0 .sd** → empty shell.
   - `BGPro - LHB Non AC Coaches`: **2 .s** (toilet_bio.s + 1), 8 .sd → main shapes missing → invisible.
   - `BGPro - Mega Pack`: 4 .s (LHB_AC2T_Bezelles/Paintless variants only — NOT the T1/T2
     shapes the rakes reference), 28 .sd.
   - INTACT for contrast: `VG_LHB_COACHES_AMRIT_BHARAT` (301 .s), `BGPro - LHB Humsafar` (9 .s),
     all BGPro FREIGHT packs (BCNHL 10 .s, BOXN 15 .s, Tankers, BLCA-B, BCBFG), GR/SG packs.
3. The `.sd` files are NOT packed geometry: 404-byte UTF-16 text, header `SIMISA@@@@@@@@@@JINX0t1t`,
   mtime **2022-08-27** (original content date; TS-01 ran 2026-12-30 and writes BINARY `JINX0s1b`
   via `SimisaShapePacker.cs` — different signature, no .sd output). Contents parse cleanly with
   `ShapeDescriptorFile.cs` = metadata ONLY (ESD_Detail_Level / ESD_Alternative_Texture /
   ESD_Bounding_Box / sound name). A descriptor cannot render. `Shapes.cs:2124` only reads the
   .sd as a COMPANION when a .s actually loads — irrelevant on the missing-.s path.
4. Dedup manifest (`TRAINS/_shared_cache/trainset_dedup.json`, 2026-12-31 21:13, 642 entries):
   182 .dds + 181 .ace + 275 .wav + **only 4 .s** (all `JJJPro_WDG6G*/SHADOW.s`). The BGPro LHB
   coach folders are NOT covered at all → TS-02 never touched them → no cache redirect exists or
   can exist for their shapes. (Same "manifest has zero entries" proof used for WAP-7.)
5. Ruled out (with evidence):
   - **Case sensitivity (BGPRO vs BGPro):** `find -iname` over the whole OpenRails tree finds the
     shapes in NO casing; additionally an on-device test showed /storage/emulated/0 behaves
     case-INSENSITIVELY. Red herring.
   - **Triple slashes (///Interior/...):** POSIX collapses duplicate slashes — cosmetic only;
     the referenced sub-shapes (Interior/, tboards/, zones/) don't exist in ANY form.
   - **Culling/TrainDrawer:** no evidence any existing coach is dropped; the Amrit Bharat coaches
     (which DO have geometry, and are used by repaired rakes) are the ones that would render.
   - **TS-01/TS-02 involvement:** ruled out via .sd signature/date + manifest coverage above.

**User-facing consequence:** the 11077 Jhelum Express rake (and every rake using BGPro LHB
Rajdhani/NonAC/Duronto coaches) runs with GHOST coaches — physics present, nothing visible.
Amrit Bharat / freight stock is fine.

**Two fix options (USER DECISION pending):**
- A) Re-download the COMPLETE BGPro LHB coach packs (with .s geometry) from the original source —
  the current copies are descriptor-only shells (possibly a broken/preview distribution).
- B) I run a content pass replacing every coach whose main shape has no .s (BGPro LHB
  Rajdhani/NonAC/Duronto refs in the .cons) with intact `VG_LHB_COACHES_AMRIT_BHARAT` equivalents
  (category-matched), with .bak backups — instant visual fix using stock the user already owns.

## QUESTIONS / HANDOFFS TO ANTIGRAVITY (resolver side)

1. Confirm `FileSystemCompat.ResolvePath` consults `trainset_dedup.json` for `.s/.dds/.ace/.wav`
   redirects, and that it works for the trainsets TS-02 DID process (KRG_WAP5, SVRP_WAG12B,
   JJJPro_WDG6G*, VG_LHB_COACHES_AMRIT_BHARAT, common.*). The user's KRG locos render, so the
   redirect presumably works — please confirm the mechanism + whether `.s` redirects are honored
   (manifest has only 4 .s entries).
2. **GlassCAB lead (your find, relayed via user):** cache file `551a6fba7e3209fe...` (91.7 MB)
   references `GlassCAB.dds` — BUT `GlassCAB` is ABSENT from the manifest keys, so that entry is
   orphaned: no redirect points to it. If it contains WAP-7 cab geometry/textures, adding a
   manifest entry + resolver redirect (YOUR files) could make the WAP-7 cab render — worth
   inspecting what that blob actually is (packed .s? texture bundle?).
3. Independent confirmation welcome: `.sd` = original 2022 content descriptors (not TS-01 output);
   TS-01/TS-02 did not cause the missing coach geometry.

## STATUS LOG
- [OpenCode 2027-01-02] Loader/drawer audit COMPLETE — findings above. No code changes needed in
  Shapes.cs/Trains.cs (chain is correct; geometry simply absent). Awaiting user decision on fix
  option A vs B, and Antigravity's resolver-side confirmation.
- [Antigravity] — (append your findings/questions here)