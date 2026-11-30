"""
Generator kokpita (interijera) igračevog vozila.

Pokretanje:
    blender -b -P Tools/blender/make_cockpit.py

Rezultat:
    Assets/Resources/PlayerCar/PlayerCar.fbx
    Tools/blender/previews/Cockpit_Driver.png      (pogled vozača)
    Tools/blender/previews/Cockpit_Exterior.png    (3/4 pogled izvana)

Koordinate u Blenderu: prednji dio -Y, gore +Z, desno +X, ishodište na tlu u
sredini vozila. Vozač sjedi lijevo (x = -0.36), oči na (-0.36, 0.0, 1.20).

Izvoz: korijen se zakrene -90° oko X prije izvoza, jer Unity FBX uvozi
Blenderove koordinate bez konverzije (isti razlog zašto su vozila izgledala
"na nosu"). Tako model dolazi ispravno orijentiran bez ikakve dorade u Unityju.

Dijelovi koje Unity koristi po imenu:
    SteeringWheel   - rotira se po kutu skretanja
    SpeedNeedle     - kazaljka brzinomjera (rotira se po brzini)
    BodyOuter       - vanjska laka (boja karoserije)
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_vehicles as mv  # pomoćne funkcije (box, cylinder, materijali, render)

PROJECT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FBX_DIR = os.path.join(PROJECT, "Assets", "Resources", "PlayerCar")
PREVIEW_DIR = os.path.join(PROJECT, "Tools", "blender", "previews")

# Vozač (lijeva strana) - oči.
EYE = Vector((-0.36, 0.05, 1.15))

ctx = bpy.context


def beam(name, p0, p1, w, h, mat, parent=None):
    """Greda između dvije točke (npr. A-stup)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(p0 + p1) * 0.5)
    obj = ctx.active_object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = d.to_track_quat("Z", "Y")
    obj.scale = (w, h, d.length)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    mv.set_material(obj, mat)
    if parent:
        obj.parent = parent
    return obj


def materials():
    return {
        # vanjska laka - u Unityju se zamjenjuje bojom karoserije
        "body": mv.new_material("BodyOuter", (0.16, 0.22, 0.34), metallic=0.5, roughness=0.3),
        "interior": mv.new_material("Interior", (0.055, 0.055, 0.065), roughness=0.85),
        "trim": mv.new_material("InteriorTrim", (0.10, 0.10, 0.11), roughness=0.6),
        "soft": mv.new_material("InteriorSoft", (0.14, 0.14, 0.15), roughness=0.95),
        "glass": mv.new_material("GlassClear", (0.10, 0.13, 0.16), roughness=0.05, metallic=0.0),
        "chrome": mv.new_material("Chrome", (0.70, 0.72, 0.75), metallic=0.9, roughness=0.18),
        "screen": mv.new_material("Screen", (0.02, 0.03, 0.05), roughness=0.15,
                                  emission=(0.10, 0.35, 0.55)),
        "gauge": mv.new_material("GaugeFace", (0.03, 0.03, 0.04), roughness=0.3),
        "needle": mv.new_material("Needle", (0.85, 0.15, 0.10), roughness=0.4,
                                  emission=(0.8, 0.1, 0.05)),
        "light": mv.new_material("LightWarm", (0.9, 0.85, 0.7), roughness=0.2,
                                 emission=(1.0, 0.85, 0.6)),
    }


