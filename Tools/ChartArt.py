"""Regenerate original chart artwork. Only needed when editing these assets."""
from pathlib import Path
import math,random
from PIL import Image,ImageDraw,ImageFilter
out=Path(__file__).resolve().parents[1]/'Source'/'Client'/'Chart';out.mkdir(exist_ok=True)
rand=random.Random(1443)
# Small seamless wave strokes over a daylight-blue sea.
s=512; sea=Image.new('RGB',(s,s),'#64b7e2');draw=ImageDraw.Draw(sea,'RGBA')
for _ in range(700):
 x,y=rand.randrange(s),rand.randrange(s); r=rand.randrange(5,55)
 draw.ellipse((x-r*1.6,y-r,x+r*1.6,y+r),rand.choice([(205,242,255,9),(29,119,188,9),(28,161,205,12)]))
sea=sea.filter(ImageFilter.GaussianBlur(5));draw=ImageDraw.Draw(sea,'RGBA')
for _ in range(510):
 x,y=rand.randrange(s),rand.randrange(s); r=rand.randrange(4,23)
 draw.arc((x-r,y-3,x+r,y+3),15,153,fill=rand.choice([(210,249,255,38),(42,130,193,32),(238,252,255,32)]),width=rand.randrange(1,3))
sea.save(out/'Ocean.png')
ink='#11354a';cream='#fff4cf';gold='#ffad48';white='#ffffff'
def start():
 global pic,d
 pic=Image.new('RGBA',(256,256));d=ImageDraw.Draw(pic)
def save(n):pic.resize((96,96),Image.Resampling.LANCZOS).save(out/(n+'.png'))
def poly(p,c,b=ink,w=8):
 d.polygon(p,fill=c);d.line(p+[p[0]],fill=b,width=w,joint='curve')
def oval(r,c,b=ink,w=7):d.ellipse(r,fill=c,outline=b,width=w)
start();oval((14,24,241,232),'#3684af70',None,0)
for x in [24,206]:
 d.rounded_rectangle((x,80,x+26,188),radius=12,fill='#f4a149',outline=ink,width=7)
 d.line((x+2,111,x+24,111),ink,6);d.line((x+3,165,x+23,165),ink,6)
poly([(128,8),(182,51),(207,109),(196,185),(160,229),(96,229),(60,185),(49,109),(74,51)],'#a95e3d',ink,10)
poly([(128,20),(174,58),(196,112),(187,177),(158,211),(98,211),(69,177),(60,112),(82,58)],cream,ink,6)
poly([(128,39),(170,78),(175,146),(156,194),(100,194),(81,146),(86,78)],'#dd9850',ink,6)
for y in (87,111,135,159):d.line((90,y,166,y),fill='#ad6442',width=5)
d.rounded_rectangle((90,153,166,217),radius=14,fill='#3f8190',outline=ink,width=7);d.line((103,183,152,183),cream,9);d.line((114,225,114,244),ink,10);d.line((142,225,142,244),ink,10);save('Ship')
start();poly([(128,11),(235,151),(176,151),(171,195),(154,218),(128,226),(102,218),(85,195),(80,151),(21,151)],white,white);save('Arrow')
start();poly([(128,12),(222,115),(161,101),(128,73),(95,101),(34,115)],white,white);save('Course')
start();oval((9,9,247,247),None,white,10);save('Ring')
start();poly([(128,240),(51,140),(39,89),(58,48),(94,22),(162,22),(198,48),(217,89),(205,140)],white,white);save('Pin')
start();oval((13,51,244,210),'#57aabc77','#d4fff6',7);oval((21,63,236,200),'#fbd186');oval((56,70,201,166),'#88bd69');oval((63,26,157,130),'#33947a');oval((114,37,207,126),'#6cc26e');save('Island')
start();poly([(30,76),(166,32),(224,179),(84,230)],'#cf854e',ink,11);poly([(30,76),(166,32),(182,77),(48,120)],'#ffcd82');poly([(84,230),(224,179),(211,142),(70,190)],'#e8a86d');d.line((87,117,108,168),ink,9);d.line((134,97,155,154),ink,9);save('Wood')
start();poly([(67,114),(102,80),(123,76),(148,37),(200,69),(174,111),(173,147),(116,225),(34,173)],'#c1f7fa',ink,10);poly([(142,36),(162,7),(223,47),(200,77)],'#fc7454');poly([(76,116),(154,164),(123,207),(44,160)],'#4184cd');d.line((79,126,112,97),white,10);save('Bottle')
