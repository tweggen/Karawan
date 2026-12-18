# Character animation: how an FBX clip becomes baked bone poses

> **What this is:** how the FBX importer (`JoyceFbx`) and the bake (`engine.joyce.ModelAnimationCollection`)
> read an animation clip. It covers what is taken from the file, what is changed on the way, and
> what reaches the shader.
> **Written:** 2026-12-18 (KAR-608), from the code at `origin/master` `ab550adb` and a probe of the
> shipped polyperfect clips. The numbers in §3 are measured, not assumed.
> **Not covered:** how a character picks a clip at runtime (`AnimationState`, `AnimationSystem`;
> see the combat stage C plan §2.1).

The importer runs only at build time: Chushi bakes every declared model into a `mo-{hash}` file.
The game never sees an FBX (`docs/main/docs/build/PIPELINE.md`, "Models are baked"). Everything below
happens inside that bake, and its result is frozen into the baked file.

## 1. Where the code is

| Step | Code |
|---|---|
| Import the model and each clip file | `JoyceFbx/fbx/FbxModel.cs` `Load` |
| Read a clip's channels and keys | `FbxModel._loadAnimations` |
| Axis and handedness conversion | `JoyceFbx/fbx/AxisInterpreter.cs` |
| Interpolate a channel at a frame | `JoyceCode/engine/joyce/ModelAnimChannel.cs` |
| Bake every frame of every clip | `ModelAnimationCollection.BakeAnimations` and `_bakeRecursiveNew` |

## 2. Import

- **The model file** (e.g. `man_casual_Rig.fbx`) is imported through Assimp with `Triangulate` and
  these properties:
  - `AI_CONFIG_IMPORT_FBX_PRESERVE_PIVOTS = 0`. The code notes this "does not work": Assimp 6
    still splits pivots, see below.
  - `AI_CONFIG_IMPORT_REMOVE_EMPTY_BONES = 0`.
  - `AI_CONFIG_IMPORT_FBX_IGNORE_UP_DIRECTION = 1`.
- **Axes:** `AxisInterpreter` builds a basis from the file's metadata: `UpAxis`, `FrontAxis`,
  `CoordAxis` and their signs. It converts positions, scales and rotations into Joyce's Y-up
  system.
  - A rotation's vector part goes through the same basis, negated if the file's system is
    left-handed.
  - Clips are converted with the animation interpreter (`_baxi`). It is the model's interpreter
    unless the load passes a separate one.
- **Scale:** the root node gets `UnitScaleFactor / 100 × Scale` (`_applyScalingToRootNode`). The
  polyperfect files are in centimetres: `FirstInstanceDescTransformWithInstance` is a uniform
  0.01, and the baked poses come out in metres.
  - Quirk: the clip files are scaled with the **model's** `UnitScaleFactor`, not their own (the
    method reads the field `_metadata`, not its parameter). Harmless while all files share units.
- **Bind matrices:** each bone's `Model2Bone` is Assimp's offset matrix, transposed and
  axis-converted; `Bone2Model` is its inverse. Under Assimp 6 the offset is first multiplied by the
  inverse of the extra node chain Assimp 6 folds in, so it equals Assimp 5.4.1's (commit
  `f81ea69`).
- **Clip files** (the `AnimationUrls`, e.g. `Punch_LeftHand.fbx`) are imported one by one with the
  same properties. For each one:
  - its node tree is read without meshes, its pivots merged and its root scaled;
  - its animation is named after the file, without folder or extension: `Punch_LeftHand`.
- **The model file's own animations** are read only when there are no `AnimationUrls`.
- **A matching baked animation collection** already on disk is adopted instead of re-importing
  the clips (`TryLoadModelAnimationCollection`).

## 3. A clip's channels and keys (`_loadAnimations`)

### Channels

- **A channel is matched to the model by name.** It must name a bone of the **model's** skeleton
  and a node of the **model's** node tree. Anything else is dropped (traced as `SKIP`).
- **Assimp 6 pivot channels are put back together:**
  - Assimp 6 splits a bone's channel into `<bone>_$AssimpFbx$_Translation`, `_Rotation` and
    `_Scaling`. The suffix is stripped and the three are merged into one channel.
  - A `_Rotation` channel's keys are pre-multiplied by the bone's static `_$AssimpFbx$_PreRotation`
    node rotation. Without it they carry only the animated part.
  - Pivot nodes left in a node tree are folded into the first real node below them
    (`_mergeAssimpPivotsRecursively`).
- **Key values** are converted with the animation axis interpreter: positions, scales, and
  rotations as in §2.

### Timing

- **The clip's length** is Assimp's `MDuration / MTicksPerSecond`.
- **The baked frame count** is `NFrames = floor(Duration × 60)`: the bake samples every clip at
  60 frames per second.
- **A key's time** is its tick divided by the ticks per second, wrapped into `[0, Duration)`. Keys
  are then sorted and keys with exactly equal times de-duplicated (`NormalizeTimes`). Two
  consequences:
  - **The last key** (tick = `NTicks`) wraps to time 0. The first baked frame shows the clip's end
    pose, which is the loop seam. The polyperfect clips start their keys at tick 1, so nothing is
    lost.
  - **A key outside `[0, NTicks]` lands inside the clip.** The polyperfect punches carry an extra
    key at tick −2, which wraps to tick `NTicks − 2`, next to a real key there.
    - The two times differ only by float rounding, so both survive.
    - The extra key's values are close to the loop pose (dot ≥ 0.98 with the last key on the
      bones probed), so the effect is not visible (the left punch's wrists stay smooth over frames
      78-82).
    - Not fixed; worth knowing for a clip whose extra key is a T-pose.

