"""Draws 20 numbered icon options into docs/icon-options.png; `icon_options.py N` makes FileRevive/app.ico from option N."""
import io, math, sys, glob, cairosvg
from PIL import Image, ImageDraw, ImageFont
def lg(i,a,b): return f'<linearGradient id="{i}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{a}"/><stop offset="1" stop-color="{b}"/></linearGradient>'
DEFS='<defs>'+lg('n','#4a7ce0','#1d3f91')+lg('d','#2a4f9f','#13295f')+lg('g','#ffe08a','#dc9316')+lg('s','#ffffff','#c5d2ea')+lg('t','#4fdcc9','#0f8480')+lg('c','#e08a55','#a34a22')+lg('a','#ffc64a','#d4660a')+lg('st','#d9cdb8','#9c8b70')+lg('p','#a97bf0','#5a2fb0')+lg('w','#a8703f','#6b4020')+'</defs>'
def R(x,y,w,h,f,r=4,o=1): return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{f}" opacity="{o}"/>'
def P(d,f='none',s='none',w=0,o=1): return f'<path d="{d}" fill="{f}" stroke="{s}" stroke-width="{w}" stroke-linecap="round" stroke-linejoin="round" opacity="{o}"/>'
def C(x,y,r,f,s='none',w=0,o=1): return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{f}" stroke="{s}" stroke-width="{w}" opacity="{o}"/>'
def G(t,x): return f'<g transform="{t}">{x}</g>'
def page(x,y,w,h,f='url(#s)',fold='#93abdb',lines='#7d98cf'):
    k=w*.32; l=''.join(R(x+w*.18,y+h*q,w*(.64 if q>.4 else .3),h*.07,lines,3) for q in (.2,.45,.62,.79))
    return P(f'M{x+8} {y}H{x+w-k}L{x+w} {y+k}V{y+h-8}q0 8-8 8H{x+8}q-8 0-8-8V{y+8}q0-8 8-8z',f)+P(f'M{x+w-k} {y}L{x+w} {y+k}H{x+w-k}z',fold)+l
def arrow(cx,cy,r,c,w): 
    return P(f'M{cx+r*math.cos(-.5)} {cy+r*math.sin(-.5)}A{r} {r} 0 1 0 {cx+r*math.cos(.6)} {cy+r*math.sin(.6)}','none',c,w)+P(f'M{cx+r+w*.5} {cy-r*1.05}V{cy-r*.05}H{cx+r*.05+w*.3}z',c)
def ammonite():
    o=''
    for i in range(30):
        t=i*.42; r=100*math.exp(-t*.135); s=max(5,r*.42)
        x=128+r*.86*math.cos(t+.4); y=128+r*.86*math.sin(t+.4)
        o+=G(f'translate({x:.1f} {y:.1f}) rotate({math.degrees(t+.4):.1f})',R(-s/2,-s/2,s,s*.92,'url(#g)' if i%4 else '#4fdcc9',s*.18))
    return o
def finger(cx,cy,c,w):
    return ''.join(P(f'M{cx-r} {cy+r*.75+10}V{cy}a{r} {r} 0 0 1 {2*r} 0v{r*.55+6}','none',c,w) for r in (14,30,46,62))
