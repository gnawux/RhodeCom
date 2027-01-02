"""Rhodeus M600 • millimetres. x right, y rear, z up. Origin under PC centre.
Python with manifold3d 4, trimesh 5, numpy 2. Export in print orientation.
"""
from pathlib import Path
from math import cos, sin, radians
from manifold3d import Manifold as M, CrossSection as S
import trimesh

OUT=Path(__file__).resolve().parent/'stl'
SIDE=64                # frame centre lines
PITCH=41.5             # half the distance between crossmembers
FIT=.30                # clearance on each side of mortises
PS_W=76.1
DIAL_X=-16
AUDIO_Y=-82
SPK_X=31

def box(w,d,h,x=0,y=0,z=0):
    return M.cube((w,d,h),center=True).translate((x,y,z+h/2))

def rr(w,d,h,r,x=0,y=0,z=0):
    path=S.square((w-2*r,d-2*r),center=True).offset(r,quality=64)
    return path.extrude(h).translate((x,y,z))

def frame():
    # Local X is front-to-back. Local Y is height above beams.
    outer=rr(138,65,16,11,y=32.5)
    window=rr(115,45,18,14,y=32.5,z=-1)
    shape=outer-window
    for s in (-1,1):
        shape+=box(20,8,16,y=-3,x=s*PITCH)
        shape+=rr(27,6,16,2.8,y=65,x=s*45)
    return shape

def upright():
    return frame().transform([[0,0,1,-8],[1,0,0,0],[0,1,0,9]])

def beam(sockets=True):
    part=rr(158 if sockets else 96,32,8,5)
    if sockets:
        for s in (-1,1):
            part-=box(16+2*FIT,20+2*FIT,10,x=s*SIDE,z=-1)
    if not sockets:
        for s in (-1,1):
            part+=rr(5,26,10,2,x=s*(PS_W/2+4),z=7)
    return part

def seat():
    # Same tilt as the first-generation dock. Origin is on the base underside.
    a=22
    zc=35.2+.3*cos(radians(a))-5.65*sin(radians(a))
    def cutter(r,y0,y1):
        return M.cylinder(y1-y0,r,r,192).rotate((-90,0,0)).translate((0,y0,0))
    body=rr(35,22.1,26.5,2.8,y=.9,z=-42)
    body-=cutter(25.8,-6.65,6.46)
    body-=cutter(23,-15.65,-6.55)
    body-=box(23,14,35,y=12.45,z=-29)
    for s in (-1,1):
        body+=rr(6,6,37,1.4,x=s*14.5,y=9.45,z=-31)
    return body.rotate((-a,0,0)).translate((DIAL_X,0,zc)) ^ box(86,60,55,z=3.5)

def audio():
    part=rr(108,47,5,7)+seat()
    # Open speaker pocket. Platform at z=18 relative to printed base.
    shelf=rr(40,26,15,3,x=SPK_X,y=-1,z=3)
    wall=rr(40,4,43,1.8,x=SPK_X,y=-12,z=3)
    for i in range(-4,5):
        # short 2.2 mm bridges over grille slots
        tool=rr(2.2,19,9,1,x=SPK_X+3.4*i,y=28).rotate((90,0,0)).translate((0,-8,0))
        wall-=tool
    back=rr(36,4,35,1.8,x=SPK_X,y=10,z=3)
    return part+shelf+wall+back

def save(name,obj):
    obj=obj.translate((0,0,-obj.bounding_box()[2]))
    m=obj.to_mesh()
    t=trimesh.Trimesh(m.vert_properties[:,:3],m.tri_verts)
    assert len(obj.decompose())==1 and t.is_volume
    t.export(OUT/(name+'.stl'))
    check=trimesh.load_mesh(OUT/(name+'.stl'))
    assert check.is_volume
    print(name, check.extents.round(2), round(check.volume/1000,2),'solid cm^3')

if __name__=='__main__':
    OUT.mkdir(exist_ok=True)
    for label,obj in [('F-frame-x2',frame()),('G-crossbar-x2',beam()),
                      ('H-power-rest-x1',beam(False)),('J-audio-x1',audio())]:
        save(label,obj)
    # Small optional test pair in the same print orientation as the real pieces.
    save('test-key', frame() ^ box(28,13,18,x=PITCH,y=-1,z=-1))
    save('test-socket', beam() ^ box(29,31,10,x=SIDE,z=-1))
