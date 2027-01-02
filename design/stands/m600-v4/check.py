"""Nominal fit of the compact layout. Includes cable envelopes, not thermal/structural simulation."""
from compact import *
from itertools import combinations
parts={'left':standing(-1),'right':standing(1),'tray':tray().translate((0,0,1)),
       'lid':hood().rotate((180,0,0)).translate((-30,-134.5,35)),
       'PC':box(145.5,149.9,48.4,z=78),'power':box(76.1,160,26.2,0,-14,10)}
for i in (-1,1):
    parts['beam%d'%i]=beam().translate((0,41.5*i,1))
    for j in (-1,1):
        parts['pad%d%d'%(i,j)]=box(9,18,1,i*64,j*45,77)
        parts['base%d%d'%(i,j)]=box(14,18,1,i*26,j*41.5,9)
a=radians(TILT)
def pose(obj):
    return obj.translate((0,.4,-.3)).rotate((-TILT,0,0)).translate((DIAL_X,DIAL_Y,36.2+.3*cos(a)-5.65*sin(a)+RAISE))
parts['1.75-B']=pose(M.cylinder(12.1,25.5,25.5,192).rotate((-90,0,0)).translate((0,-6.05,0)))
parts['plug']=pose(box(13,10,14,-32,0,-7))
parts['speaker']=box(7,30,20.2,58.5,-98.5,15)
parts['lead']=box(3,6,3,58.5,-116.5,23.6)
parts['DC loop']=box(55,72,7,-23.5,-132,19.6)
parts['DC strain relief']=box(11,29,11,0,-108.5,17.6)
parts['left lane']=box(8,162,8,-47,-15,19.1)
parts['AC']=box(30,68,18,0,100,14.1)
parts['USB lane']=box(8,179,8,46,-30,41)
for k,l in combinations(parts,2):
    if {k,l}=={'DC loop','DC strain relief'}:continue
    v=(parts[k]^parts[l]).volume()
    assert v < 1e-5, (k,l,v)
print('Fit checked for',len(parts),'objects')

# Sweep the shell and each protrusion separately, in the direction of the backrest.
# Approximate the button locations per ZenGadget/Kage; allow larger-than-life mic zones.
from math import pi,dist
lift=(0,60*sin(a),60*cos(a))
def sweep(obj):
    return M.batch_hull([obj,obj.translate(lift)])
def check_path(name,obj):
    path=sweep(obj)
    for k in ('tray','lid','PC','speaker','left','right'):
        assert (path^parts[k]).volume()<1e-5,(name,k)
def radial(r,h,d,angle,offset):
    return pose(M.cylinder(h,d,d,72).translate((0,0,r)).rotate((0,180-angle,0)).translate((0,offset,0)))
check_path('shell',parts['1.75-B'])
check_path('elbow',parts['plug'])
front=pose(M.cylinder(12,21.88,21.88,144).rotate((90,0,0)).translate((0,-6.05,0)))
check_path('front',front)
assert sweep(front).min_gap(parts['tray'],2)>.8
assert parts['plug'].min_gap(parts['lid'],4)>2
for shoulder in (55.3,124.7):
    button=radial(25.4,1.3,2.35,shoulder,1.5)
    check_path('button',button)
    assert sweep(button).min_gap(parts['tray'],4)>2.8
for angle in range(48,133,3):
    mic=radial(25.2,7,2.4,-angle,0)
    check_path('mic keepout',mic)
    assert sweep(mic).min_gap(parts['tray'],2)>1.2
print('Clear: 60 mm release along backrest (estimated controls, left mic band and elbow).')
# Simulated centreline of a loose turn around both posts, 48 mm pitch.
# The inflated swept volume bounds a 5 mm diameter cord with extra clearance.
def loop(side):
    path=[]
    for j in range(2):
        for i in range(19):
            u=pi*i/18
            path.append((side*(66.5-(-1)**j*18.5*cos(u)),(-1)**j*(POST_CENTER+18.5*sin(u)),34+6*j+4*i/18))
    path=[(side*48,-24,32)]+path+[(side*48,24,46)]
    for v,w in zip(path,path[1:]):
        cord=M.batch_hull([M.sphere(3,16).translate(t) for t in (v,w)])
        for k in ('left','right','power','PC','beam1','beam-1'):
            assert (cord^parts[k]).volume()<1e-5,k
    return sum(dist(v,w) for v,w in zip(path,path[1:]))-dist(path[0],path[-1])
print('Extra length per example turn, mm:',[round(loop(s),1) for s in (-1,1)])
# Keep the normal position fixed to the backrest and slide the shell in its own plane.
# The convex hull is the exact swept solid for the translating cylindrical envelope.
def lateral_stop(side, up, travel):
    shell=parts['1.75-B'].translate((0,up*sin(a),up*cos(a)))
    path=M.batch_hull([shell,shell.translate((side*travel,0,0))])
    return (parts['tray']^path).volume()>1e-6

def threshold(predicate):
    low,high=0,30
    assert not predicate(low) and predicate(high)
    for _ in range(15):
        mid=(low+high)/2
        if predicate(mid):
            high=mid
        else:
            low=mid
    return high

for direction in (-1,1):
    play=threshold(lambda x:lateral_stop(direction,5,x))
    rise=threshold(lambda z:not lateral_stop(direction,z,34))
    print('Left' if direction<0 else 'Right','travel after 5 mm lift / lift to pass ear:',
          round(play,2),round(rise,2),'mm')
    assert rise >= (15 if direction<0 else 22) and play < (3.5 if direction<0 else 1.5)

# Model flexible leads with short straight sections and a rounded envelope.
def check_cord(points,radius,ignore):
    for p,q in zip(points,points[1:]):
        segment=M.batch_hull([M.sphere(radius,24).translate(t) for t in (p,q)])
        for name,obj in parts.items():
            if name not in ignore:
                assert (segment^obj).volume()<1e-5,(name,p,q)

speaker_path=[(49,-129,61),(54,-119,56),(58,-117,44),(58,-118,29),(58,-113,25)]
check_cord(speaker_path,1.4,('speaker','lead','1.75-B'))
check_cord([(10,-137,44),(10,-127,44),(17,-114,46),(33,-104,45),
            (46,-80,45),(47,-52,36),(48,-24,32)],2.5,('plug','USB lane'))
dc_turn=[(-23.5+23.5*cos(i*pi/24),-139-23.5*sin(i*pi/24),23.1) for i in range(25)]
check_cord([(0,-111,23.1),(0,-125,23.1)]+dc_turn+[(-47,-100,23.1),
            (-47,-61,25),(-48,-24,32)],3,('DC loop','DC strain relief','left lane'))
print('Front cable routes clear. Approx. speaker route (mm):',
      round(sum(dist(p,q) for p,q in zip(speaker_path,speaker_path[1:])),1))