**Measured on the shipped clips:**

| Clip | Ticks/s | NTicks | Duration | NFrames | Keys |
|---|---|---|---|---|---|
| `Idle_Generic` | 24 | 117 | 4.875 s | 292 | 1..117 |
| `Punch_LeftHand` | 24 | 34 | 1.4167 s | 85 | −2, 1..34 |
| `Punch_RightHand` | 24 | 19 | 0.7917 s | 47 | −2, 1..19 |

**Other tools see more keys.** Blender 5 shows the punches keyed to frame 201 at 24 fps. The game
plays only the first `NTicks` (the take's length as Assimp reports it). Map a game frame f to tick
`f / 60 × 24`, never proportionally over another tool's key range.

### Rest-frame removal

- **What it removes:** some exporters add a rest pose (T-pose) key at the loop point. `_loadAnimations`
  removes it from every channel, but only if the clip has one.
- **How the vote works:**
  - Each rotation channel with **more than one** key at a time that wraps to 0 votes for the one
    whose rotation is closest to the model's rest rotation (largest dot product).
  - The tick with the most votes is then removed from all channels' positions, rotations and
    scalings.
- **The polyperfect clips have no such key:** only one key per channel wraps to 0, so nothing is
  removed.

### Interpolation (`ModelAnimChannel`)

- **The time:** frame f is time `t = (f / 60) mod Duration`.
- **Between keys:** positions and scalings are interpolated linearly and rotations with slerp
  (shortest arc). The neighbours are found by binary search, wrapping from the last key to the
  first: every clip loops.
- **At exactly `t = 0`** the first key is returned.

## 4. The bake (`_bakeRecursiveNew`, mode `Relative`)

- **It walks the model's node tree, not the clip's.** For each frame the bake recurses through the
  **model's** node tree from the root, so every bone of the model is visited even when the clip
  does not animate it (face bones, say). The clip's own node tree (`ModelAnimation.RestPose`) is
  not used.
- **Each node's local transform:**
  - A node with a channel takes the channel's interpolated **local** transform, Scale × Rotation ×
    Translation. It **replaces** the node's own local transform, combined with the parent's global
    as usual.
  - A node without a channel keeps the **model's** rest local transform.
  - Consequence: only the clip's local keys matter, never its rest pose. When the model's and the
    clip's skeletons differ in rest pose, the clip still plays as authored, because its keys carry
    full local transforms.
- **What is stored per bone and frame:**
  `FirstInstanceDescTransformWithInstance · (InverseFirstInstanceDescTransformWoInstance · Model2Bone) · global · InverseFirstInstanceDescTransformWithInstance`,
  at `AllBakedMatrices[(FirstFrame + f) · NBones + boneIndex]`.
  - Clips are laid out **alphabetically** (`MapAnimations` is a `SortedDictionary`), so
    `FirstFrame` is a running sum in that order.
  - `AnimationBatch.FrameNos` carries `FirstFrame + f`, the global frame (CLAUDE.md rule).
- **In the shader:** the vertex shader computes `m4BoneMatrix * v4Vertex` on the mesh's own
  vertex coordinates (`models/shaders/LIghtingVS.vert`). The bake's comment says the product is written in M·V
  order on purpose, and that SSBO and uniform uploads differ in transposition. Which C# expression
  reproduces the shader was not verified; see §5.

### CPU frames (`CPUNodes`)

- **What they are:** for the bones named in the model's `CPUNodes` property (the player:
  `MiddleFinger2_R;MiddleFinger2_L`), the bake also stores a rotation and translation per frame in
  `ModelAnimation.CpuFrames[name]`. This is how the punch collider follows the hand.
- **Units:** metres in the model's space, Y up.
  - Measured in `Punch_LeftHand`: the frame named after `Head_M` stands at about 1.5 m, and the
    frames named after the wrists at about 1.1 m (each is its parent's joint, see next point).
- **They are the parent's transform:** the code decomposes the transform passed into the node,
  which is its **parent's** global transform, not the node's own (`m4BoneSpaceToRestPose` rather
  than `m4MyBoneSpaceToRestPose`). The collider named after `MiddleFinger2_R` therefore sits at
  `MiddleFinger1_R`'s joint, which is harmless for a fist. Name the child bone to get a joint's
  own place.

## 5. Measuring or judging a pose

- **To read a joint's place,** use `CpuFrames` through a test's model load
  (`AssimpFixture.LoadThroughAssimp` with a `CPUNodes` property), with the parent caveat above.
  - Transforming `Bone2Model.Translation` by `AllBakedMatrices` does **not** give plausible joint
    places; it was tried in KAR-602 and KAR-608. It was not investigated further.
- **To judge a pose by eye,** render the clip with `tools/render-clip-sheet.py` (Blender headless,
  CPU rendering).
  - It approximates the bake: each character bone copies the clip bone's world transform, which
    matches the bake while both skeletons share their hierarchy and every bone is keyed.
  - It maps game frames to ticks as in §3.

## 6. When you change any of this

- The importer and the bake run inside Chushi. Publish Chushi (`bash Chushi/build.sh`) before
  building `nogame`, or the old baker bakes silently (CLAUDE.md).
- A change to how a clip is read changes every baked model. The bake identity follows the baker's
  hash (KAR-501), so models re-bake on their own.
- `BakedModelEquivalenceTests` and `BakedAnimationLayoutTests` pin the baked models against a
  fresh FBX load and the frame layout.
