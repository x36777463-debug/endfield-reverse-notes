"""
USM → IVF + ADX 拆包器（纯 Python）
USM 结构：CRID 头 + 若干块，每块：
   0x00  u32 signature  "@SFV"/"@SFA"/...
   0x04  u32 block_size（含 0x20 头）
   0x20  payload（video/audio 各有 0x20 字节子头）
"""
import struct, sys, os

def demux(path, outdir):
    d = open(path, 'rb').read()
    if d[:4] != b'CRID':
        return None
    os.makedirs(outdir, exist_ok=True)
    base = os.path.splitext(os.path.basename(path))[0]

    # 找 IVF 头（DKIF）
    ivf_off = d.find(b'DKIF')
    ivf_hdr = None
    if ivf_off >= 0 and ivf_off + 32 <= len(d):
        ivf_hdr = bytearray(d[ivf_off:ivf_off+32])

    video_frames = []
    audio = bytearray()

    pos = 0
    n = len(d)
    while pos + 0x20 <= n:
        sig = d[pos:pos+4]
        if sig[:1] != b'@':
            pos += 1
            continue
        size = struct.unpack_from('<I', d, pos+4)[0]
        if size < 0x20 or pos + size > n:
            pos += 4
            continue
        payload = d[pos+0x20: pos+size]
        if sig == b'@SFV' and len(payload) > 0x20:
            frame = payload[0x20:]
            if len(frame) > 2 and frame[:4] != b'\x00\x00\x00\x00':
                video_frames.append(frame)
        elif sig == b'@SFA' and len(payload) > 0x20:
            audio += payload[0x20:]
        pos += size

    # 写 IVF
    ivf_path = os.path.join(outdir, base + '.ivf')
    if video_frames and ivf_hdr:
        hdr = bytearray(ivf_hdr)
        struct.pack_into('<I', hdr, 24, len(video_frames))   # frame count
        with open(ivf_path, 'wb') as f:
            f.write(hdr)
            ts = 0
            for fr in video_frames:
                f.write(struct.pack('<IQ', len(fr), ts))
                f.write(fr)
                ts += 1
    # 写 ADX
    adx_path = os.path.join(outdir, base + '.adx')
    if audio:
        open(adx_path, 'wb').write(audio)

    return dict(ivf=ivf_path if video_frames else None,
                adx=adx_path if audio else None,
                frames=len(video_frames), audio=len(audio))

if __name__ == '__main__':
    src = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else r'F:\ek_dump\usm_out'
    r = demux(src, out)
    print(r)
