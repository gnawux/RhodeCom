"""Rhodeus M600 • millimetres. x right, y rear, z up. Origin under PC centre.
Python with manifold3d 4, trimesh 5, numpy 2. Export in print orientation.
"""
from pathlib import Path
from math import cos, sin, radians
from manifold3d import Manifold as M, CrossSection as S
import trimesh

OUT=Path(__file__).resolve().parent/'stl'
PITCH=41.5
FIT=.25
DIAL_X=42
DIAL_Y=-141
RAISE=11.5
F_WIDTH=17.5
POST_CENTER=24
TILT=22
EAR_TIPS=((-1,-10.5),(1,-3.0))  # relative to the groove centre, in the dial plane

def strut():
    # Vertical after assembly. Round inner face, 45 degree chamfers at the bed.
    path=S([[( -5,0),(5,0),(7,2),(7,10.5)] +
            [(7*cos(radians(i)),10.5+7*sin(radians(i))) for i in range(5,181,5)] +
            [(-7,2)]])
    post=path.extrude(49).rotate((-90,0,0)).mirror((0,0,1)).translate((0,8,0))
    # Blend the roots into the horizontal rails.
    for sign in (-1,1):
        y=32.5+sign*22.5
        for edge in (-1,1):
            gusset=M.batch_hull([box(8.5,1.1,.2,edge*8.25,y-sign*.05,0),
                                 box(8.5,7,6.5,edge*8.25,y-sign*2.5,6)])
            relief=M.cylinder(15,6,6,64).translate((edge*13,y-sign*6,-1))
            post+=gusset-relief
    return post

def box(w,d,h,x=0,y=0,z=0):
    return M.cube((w,d,h),center=True).translate((x,y,z+h/2))

def rr(w,d,h,r,x=0,y=0,z=0):
    path=S.square((w-2*r,d-2*r),center=True).offset(r,quality=64)
    return path.extrude(h).translate((x,y,z))

def frame():
    # Printed with the outside face on the bed, integral lips at the ends.
    outer=rr(138,65,F_WIDTH,11,y=32.5)
    window=rr(115,45,F_WIDTH+2,14,y=32.5,z=-1)
    f=outer-window
    for sign in (-1,1):
        f+=strut().translate((sign*POST_CENTER,0,0))
        f+=box(20,8,F_WIDTH,y=-3,x=sign*PITCH)
        f+=rr(27,6,F_WIDTH,2.8,y=65,x=sign*45)
        f+=rr(15,14,2.75,3,x=sign*54,y=67)
    return f

def standing(side):
    return frame().transform([[0,0,-side,side*76.5],[-side,0,0,0],[0,1,0,9]])

def beam():
    part=rr(164,32,8,5)
    for sign in (-1,1):
        part-=box(F_WIDTH+2*FIT,20+2*FIT,10,x=sign*67.75,z=-1)
    return part

def seat():
    # Same tilt as the first-generation dock. Origin is on the base underside.
    a=TILT
    zc=35.2+.3*cos(radians(a))-5.65*sin(radians(a))
    def cutter(r,y0,y1):
        return M.cylinder(y1-y0,r,r,192).rotate((-90,0,0)).translate((0,y0,0))
    body=rr(35,22.1,26.5,2.8,y=.9,z=-42)
    body-=cutter(25.8,-6.65,6.46)
    body-=cutter(23,-15.65,-6.55)
    body-=box(23,14,35,y=12.45,z=-29)
    for s in (-1,1):
        body+=rr(6,6,37,1.4,x=s*14.5,y=9.45,z=-31)
    for sign,tip in EAR_TIPS:
        # Front edge only. Preserve a continuous opening along keys and microphones.
        edge=26 if sign<0 else 29.5
        profile=S([[(10,-34),(16,-34),(edge,-34+(edge-16)*1.25),
                    (edge,tip),(10,tip)]])
        profile=profile.offset(-2.0,quality=64).offset(2.0,quality=64)
        ear=profile.extrude(6.85).rotate((90,0,0)).translate((0,-3.30,0))
        if sign<0:
            ear=ear.mirror((1,0,0))
        ear-=cutter(25.90,-6.65,0)
        ear-=cutter(23.25,-12,-6.55)
        body+=ear
    # Give the lower microphone a clear lateral path through the old shoulder.
    body-=box(16,7.3,26,x=-23,y=.50,z=-21)
    # Trim in local coordinates so an offset dial cannot clip its right ear.
    cradle=body.rotate((-a,0,0)).translate((0,0,zc)) ^ box(100,60,55,z=3.5)
    return cradle.translate((DIAL_X,0,0))

def tray():
    # Installed coordinates, prior to adding 1 mm non-slip pads.
    foot=rr(148,103,4,9,y=-122.5)
    plinth=rr(54,52,RAISE+3,8,x=DIAL_X,y=DIAL_Y,z=2)
    part=foot+plinth+seat().translate((0,DIAL_Y,RAISE))
    # Driver, long dimension along Y. Front (negative Y) open for the wire.
    side=rr(41,4,39,1.8,z=3)
    for i in range(-4,5):
        cutter=rr(2.2,18.8,8,1,x=3.4*i,y=24.1).rotate((90,0,0)).translate((0,4,0))
        side-=cutter
    part+=side.rotate((0,0,90)).translate((66,-98,0))
    part+=rr(4,34,30,1.5,x=52,y=-98,z=3)
    part+=rr(18,37,12,2,x=59,y=-98,z=2)
    part+=rr(17,3,26,1.2,x=59,y=-80.6,z=3)
    return part

def hood():
    # Printed roof down. Map with rotate X 180 then translate to (-30,-134.5,35).
    sh=rr(82,75,3,6)
    for sign in [-1,1]:
        sh+=rr(3.2,66,28,1.45,x=sign*39.4,z=2)
    sh+=rr(77,3.5,28,1.6,y=35.5,z=2)
    for i in range(-6,7):
        sh-=rr(2.6,42,5,1.27,x=i*5.4,z=-1)
    return sh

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
    for label,obj in [('F-frame-x2',frame()),('G-beam-x2',beam()),
                      ('J-console-x1',tray()),('L-cover-x1',hood())]:
        save(label,obj)
    save('test-key', frame() ^ box(28,13,22,x=PITCH,y=-1,z=-1))
    save('test-socket', beam() ^ box(28,31,10,x=67.75,z=-1))