def build_interior(m):
    root = mv.new_empty("PlayerCar")

    # =====================================================================
    # INTERIJER
    # =====================================================================
    # Pod i tunel.
    mv.box("Floor", (1.66, 2.05, 0.05), (0.0, 0.05, 0.31), m["interior"], root)
    mv.box("Tunnel", (0.30, 1.70, 0.16), (0.02, 0.05, 0.38), m["trim"], root, bevel=0.03)

    # Instrumentna ploča (gornja ploha ~1.03).
    mv.box("Dashboard", (1.70, 0.40, 0.22), (0.0, -0.77, 0.86), m["interior"], root, bevel=0.04)
    mv.box("DashTop", (1.68, 0.42, 0.05), (0.0, -0.77, 0.965), m["soft"], root, bevel=0.02)
    mv.box("DashLip", (1.68, 0.10, 0.06), (0.0, -0.96, 0.94), m["trim"], root)

    # "Binnacle" - zaslon instrumenta iznad volana.
    mv.box("ClusterHood", (0.56, 0.26, 0.07), (-0.36, -0.62, 0.995), m["interior"], root, bevel=0.03)
    mv.box("ClusterFace", (0.50, 0.06, 0.20), (-0.36, -0.575, 0.92), m["gauge"], root)

    # Dva okrugla instrumenta (brzinomjer lijevo, okretaji desno).
    for cx, label in ((-0.50, "SpeedGauge"), (-0.22, "TachGauge")):
        mv.cylinder(label, 0.078, 0.03, (cx, -0.54, 0.92), m["gauge"], root,
                    rot=(math.radians(90.0), 0.0, 0.0), verts=24)
    mv.annulus("SpeedGaugeRim", 0.078, 0.088, 0.026, (-0.50, -0.54, 0.92), m["chrome"], root, verts=24)
    mv.annulus("TachGaugeRim", 0.078, 0.088, 0.026, (-0.22, -0.54, 0.92), m["chrome"], root, verts=24)

    # Kazaljka brzinomjera - zaseban pivot (Unity ga rotira po brzini).
    pivot = mv.new_empty("SpeedNeedle")
    pivot.parent = root
    pivot.location = Vector((-0.50, -0.528, 0.92))
    mv.box("SpeedNeedleMesh", (0.012, 0.008, 0.070), (0.0, 0.0, 0.030), m["needle"], pivot)

    # Srednja konzola + infotainment ekran.
    mv.box("CenterConsole", (0.34, 1.05, 0.34), (0.02, -0.10, 0.55), m["interior"], root, bevel=0.04)
    mv.box("ConsoleTop", (0.32, 1.02, 0.05), (0.02, -0.10, 0.73), m["trim"], root, bevel=0.02)
    mv.box("ScreenBezel", (0.30, 0.06, 0.20), (0.02, -0.60, 0.88), m["trim"], root, bevel=0.02)
    mv.box("Screen", (0.26, 0.02, 0.16), (0.02, -0.566, 0.88), m["screen"], root)
    mv.cylinder("GearLever", 0.018, 0.16, (0.02, -0.02, 0.82), m["chrome"], root, verts=10)
    mv.box("GearKnob", (0.06, 0.06, 0.06), (0.02, -0.02, 0.91), m["trim"], root, bevel=0.02)
    for i, y in enumerate((-0.42, -0.32)):
        mv.box("ConsoleButton", (0.05, 0.05, 0.02), (0.02, y, 0.76), m["trim"], root)

    # Volan (Stup + obruč + glavčina + prečke). Objekt "SteeringWheel" rotira Unity.
    column = mv.cylinder("SteeringColumn", 0.045, 0.26, (-0.36, -0.59, 0.88), m["trim"], root,
                         rot=(math.radians(65.0), 0.0, 0.0), verts=12)
    bpy.ops.mesh.primitive_torus_add(
        major_radius=0.175, minor_radius=0.024, major_segments=28, minor_segments=10,
        location=(0.0, 0.0, 0.0), rotation=(math.radians(90.0), 0.0, 0.0),
    )
    wheel = ctx.active_object
    wheel.name = "SteeringWheel"
    mv.set_material(wheel, m["trim"])
    for poly in wheel.data.polygons:
        poly.use_smooth = True
    wheel.parent = root
    wheel.location = Vector((-0.36, -0.46, 0.90))
    wheel.rotation_euler = (math.radians(65.0), 0.0, 0.0)

    # glavčina i prečke (djeca volana da se vrte s njim)
    hub = mv.cylinder("WheelHub", 0.052, 0.05, (0.0, 0.0, 0.0), m["interior"], wheel,
                      rot=(math.radians(90.0), 0.0, 0.0), verts=16)
    for ang in (0.0, 120.0, 240.0):
        spoke = mv.box("WheelSpoke", (0.150, 0.030, 0.022), (0.0, 0.0, 0.0), m["trim"], wheel)
        spoke.location = Vector((math.cos(math.radians(ang)) * 0.085,
                                 math.sin(math.radians(ang)) * 0.085, 0.0))
        spoke.rotation_euler = (0.0, 0.0, math.radians(ang))

    # Vrata (unutarnje obloge, nasloni za ruke).
    for sign in (-1, 1):
        mv.box("DoorCard", (0.05, 1.85, 0.58), (sign * 0.845, -0.05, 0.68), m["soft"], root)
        mv.box("Armrest", (0.08, 0.72, 0.06), (sign * 0.80, 0.02, 0.97), m["soft"], root, bevel=0.02)
        mv.box("DoorHandleInner", (0.05, 0.14, 0.05), (sign * 0.83, -0.42, 0.99), m["chrome"], root)

    # Sjedala (vozač + suvozač).
    for sign, seat_x in ((-1, -0.36), (1, 0.36)):
        mv.box("SeatBase", (0.50, 0.54, 0.12), (seat_x, 0.28, 0.50), m["soft"], root, bevel=0.04)
        back = mv.box("SeatBack", (0.50, 0.14, 0.66), (seat_x, 0.56, 0.84), m["soft"], root, bevel=0.04)
        back.rotation_euler = (math.radians(-10.0), 0.0, 0.0)
        mv.box("Headrest", (0.26, 0.12, 0.16), (seat_x, 0.60, 1.24), m["soft"], root, bevel=0.03)

    # Stražnja klupa i pregrada.
    mv.box("RearBench", (1.46, 0.48, 0.12), (0.0, 1.05, 0.52), m["soft"], root, bevel=0.04)
    mv.box("RearBenchBack", (1.46, 0.14, 0.52), (0.0, 1.28, 0.80), m["soft"], root, bevel=0.04)

    # Krovna obloga, suncobrani, unutarnji retrovizor.
    mv.box("RoofLiner", (1.24, 1.00, 0.03), (0.0, 0.32, 1.42), m["soft"], root)
    for sign in (-1, 1):
        mv.box("SunVisor", (0.42, 0.20, 0.03), (sign * 0.30, -0.10, 1.40), m["soft"], root)
    mv.cylinder("MirrorStem", 0.012, 0.10, (0.0, -0.24, 1.42), m["trim"], root, verts=8)
    mv.box("RearViewMirror", (0.26, 0.05, 0.075), (0.0, -0.26, 1.35), m["trim"], root, bevel=0.02)
    mv.box("MirrorGlass", (0.23, 0.01, 0.055), (0.0, -0.235, 1.35), m["chrome"], root)

    # Pedale.
    for x, y in ((-0.50, -0.98), (-0.38, -1.00), (-0.26, -0.98)):
        mv.box("Pedal", (0.10, 0.05, 0.16), (x, y, 0.42), m["trim"], root, rot=(math.radians(-20.0), 0, 0))

    # Osvjetljenje kabine (plafonjera).
    mv.box("DomeLight", (0.16, 0.10, 0.02), (0.0, 0.10, 1.40), m["light"], root)

    return root


