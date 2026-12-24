"""Draws the icon options into docs/icon-options.png; `make_icon.py a` also writes LostTrace/app.ico from option a."""
import io, sys, cairosvg
from PIL import Image, ImageDraw, ImageFont
DEFS='''<defs>
<linearGradient id="n" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3f6fd1"/><stop offset="1" stop-color="#1d3f91"/></linearGradient>
<linearGradient id="nd" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#2a53ad"/><stop offset="1" stop-color="#16306f"/></linearGradient>
<linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ffd978"/><stop offset="1" stop-color="#e09a1c"/></linearGradient>
<linearGradient id="s" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#c9d5ec"/></linearGradient>
<linearGradient id="t" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#46d3c1"/><stop offset="1" stop-color="#128a86"/></linearGradient></defs>'''
def dots(x0,y0,cols,rows,step,size,c):
    # a file that falls apart into pieces towards the right
    keep=['11111','11110','11101','11110','11011','11100']
    return ''.join(f'<rect x="{x0+i*step}" y="{y0+r*step}" width="{size}" height="{size}" rx="3" fill="{c}" opacity="{1-.13*i}"/>' for r in range(rows) for i in range(cols) if keep[r%6][i%5]=='1')
def finger(cx,cy,c,w):
    out=''
    for k,r in enumerate((14,30,46,62)):
        out+=f'<path d="M{cx-r} {cy+r*.75+10}V{cy}a{r} {r} 0 0 1 {2*r} 0v{r*.55+6}" fill="none" stroke="{c}" stroke-width="{w}" stroke-linecap="round"/>'
    return out
OPT={
'a':f'''<path d="M34 22h92l44 44v168H50a16 16 0 0 1-16-16z" fill="url(#s)"/><path d="M126 22l44 44h-44z" fill="#9db4e0"/>
<circle cx="150" cy="142" r="58" fill="url(#n)"/><circle cx="150" cy="142" r="43" fill="#0f1f49"/><path d="M190 186l40 42" stroke="url(#g)" stroke-width="24" stroke-linecap="round"/>
<path d="M172 137a24 24 0 1 0-4 20" fill="none" stroke="#ffd978" stroke-width="11" stroke-linecap="round"/><path d="M178 116v25h-25z" fill="#ffd978"/>''',
'b':f'''<rect x="20" y="20" width="216" height="216" rx="50" fill="url(#nd)"/>{finger(128,112,'#ffd06a',13)}''',
'c':f'''<circle cx="128" cy="128" r="112" fill="url(#n)"/><circle cx="128" cy="128" r="98" fill="url(#nd)"/><path d="M128 128L128 30A98 98 0 0 1 222 100z" fill="#ffd06a" opacity=".9"/><circle cx="128" cy="128" r="34" fill="url(#s)"/><circle cx="128" cy="128" r="13" fill="#16306f"/>
<path d="M66 178a80 80 0 0 0 124 0" fill="none" stroke="#6d94e6" stroke-width="10" stroke-linecap="round"/>''',
'd':f'''<path d="M36 24h94v208H52a16 16 0 0 1-16-16z" fill="url(#t)"/>{dots(140,24,4,7,30,24,'#22a89f')}<path d="M62 78h50M62 112h50M62 146h34" stroke="#fff" stroke-width="13" stroke-linecap="round"/>''',
}
def png(k,size): return Image.open(io.BytesIO(cairosvg.svg2png(bytestring=f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256">{DEFS}{OPT[k]}</svg>'.encode(),output_width=size,output_height=size))).convert('RGBA')
if __name__=='__main__':
    if len(sys.argv)>1:
        k=sys.argv[1]; sizes=[16,20,24,32,40,48,64,128,256]
        ims=[png(k,s) for s in sizes]; ims[-1].save('LostTrace/app.ico',sizes=[(s,s) for s in sizes],append_images=ims[:-1]); ims[-1].save('docs/icon.png')
    f=lambda s:ImageFont.truetype('/usr/share/fonts/truetype/open-sans/OpenSans-Semibold.ttf',s)
    sheet=Image.new('RGB',(1200,560),'#f6f8fa'); d=ImageDraw.Draw(sheet); d.rectangle((0,360,1200,560),fill='#14171d')
    for i,(k,t) in enumerate(zip('abcd',['1  Φακός που επαναφέρει','2  Αποτύπωμα','3  Δίσκος που σαρώνεται','4  Αρχείο από κομμάτια'])):
        x=i*300; im=png(k,190); sheet.paste(im,(x+55,40),im); d.text((x+150,275),t,font=f(22),fill='#18202a',anchor='mm')
        for y,c in ((312,0),(420,1)):
            px=x+40
            for s in (16,24,32,48,64) if c else (16,24,32):
                im=png(k,s); sheet.paste(im,(px,y+(32-s if s<=32 else 0)//2),im); px+=s+16
    sheet.save('docs/icon-options.png')
