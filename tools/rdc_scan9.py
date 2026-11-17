# -*- coding: utf-8 -*-
# v9: 扫多个 capture：对每张 R16/R32/R8 大图取数据算非零比例，有内容才存图。
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_scan_log3.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def scan(path):
    log('--- capture', os.path.basename(path))
    cap = rd.OpenCaptureFile()
    if cap.OpenFile(path, '', None) != rd.ResultCode.Succeeded:
        log('   open fail')
        return
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        log('   no ctrl')
        return
    try:
        for t in ctrl.GetTextures():
            nm = str(t.format.Name())
            if 'R16' not in nm and 'R32' not in nm and 'R8' not in nm:
                continue
            if t.arraysize > 1 or t.width * t.height < 512 * 512:
                continue
            try:
                data = ctrl.GetTextureData(t.resourceId, rd.Subresource())
            except Exception as e:
                log('   data err', t.resourceId, e)
                continue
            if not data:
                continue
            n = len(data)
            nonzero = sum(1 for i in range(0, n, max(1, n // 4096)) if data[i] != 0)
            total = len(range(0, n, max(1, n // 4096)))
            ratio = nonzero / float(total)
            log('   %dx%d %s id=%s bytes=%d sampledNonZero=%.3f' % (t.width, t.height, nm, str(t.resourceId), n, ratio))
            if 0.01 < ratio < 0.995:
                base = 'cap_%dx%d_%s_%s' % (t.width, t.height, nm, str(t.resourceId).split('::')[-1])
                try:
                    ts = rd.TextureSave()
                    ts.resourceId = t.resourceId
                    ts.destType = rd.FileType.DDS
                    ctrl.SaveTexture(ts, os.path.join(OUT_DIR, base + '.dds'))
                    ts.destType = rd.FileType.PNG
                    ctrl.SaveTexture(ts, os.path.join(OUT_DIR, base + '.png'))
                    log('     saved', base)
                except Exception as e:
                    log('     save err', e)
    finally:
        try:
            ctrl.Shutdown()
        except Exception:
            pass
        try:
            cap.Shutdown()
        except Exception:
            pass


def main():
    for p in [x for x in os.environ.get('RDC_LIST', '').split(';') if x]:
        try:
            scan(p)
        except Exception:
            log('FATAL', traceback.format_exc())
    log('=== done ===')


try:
    main()
except Exception:
    log('FATAL', traceback.format_exc())
