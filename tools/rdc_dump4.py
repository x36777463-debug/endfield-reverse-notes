# -*- coding: utf-8 -*-
# v4: 找出写这些资源的 draw（哪个 pass 渲染的），并把候选纹理存 PNG。
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log2.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def save_png(ctrl, res_id, name, slice_idx=None):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    path = os.path.join(OUT_DIR, name + '.png')
    try:
        ts = rd.TextureSave()
        ts.resourceId = res_id
        ts.destType = rd.FileType.PNG
        if slice_idx is not None:
            sl = rd.Subresource()
            sl.slice = slice_idx
            sl.mip = 0
            sl.sample = 0
            ts.slice = sl
        ctrl.SaveTexture(ts, path)
        log('  png saved', path)
    except Exception as e:
        log('  png error', name, e)


def walk(actions, out):
    for a in actions:
        out.append(a)
        if len(a.children) > 0:
            walk(a.children, out)


def main():
    rdc = os.environ.get('RDC_PATH')
    log('=== v4 start ===', rdc)
    cap = rd.OpenCaptureFile()
    cap.OpenFile(rdc, '', None)
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        log('no ctrl')
        return
    try:
        # 目标资源：先列出所有，找 <512 的 R8/R8G8 和 array
        targets = {}
        for t in ctrl.GetTextures():
            nm = str(t.format.Name())
            if t.arraysize >= 8:
                targets[t.resourceId] = 'ARR_%dx%d_a%d_%s' % (t.width, t.height, t.arraysize, nm)
            elif ('R8_UNORM' in nm) and t.width >= 1024:
                targets[t.resourceId] = 'R8_%dx%d' % (t.width, t.height)
            elif ('R8G8_UNORM' in nm):
                targets[t.resourceId] = 'R8G8_%dx%d' % (t.width, t.height)
        log('targets:', len(targets))
        for rid, nm in list(targets.items())[:20]:
            log('   ', str(rid), nm)

        acts = []
        walk(ctrl.GetRootActions(), acts)
        writers = {}
        for a in acts:
            if not (a.flags & rd.ActionFlags.Drawcall):
                continue
            try:
                ctrl.SetFrameEvent(a.eventId, False)
                pipe = ctrl.GetPipelineState()
                outs = pipe.GetOutputTargets()
            except Exception:
                continue
            for br in outs:
                rid = getattr(br, 'resource', None)
                if rid is None:
                    rid = getattr(br, 'resourceId', None)
                if rid in targets:
                    writers.setdefault(str(rid), []).append(a.eventId)

        log('--- who writes what ---')
        for rid in sorted(writers.keys()):
            evs = writers[rid]
            log('   res', rid, targets.get(rd.ResourceId.Null()) if False else '', 'writes at events', evs[:8], 'total', len(evs))

        # 把候选存 PNG
        for t in ctrl.GetTextures():
            nm = str(t.format.Name())
            tag = None
            if t.arraysize == 15:
                tag = 'arr15_%dx%d' % (t.width, t.height)
                for s in (0, 1, 7, 14):
                    save_png(ctrl, t.resourceId, tag + '_s%d' % s, s)
            elif t.arraysize == 32:
                tag = 'arr32_%dx%d' % (t.width, t.height)
                for s in (0, 16):
                    save_png(ctrl, t.resourceId, tag + '_s%d' % s, s)
            elif 'R8_UNORM' in nm and t.width >= 1024 and t.height >= 1024:
                save_png(ctrl, t.resourceId, 'r8_%dx%d' % (t.width, t.height))
            elif 'R8G8_UNORM' in nm and t.width >= 512:
                save_png(ctrl, t.resourceId, 'r8g8_%dx%d' % (t.width, t.height))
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
