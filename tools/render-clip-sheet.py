"""
Render an animation clip on a character as a contact sheet, to judge a pose by looking at it
(KAR-608; combat stage C, docs/tale/plans/proposed/TALE-FIGHT-STAGE-C.md §2.3 and C6).

Runs inside Blender, headless (Blender 5's own FBX importer, bpy.ops.wm.fbx_import):

    blender -b --factory-startup -P tools/render-clip-sheet.py -- \
        --model models/models/people/polyperfect/man_casual_Rig.fbx \
        --clip  models/models/people/polyperfect/Punch_LeftHand.fbx \
        --out   /tmp/sheet.png --baked-frames 85 [--frames 0-84] [--step 2] [--views front,side] [--tile 220]

Renders with Cycles on the CPU, so it needs no GPU; a sheet of 22 frames in two views takes a
minute or two.

Frame numbers are the GAME's baked frames: the bake samples every clip at 60 frames per second
(engine.joyce.ModelAnimationCollection), so baked frame f is the clip at f/60 s. Blender reads the
FBX at the scene's frame rate after import (24 for the polyperfect files): baked frame f is action
frame f / 60 * 24. Pass --baked-frames, the clip's NFrames from the bake trace (Punch_LeftHand 85,
Punch_RightHand 47): the files carry keys beyond what the game plays (the polyperfect punches are
keyed to frame 201, but the game plays their first 1.42 s), so the keys do not tell the length. Each tile is
labelled with its baked frame.

Needs Blender 5 plus numpy (Blender's FBX importer) and Pillow (the sheet) for Blender's Python:
on Ubuntu `apt install blender python3-numpy python3-pil`. Blender's Python ignores PYTHONPATH; to
use packages installed elsewhere, set KARAWAN_BLENDER_PYPATH to their folder.

How the game itself reads a clip - and so what this approximates - is in
docs/main/docs/architecture/ANIMATION.md.
"""
import math
import os
import sys

extra = os.environ.get("KARAWAN_BLENDER_PYPATH")
if extra:
    sys.path.insert(0, extra)

import bpy
from mathutils import Vector


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    opts = {"--frames": None, "--step": "2", "--views": "front,side", "--tile": "220"}
    i = 0
    while i < len(argv):
        opts[argv[i]] = argv[i + 1]
        i += 2
    for required in ("--model", "--clip", "--out"):
        if required not in opts:
            raise SystemExit(f"render-clip-sheet: {required} is required")
    return opts


def _import(path):
    before = set(bpy.data.objects)
    actions_before = set(bpy.data.actions)
    bpy.ops.wm.fbx_import(filepath=path)
    objects = [o for o in bpy.data.objects if o not in before]
    actions = [a for a in bpy.data.actions if a not in actions_before]
    return objects, actions


def _key_range(action, slot):
    """The first and last key of the slot's channels (Blender 5 layered actions), or the action's range."""
    lo, hi = None, None
    try:
        for layer in action.layers:
            for strip in layer.strips:
                bag = strip.channelbag(slot) if slot is not None else None
                for fc in (bag.fcurves if bag else []):
                    for kp in fc.keyframe_points:
                        t = kp.co[0]
                        lo = t if lo is None else min(lo, t)
                        hi = t if hi is None else max(hi, t)
    except (AttributeError, TypeError):
        pass
    if lo is None:
        return action.frame_range[0], action.frame_range[1]
    return lo, hi


