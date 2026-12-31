import bpy
import addon_utils
import json
import os
import sys

BLEND_PATH = "SourceAssets/HazmatNBC/HAZMAT_SUIT_NBC.blend"
OUT_DIR = "Assets/Resources/Models/Player"
LOD0_TARGET_TRIS = 32000
LOD1_TARGET_TRIS = 10000

os.makedirs(OUT_DIR, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=os.path.abspath(BLEND_PATH))

# Explicitly enable FBX exporter addon (Ubuntu headless Blender leaves it unloaded by default!)
fbx_ok = False
try:
    addon_utils.enable("io_scene_fbx", default_set=True, persistent=True)
    props = list(bpy.ops.export_scene.fbx.get_rna_type().properties.keys())
    print(f"io_scene_fbx enabled | props ({len(props)}): {props[:20]}")
    fbx_ok = "use_selection" in props
except Exception as exc:
    print(f"io_scene_fbx enable note: {exc}")

scene = bpy.context.scene
print("=== BLEND SCENE SUMMARY ===")
armatures = [obj for obj in bpy.data.objects if obj.type == "ARMATURE"]
print(f"Armatures ({len(armatures)}):", [a.name for a in armatures])
bone_names = []
for a in armatures:
    bnames = [b.name for b in a.data.bones]
    bone_names.extend(bnames)
    print(f"  Armature '{a.name}': {len(bnames)} bones | sample={bnames[:40]}")

actions = [act.name for act in bpy.data.actions]
print(f"Actions ({len(actions)}):", actions)

mesh_objs = []
for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    low = obj.name.lower()
    if low.startswith(("wgt", "cs_", "bone", "ctrl", "rig_", "icosphere")):
        continue
    has_arm = any(m.type == "ARMATURE" for m in obj.modifiers) or (obj.parent in armatures)
    poly_count = len(obj.data.polygons)
    print(f"  Mesh '{obj.name}': polys={poly_count} hasArm={has_arm} mats={[m.name if m else 'None' for m in obj.data.materials]}")
    if has_arm or poly_count >= 50:
        if any(k in low for k in ("hazmat", "mask", "suit", "glass", "body", "helmet", "visor", "tank")) or has_arm:
            mesh_objs.append(obj)

if not mesh_objs:
    mesh_objs = [obj for obj in bpy.data.objects if obj.type == "MESH" and len(obj.data.polygons) >= 50]

def count_tris(objs):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total = 0
    for obj in objs:
        eval_obj = obj.evaluated_get(depsgraph)
        me = eval_obj.to_mesh()
        me.calc_loop_triangles()
        total += len(me.loop_triangles)
        eval_obj.to_mesh_clear()
    return total

raw_tris = count_tris(mesh_objs)
print(f"Selected meshes ({len(mesh_objs)}):", [o.name for o in mesh_objs], f"| rawTris={raw_tris}")

def duplicate_and_decimate_and_export(tag, target_tris, out_fbx):
    bpy.ops.object.select_all(action="DESELECT")
    created_copies = []
    ratio = min(1.0, max(0.02, target_tris / max(1, raw_tris)))
    print(f"\n=== BUILDING {tag}: targetTris={target_tris} ratio={ratio:.4f} ===")

    for src in mesh_objs:
        dup = src.copy()
        dup.data = src.data.copy()
        dup.name = f"{src.name}_{tag}"
        scene.collection.objects.link(dup)
        created_copies.append(dup)

        # Apply object scale? Skip when parented to armature with active deform to keep weights exact.
        bpy.ops.object.select_all(action="DESELECT")
        dup.select_set(True)
        bpy.context.view_layer.objects.active = dup

        # Remove shape keys if present so DECIMATE modifier_apply succeeds cleanly
        if dup.data.shape_keys is not None:
            print(f"  Warning: clearing shape keys on {dup.name} to apply LOD decimate")
            dup.shape_key_clear()

        # Keep ARMATURE modifier intact; apply DECIMATE strictly ABOVE ARMATURE to preserve 100% skin weights!
        if ratio < 0.995:
            mod = dup.modifiers.new(name=f"LOD_{tag}", type="DECIMATE")
            mod.decimate_type = "COLLAPSE"
            mod.ratio = ratio
            mod.use_collapse_triangulate = True
            # Move to index 0 (before Armature)
            try:
                bpy.ops.object.modifier_move_to_index(modifier=mod.name, index=0)
            except Exception as exc:
                print(f"  modifier_move_to_index note: {exc}")
            bpy.ops.object.modifier_apply(modifier=mod.name)

    final_tris = count_tris(created_copies)
    print(f"  {tag} finalTris={final_tris}")

    # Export selected copies + armatures (ensure nothing is viewport-hidden!)
    bpy.ops.object.select_all(action="DESELECT")
    for a in armatures:
        a.hide_viewport = False
        a.hide_set(False)
        a.select_set(True)
    for c in created_copies:
        c.hide_viewport = False
        c.hide_set(False)
        c.select_set(True)
    bpy.context.view_layer.objects.active = armatures[0] if armatures else created_copies[0]

    has_actions = len(bpy.data.actions) > 0
    if not fbx_ok:
        avail = [m.__name__ for m in addon_utils.modules() if "fbx" in m.__name__.lower() or "gltf" in m.__name__.lower()]
        raise RuntimeError(f"io_scene_fbx missing 'use_selection' (available exporters: {avail})")

    valid_props = set(bpy.ops.export_scene.fbx.get_rna_type().properties.keys())
    raw_kwargs = dict(
        filepath=os.path.abspath(out_fbx),
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        use_mesh_modifiers=False,
        apply_unit_scale=True,
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        bake_anim=has_actions,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=has_actions,
        path_mode="STRIP",
    )
    filtered_kwargs = {k: v for k, v in raw_kwargs.items() if k in valid_props}
    dropped = [k for k in raw_kwargs if k not in valid_props]
    if dropped:
        print(f"  Note: dropped unsupported FBX kwargs for this Blender version: {dropped}")
    bpy.ops.export_scene.fbx(**filtered_kwargs)
    print(f"  Exported {out_fbx} ({os.path.getsize(out_fbx) / 1048576:.2f} MB)")

    # Remove temporary duplicates so next LOD derives cleanly from pristine source
    for c in created_copies:
        data_ref = c.data
        bpy.data.objects.remove(c, do_unlink=True)
        if data_ref and data_ref.users == 0:
            bpy.data.meshes.remove(data_ref)

    return final_tris

lod0_path = os.path.join(OUT_DIR, "Hazmat_NBC_LOD0.fbx")
lod1_path = os.path.join(OUT_DIR, "Hazmat_NBC_LOD1.fbx")
lod0_tris = duplicate_and_decimate_and_export("LOD0", LOD0_TARGET_TRIS, lod0_path)
lod1_tris = duplicate_and_decimate_and_export("LOD1", LOD1_TARGET_TRIS, lod1_path)

mat_names = sorted({m.name for o in mesh_objs for m in o.data.materials if m})
report = {
    "armatures": [a.name for a in armatures],
    "boneCount": len(bone_names),
    "bonesSample": bone_names[:60],
    "actions": actions,
    "materials": mat_names,
    "rawTris": raw_tris,
    "lod0Tris": lod0_tris,
    "lod1Tris": lod1_tris,
}
with open(os.path.join(OUT_DIR, "hazmat_report.json"), "w") as rf:
    json.dump(report, rf, indent=2)
print("\n=== REPORT SAVED ===")
print(json.dumps(report, indent=2))
