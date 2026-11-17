# -*- coding: utf-8 -*-
# v8: 直接存角色 draw 里那几个可疑 SRV（77888 6144x4096 R16 = 极可能是 15 槽图集）
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log5.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
IDS = [77888, 16308, 16314, 79122, 245, 133]


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def main():
    rdc = os.environ.get('RDC_PATH')
    log('=== v8', rdc)
    cap = rd.OpenCaptureFile()
    cap.OpenFile(rdc, '', None)
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        return
    try:
        if not os.path.isdir(OUT_DIR):
            os.makedirs(OUT_DIR)
        for t in ctrl.GetTextures():
            num = int(str(t.resourceId).split('::')[-1])
            if num not in IDS:
                continue
            base = 'srv%d_%dx%d_%s' % (num, t.width, t.height, str(t.format.Name()))
            try:
                ts = rd.TextureSave()
                ts.resourceId = t.resourceId
                ts.destType = rd.FileType.DDS
                ctrl.SaveTexture(ts, os.path.join(OUT_DIR, base + '.dds'))
                log('  saved', base)
            except Exception as e:
                log('  err', base, e)
        # 缓冲区（可能是 atlas 参数）
        for num in (79122, 245, 133):
            try:
                res = rd.ResourceId.FromString('ResourceId::%d' % num)
                buf = ctrl.GetBufferData(res, 0, 4096)
                if buf:
                    with open(os.path.join(OUT_DIR, 'buf%d.bin' % num), 'wb') as f:
                        f.write(buf)
                    log('  buffer', num, len(buf), 'bytes')
            except Exception as e:
                log('  buffer err', num, e)
    finally:
        log('=== done ===')
        try:
            ctrl.Shutdown()
        except Exception:
            pass


try:
    main()
except Exception:
    log('FATAL', traceback.format_exc())
