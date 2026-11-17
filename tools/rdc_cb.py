# -*- coding: utf-8 -*-
# v10: 在角色 draw 上把 PS 的所有 constant block 倒出来（找 _CharacterShadow* 那几组）
import os
import struct
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_cb_log.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_cb'
EVENTS = [1116, 1138]


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def main():
    rdc = os.environ.get('RDC_PATH')
    log('=== v10', rdc)
    cap = rd.OpenCaptureFile()
    cap.OpenFile(rdc, '', None)
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        return
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    try:
        for ev in EVENTS:
            ctrl.SetFrameEvent(ev, False)
            pipe = ctrl.GetPipelineState()
            for stage, tag in ((rd.ShaderStage.Pixel, 'PS'), (rd.ShaderStage.Vertex, 'VS')):
                for slot in range(0, 32):
                    try:
                        cb = pipe.GetConstantBlock(stage, slot, 0)
                    except Exception:
                        break
                    d = getattr(cb, 'descriptor', cb)
                    size = getattr(d, 'byteSize', 0)
                    res = getattr(d, 'resource', None)
                    off = getattr(d, 'byteOffset', 0)
                    if not size or res is None:
                        continue
                    try:
                        data = ctrl.GetBufferData(res, off, size)
                    except Exception as e:
                        log('  read err', ev, tag, slot, e)
                        continue
                    name = 'cb_ev%d_%s_slot%d_%d.bin' % (ev, tag, slot, size)
                    with open(os.path.join(OUT_DIR, name), 'wb') as f:
                        f.write(data)
                    log('  %s slot%-3d size=%-6d res=%s -> %s' % (tag, slot, size, str(res), name))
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