def bits(x,y,step,size,rows,c): return ''.join(R(x+i*step,y+j*step,size,size,c,size*.2) for j,row in enumerate(rows) for i,v in enumerate(row) if v=='1')
O=[]
A=lambda n,s:O.append((n,s))
A('Amber',P('M128 14C190 74 218 112 218 154a90 88 0 0 1-180 0C38 112 66 74 128 14z','url(#a)')+G('rotate(-12 128 150)',page(90,98,76,100,'#fff6dc','#eab75a','#d98a1c'))+P('M72 150q4-30 26-56','none','#fff',11,.65))
A('Ammonite',ammonite())
A('Amphora',P('M92 26h72v20q-8 10-8 26 44 22 44 74 0 44-46 76v12h-52v-12q-46-32-46-76 0-52 44-74 0-16-8-26z','url(#c)')+P('M96 58Q48 54 52 116M160 58q48-4 44 58','none','#a34a22',14)+R(84,20,88,16,'#c96a38',7)+bits(76,116,22,17,['10110','01101','11011'],'#ffe2b8')+R(66,192,124,9,'#6e2c10',4))
A('Tablet',P('M52 24h150q18 0 18 18l-8 60 10 40-6 74q0 16-18 16H58q-18 0-20-16l8-60-10-46 2-68q0-18 14-18z','url(#st)')+P('M150 24l-18 46 22 30-16 34','none','#6d5e47',8)+bits(68,84,26,17,['1011','0110','1101','1011'],'#5b4c36'))
A('Column',R(48,24,160,24,'url(#st)',6)+R(64,50,128,16,'#8c7b60',4)+''.join(R(78+i*36,70,28,110,'url(#s)' if i!=2 else 'url(#n)',4) for i in range(3))+bits(152,74,16,12,['10','11','01'],'#ffd978')+R(64,184,128,16,'#8c7b60',4)+R(44,204,168,28,'url(#st)',6))
A('Pyramid',''.join(R(128-(j+1)*22+i*44+2,28+j*40,40,36,['url(#g)','#f0bb4e','#e7a93a','#c98a22'][(i*3+j)%4] if (i,j)!=(2,3) else 'url(#t)',5) for j in range(5) for i in range(j+1)))
A('Excavation',page(84,20,88,130)+P('M14 128q34-22 60 0t54 0 54 0 60 0v88q0 20-20 20H34q-20 0-20-20z','url(#w)')+P('M14 172q34-18 60 0t54 0 54 0 60 0v44q0 20-20 20H34q-20 0-20-20z','#4f2d14')+bits(46,196,30,16,['101101'],'#ffd978'))
A('Brush',G('translate(-14 30)',page(30,60,104,130))+G('rotate(42 178 82)',R(166,-22,26,92,'url(#w)',12)+R(156,66,46,26,'url(#g)',4)+P('M156 92h46l8 56q-31 16-62 0z','#efe3cc')+P('M166 100v44M179 100v50M192 100v44','none','#c9b48c',5)))
A('Shovel',page(26,30,120,160)+G('rotate(38 170 128)',R(158,8,24,110,'url(#w)',8)+R(138,2,64,20,'#6b4020',10)+P('M132 112h76v52q-4 44-38 62-34-18-38-62z','url(#n)')+P('M170 128v64','none','#a9c4ff',8)))
A('Scarab',P('M70 104L30 80M66 144H22M74 180L38 212M186 104l40-24M190 144h44M182 180l36 32','none','#dc9316',13)+C(128,66,34,'url(#g)')+P('M128 88c50 0 66 34 66 72s-28 74-66 74-66-36-66-74 16-72 66-72z','url(#t)')+P('M128 92v140M64 130h128','none','#0a5c59',8)+bits(84,150,24,14,['101','011'],'#d6fff8')+C(113,58,6,'#5b3a06')+C(143,58,6,'#5b3a06'))
A('Coin',C(128,128,112,'url(#g)')+C(128,128,92,'none','#a8690c',7)+''.join(G(f'rotate({i*30} 128 128)',R(122,20,12,14,'#a8690c',2)) for i in range(12))+bits(84,72,24,20,['1110','1001','1110','1001','1110'],'#7d4b05'))
A('Chest',page(86,14,84,110)+P('M30 118q0-34 34-34h128q34 0 34 34v14H30z','url(#w)')+R(30,132,196,96,'url(#w)',12)+R(30,124,196,16,'url(#g)',4)+R(54,132,16,96,'url(#g)',2)+R(186,132,16,96,'url(#g)',2)+R(108,118,40,48,'url(#g)',8)+C(128,138,8,'#5b3a06')+R(124,140,8,16,'#5b3a06',3))
A('Hourglass',R(52,18,152,22,'url(#g)',9)+R(52,216,152,22,'url(#g)',9)+P('M70 40h116q0 54-46 88 46 34 46 88H70q0-54 46-88-46-34-46-88z','#dbe7ff')+P('M86 70h84q-10 28-42 50-32-22-42-50z','url(#n)')+bits(120,124,1,14,['1'],'#2f5fc4')+bits(121,148,1,14,['1'],'#2f5fc4')+bits(82,192,24,19,['1111'],'#2f5fc4')+bits(106,168,24,19,['11'],'#4a7ce0'))
A('Crystal',P('M128 14l84 70-84 158L44 84z','url(#p)')+P('M128 14l36 70-36 158-36-158z','#c9a6ff')+P('M44 84h168','none','#efe2ff',7)+bits(108,104,22,17,['11','10','11'],'#4a2596'))
A('Fossil disk',R(26,34,204,188,'url(#d)',26)+C(128,122,72,'url(#s)')+''.join(P(f'M{128+18*math.cos(t)} {122+18*math.sin(t)}Q{128+48*math.cos(t+.35)} {122+48*math.sin(t+.35)} {128+66*math.cos(t+.2)} {122+66*math.sin(t+.2)}','none','#b8892f',7) for t in [i*math.pi/6 for i in range(12)])+C(128,122,17,'url(#g)')+C(52,60,7,'#7fa0e6')+C(204,60,7,'#7fa0e6')+R(56,204,60,8,'#4fdcc9',4))
A('Magnifier',page(34,20,136,190)+C(152,142,58,'url(#n)')+C(152,142,43,'#0f1f49')+P('M192 186l38 40','none','#e8a92e',24)+arrow(150,144,21,'#ffd978',10))
A('Fingerprint',R(18,18,220,220,'url(#d)',50)+finger(128,112,'#ffd06a',13))
A('Disk scan',C(128,128,112,'url(#n)')+C(128,128,98,'url(#d)')+P('M128 128V30A98 98 0 0 1 222 100z','#ffd06a',o=.92)+C(128,128,34,'url(#s)')+C(128,128,13,'#16306f')+P('M66 178a80 80 0 0 0 124 0','none','#6d94e6',10))
A('Pieces',P('M36 24h94v208H52a16 16 0 0 1-16-16z','url(#t)')+P('M62 78h44M62 112h44M62 146h30','none','#fff',13)+''.join(R(140+i*30,24+r*30,25,25,'#22a89f',4,1-.14*i) for r,k in enumerate(['1111','1110','1101','1111','1011','1110','1100']) for i,v in enumerate(k) if v=='1'))
A('Restore',C(128,128,112,'url(#d)')+arrow(128,128,80,'#ffd06a',19)+page(92,80,72,96))
def png(i,size): return Image.open(io.BytesIO(cairosvg.svg2png(bytestring=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">{DEFS}{O[i][1]}</svg>'.encode(),output_width=size,output_height=size))).convert('RGBA')
if len(sys.argv)>1:
    k=int(sys.argv[1])-1; sizes=[16,20,24,32,40,48,64,128,256]; ims=[png(k,s) for s in sizes]; app=glob.glob('*/app.manifest')[0].split('/')[0]
    ims[-1].save(app+'/app.ico',sizes=[(s,s) for s in sizes],append_images=ims[:-1]); ims[-1].save('docs/icon.png')
F=lambda s:ImageFont.truetype('/usr/share/fonts/truetype/open-sans/OpenSans-Semibold.ttf',s)
W,H=300,330; im=Image.new('RGB',(W*5,H*4),'#eef1f6'); d=ImageDraw.Draw(im)
for i,(n,_) in enumerate(O):
    x,y=i%5*W,i//5*H; d.rounded_rectangle((x+8,y+8,x+W-8,y+H-8),16,fill='#ffffff'); d.rounded_rectangle((x+8,y+254,x+W-8,y+H-8),16,fill='#171b22')
    a=png(i,176); im.paste(a,(x+62,y+22),a); d.text((x+150,y+228),f'{i+1}  {n}',font=F(21),fill='#18202a',anchor='mm')
    px=x+62
    for s in (16,24,32,48): b=png(i,s); im.paste(b,(px,y+288-s//2),b); px+=s+18
im.save('docs/icon-options.png')