def main():
    o = _args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    model_objects, _ = _import(os.path.abspath(o["--model"]))
    rig = next(x for x in model_objects if x.type == "ARMATURE")
    meshes = [x for x in model_objects if x.type == "MESH"]

    clip_objects, clip_actions = _import(os.path.abspath(o["--clip"]))
    clip_rig = next((x for x in clip_objects if x.type == "ARMATURE"), None)
    if clip_rig is None or clip_rig.animation_data is None or clip_rig.animation_data.action is None:
        raise SystemExit("render-clip-sheet: the clip has no animated skeleton")
    # Blender 5 actions carry slots; the skeleton's animation is the slot the clip's own armature
    # uses (the clip's other objects have slots of their own in the same action).
    action = clip_rig.animation_data.action
    slot = getattr(clip_rig.animation_data, "action_slot", None)
    fps = scene.render.fps / scene.render.fps_base
    # The skeleton's own keys, not the action's frame range: other objects of the clip (its "Main"
    # helper) can carry keys far beyond the skeleton's.
    first, last = _key_range(action, slot)
    # The clip's own skeleton and helpers are not drawn: only the character.
    for x in clip_objects:
        x.hide_render = True
    # Like the bake, each of the character's bones takes the clip bone's absolute (world)
    # transform: the clip's rest pose differs from the character's, so applying its action to the
    # character relative to the character's rest pose distorts it.
    for pb in rig.pose.bones:
        if pb.name in clip_rig.pose.bones:
            c = pb.constraints.new("COPY_TRANSFORMS")
            c.target = clip_rig
            c.subtarget = pb.name

    # The bake takes a clip's length from the FBX's own timing (Assimp: duration / ticks per
    # second, times 60), which Blender's importer does not carry into the scene's frame rate. So
    # the caller passes the baked frame count (the bake's trace says it: "NFrames=..."), and baked
    # frame f maps proportionally onto the action.
    if o.get("--baked-frames"):
        n_baked = int(o["--baked-frames"])
    else:
        n_baked = max(1, int((last - first) / fps * 60.0))

    def action_frame(f):
        return first + f / 60.0 * fps
    if o["--frames"]:
        a, b = (int(v) for v in o["--frames"].split("-"))
    else:
        a, b = 0, n_baked - 1
    step = int(o["--step"])
    frames = list(range(a, min(b, n_baked - 1) + 1, step))
    views = o["--views"].split(",")
    tile = int(o["--tile"])

    # Cycles on the CPU: needs no GPU (Workbench and EEVEE crash headless on a GPU-less EGL, as
    # with nouveau). A few samples are enough for a silhouette.
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 8
    scene.cycles.use_denoising = False
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 3.0
    sun.rotation_euler = (math.radians(50), 0.0, math.radians(30))
    scene.collection.objects.link(sun)
    scene.render.resolution_x = tile
    scene.render.resolution_y = tile
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("w")
    if hasattr(world, "use_nodes"):
        world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.8, 0.8, 0.8, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 2.3
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    # Centre on the character's bounds in the rest pose.
    corners = [m.matrix_world @ Vector(c) for m in meshes for c in m.bound_box]
    centre = sum(corners, Vector()) / len(corners)
    height = max(c.z for c in corners) - min(c.z for c in corners)
    # Polyperfect characters face -Y in Blender after import; "front" looks at their face.
    placements = {
        "front": (Vector((0.0, -6.0, 0.0)), (math.radians(90), 0.0, 0.0)),
        "side": (Vector((6.0, 0.0, 0.0)), (math.radians(90), 0.0, math.radians(90))),
        "back": (Vector((0.0, 6.0, 0.0)), (math.radians(90), 0.0, math.radians(180))),
    }
    cam_data.ortho_scale = max(2.0, height * 1.25)

    out_dir = os.path.splitext(os.path.abspath(o["--out"]))[0] + "_tiles"
    os.makedirs(out_dir, exist_ok=True)
    tiles = []
    for f in frames:
        af = action_frame(f)
        scene.frame_set(int(math.floor(af)), subframe=af - math.floor(af))
        row = []
        for v in views:
            offset, rot = placements[v]
            cam.location = centre + offset
            cam.rotation_euler = rot
            path = os.path.join(out_dir, f"f{f:03d}_{v}.png")
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            row.append(path)
        tiles.append((f, row))

    from PIL import Image, ImageDraw
    per_row = max(1, 8 // len(views))
    cols = per_row * len(views)
    rows = (len(tiles) + per_row - 1) // per_row
    sheet = Image.new("RGB", (cols * tile, rows * tile), (255, 255, 255))
    draw = ImageDraw.Draw(sheet)
    for i, (f, row) in enumerate(tiles):
        r, c = divmod(i, per_row)
        for j, path in enumerate(row):
            x, y = (c * len(views) + j) * tile, r * tile
            sheet.paste(Image.open(path).convert("RGB"), (x, y))
            draw.rectangle([x, y, x + tile - 1, y + tile - 1], outline=(120, 120, 120))
            draw.text((x + 4, y + 4), f"{f} {views[j]}", fill=(200, 0, 0))
    sheet.save(os.path.abspath(o["--out"]))
    print(f"render-clip-sheet: {len(tiles)} frames x {len(views)} views -> {o['--out']} "
          f"(clip {action.name}, keys {first:.0f}-{last:.0f} at {fps:g} fps; {n_baked} baked frames = action 0-{action_frame(n_baked - 1):.1f})")


main()
