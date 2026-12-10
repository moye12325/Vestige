# Original generated Bayer CFA DNG. Not a camera compatibility or image quality fixture.
import struct
from pathlib import Path
import sys

def generate(path):
    width, height = 128, 96
    entries = []
    def shorts(tag, *v): entries.append((tag, 3, len(v), struct.pack('<'+'H'*len(v), *v)))
    def long(tag, v): entries.append((tag, 4, 1, struct.pack('<I', v)))
    def data(tag, *v): entries.append((tag, 1, len(v), bytes(v)))
    def text(tag, v):
        v = v.encode('ascii') + b'\0'
        entries.append((tag, 2, len(v), v))
    long(256,width); long(257,height); shorts(258,16); shorts(259,1); shorts(262,32803)
    text(271,'Vestige'); text(272,'Synthetic CFA'); long(273,0); shorts(274,1)
    shorts(277,1); long(278,height); long(279,width*height*2); shorts(284,1)
    shorts(33421,2,2); data(33422,0,1,1,2); data(50706,1,4,0,0); data(50707,1,1,0,0)
    text(50708,'Vestige Synthetic CFA'); long(50717,4095); shorts(50778,21)
    entries.append((50721,10,9,b''.join(struct.pack('<ii',v,1) for v in [1,0,0,0,1,0,0,0,1])))
    entries.sort()
    offset = 8+2+len(entries)*12+4
    pixels = offset+sum((len(d)+1)&~1 for _,_,_,d in entries if len(d)>4)
    entries = [(t,typ,n,struct.pack('<I',pixels) if t==273 else d) for t,typ,n,d in entries]
    header = b'II'+struct.pack('<HIH',42,8,len(entries))
    extra=b''
    for tag,typ,count,d in entries:
        value = d.ljust(4,b'\0') if len(d)<=4 else struct.pack('<I',offset+len(extra))
        header += struct.pack('<HHI',tag,typ,count)+value
        if len(d)>4: extra += d + (b'\0' if len(d)%2 else b'')
    raster=b''.join(struct.pack('<H',500+(x*17+y*11)%3000) for y in range(height) for x in range(width))
    Path(path).write_bytes(header+struct.pack('<I',0)+extra+raster)

if __name__=='__main__': generate(sys.argv[1])
