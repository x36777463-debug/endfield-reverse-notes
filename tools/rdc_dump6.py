# -*- coding: utf-8 -*-
# v6: 按已知 resourceId 直接存图（来源：F:\ef_capture\out\rt_usage.csv）
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log3.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
IDS = [78013, 79036, 120937, 79039, 79145, 651, 654, 648]


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def main():
    rdc = os.environ.get('RDC_PATH')
    log('=== v6', rdc)
    cap = rd.OpenCaptureFile()
    cap.OpenFile(rdc, '', None)
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        log('no ctrl')
        return
    try:
        if not os.path.isdir(OUT_DIR):
            os.makedirs(OUT_DIR)
        for t in ctrl.GetTextures():
            rid = t.resourceId
            num = int(str(rid).split('::')[-1]) if '::' in str(rid) else -1
            if num not in IDS:
                continue
            base = 'res%d_%dx%d_%s' % (num, t.width, t.height, str(t.format.Name()))
            for ext, png in (('.dds', False), ('.png', True)):
                path = os.path.join(OUT_DIR, base + ext)
                try:
                    ts = rd.TextureSave()
                    ts.resourceId = rid
                    ts.destType = rd.FileType.PNG if png else rd.FileType.DDS
                    ctrl.SaveTexture(ts, path)
                    log('  saved', path)
                except Exception as e:
                    log('  err', base, ext, e)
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
