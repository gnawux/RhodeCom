"""Rhodeus stand prototypes. Millimetres, +Y rear, +Z up.
Run with Python 3 and manifold3d 4, numpy 2, trimesh 5.
"""
from pathlib import Path
from math import cos, sin, radians
from manifold3d import Manifold as M, CrossSection as S
import trimesh

OUT = Path(__file__).resolve().parent / "stl"
THICKNESS = 48.4
PAD = 1.0
CLEARANCE = 0.5  # each side of the vertical cradle after lining
DIAL_D, DIAL_T = 51.0, 12.1
TILT, SCREEN_Z = 22, 36.2  # angle from vertical and screen centre above desk
RAIL_PITCH, RAIL_LIFT = 114, 12

def slab(w, d, h, r, x=0, y=0, z=0):
    rect = S.square((w-2*r, d-2*r), center=True).offset(r, quality=64)
    return rect.extrude(h).translate((x,y,z))

def block(w,d,h,x=0,y=0,z=0):
    return M.cube((w,d,h),center=True).translate((x,y,z+h/2))

def taper(a,b):
    return M.batch_hull([a,b])

def rail():
    # Low web stays well below the chassis. Two raised landing pads.
    H = RAIL_LIFT - 2*PAD
    base = slab(16,138,3,7.8)
    for s in [-1,1]:
        foot = taper(slab(16,32,1,7.8,y=s*53,z=2),
                     slab(16,24,1,7.8,y=s*RAIL_PITCH/2,z=H-1))
        base += foot
    return base

def button():
    # Recessed waist between the flared base and smaller upper pad.
    def cone(z,h,r1,r2):
        return M.cylinder(h,r1,r2,96).translate((0,0,z))
    return (cone(0,1,11,12) + cone(1,3,12,12) + cone(4,4,12,8)
            + cone(8,2,8,8) + cone(10,1,8,9) + cone(11,3,9,9))

def saddle():
    gap = THICKNESS + 2*(PAD + CLEARANCE)
    base = slab(104,18,5,8.8)
    for s in [-1,1]:
        # Only two 12 mm lands touch the downward-facing side.
        base += slab(12,16,5,4,x=s*(THICKNESS/2-7),z=4)
        base += taper(slab(22,18,1,6,x=s*(gap/2+11),z=4),
                      slab(6,14,2,2.6,x=s*(gap/2+3),z=32))
    return base

def dock():
    # Work in the plane of the display, cut the curved seat and lip,
    # then lean the complete assembly back. Rear contacts flank the header.
    R = DIAL_D/2
    back = DIAL_T/2 + .4
    front = -DIAL_T/2 - .6
    # Account for the face sitting forward of the tilted case centre.
    axis_z = SCREEN_Z + .3*cos(radians(TILT)) - (DIAL_T-back)*sin(radians(TILT))
    def orient(part):
        return part.rotate((-TILT,0,0)).translate((0,0,axis_z-PAD))
    def cutter(r,y0,y1):
        return M.cylinder(y1-y0,r,r,192).rotate((-90,0,0)).translate((0,y0,0))
    body = slab(35,back-front+9,26.5,2.8,y=(back+front+2)/2,z=-42)
    body -= cutter(R+.3,front,back+.01)
    body -= cutter(R-2.5,front-9,front+.1)
    body -= block(23,14,35,y=back+6,z=-29)
    for s in [-1,1]:
        body += slab(6,6,37,1.4,x=s*14.5,y=back+3,z=-31)
    foot = slab(54,56,5,19,y=1)
    body = orient(body) ^ block(65,65,55,z=3.5)
    return foot + body

def save(name, part):
    mesh = part.to_mesh()
    t = trimesh.Trimesh(mesh.vert_properties[:,:3],mesh.tri_verts)
    t.update_faces(t.nondegenerate_faces(height=1e-6))
    t.remove_unreferenced_vertices()
    assert t.is_volume and len(part.decompose()) == 1 and abs(t.bounds[0,2]) < 1e-5
    t.export(OUT / (name + ".stl"))
    check = trimesh.load_mesh(OUT / (name + ".stl"))
    assert check.is_volume
    print(name,check.extents.round(2),round(check.volume/1000,2),'cm³ solid')

if __name__ == '__main__':
    OUT.mkdir(exist_ok=True)
    for name, obj in [('A-rail-x2',rail()), ('B-foot-x4',button()),
                      ('C-saddle-x2',saddle()), ('D-dial-x1',dock())]:
        save(name,obj)
