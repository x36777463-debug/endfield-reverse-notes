"""
USM → MP4（用 ffmpeg 转码）
正确结构：'#METADATA END' 之后是数据块
  每块: u8@ + sig(3) + u32 BE total_size + 0x18 字节头 + payload(+0x20)
  第一个 @SFV 的 payload 以 DKIF(32字节 IVF头) 开头
"""
import struct, os, sys, re, subprocess

FFMPEG = r"D:\ef\ffmpeg\ffmpeg.exe"

def demux(path, outdir):
    d = open(path, 'rb').read()
    if d[:4] != b'CRID':
        return None, "not USM"
    os.makedirs(outdir, exist_ok=True)
    base = os.path.splitext(os.path.basename(path))[0]

    # 数据块起点：METADATA END 之后的第一个 '@'
    k = d.find(b'#METADATA END')
    pos = d.find(b'@', k if k >= 0 else 0x40)
    if pos < 0:
        return None, "no data block"

    audio = bytearray()
    # 扫描所有 @SFV，每块内部自带帧大小
    frames = []
    ivf_hdr = None
    n = len(d)
    for m in re.finditer(rb'@SFV', d):
        o = m.start()
        p = o + 0x20
        if p + 12 > n: continue
        if d[p:p+4] == b'DKIF':
            if ivf_hdr is None: ivf_hdr = d[p:p+32]
            p += 32
        if p + 12 > n: continue
        fs = struct.unpack_from('<I', d, p)[0]
        if fs < 16 or fs > 4*1024*1024: continue
        if p + 12 + fs > n: continue
        fr = d[p+12 : p+12+fs]
        if fr[0] & 0xC0 != 0x80:      # VP9 frame marker
            continue
        frames.append(fr)

    if not frames or not ivf_hdr:
        return None, f"frames={len(frames)} ivf={bool(ivf_hdr)}"

    ivf = os.path.join(outdir, base + '.ivf')
    hdr = bytearray(ivf_hdr)
    struct.pack_into('<I', hdr, 24, len(frames))
    with open(ivf, 'wb') as f:
        f.write(hdr)
        ts = 0
        for fr in frames:
            f.write(struct.pack('<IQ', len(fr), ts))
            f.write(fr)
            ts += 1

    adx = None
    if audio:
        adx = os.path.join(outdir, base + '.adx')
        open(adx, 'wb').write(audio)
    return dict(ivf=ivf, adx=adx, frames=len(frames)), None

def to_mp4(ivf, out_mp4):
    cmd = [FFMPEG, '-y', '-hide_banner', '-loglevel', 'error',
           '-f', 'ivf', '-i', ivf, '-c:v', 'libx264', '-preset', 'veryfast',
           '-crf', '23', '-pix_fmt', 'yuv420p', out_mp4]
    r = subprocess.run(cmd, capture_output=True, text=True)
    return r.returncode, (r.stderr or '')[:400]

if __name__ == '__main__':
    src = sys.argv[1]
    outdir = sys.argv[2] if len(sys.argv) > 2 else r'F:\ek_dump\mp4'
    info, err = demux(src, outdir)
    if err:
        print("拆包失败:", err); sys.exit(1)
    print("拆包:", info)
    mp4 = os.path.join(outdir, os.path.splitext(os.path.basename(src))[0] + '.mp4')
    rc, e = to_mp4(info['ivf'], mp4)
    print("ffmpeg rc =", rc, e if rc else '')
    if rc == 0 and os.path.exists(mp4):
        print(f"OK -> {mp4}  ({os.path.getsize(mp4)/1048576:.1f} MB)")
