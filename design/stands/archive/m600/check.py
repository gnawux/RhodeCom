from m600 import *
import itertools
parts=dict(front=beam().translate((0,-41.5,1)),rear=beam().translate((0,41.5,1)),rest=beam(False).translate((0,154,1)),stage=audio().translate((0,-82,1)),pc=box(145.5,149.9,48.4,z=78),psu=box(76.1,160,26.2,0,102,10))
for s in [-1,1]:
    parts['frame%i'%s]=upright().translate((64*s,0,0))
    for h in [-1,1]:
        parts['pad%i%i'%(s,h)]=box(9,18,1,s*64,h*45,77)
    for y in [41.5,154]:
        parts['rubber%i%s'%(s,y)]=box(14,18,1,s*26,y,9)
ang=radians(22)
def dial(m):
    return m.translate((0,.4,-.3)).rotate((-22,0,0)).translate((-16,-82,36.2+.3*cos(ang)-5.65*sin(ang)))
parts['screen']=dial(M.cylinder(12.1,25.5,25.5,192).rotate((-90,0,0)).translate((0,-6.05,0)))
parts['usb']=dial(box(13,10,14,-32,0,-7))
parts['speaker']=box(30,12,20,31,-84,19)
parts['dc-turn']=box(63,79,13,23.5,-17.5,16.6)
parts['dc-right']=box(8,131,8,47,87.5,19.1)
parts['usb-left']=box(7,150,7,-47,5,27)
for a,b in itertools.combinations(parts,2):
    vol=(parts[a]^parts[b]).volume()
    assert vol < 1e-6,(a,b,vol)
print('tested',len(parts),'solids')
for name,m in [('F',frame()),('G',beam()),('H',beam(False)),('J',audio())]:
 excess=[]
 for i in range(1,int(m.bounding_box()[-1]*5)):
  layer=m.slice(i*.2+.001)
  below=m.slice(i*.2-.199)
  dif=layer-below.offset(.21)
  if dif.area()>.005:excess.append((round(i*.2,1),round(dif.area(),2)))
 print(name,'overhangs >46°',len(excess),excess[:8])
