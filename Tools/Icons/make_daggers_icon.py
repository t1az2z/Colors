"""
Иконка кинжалов (Assets/Game/Art/UI/Icons/Daggers.png): два жёлтых кинжала крест-накрест в стиле иконок концепта,
как модель (make_daggers): каменная гарда с загнутыми концами и жёлтым ромбом, тёмная рукоять, шестигранное навершие.
Заглушка до настоящего арта. Запуск: python Tools/Icons/make_daggers_icon.py Assets/Game/Art/UI/Icons/Daggers.png
"""
import math, sys
from PIL import Image, ImageDraw, ImageFilter
S=4; W=256*S
img=Image.new('RGBA',(W,W),(0,0,0,0))
OUT=(52,38,40,255)
def rot(p,ang,c):
    a=math.radians(ang); x,y=p[0]-c[0],p[1]-c[1]
    return (c[0]+x*math.cos(a)-y*math.sin(a), c[1]+x*math.sin(a)+y*math.cos(a))
def dagger(d, cx, cy, ang):
    # local coords: blade points up (-y). units in px of 256 grid
    def P(pts): return [rot((cx+x*S/1, cy+y*S/1),ang,(cx,cy)) for x,y in pts]
    def poly(pts, fill, outline=True, w=7):
        pp=P([(x*S,y*S) for x,y in pts])
        pp=[(cx+(px-cx)/S*1, cy+(py-cy)/S*1) for px,py in pp]
        d.polygon(pp, fill=fill)
        if outline: d.line(pp+[pp[0]], fill=OUT, width=w*S//2, joint='curve')
    L=lambda pts: [(x,y) for x,y in pts]
    # blade (leaf): from guard y=10 to tip y=-120
    blade=[(-13,6),(-19,-30),(-14,-70),(0,-118),(14,-70),(19,-30),(13,6)]
    poly(blade,(242,194,48,255))
    poly([(0,6),(0,-112),(14,-70),(19,-30),(13,6)],(201,150,26,255),outline=False)
    poly([(-3,-4),(-12,-32),(-9,-66),(-2,-100),(-3,-40)],(255,232,140,255),outline=False)
    d.line([pp for pp in [(cx,cy+0),(cx,cy)]],fill=OUT)
    poly(blade,(0,0,0,0)) if False else None
    # redraw outline of blade
    pp=[rot((cx+x*S,cy+y*S),ang,(cx,cy)) for x,y in blade]
    d.line(pp+[pp[0]],fill=OUT,width=7*S//2,joint='curve')
    # guard: stone, arms flare up and curl down, a yellow diamond in the middle
    STONE=(128,120,113,255)
    poly([(-38,0),(-34,-12),(-24,-4),(24,-4),(34,-12),(38,0),(34,14),(28,8),(18,4),(-18,4),(-28,8),(-34,14)],STONE)
    poly([(0,-12),(13,2),(0,16),(-13,2)],STONE)
    poly([(0,-5),(7,2),(0,9),(-7,2)],(255,198,31,255),w=4)
    # grip
    poly([(-8,14),(8,14),(8,52),(-8,52)],(74,59,61,255))
    for y in (22,33,44):
        poly([(-10,y-2),(10,y-5),(10,y+1),(-10,y+4)],(96,76,76,255),w=4)
    # pommel: hexagon of stone with a yellow diamond
    poly([(-8,52),(8,52),(15,61),(8,70),(-8,70),(-15,61)],STONE)
    poly([(0,56),(5,61),(0,66),(-5,61)],(255,198,31,255),w=3)
d=ImageDraw.Draw(img)
c=W/2
dagger(d, c-30*S, c+22*S, 30)
dagger(d, c+30*S, c+22*S, -30)
img=img.resize((256,256),Image.LANCZOS)
bbox=img.getbbox(); print(bbox)
# centre
canvas=Image.new('RGBA',(256,256),(0,0,0,0))
crop=img.crop(bbox); w,h=crop.size
sc=min(236/w,236/h,1.0)
crop=crop.resize((int(w*sc),int(h*sc)),Image.LANCZOS)
canvas.paste(crop,((256-crop.size[0])//2,(256-crop.size[1])//2))
canvas.save(sys.argv[1])
