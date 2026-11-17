# -*- coding: utf-8 -*-
# Dump Endfield character shadow atlas (and SS shadow mask) from .rdc captures.
# Standalone: uses renderdoc module + local replay (no pyrenderdoc needed).
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
HINTS = ('charshadow', 'shadowatlas', 'ssshadow', 'screenspaceshadow', 'character shadow')


def log(*args):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(a) for a in args) + '\n')
    except Exception:
        pass


def safe_name(s):
    return ''.join(c if (c.isalnum() or c in '._-') else '_' for c in s)[:80]


def save(ctrl, res_id, name, suffix=''):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    path = os.path.join(OUT_DIR, safe_name(name) + suffix + '.dds')
    try:
        ok = rd.SaveTexture(ctrl, res_id, path)
    except Exception as e:
        log('  SaveTexture error:', e)
        return False
    log('  saved:', path, ok)
    return ok


def walk(actions, out):
    for a in actions:
        out.append(a)
        if len(a.children) > 0:
            walk(a.children, out)


def main():
    rdc_path = os.environ.get('RDC_PATH') or (sys.argv[1] if len(sys.argv) > 1 else '')
    log('=== start ===')
    log('rdc:', rdc_path)
    log('renderdoc version:', rd.GetVersionString())

    cap = rd.OpenCaptureFile()
    res = cap.OpenFile(rdc_path, '', None)
    log('OpenFile:', res)
    if res != rd.ResultCode.Succeeded:
        log('open failed, abort')
        return

    opts = rd.ReplayOptions()
    status, ctrl = cap.OpenCapture(opts, None)
    log('OpenCapture:', status, ctrl)
    if ctrl is None:
        return

    try:
        try:
            ap = ctrl.GetAPIProperties()
            log('api:', ap.pipelineType, ap.localRenderer)
        except Exception as e:
            log('api props error:', e)
        texs = ctrl.GetTextures()
        log('textures:', len(texs))
        arrays = []
        big = []
        for t in texs:
            desc = '%dx%d d=%d arr=%d mips=%d fmt=%s id=%s' % (
                t.width, t.height, t.depth, t.arraysize, t.mips, str(t.format.Name()), str(t.resourceId))
            if t.arraysize >= 8:
                arrays.append((t, desc))
            if t.width >= 1024 and t.height >= 1024:
                big.append((t, desc))
        log('array textures (>=8 slices):', len(arrays))
        for _, d in arrays[:40]:
            log('   ', d)
        log('big textures (>=1024^2):', len(big))
        for _, d in big[:25]:
            log('   ', d)

        acts = []
        walk(ctrl.GetRootActions(), acts)
        draws = [a for a in acts if a.flags & rd.ActionFlags.Drawcall]
        log('actions:', len(acts), 'draws:', len(draws))

        hits = {}
        dumped_pipeline = False
        scanned = 0
        for a in draws:
            scanned += 1
            if scanned > 3000:
                break
            try:
                ctrl.SetFrameEvent(a.eventId, False)
                pipe = ctrl.GetPipelineState()
            except Exception:
                continue
            for stage in (rd.ShaderStage.Pixel, rd.ShaderStage.Vertex):
                try:
                    sname = ''
                    sh = pipe.GetShader(stage)
                    if sh != rd.ResourceId.Null():
                        sname = pipe.GetShaderEntryPoint(stage)
                except Exception:
                    sname = ''
                try:
                    bound = pipe.GetReadOnlyResources(stage, False)
                except Exception:
                    continue
                is_char = 'charnpr' in sname.lower() or 'character' in sname.lower()
                if is_char and not dumped_pipeline:
                    dumped_pipeline = True
                    log('--- character draw at event %d, stage %s, srv count %d' % (a.eventId, stage, len(bound)))
                    for br in bound:
                        try:
                            dd = ctrl.GetTexture(br.resourceId)
                            info = '%dx%d arr=%d fmt=%s' % (dd.width, dd.height, dd.arraysize, str(dd.format.Name()))
                        except Exception:
                            info = '(not texture)'
                        log('     t%-3d %-40s %s' % (br.bindPoint.bind, getattr(br, 'name', ''), info))
                for br in bound:
                    nm = getattr(br, 'name', '')
                    if not nm:
                        continue
                    low = nm.lower()
                    if any(h in low for h in HINTS):
                        if br.resourceId not in hits:
                            hits[br.resourceId] = nm
                            log('HIT', nm, 'event', a.eventId, 'stage', stage, 'bind t%d' % br.bindPoint.bind)

        log('hits:', len(hits))
        for rid, nm in hits.items():
            save(ctrl, rid, nm)

        if not hits:
            log('no named hit; dumping array textures')
            for t, d in arrays[:12]:
                save(ctrl, t.resourceId, 'arr_%dx%d_a%d' % (t.width, t.height, t.arraysize))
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
