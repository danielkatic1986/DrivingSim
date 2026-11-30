"""
Karoserija igračevog vozila - limuzina s PRAVIM otvorima za prozore.

Za razliku od prometnih vozila (koja se gledaju samo izvana, pa je karoserija
zatvorena školjka sa staklima preko lima), ovdje su prozori stvarni otvori pa se
iz kabine vidi van. Stakla su zasebni objekti (Windshield, RearGlass, SideGlass*)
koje Unity može sakriti u pogledu iz kabine.

Pokretanje:
    blender -b -P Tools/blender/make_player_car.py
"""
import math
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_vehicles as mv

PROJECT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(PROJECT, "Assets", "Resources", "PlayerCar")
PREVIEW = os.path.join(PROJECT, "Tools", "blender", "previews")


def main():
    mv.clear_scene()
    mats = mv.build_materials()

    spec = dict(
        name="PlayerCarExterior", L=4.70, W=1.82, H=1.45, wheel_r=0.32, wheel_w=0.23,
        axle_y=[1.38, -1.38], half_track=0.82,
        profile=dict(sill=0.44, rear_top=0.88, deck=1.04, deck_front=1.06, roof_rear=1.37,
                     roof_front=1.44, cowl=1.04, hood=0.98, nose=0.90, nose_bottom=0.76),
        deck_len=0.62, rear_glass_len=0.80, windshield_len=1.15, roof_len=0.72,
        hood_len=0.85, glass_z=1.16,
        side_glass=[(-0.62, 0.30, 1.06, 1.33), (0.42, 1.00, 1.06, 1.33)],
        door_y=[-0.12],
        open_windows=True,
    )

    root = mv.build_car(mats, spec)
    bpy.context.view_layer.update()

    # preview izvana
    cam, _ = mv.setup_preview_scene()
    cam.data.lens = 50
    cam.location = (4.5, -6.0, 2.9)
    from mathutils import Vector
    target = Vector((0.0, 0.0, 0.9))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    os.makedirs(PREVIEW, exist_ok=True)
    bpy.context.scene.render.filepath = os.path.join(PREVIEW, "PlayerCar_Exterior.png")
    bpy.ops.render.render(write_still=True)

    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, "Exterior.fbx")
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root

    props = {p.identifier for p in bpy.ops.export_scene.fbx.get_rna_type().properties}
    kwargs = {
        "filepath": path, "use_selection": True,
        "apply_scale_options": "FBX_SCALE_NONE",
        "axis_forward": "-Z", "axis_up": "Y",
        "export_apply": True, "bake_anim": False,
        "object_types": {"MESH", "EMPTY"},
    }
    kwargs = {k: v for k, v in kwargs.items() if k in props}
    bpy.ops.export_scene.fbx(**kwargs)

    tris = 0
    for obj in root.children_recursive:
        if obj.type == "MESH":
            obj.data.calc_loop_triangles()
            tris += len(obj.data.loop_triangles)
    print(f"[OK] karoserija igrača (otvoreni prozori): {tris} trokuta -> {os.path.relpath(path, PROJECT)}")


if __name__ == "__main__":
    main()
