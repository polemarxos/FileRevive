"""Makes the small disk images of the tests: files are written by real drivers and then deleted. Run as root on Linux."""
import gzip, hashlib, io, os, random, shutil, struct, subprocess, sys, tempfile, zipfile
from PIL import Image
here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'images')
tmp = tempfile.mkdtemp(); mnt = os.path.join(tmp, 'mnt'); os.makedirs(mnt)
R = random.Random(7)
run = lambda *a: subprocess.run(a, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

def jpg(n, w=640, h=480):
    b = io.BytesIO(); e = Image.Exif(); e.get_ifd(0x8769)[0x9003] = '2024:08:%02d 14:33:10' % n
    Image.linear_gradient('L').resize((w, h)).convert('RGB').rotate(n * 9).save(b, 'JPEG', quality=80, exif=e); return b.getvalue()
def png():
    b = io.BytesIO(); Image.radial_gradient('L').resize((300, 200)).save(b, 'PNG'); return b.getvalue()
def pdf():
    b = io.BytesIO(); Image.linear_gradient('L').convert('RGB').save(b, 'PDF'); return b.getvalue()
def docx():
    b = io.BytesIO()
    with zipfile.ZipFile(b, 'w', zipfile.ZIP_DEFLATED) as z:
        for n in ('[Content_Types].xml', '_rels/.rels', 'word/document.xml'): z.writestr(zipfile.ZipInfo(n), bytes(R.randrange(256) for _ in range(3000)))
    return b.getvalue()
FILES = [('Pictures/Summer', 'Παραλία.jpg', jpg(12)), ('Pictures/Summer', 'IMG_0002.jpg', jpg(13)), ('Pictures', 'drawing.png', png()), ('Docs', 'Contract with a long name.pdf', pdf()),
         ('Docs', 'Letter.docx', docx()), ('Docs', 'tiny note.txt', b'only a few words'), ('Docs', 'data.bin', bytes(R.randrange(256) for _ in range(20000)))]
hashes = {}
def note(image, data): hashes.setdefault(image, []).append(hashlib.sha256(data).hexdigest())
def pack(image):
    with open(os.path.join(tmp, image), 'rb') as f, open(os.path.join(here, image + '.gz'), 'wb') as raw, gzip.GzipFile('', 'wb', 9, raw, 0) as g: shutil.copyfileobj(f, g)
def blank(image, mb):
    p = os.path.join(tmp, image); open(p, 'wb').truncate(mb << 20); return p

# NTFS: a compressed file, a second stream, an emptied Recycle Bin and a journal
p = blank('ntfs.img', 24); run('mkfs.ntfs', '-Q', '-F', p); run('ntfs-3g', '-o', 'streams_interface=windows,compression', p, mnt)
for d, n, b in FILES:
    os.makedirs(f'{mnt}/{d}', exist_ok=True); open(f'{mnt}/{d}/{n}', 'wb').write(b); note('ntfs.img', b)
os.makedirs(mnt + '/Packed'); os.setxattr(mnt + '/Packed', 'system.ntfs_attrib', struct.pack('<I', 0x800))
b = b'compressed text %d ' * 4000 + bytes(R.randrange(256) for _ in range(30000)) + bytes(100000); open(mnt + '/Packed/log.txt', 'wb').write(b); note('ntfs.img', b)
b = b'hidden words ' * 500; open(mnt + '/Docs/tiny note.txt:second', 'wb').write(b); note('ntfs.img', b)
ft = lambda t: int((t + 11644473600) * 1e7)
S = mnt + '/$RECYCLE.BIN/S-1-5-21-1'; os.makedirs(S); path = 'C:\\Users\\Μαρία\\Οικογένεια.jpg\0'; b = jpg(20)
open(S + '/$RABC123.jpg', 'wb').write(b); note('ntfs.img', b); open(S + '/$IABC123.jpg', 'wb').write(struct.pack('<qqqi', 2, len(b), ft(1766500000), len(path)) + path.encode('utf-16le'))
b = jpg(21); open(S + '/$RQQQQQQ.jpg', 'wb').write(b); note('ntfs.img', b)
ino = lambda x: os.stat(mnt + '/' + x).st_ino
def rec(i, parent, name, reason, t):
    n = name.encode('utf-16le'); l = (60 + len(n) + 7) // 8 * 8
    return (struct.pack('<IHHQQqqIIIIHH', l, 2, 0, i | 1 << 48, parent | 1 << 48, 0, ft(t), reason, 0, 0, 0x20, len(n), 60) + n).ljust(l, b'\0')
q, sid = ino('$RECYCLE.BIN/S-1-5-21-1/$RQQQQQQ.jpg'), ino('$RECYCLE.BIN/S-1-5-21-1')
j = rec(q, ino('Pictures'), 'Renamed by the bin.jpg', 0x1000, 1766560000) + rec(q, sid, '$RQQQQQQ.jpg', 0x80002000, 1766560000) + rec(ino('Docs/data.bin'), ino('Docs'), 'data.bin', 0x80000200, 1766570000) + \
    rec(9999, ino('Docs'), 'gone forever.txt', 0x80000200, 1766570060) + rec(q, sid, '$RQQQQQQ.jpg', 0x80000200, 1766570100)
open(mnt + '/$UsnJrnl', 'wb').close(); open(mnt + '/$UsnJrnl:$J', 'wb').write(j.ljust(4096, b'\0'))
open(mnt + '/kept.txt', 'wb').write(b'this one is not deleted'); os.sync()
for d in ('Pictures', 'Docs', 'Packed', '$RECYCLE.BIN/S-1-5-21-1'): shutil.rmtree(f'{mnt}/{d}')
os.sync(); run('umount', mnt); pack('ntfs.img')
# the same after a quick format
shutil.copy(p, os.path.join(tmp, 'formatted.img')); run('mkfs.ntfs', '-Q', '-F', os.path.join(tmp, 'formatted.img')); pack('formatted.img')

for image, mb, bits in (('fat16.img', 20, '16'), ('fat32.img', 40, '32')):
    p = blank(image, mb); run('mkfs.fat', '-F' + bits, p, *(['-s', '1'] if bits == '32' else []))
    for d in ('Pictures', 'Pictures/Summer', 'Docs'): run('mmd', '-i', p, '::' + d)
    for d, n, b in FILES:
        n = n.replace('Παραλία', 'Beach at noon'); f = os.path.join(tmp, n); open(f, 'wb').write(b); run('mcopy', '-i', p, f, '::' + d + '/'); note(image, b)
    run('mdeltree', '-i', p, '::Pictures', '::Docs'); pack(image)

p = blank('exfat.img', 20); run('mkfs.exfat', p); loop = subprocess.check_output(['losetup', '-f', '--show', p], text=True).strip(); run('mount.exfat-fuse', loop, mnt)
for d, n, b in FILES:
    os.makedirs(f'{mnt}/{d}', exist_ok=True); open(f'{mnt}/{d}/{n}', 'wb').write(b); note('exfat.img', b)
os.sync(); shutil.rmtree(mnt + '/Pictures'); shutil.rmtree(mnt + '/Docs'); os.sync(); run('umount', mnt); run('losetup', '-d', loop); pack('exfat.img')
hashes['formatted.img'] = hashes['ntfs.img']
open(os.path.join(here, 'hashes.txt'), 'w').write(''.join(f'{i} {h}\n' for i in hashes for h in hashes[i]))
shutil.rmtree(tmp)
