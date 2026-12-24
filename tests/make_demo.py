"""Makes tests/images/demo.img.gz: invented photos, films, sound and documents, deleted. For the pictures of the windows and to test the preview. Linux, root, needs ntfs-3g and ffmpeg."""
import gzip, io, os, random, shutil, struct, subprocess, tempfile, zipfile
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'images'); tmp = tempfile.mkdtemp(); mnt = tmp + '/mnt'; os.makedirs(mnt)
run = lambda *a: subprocess.run(a, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
R = random.Random(11)
SKY = [((60, 130, 210), (190, 225, 245)), ((250, 160, 90), (255, 225, 170)), ((120, 170, 220), (230, 240, 250)), ((40, 60, 120), (200, 120, 140)), ((90, 180, 200), (235, 245, 240))]
def photo(i, w=1600, h=1200):
    a = np.linspace(0, 1, h)[:, None, None]; t, b = map(np.array, SKY[i % 5]); x0 = .15 + .14 * i
    im = Image.fromarray(np.broadcast_to(t * (1 - a) + b * a, (h, w, 3)).astype('uint8')); d = ImageDraw.Draw(im); d.ellipse((w * x0, h * .12, w * x0 + 150, h * .12 + 150), fill=(255, 244, 200))
    for k, c in enumerate([(70, 110, 120), (45, 85, 90), (25, 55, 60)]):
        y = h * (.5 + .12 * k); d.polygon([(0, h)] + [(x, y + R.randint(-120, 60) // (k + 1)) for x in range(0, w + 100, 100)] + [(w, h)], fill=c)
    d.rectangle((0, h * .86, w, h), fill=(30, 110, 150)); return im.filter(ImageFilter.GaussianBlur(1.5))
def jpg(i):
    b = io.BytesIO(); e = Image.Exif(); e.get_ifd(0x8769)[0x9003] = '2026:08:%02d 18:%02d:10' % (i + 3, i * 7 + 5); photo(i).save(b, 'JPEG', quality=82, exif=e); return b.getvalue()
def media(name, *args):
    f = tmp + '/' + name; run('ffmpeg', '-y', *args, f); return open(f, 'rb').read()
photo(6, 1400, 800).save(tmp + '/pan.png')
pan = ('-loop', '1', '-i', tmp + '/pan.png', '-f', 'lavfi', '-i', 'sine=330:d=6', '-vf', "crop=640:360:x='60+t*90':y=300", '-t', '6', '-r', '25', '-pix_fmt', 'yuv420p')
song = ('-f', 'lavfi', '-i', "aevalsrc='0.5*sin(2*PI*330*t)*abs(sin(2*PI*0.7*t))*abs(sin(2*PI*2.3*t))':d=9")
def office(parts):
    b = io.BytesIO()
    with zipfile.ZipFile(b, 'w', zipfile.ZIP_DEFLATED) as z:
        for n, t in parts.items(): z.writestr(n, t)
    return b.getvalue()
LETTER = ['Dear Anna,', 'thank you for the wonderful week by the sea. The photos are on the USB stick, the ones from the boat too.', 'We found the recipe you asked for: tomatoes, feta, oregano and a lot of olive oil.', 'See you in the spring!', 'Nikos']
docx = office({'[Content_Types].xml': '<Types/>', 'word/document.xml': '<w:document><w:body>' + ''.join(f'<w:p><w:r><w:t>{l}</w:t></w:r></w:p>' for l in LETTER) + '</w:body></w:document>'})
xlsx = office({'[Content_Types].xml': '<Types/>', 'xl/sharedStrings.xml': '<sst>' + ''.join(f'<si><t>{l}</t></si>' for l in ('Travel budget', 'Tickets', 'Hotel', 'Food', 'Car', 'Total')) + '</sst>', 'xl/workbook.xml': '<workbook/>'})
def pdf():
    im = Image.new('RGB', (827, 1169), 'white'); d = ImageDraw.Draw(im); d.rectangle((90, 90, 520, 125), fill='#1d3f91')
    for i in range(24): d.rectangle((90, 190 + i * 36, 90 + R.randint(430, 640), 200 + i * 36), fill='#9aa5bb')
    b = io.BytesIO(); im.save(b, 'PDF', resolution=100); return b.getvalue()
webp = io.BytesIO(); photo(2, 900, 600).save(webp, 'WEBP', quality=80)
svg = b'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 120"><rect width="200" height="120" rx="20" fill="#2450ae"/><circle cx="70" cy="60" r="35" fill="#ffd06a"/><path d="M110 90L150 30L190 90z" fill="#46d3c1"/></svg>'
U = 'Users/Anna/'
FILES = [(U + 'Documents', 'Letter to Anna.docx', docx), (U + 'Documents', 'Travel budget.xlsx', xlsx), (U + 'Documents', 'Contract.pdf', pdf()), (U + 'Documents', 'Packing list.txt', b'For the trip:\r\n- tickets\r\n- passport\r\n- charger\r\n'),
         (U + 'Downloads', 'backup.zip', office({'photos/list.txt': 'one\ntwo', 'readme.txt': 'hello'})), (U + 'Downloads', 'logo.svg', svg),
         (U + 'Music', 'Recording.flac', media('a.flac', *song)), (U + 'Music', 'Demo 3.mp3', media('a.mp3', *song)),
         (U + 'Videos', 'Boat trip.mkv', media('a.mkv', *pan, '-c:v', 'libx264', '-crf', '26')), (U + 'Videos', 'By the sea.mp4', media('a.mp4', *pan, '-c:v', 'libx264', '-crf', '24', '-c:a', 'aac')),
         (U + 'Pictures', 'Cabin.webp', webp.getvalue()), (U + 'Pictures', 'Half gone.jpeg', jpg(5)[:42000])] + [(U + 'Pictures/Summer 2026', f'IMG_{803 + i:04}.jpg', jpg(i)) for i in range(6)]
img = tmp + '/demo.img'; open(img, 'wb').truncate(48 << 20); run('mkfs.ntfs', '-Q', '-F', img); run('ntfs-3g', '-o', 'streams_interface=windows', img, mnt)
T = 1798090000; ft = lambda t: int((t + 11644473600) * 1e7); ino = lambda p: os.stat(mnt + '/' + p).st_ino
def rec(i, p, name, t):
    n = name.encode('utf-16le'); l = (60 + len(n) + 7) // 8 * 8
    return (struct.pack('<IHHQQqqIIIIHH', l, 2, 0, i | 1 << 48, p | 1 << 48, 0, ft(t), 0x80000200, 0, 0, 0x20, len(n), 60) + n).ljust(l, b'\0')
for d, n, b in FILES: os.makedirs(f'{mnt}/{d}', exist_ok=True); open(f'{mnt}/{d}/{n}', 'wb').write(b); os.utime(f'{mnt}/{d}/{n}', (T - 9e6 + R.randint(0, 6000000),) * 2)
j = b''.join(rec(ino(f'{d}/{n}'), ino(d), n, T + k * 431) for k, (d, n, _) in enumerate(FILES)) + rec(70001, ino(U + 'Documents'), 'Old invoice.pdf', T + 8300) + rec(70002, ino(U + 'Pictures'), 'screenshot (4).png', T + 8400)
open(mnt + '/$UsnJrnl', 'wb').close(); open(mnt + '/$UsnJrnl:$J', 'wb').write(j); os.sync()
for d, n, _ in FILES: os.remove(f'{mnt}/{d}/{n}')
os.sync(); run('umount', mnt)
with open(img, 'rb') as f, gzip.GzipFile('', 'wb', 9, open(here + '/demo.img.gz', 'wb'), 0) as g: shutil.copyfileobj(f, g)
shutil.rmtree(tmp)
