### KAR-502: bakes are byte-stable, and compare-bakes compares them by content (2026-12-08)

**Cause, measured:** two bakes of identical content differed in their bytes because of how
they were cut into LZ4 blocks, not because of what they held:
- MessagePack's `Lz4BlockArray` compresses each segment of its output buffer as its own block.
  A segment is as long as the array the buffer pool hands out.
- The default `SequencePool` is process-wide, and its `ArrayPool` holds at most 100 arrays per
  size. Chushi bakes one model per task. Concurrent animation bakes (~3.8 MB, ~120 segments of
  32 KiB each) drained the 32 KiB bucket and continued with 64 KiB arrays.
- Found on this machine: one bake with 32 KiB blocks, another with 64 KiB, identical decoded
  payloads. Re-compressing one payload in a single process was stable, which ruled out LZ4
  itself.

**Fix:**
- `builtin.baking.BakeSerialization.ForOneWrite()` gives every bake write a fresh private pool,
  big enough for the largest bake. `ModelWriter` and `ModelAnimationCollectionWriter` use it.
- The file format is unchanged; readers are untouched.
- `BakeVersions` Model and Animation 1 → 2, so every machine re-bakes once into the stable
  layout (about 7 s).

**Compare by content:** `Chushi compare-bakes <a> <b>` takes two files or two `generated/`
directories (`builtin.baking.BakeComparer`).
- It decodes both payloads and reports the first difference per file as a path, e.g.
  `$[0].Death_FallForwards[0]: 4 vs 5`.
- Numbers count as equal within 1e-5.
- Exit code 0 means the same content, 1 means differences.
- Documented in `docs/main/docs/build/PIPELINE.md`.
- The open KAR-500 question (does a Windows bake differ from a Linux one in content) can now
  be answered by running it on both machines' `generated/`.

**Verified:**
- `BakeBytesStableTests`: a bake written alone and six written concurrently must give the
  same bytes. Without the fix it fails (2,068,204 vs 2,069,875 bytes).
- `BakeComparerTests` (+4).
- Two consecutive real Chushi bakes: 27 of 27 declared files byte-identical.
- `compare-bakes` between the pre-fix bake and the new one: same content in all 40 files,
  about 9 s.
- Real-file negative checks: two different animation files are named by a clip's frame index,
  two different models by their source rig.
- The first real-file run found that a model's node tree nests deeper than `JsonDocument`'s
  default 64 levels. The depth limit is now raised.