# ----------------------------------------------------------------------------
# Render + izvoz
# ----------------------------------------------------------------------------


def render_driver_view(name):
    cam = ctx.active_object if ctx.active_object and ctx.active_object.type == "CAMERA" else None
    if cam is None:
        bpy.ops.object.camera_add(location=(0, 0, 0))
        cam = ctx.active_object
    ctx.scene.camera = cam
    cam.data.lens = 28                      # približno Unity kokpit kameri (45° vertikalno)
    cam.location = (EYE.x, EYE.y, EYE.z)
    target = Vector((-0.30, -6.0, EYE.z - 0.55))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()

    os.makedirs(PREVIEW_DIR, exist_ok=True)
    ctx.scene.render.resolution_x = 1280
    ctx.scene.render.resolution_y = 720
    ctx.scene.render.filepath = os.path.join(PREVIEW_DIR, f"{name}.png")
    bpy.ops.render.render(write_still=True)


def render_exterior(name):
    cam = ctx.scene.camera
    cam.data.lens = 50
    cam.location = (4.6, -6.2, 3.0)
    target = Vector((0.0, 0.0, 0.9))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    ctx.scene.render.resolution_x = 1000
    ctx.scene.render.resolution_y = 620
    ctx.scene.render.filepath = os.path.join(PREVIEW_DIR, f"{name}.png")
    bpy.ops.render.render(write_still=True)


def main():
    mv.clear_scene()
    m = materials()
    root = build_interior(m)
    ctx.view_layer.update()

    # Preview scene (svjetla, pod, kamera).
    cam, ground = mv.setup_preview_scene()
    render_driver_view("Cockpit_Driver")

    # Korijen zakreni -90° oko X: Blenderove osi -> Unity osi (prednji dio +Z, gore +Y).
    root.rotation_mode = "XYZ"
    root.rotation_euler = (math.radians(-90.0), 0.0, 0.0)

    os.makedirs(FBX_DIR, exist_ok=True)
    path = os.path.join(FBX_DIR, "Interior.fbx")
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)
    ctx.view_layer.objects.active = root

    props = {p.identifier for p in bpy.ops.export_scene.fbx.get_rna_type().properties}
    kwargs = {
        "filepath": path,
        "use_selection": True,
        "apply_scale_options": "FBX_SCALE_NONE",
        "axis_forward": "-Z",
        "axis_up": "Y",
        "export_apply": True,
        "bake_anim": False,
        "object_types": {"MESH", "EMPTY"},
    }
    kwargs = {k: v for k, v in kwargs.items() if k in props}
    bpy.ops.export_scene.fbx(**kwargs)

    tris = 0
    for obj in root.children_recursive:
        if obj.type == "MESH":
            obj.data.calc_loop_triangles()
            tris += len(obj.data.loop_triangles)
    print(f"[OK] interijer: {tris} trokuta -> {os.path.relpath(path, PROJECT)}")


if __name__ == "__main__":
    main()
