"""
Generator low-poly vozila za DrivingSim (promet).

Pokretanje (headless):
    blender -b -P Tools/blender/make_vehicles.py

Rezultat:
    Assets/Models/Traffic/<Tip>.fbx     - modeli za Unity
    Tools/blender/previews/<Tip>.png    - renderi za pregled

Konvencija osi (Blender -> Unity FBX izvoz s axis_forward='-Z', axis_up='Y'):
    Blender -Y  ->  Unity +Z   (prednji dio vozila)
    Blender +X  ->  Unity +X   (desna strana)
    Blender +Z  ->  Unity +Y   (gore)
    ishodište   ->  na tlu, sredina vozila

Materijali su namjerno jednostavni (bez tekstura) - boja karoserije se u Unityju
zamjenjuje zajedničkim URP materijalom iz palete, po imenu materijala.
"""

import math
import os

import bmesh
import bpy
from mathutils import Vector

PROJECT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FBX_DIR = os.path.join(PROJECT, "Assets", "Resources", "Traffic")
PREVIEW_DIR = os.path.join(PROJECT, "Tools", "blender", "previews")

# ----------------------------------------------------------------------------
# Pomoćne funkcije
# ----------------------------------------------------------------------------


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def new_material(name, color, metallic=0.0, roughness=0.45, emission=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.5
    return mat


def link(obj, parent):
    obj.parent = parent
    return obj


def new_empty(name, parent=None):
    empty = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(empty)
    if parent:
        empty.parent = parent
    return empty


def add_bevel(obj, width=0.04, segments=2, angle=40.0):
    mod = obj.modifiers.new("Bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(angle)
    mod.harden_normals = True
    return mod


def shade_smooth(obj, angle=35.0):
    for poly in obj.data.polygons:
        poly.use_smooth = True
    mod = obj.modifiers.new("Smooth by Angle", "NODES")
    # Ako Geometry Nodes grupa nije dostupna, ostajemo na flat shading.
    try:
        group = bpy.data.node_groups.get("Smooth by Angle")
        if group:
            mod.node_group = group
        else:
            obj.modifiers.remove(mod)
    except Exception:
        obj.modifiers.remove(mod)


def set_material(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)


def box(name, size, loc, mat, parent=None, rot=(0.0, 0.0, 0.0), bevel=0.0):
    """Kocka zadane veličine (size = pune dimenzije) na lokaciji loc."""
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = Vector(size)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    set_material(obj, mat)
    if bevel > 0.0:
        add_bevel(obj, bevel, 2)
    if parent:
        obj.parent = parent
    return obj


def cylinder(name, radius, depth, loc, mat, parent=None, rot=(0.0, 0.0, 0.0), verts=20, bevel=0.0):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=verts, radius=radius, depth=depth, location=loc, rotation=rot
    )
    obj = bpy.context.active_object
    obj.name = name
    set_material(obj, mat)
    for poly in obj.data.polygons:
        poly.use_smooth = True
    if bevel > 0.0:
        add_bevel(obj, bevel, 2)
    if parent:
        obj.parent = parent
    return obj


def beam(name, p0, p1, w, h, mat, parent=None):
    """Greda između dvije točke (npr. A-stup)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(p0 + p1) * 0.5)
    obj = bpy.context.active_object
    obj.name = name
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = d.to_track_quat("Z", "Y")
    obj.scale = (w, h, d.length)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    set_material(obj, mat)
    if parent:
        obj.parent = parent
    return obj


def profile_solid(name, profile, half_width, mat, taper=None, bevel=0.05, parent=None):
    """
    Tijelo od bočnog profila: lista (y, z) točaka zatvorene konture,
    extrudirano po X na ±half_width.

    taper: funkcija z -> faktor (0..1) kojim se sužava širina na toj visini.
    """
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    bm = bmesh.new()
    left = []
    right = []
    for (y, z) in profile:
        factor = taper(z) if taper else 1.0
        hw = half_width * factor
        left.append(bm.verts.new((-hw, y, z)))
        right.append(bm.verts.new((hw, y, z)))
    bm.verts.ensure_lookup_table()

    n = len(profile)
    # bočne plohe (između uzastopnih točaka profila)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((left[i], left[j], right[j], right[i]))
    # čepovi (n-gon) na obje strane
    bm.faces.new(tuple(reversed(left)))
    bm.faces.new(tuple(right))

    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()

    set_material(obj, mat)
    if bevel > 0.0:
        add_bevel(obj, bevel, 2)
    if parent:
        obj.parent = parent
    return obj


def quad_panel(name, corners, mat, parent=None, thickness=0.02):
    """Tanki panel (staklo) iz 4 točke - pravi se kao ploha s debljinom."""
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    bm = bmesh.new()
    verts = [bm.verts.new(Vector(c)) for c in corners]
    bm.faces.new(verts)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()

    # Solidify da panel ima debljinu (vidljiv s obje strane).
    mod = obj.modifiers.new("Solidify", "SOLIDIFY")
    mod.thickness = thickness
    mod.offset = 0.0

    set_material(obj, mat)
    if parent:
        obj.parent = parent
    return obj


# ----------------------------------------------------------------------------
# Dijelovi vozila
# ----------------------------------------------------------------------------


def make_wheel(parent, name, loc, radius, width, mats, side=1):
    """Guma + vanjski naplatak, os kotača po X. Nutarnji naplatak se ne vidi pa se ne gradi."""
    rot = (0.0, math.radians(90.0), 0.0)
    tyre = cylinder(
        name, radius, width, loc, mats["tyre"], parent, rot=rot, verts=18, bevel=radius * 0.16
    )
    if side != 0:
        cylinder(
            name + "_Rim",
            radius * 0.62,
            0.03,
            (loc[0] + side * (width * 0.5 + 0.005), loc[1], loc[2]),
            mats["rim"],
            parent,
            rot=rot,
            verts=12,
        )
    return tyre


def annulus(name, inner_r, outer_r, thickness, loc, mat, parent=None, verts=24,
            a0=-15.0, a1=195.0):
    """
    Luk (dio prstena) u ravnini YZ, os po X - koristi se kao luk kotača.
    Kutovi su u stupnjevima; 90 = vrh. Luk ne pada ispod tla.
    """
    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)

    bm = bmesh.new()
    steps = max(2, verts)
    angles = [math.radians(a0 + (a1 - a0) * i / steps) for i in range(steps + 1)]

    outer = []
    inner = []
    for x in (-thickness * 0.5, thickness * 0.5):
        outer.append([bm.verts.new((x, math.cos(a) * outer_r, math.sin(a) * outer_r)) for a in angles])
        inner.append([bm.verts.new((x, math.cos(a) * inner_r, math.sin(a) * inner_r)) for a in angles])

    for i in range(steps):
        j = i + 1
        bm.faces.new((outer[0][i], outer[0][j], outer[1][j], outer[1][i]))   # vanjski plašt
        bm.faces.new((inner[1][i], inner[1][j], inner[0][j], inner[0][i]))   # unutarnji plašt
        bm.faces.new((outer[1][i], outer[1][j], inner[1][j], inner[1][i]))   # prednja ploha
        bm.faces.new((inner[0][i], inner[0][j], outer[0][j], outer[0][i]))   # stražnja ploha

    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    set_material(obj, mat)
    obj.parent = parent
    obj.location = Vector(loc)
    return obj


def make_wheel_arches(parent, mats, half_width, wheel_r, axle_y):
    """Tamni lukovi oko kotača - auto izgleda kao da ima blatobrane."""
    for y in axle_y:
        for sign in (-1, 1):
            annulus(
                "Arch",
                wheel_r * 1.02,
                wheel_r * 1.32,
                0.02,
                (sign * (half_width + 0.004), y, wheel_r),
                mats["trim"],
                parent,
                verts=14,
            )


def make_wheels(parent, mats, radius, width, axle_y, half_track):
    for i, y in enumerate(axle_y):
        for side, sign in enumerate((-1, 1)):
            make_wheel(
                parent,
                f"Wheel_{i}_{'L' if side == 0 else 'D'}",
                (sign * half_track, y, radius),
                radius,
                width,
                mats,
                side=sign,
            )


def make_lights(parent, mats, width, front_y, rear_y, z, size=0.22):
    for sign in (-1, 1):
        x = sign * width * 0.5 * 0.68
        box("LightFront", (size, 0.06, 0.12), (x, front_y, z), mats["head"], parent)
        box("LightRear", (size, 0.06, 0.12), (x, rear_y, z), mats["tail"], parent)


def make_mirrors(parent, mats, half_width, y, z):
    for sign in (-1, 1):
        # držač
        box("MirrorArm", (0.10, 0.05, 0.04), (sign * (half_width + 0.04), y, z), mats["trim"], parent)
        # kućište retrovizora
        box("Mirror", (0.10, 0.09, 0.11), (sign * (half_width + 0.11), y, z), mats["trim"], parent, bevel=0.02)


# ----------------------------------------------------------------------------
# Tipovi vozila
# ----------------------------------------------------------------------------


def build_car(mats, spec):
    """
    Osobno vozilo iz bočnog profila (hečbek / limuzina / SUV).
    """
    root = new_empty(spec["name"])
    L, W = spec["L"], spec["W"]
    hw = W * 0.5
    rear_y, front_y = L * 0.5, -L * 0.5

    r = spec["profile"]
    open_windows = spec.get("open_windows", False)
    belt = spec["glass_z"] - 0.10

    if open_windows:
        # Karoserija se zaustavlja na pojasu prozora - otvori su stvarni, pa se iz
        # kabine vidi van. Krov i stupovi se dodaju zasebno ispod.
        profile = [
            (rear_y, r["sill"]),
            (rear_y, r["rear_top"]),
            (rear_y - 0.18, r["deck"]),
            (rear_y - spec["deck_len"], min(r["deck_front"], belt)),
            (front_y + spec["windshield_len"], min(r["cowl"], belt)),
            (front_y + spec["hood_len"], r["hood"]),
            (front_y + 0.06, r["nose"]),
            (front_y, r["nose_bottom"]),
            (front_y, r["sill"]),
        ]
    else:
        profile = [
            (rear_y, r["sill"]),
            (rear_y, r["rear_top"]),
            (rear_y - 0.18, r["deck"]),
            (rear_y - spec["deck_len"], r["deck_front"]),
            (rear_y - spec["deck_len"] - spec["rear_glass_len"], r["roof_rear"]),
            (front_y + spec["windshield_len"] + spec["roof_len"], r["roof_front"]),
            (front_y + spec["windshield_len"], r["cowl"]),
            (front_y + spec["hood_len"], r["hood"]),
            (front_y + 0.06, r["nose"]),
            (front_y, r["nose_bottom"]),
            (front_y, r["sill"]),
        ]

    def taper(z):
        if z <= r["deck"]:
            return 1.0
        t = min(1.0, (z - r["deck"]) / max(0.001, r["roof_front"] - r["deck"]))
        return 1.0 - 0.18 * t

    profile_solid("Body", profile, hw, mats["body"],
                  taper=(taper if not open_windows else None), bevel=0.05, parent=root)

    if open_windows:
        roof_front_y = front_y + spec["windshield_len"] + spec["roof_len"]
        roof_rear_y = rear_y - spec["deck_len"] - spec["rear_glass_len"]
        roof_z = r["roof_front"]
        roof_half = hw * 0.82
        belt_z = belt

        # krovna ploča
        box("Roof", (roof_half * 2.0, abs(roof_rear_y - roof_front_y), 0.07),
            (0.0, (roof_front_y + roof_rear_y) * 0.5, roof_z - 0.035),
            mats["body"], root, bevel=0.03)

        # A i C stupovi + B stup na obje strane
        for sign in (-1, 1):
            beam("APillar", (sign * hw * 0.94, front_y + spec["windshield_len"], belt_z),
                 (sign * roof_half, roof_front_y, roof_z - 0.04), 0.09, 0.09, mats["body"], root)
            beam("CPillar", (sign * hw * 0.96, rear_y - spec["deck_len"], belt_z),
                 (sign * roof_half, roof_rear_y, roof_z - 0.04), 0.11, 0.09, mats["body"], root)
            b_pillar_y = roof_front_y + (roof_rear_y - roof_front_y) * 0.55
            box("BPillar", (0.07, 0.10, roof_z - belt_z - 0.05),
                (sign * hw * 0.90, b_pillar_y, belt_z + (roof_z - belt_z) * 0.5),
                mats["body"], root)

        # gornji rub vrata (pojas) - tanka letva da rub izgleda završeno
        for sign in (-1, 1):
            box("BeltTrim", (0.05, abs(roof_rear_y - roof_front_y) + 0.6, 0.04),
                (sign * hw * 0.965, 0.25, belt_z + 0.02), mats["trim"], root)

    # Donji dio (prag, podvozje) - tamna traka da auto ne izgleda kao da lebdi.
    box(
        "Underbody",
        (W * 0.92, L * 0.82, 0.16),
        (0.0, 0.0, r["sill"] - 0.02),
        mats["trim"],
        root,
        bevel=0.02,
    )

    # Stakla: vjetrobransko i stražnje.
    ws_y0, ws_z0 = front_y + spec["windshield_len"], r["cowl"]
    ws_y1, ws_z1 = front_y + spec["windshield_len"] + spec["roof_len"], r["roof_front"]
    glass_hw0 = hw * taper(ws_z0) * 0.94
    glass_hw1 = hw * taper(ws_z1) * 0.86
    quad_panel(
        "Windshield",
        [(-glass_hw0, ws_y0, ws_z0 + 0.012), (glass_hw0, ws_y0, ws_z0 + 0.012),
         (glass_hw1, ws_y1, ws_z1 + 0.006), (-glass_hw1, ws_y1, ws_z1 + 0.006)],
        mats["glass"], root,
    )

    rw_y0, rw_z0 = rear_y - spec["deck_len"], r["deck_front"]
    rw_y1, rw_z1 = rear_y - spec["deck_len"] - spec["rear_glass_len"], r["roof_rear"]
    g0 = hw * taper(rw_z0) * 0.94
    g1 = hw * taper(rw_z1) * 0.86
    quad_panel(
        "RearGlass",
        [(-g1, rw_y1, rw_z1 + 0.006), (g1, rw_y1, rw_z1 + 0.006),
         (g0, rw_y0, rw_z0 + 0.012), (-g0, rw_y0, rw_z0 + 0.012)],
        mats["glass"], root,
    )

    # Bočna stakla.
    side_hw = hw * taper(spec["glass_z"]) + 0.006
    for sign in (-1, 1):
        x = sign * side_hw
        for idx, (y0, y1, z0, z1) in enumerate(spec["side_glass"]):
            quad_panel(
                f"SideGlass_{'L' if sign < 0 else 'D'}{idx}",
                [(x, y0, z0), (x, y1, z0), (x, y1, z1), (x, y0, z1)],
                mats["glass"], root, thickness=0.012,
            )

    # Branici, rešetka, tablice.
    box("BumperFront", (W * 0.99, 0.16, 0.22), (0.0, front_y + 0.05, r["sill"] + 0.14), mats["trim"], root, bevel=0.03)
    box("BumperRear", (W * 0.99, 0.16, 0.22), (0.0, rear_y - 0.05, r["sill"] + 0.14), mats["trim"], root, bevel=0.03)
    box("Grille", (W * 0.48, 0.04, 0.12), (0.0, front_y + 0.015, r["nose"] - 0.14), mats["trim"], root)
    box("PlateFront", (0.44, 0.03, 0.11), (0.0, front_y + 0.02, r["sill"] + 0.30), mats["plate"], root)
    box("PlateRear", (0.44, 0.03, 0.11), (0.0, rear_y - 0.02, r["sill"] + 0.32), mats["plate"], root)

    # Linije vrata + ručke (vizualni detalj s boka).
    seam_h = (spec["glass_z"] - r["sill"]) * 0.55
    handle_z = r["deck_front"] - 0.25
    for sign in (-1, 1):
        x = sign * (hw + 0.004)
        for door_y in spec["door_y"]:
            box("DoorSeam", (0.012, 0.02, seam_h * 2), (x, door_y, r["sill"] + seam_h), mats["trim"], root)
            box("Handle", (0.02, 0.16, 0.045), (sign * (hw + 0.012), door_y + 0.22, handle_z), mats["rim"], root)

    make_lights(root, mats, W, front_y + 0.01, rear_y - 0.01, r["nose"] - 0.06, size=0.26)
    make_mirrors(root, mats, hw, front_y + spec["windshield_len"] + 0.10, r["cowl"] + 0.05)
    make_wheel_arches(root, mats, hw, spec["wheel_r"], spec["axle_y"])
    make_wheels(root, mats, spec["wheel_r"], spec["wheel_w"], spec["axle_y"], spec["half_track"])
    return root


def build_van(mats, spec):
    """Dostavni kombi: visoka kutija, kratka hauba, veliko vjetrobransko staklo."""
    root = new_empty(spec["name"])
    L, W = spec["L"], spec["W"]
    hw = W * 0.5
    rear_y, front_y = L * 0.5, -L * 0.5
    sill = 0.44
    roof_z = spec["H"]
    nose_len = 1.15
    body_front = front_y + nose_len

    # Teretni dio.
    body_len = L - nose_len
    box(
        "Body",
        (W, body_len, roof_z - sill),
        (0.0, body_front + body_len * 0.5, sill + (roof_z - sill) * 0.5),
        mats["body"], root, bevel=0.06,
    )

    # Nos (kratka hauba) - niži od kabine.
    nose_h = 0.68
    box(
        "Nose",
        (W * 0.97, nose_len, nose_h),
        (0.0, front_y + nose_len * 0.5, sill + nose_h * 0.5),
        mats["body"], root, bevel=0.05,
    )

    # Nakošeno vjetrobransko staklo - uvučeno u karoseriju.
    quad_panel(
        "Windshield",
        [(-hw * 0.92, body_front - 0.02, sill + nose_h + 0.02),
         (hw * 0.92, body_front - 0.02, sill + nose_h + 0.02),
         (hw * 0.90, body_front - 0.02, roof_z - 0.14),
         (-hw * 0.90, body_front - 0.02, roof_z - 0.14)],
        mats["glass"], root, thickness=0.02,
    )

    # Bočna stakla kabine (prednja vrata) + stražnja vrata s prozorom.
    for sign in (-1, 1):
        x = sign * (hw + 0.006)
        quad_panel(
            "SideGlass",
            [(x, body_front + 0.10, roof_z - 0.78), (x, body_front + 1.35, roof_z - 0.78),
             (x, body_front + 1.35, roof_z - 0.18), (x, body_front + 0.10, roof_z - 0.18)],
            mats["glass"], root, thickness=0.012,
        )
        # linija vrata
        box("DoorSeam", (0.012, 0.02, roof_z - sill - 0.35),
            (sign * (hw + 0.004), body_front + 0.02, sill + (roof_z - sill) * 0.5),
            mats["trim"], root)
        # rucka
        box("Handle", (0.02, 0.16, 0.045), (sign * (hw + 0.012), body_front + 0.30, roof_z - 0.62),
            mats["rim"], root)
        # stepenica ispod vrata
        box("Step", (0.24, 0.5, 0.07), (sign * (hw + 0.10), body_front + 0.55, sill - 0.02), mats["trim"], root)

    quad_panel(
        "RearGlass",
        [(-hw * 0.78, rear_y - 0.006, roof_z - 0.95), (hw * 0.78, rear_y - 0.006, roof_z - 0.95),
         (hw * 0.78, rear_y - 0.006, roof_z - 0.30), (-hw * 0.78, rear_y - 0.006, roof_z - 0.30)],
        mats["glass"], root, thickness=0.012,
    )
    # stražnja vrata - okomita linija
    box("RearDoorSeam", (W * 0.9, 0.02, 0.02), (0.0, rear_y - 0.005, roof_z - 0.98), mats["trim"], root)

    # Branik, rešetka, tablica, podvozje.
    box("BumperFront", (W * 0.99, 0.16, 0.26), (0.0, front_y + 0.06, sill + 0.13), mats["trim"], root, bevel=0.03)
    box("Grille", (W * 0.5, 0.04, 0.12), (0.0, front_y + 0.02, sill + 0.45), mats["trim"], root)
    box("PlateRear", (0.44, 0.03, 0.11), (0.0, rear_y - 0.02, sill + 0.42), mats["plate"], root)
    box("Underbody", (W * 0.9, L * 0.8, 0.14), (0.0, 0.0, sill - 0.05), mats["trim"], root)

    make_lights(root, mats, W, front_y + 0.01, rear_y - 0.01, sill + 0.30, size=0.28)
    make_mirrors(root, mats, hw, front_y + nose_len * 0.95, roof_z - 0.62)
    make_wheel_arches(root, mats, hw, spec["wheel_r"], spec["axle_y"])
    make_wheels(root, mats, spec["wheel_r"], spec["wheel_w"], spec["axle_y"], spec["half_track"])
    return root


def build_truck(mats, spec):
    """Kamion: kabina + prikolica, 6 kotača. Prednji dio je na -Y."""
    root = new_empty(spec["name"])
    L, W = spec["L"], spec["W"]
    hw = W * 0.5
    rear_y, front_y = L * 0.5, -L * 0.5
    sill = 0.62

    cab_len = 2.45
    cab_h = 2.30
    cab_front = front_y
    cab_y = cab_front + cab_len * 0.5
    cab_top = sill + cab_h

    # Kabina.
    box("Cab", (W, cab_len, cab_h), (0.0, cab_y, sill + cab_h * 0.5), mats["body"], root, bevel=0.07)
    # Vjetrobransko staklo (uvučeno).
    quad_panel(
        "CabGlass",
        [(-hw * 0.90, cab_front - 0.02, sill + cab_h * 0.50), (hw * 0.90, cab_front - 0.02, sill + cab_h * 0.50),
         (hw * 0.86, cab_front - 0.02, cab_top - 0.14), (-hw * 0.86, cab_front - 0.02, cab_top - 0.14)],
        mats["glass"], root, thickness=0.02,
    )
    # Bočna stakla kabine.
    for sign in (-1, 1):
        x = sign * (hw + 0.006)
        quad_panel(
            "CabSideGlass",
            [(x, cab_front + 0.30, sill + cab_h * 0.52), (x, cab_front + 1.55, sill + cab_h * 0.52),
             (x, cab_front + 1.55, cab_top - 0.16), (x, cab_front + 0.30, cab_top - 0.16)],
            mats["glass"], root, thickness=0.012,
        )
        # vrata kabine (linija + rucka + stepenice)
        box("CabDoorSeam", (0.012, 0.02, cab_h * 0.85), (x, cab_front + 0.22, sill + cab_h * 0.45), mats["trim"], root)
        box("Handle", (0.02, 0.14, 0.05), (sign * (hw + 0.012), cab_front + 1.35, sill + cab_h * 0.45), mats["rim"], root)
        box("Step", (0.20, 0.40, 0.06), (sign * (hw + 0.02), cab_front + 0.80, sill + 0.02), mats["trim"], root)

    # Krovni deflektor (aerodinamicki nastavak iza kabine) i suncobran.
    box("RoofDeflector", (W * 0.94, 0.75, 0.32), (0.0, cab_front + cab_len - 0.1, cab_top + 0.10),
        mats["body"], root, rot=(math.radians(-8.0), 0.0, 0.0), bevel=0.04)
    box("SunVisor", (W * 0.98, 0.22, 0.06), (0.0, cab_front + 0.06, cab_top - 0.02), mats["trim"], root)

    # Prikolica.
    trailer_len = L - cab_len - 0.55
    trailer_h = spec["H"] - sill - 0.45
    trailer_y = rear_y - trailer_len * 0.5
    box(
        "Trailer",
        (W, trailer_len, trailer_h),
        (0.0, trailer_y, sill + 0.55 + trailer_h * 0.5),
        mats["cargo"], root, bevel=0.06,
    )
    # donji rub prikolice (tamna traka)
    box("TrailerRail", (W * 1.01, trailer_len, 0.18), (0.0, trailer_y, sill + 0.62), mats["trim"], root)
    # bočni rub (gornji) - daje prikolici okvir
    box("TrailerTopRail", (W * 1.005, trailer_len, 0.10),
        (0.0, trailer_y, sill + 0.55 + trailer_h - 0.05), mats["trim"], root)

    # ---- stražnja vrata prikolice (dvoja vrata s okomitim šipkama) ----
    door_z = sill + 0.55 + trailer_h * 0.5
    door_h = trailer_h * 0.92
    rear_face = rear_y - 0.012
    box("TrailerDoorPanel", (W * 0.97, 0.03, door_h), (0.0, rear_face, door_z), mats["cargo"], root)
    for x in (-W * 0.28, 0.0, W * 0.28):
        box("TrailerDoorSeam", (0.03, 0.02, door_h), (x, rear_face - 0.015, door_z), mats["trim"], root)
    for x in (-W * 0.14, W * 0.14):
        box("TrailerDoorBar", (0.05, 0.03, door_h * 0.95), (x, rear_face - 0.03, door_z), mats["rim"], root)
        box("TrailerDoorHandle", (0.06, 0.05, 0.14), (x, rear_face - 0.06, door_z - door_h * 0.30),
            mats["rim"], root)
    # gornja i donja letva vrata
    box("TrailerDoorTop", (W * 0.99, 0.05, 0.07), (0.0, rear_face - 0.02, door_z + door_h * 0.5), mats["trim"], root)
    box("TrailerDoorBottom", (W * 0.99, 0.05, 0.07), (0.0, rear_face - 0.02, door_z - door_h * 0.5), mats["trim"], root)

    # ---- stražnja zaštitna greda (underride guard) + blatobrani ----
    box("UnderrideBar", (W * 0.92, 0.12, 0.16), (0.0, rear_y + 0.02, 0.50), mats["trim"], root)
    for x in (-W * 0.36, -W * 0.12, W * 0.12, W * 0.36):
        box("UnderrideStrut", (0.08, 0.08, 0.42), (x, rear_y + 0.02, 0.26), mats["trim"], root)
    for sign in (-1, 1):
        box("Mudflap", (0.34, 0.04, 0.34), (sign * (hw - 0.20), rear_y + 0.34, 0.20),
            mats["trim"], root)
    # bočna zaštita (skirt) između osovina
    for sign in (-1, 1):
        box("SideSkirt", (0.03, 3.4, 0.55), (sign * (hw + 0.01), trailer_y - 0.6, sill + 0.10),
            mats["trim"], root)

    # Šasija (okvir između kabine i prikolice) i spremnik goriva.
    rail_start = cab_y + cab_len * 0.5          # iza kabine
    rail_end = rear_y
    for sign in (-1, 1):
        box("ChassisRail", (0.12, rail_end - rail_start, 0.18),
            (sign * hw * 0.55, (rail_start + rail_end) * 0.5, sill + 0.20), mats["trim"], root)
    cylinder("FuelTank", 0.30, 1.10, (-hw * 0.72, rail_start + 0.75, sill + 0.05),
             mats["rim"], root, rot=(math.radians(90.0), 0.0, 0.0), verts=16)

    # Branik, rešetka, tablice, svjetla.
    box("BumperFront", (W * 1.0, 0.18, 0.45), (0.0, front_y + 0.05, sill + 0.18), mats["trim"], root, bevel=0.03)
    box("Grille", (W * 0.62, 0.04, 0.30), (0.0, front_y + 0.02, sill + cab_h * 0.34), mats["trim"], root)
    box("PlateFront", (0.44, 0.03, 0.11), (0.0, front_y + 0.02, sill + 0.36), mats["plate"], root)
    make_lights(root, mats, W, front_y + 0.01, rear_y - 0.01, sill + 0.30, size=0.30)
    # stražnja svjetlosna grupa ispod vrata prikolice
    for sign in (-1, 1):
        x = sign * W * 0.40
        box("LightRearLow", (0.28, 0.05, 0.12), (x, rear_y - 0.02, 0.72), mats["tail"], root)
        box("LightRearAmber", (0.14, 0.05, 0.12), (x + sign * W * 0.11, rear_y - 0.02, 0.72), mats["plate"], root)
        box("LightRearWhite", (0.14, 0.05, 0.12), (x - sign * W * 0.11, rear_y - 0.02, 0.72), mats["plate"], root)
    make_mirrors(root, mats, hw, cab_front + 1.45, cab_top - 0.35)

    make_wheel_arches(root, mats, hw, spec["wheel_r"], spec["axle_y"])
    make_wheels(root, mats, spec["wheel_r"], spec["wheel_w"], spec["axle_y"], spec["half_track"])
    return root


# ----------------------------------------------------------------------------
# Definicije vozila
# ----------------------------------------------------------------------------


def vehicle_builders():
    """Vraća listu (ime, funkcija koja gradi model uz zadane materijale)."""

    def car(name, L, W, H, wheel_r, wheel_w, axle_y, half_track, prof, deck_len,
            rear_glass_len, windshield_len, roof_len, hood_len, glass_z, side_glass, door_y):
        return dict(
            name=name, L=L, W=W, H=H, wheel_r=wheel_r, wheel_w=wheel_w,
            axle_y=axle_y, half_track=half_track, profile=prof, deck_len=deck_len,
            rear_glass_len=rear_glass_len, windshield_len=windshield_len,
            roof_len=roof_len, hood_len=hood_len, glass_z=glass_z, side_glass=side_glass,
            door_y=door_y,
        )

    hatch = car(
        "Hatchback", 4.00, 1.76, 1.46, 0.31, 0.22, [1.28, -1.28], 0.80,
        dict(sill=0.42, rear_top=0.86, deck=0.98, deck_front=1.02, roof_rear=1.36,
             roof_front=1.43, cowl=1.02, hood=0.96, nose=0.88, nose_bottom=0.74),
        deck_len=0.30, rear_glass_len=0.85, windshield_len=1.05, roof_len=0.55,
        hood_len=0.72, glass_z=1.15,
        side_glass=[(-0.55, 0.45, 1.05, 1.31), (0.55, 0.95, 1.05, 1.31)],
        door_y=[-0.05],
    )
    sedan = car(
        "Sedan", 4.70, 1.82, 1.45, 0.32, 0.23, [1.38, -1.38], 0.82,
        dict(sill=0.44, rear_top=0.88, deck=1.04, deck_front=1.06, roof_rear=1.37,
             roof_front=1.44, cowl=1.04, hood=0.98, nose=0.90, nose_bottom=0.76),
        deck_len=0.62, rear_glass_len=0.80, windshield_len=1.15, roof_len=0.72,
        hood_len=0.85, glass_z=1.16,
        side_glass=[(-0.62, 0.30, 1.06, 1.33), (0.42, 1.00, 1.06, 1.33)],
        door_y=[-0.12],
    )
    suv = car(
        "Suv", 4.85, 1.96, 1.80, 0.37, 0.26, [1.42, -1.42], 0.88,
        dict(sill=0.52, rear_top=1.04, deck=1.20, deck_front=1.24, roof_rear=1.64,
             roof_front=1.71, cowl=1.24, hood=1.16, nose=1.06, nose_bottom=0.90),
        deck_len=0.42, rear_glass_len=0.72, windshield_len=1.10, roof_len=0.95,
        hood_len=0.80, glass_z=1.34,
        side_glass=[(-0.75, 0.35, 1.22, 1.57), (0.45, 1.10, 1.22, 1.57)],
        door_y=[-0.15],
    )
    van = dict(
        name="Van", L=5.35, W=2.00, H=2.30, wheel_r=0.36, wheel_w=0.26,
        axle_y=[1.55, -1.55], half_track=0.90,
    )
    truck = dict(
        name="Truck", L=9.60, W=2.50, H=3.60, wheel_r=0.50, wheel_w=0.32,
        # prednja osovina je na -Y (prednji dio), stražnje dvije pod prikolicom (+Y)
        axle_y=[-3.30, 2.45, 3.85], half_track=1.10,
    )

    return [
        ("Hatchback", lambda mats: build_car(mats, hatch)),
        ("Sedan", lambda mats: build_car(mats, sedan)),
        ("Suv", lambda mats: build_car(mats, suv)),
        ("Van", lambda mats: build_van(mats, van)),
        ("Truck", lambda mats: build_truck(mats, truck)),
    ]


# ----------------------------------------------------------------------------
# Materijali, izvoz, render
# ----------------------------------------------------------------------------


def build_materials():
    return {
        "body": new_material("Body", (0.72, 0.73, 0.75), metallic=0.35, roughness=0.35),
        "glass": new_material("Glass", (0.05, 0.07, 0.09), metallic=0.2, roughness=0.12),
        "tyre": new_material("Tyre", (0.03, 0.03, 0.035), roughness=0.85),
        "rim": new_material("Rim", (0.65, 0.66, 0.68), metallic=0.85, roughness=0.25),
        "trim": new_material("Trim", (0.05, 0.05, 0.055), roughness=0.6),
        "plate": new_material("Plate", (0.9, 0.9, 0.88), roughness=0.5),
        "cargo": new_material("Cargo", (0.88, 0.88, 0.9), roughness=0.5),
        "head": new_material("Headlight", (1.0, 0.96, 0.85), roughness=0.15, emission=(1.0, 0.93, 0.72)),
        "tail": new_material("Taillight", (0.55, 0.03, 0.03), roughness=0.2, emission=(0.8, 0.04, 0.04)),
    }


def export_fbx(root, name):
    os.makedirs(FBX_DIR, exist_ok=True)
    path = os.path.join(FBX_DIR, f"{name}.fbx")

    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root

    props = {p.identifier for p in bpy.ops.export_scene.fbx.get_rna_type().properties}
    kwargs = {
        "filepath": path,
        "use_selection": True,
        "apply_scale_options": "FBX_SCALE_NONE",
        "axis_forward": "-Z",
        "axis_up": "Y",
        "export_apply": True,
        "use_mesh_modifiers": True,
        "bake_anim": False,
        "object_types": {"MESH", "EMPTY"},
        "use_custom_props": False,
    }
    kwargs = {k: v for k, v in kwargs.items() if k in props}
    bpy.ops.export_scene.fbx(**kwargs)
    return path


def setup_preview_scene():
    scene = bpy.context.scene
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "BLENDER_WORKBENCH"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    scene.render.resolution_x = 900
    scene.render.resolution_y = 540
    scene.render.film_transparent = False
    for transform in ("AgX", "Filmic", "Standard"):
        try:
            scene.view_settings.view_transform = transform
            break
        except TypeError:
            continue

    world = bpy.data.worlds.new("PreviewWorld")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.55, 0.62, 0.70, 1.0)
    bg.inputs["Strength"].default_value = 1.0
    scene.world = world

    bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, 0))
    ground = bpy.context.active_object
    ground.name = "PreviewGround"
    ground.data.materials.append(
        new_material("PreviewGround", (0.20, 0.20, 0.21), roughness=0.9)
    )

    bpy.ops.object.light_add(type="AREA", location=(5, -7, 7))
    key = bpy.context.active_object
    key.data.energy = 1500
    key.data.size = 8

    bpy.ops.object.light_add(type="AREA", location=(-7, 5, 5))
    fill = bpy.context.active_object
    fill.data.energy = 500
    fill.data.size = 10

    bpy.ops.object.camera_add(location=(0, 0, 0))
    cam = bpy.context.active_object
    scene.camera = cam
    cam.data.lens = 60
    return cam, ground


def render_preview(cam, name, length):
    cam.location = (length * 1.45, -length * 1.70, length * 0.85)
    target = Vector((0.0, 0.0, length * 0.22))
    direction = target - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

    os.makedirs(PREVIEW_DIR, exist_ok=True)
    bpy.context.scene.render.filepath = os.path.join(PREVIEW_DIR, f"{name}.png")
    bpy.ops.render.render(write_still=True)


def measure(root):
    """Dimenzije modela u metrima (za provjeru mjerila nakon izvoza)."""
    bpy.context.view_layer.update()
    mins = Vector((1e9, 1e9, 1e9))
    maxs = Vector((-1e9, -1e9, -1e9))
    for obj in root.children_recursive:
        if obj.type != "MESH":
            continue
        for corner in obj.bound_box:
            world = obj.matrix_world @ Vector(corner)
            mins = Vector((min(mins[i], world[i]) for i in range(3)))
            maxs = Vector((max(maxs[i], world[i]) for i in range(3)))
    return maxs - mins, mins, maxs


def main():
    results = []
    for name, builder in vehicle_builders():
        clear_scene()
        mats = build_materials()
        root = builder(mats)

        size, mins, maxs = measure(root)
        cam, _ = setup_preview_scene()
        render_preview(cam, name, size.y)
        path = export_fbx(root, name)

        results.append((name, size, mins, maxs, path))
        print(f"[OK] {name}: dimenzije X={size.x:.2f} Y={size.y:.2f} Z={size.z:.2f} "
              f"| min_z={mins.z:.3f}")

    print("\n=== SAŽETAK ===")
    for name, size, mins, maxs, path in results:
        print(f"{name:10s} duzina(Y)={size.y:5.2f} m  sirina(X)={size.x:5.2f} m  "
              f"visina(Z)={size.z:5.2f} m  -> {os.path.relpath(path, PROJECT)}")


if __name__ == "__main__":
    main()
