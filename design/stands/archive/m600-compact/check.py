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
a=radians(22)
def pose(obj):
    return obj.translate((0,.4,-.3)).rotate((-22,0,0)).translate((DIAL_X,DIAL_Y,36.2+.3*cos(a)-5.65*sin(a)+RAISE))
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
