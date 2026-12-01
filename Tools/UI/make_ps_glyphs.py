"""
LB/RB/LT/RT Xbox из листа Tools/UI/input_glyphs_ps_sheet.png (нарисован на тёмном фоне): вырезает кнопку по светлому
контуру, убирает фон и кладёт в Resources/UI/InputGlyphs/xbox/<контрол Input System>.png (их берёт InputGlyphs).
Остальной Xbox — input_glyphs_atlas (make_ui_sprites.py); кнопки PlayStation (папка ps5) вырезаны из этого же листа вручную.
Нужны numpy, scipy, Pillow. Запуск: python Tools/UI/make_ps_glyphs.py
"""
import numpy as np
from PIL import Image
from scipy import ndimage as nd
import os,sys
ROOT=os.path.abspath(os.path.join(os.path.dirname(__file__),'..','..'))
SHEET=os.path.join(ROOT,'Tools','UI','input_glyphs_ps_sheet.png')
OUT=os.path.join(ROOT,'Assets','Game','Resources','UI','InputGlyphs')
SCALE=0.62  # под размер кнопок PS из ps5/ (L2 ~118 px в ширину)
src=Image.open(SHEET).convert('RGB'); im=np.asarray(src).astype(np.float32)/255
lum=im.mean(axis=2)
mm=nd.binary_closing(nd.binary_opening(lum>115/255,iterations=1),iterations=3)
lab,_=nd.label(nd.binary_fill_holes(mm))
B={'xbox/leftTrigger':(253,418,1346,1491),'xbox/rightTrigger':(253,421,1543,1688),
 'xbox/leftShoulder':(289,388,1750,1918),'xbox/rightShoulder':(289,388,1957,2122)}
P=10
for name,(y0,y1,x0,x1) in B.items():
    y0-=P;y1+=P;x0-=P;x1+=P
    sub=lab[y0:y1,x0:x1]
    ids=[i for i in np.unique(sub) if i]
    m=np.isin(sub,ids)
    m=nd.binary_fill_holes(nd.binary_closing(m,iterations=4))
    m=nd.binary_dilation(m,iterations=3)
    d_in=nd.distance_transform_edt(m)
    a=np.clip(d_in/2.0,0,1)
    rgb=im[y0:y1,x0:x1]
    out=np.dstack([rgb,a]); out=(out*255+.5).astype(np.uint8)
    img=Image.fromarray(out,'RGBA')
    img=img.crop(img.getchannel('A').point(lambda v:255 if v>8 else 0).getbbox())
    img=img.resize((round(img.width*SCALE),round(img.height*SCALE)),Image.LANCZOS)
    w,h=img.size; padded=Image.new('RGBA',(w+4,h+4),(0,0,0,0)); padded.paste(img,(2,2))
    path=os.path.join(OUT,name+'.png'); os.makedirs(os.path.dirname(path),exist_ok=True); padded.save(path)
print('ok', len(B))
