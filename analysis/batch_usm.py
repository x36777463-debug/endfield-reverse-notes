"""批量把 USM 过场动画转成 MP4"""
import os, sys, glob, subprocess
sys.path.insert(0, r"F:\桌面\3\ek_nk51\analysis")
from usm2mp4 import demux, to_mp4

SRC = r"F:\ek_dump\videos\Data\Video\PC\Narrative\Cutscene"
OUT = r"F:\ek_dump\mp4_all"

files = sorted(glob.glob(os.path.join(SRC, "*.usm")))
print(f"共 {len(files)} 个过场动画\n")
os.makedirs(OUT, exist_ok=True)

ok = fail = 0
for i, f in enumerate(files, 1):
    base = os.path.splitext(os.path.basename(f))[0]
    mp4 = os.path.join(OUT, base + ".mp4")
    if os.path.exists(mp4):
        print(f"[{i}/{len(files)}] 跳过（已存在）{base}")
        ok += 1
        continue
    try:
        info, err = demux(f, OUT)
        if err:
            print(f"[{i}/{len(files)}] ✗ {base}: {err}")
            fail += 1
            continue
        rc, e = to_mp4(info['ivf'], mp4)
        try: os.remove(info['ivf'])
        except OSError: pass
        if rc == 0:
            print(f"[{i}/{len(files)}] ✓ {base}  {os.path.getsize(mp4)/1048576:.0f} MB  ({info['frames']} 帧)")
            ok += 1
        else:
            print(f"[{i}/{len(files)}] ✗ {base} ffmpeg rc={rc} {e[:120]}")
            fail += 1
    except Exception as ex:
        print(f"[{i}/{len(files)}] ✗ {base}: {ex}")
        fail += 1

print(f"\n完成: 成功 {ok}, 失败 {fail}")
print(f"输出: {OUT}")
