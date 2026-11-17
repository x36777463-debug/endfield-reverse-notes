# -*- coding: utf-8 -*-
# v7: 在角色 draw 上把像素阶段所有 SRV 列出来，并把「像图集」的纹理全存下来。
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log4.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
EVENTS = [1116, 1138, 1307, 1328]
ATLAS_SIZES = {(256, 256), (512, 512), (1024, 1024), (2048, 2048), (1024, 2048), (2048, 1024), (512, 1024), (1024, 512)}


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def save(ctrl, rid, name, png=True):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    for ext, pt in (('.dds', False), ('.png', True)):
        if pt and not png:
            continue
        try:
            ts = rd.TextureSave()
            ts.resourceId = rid
            ts.destType = rd.FileType.PNG if pt else rd.FileType.DDS
            ctrl.SaveTexture(ts, os.path.join(OUT_DIR, name + ext))
        except Exception as e:
            log('   save err', name, ext, e)


def main():
    rdc = os.environ.get('RDC_PATH')
    log('=== v7', rdc)
    cap = rd.OpenCaptureFile()
    cap.OpenFile(rdc, '', None)
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        log('no ctrl')
        return
    try:
        texs = {int(str(t.resourceId).split('::')[-1]): t for t in ctrl.GetTextures()}
        log('textures:', len(texs))

        # 1) 角色 draw 的 SRV 清单
        for ev in EVENTS:
            try:
                ctrl.SetFrameEvent(ev, False)
                pipe = ctrl.GetPipelineState()
            except Exception as e:
                log('event', ev, 'err', e)
                continue
            for stage, sname in ((rd.ShaderStage.Pixel, 'PS'), (rd.ShaderStage.Vertex, 'VS')):
                try:
                    bound = pipe.GetReadOnlyResources(stage, False)
                except Exception:
                    continue
                log('--- event %d %s: %d SRVs' % (ev, sname, len(bound)))
                if bound:
                    log('    fields:', [a for a in dir(bound[0]) if not a.startswith('_')])
                for br in bound:
                    d = getattr(br, 'descriptor', br)
                    rid = getattr(d, 'resource', None)
                    if rid is None:
                        rid = getattr(br, 'resource', None)
                    bp = getattr(d, 'bindPoint', None)
                    bind = getattr(bp, 'bind', -1) if bp is not None else -1
                    num = int(str(rid).split('::')[-1]) if rid is not None and '::' in str(rid) else -1
                    t = texs.get(num)
                    if t is None:
                        log('    t%-3d (not texture) res=%s' % (bind, rid))
                        continue
                    log('    t%-3d %dx%d a=%d %s id=%d' % (bind, t.width, t.height, t.arraysize, str(t.format.Name()), num))
                    if sname == 'PS':
                        save(ctrl, rid, 'charSRV_ev%d_t%d_%dx%d_%s' % (ev, bind, t.width, t.height, str(t.format.Name()).replace('/', '-')))

        # 2) 全量：把「方形小图 + 深度/单通道」存下来
        for num, t in texs.items():
            nm = str(t.format.Name())
            if (t.width, t.height) in ATLAS_SIZES and ('R16' in nm or 'R32' in nm or 'R8' in nm):
                save(ctrl, t.resourceId, 'sq_%d_%dx%d_%s' % (num, t.width, t.height, nm.replace('/', '-')))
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
