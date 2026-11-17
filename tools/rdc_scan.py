# -*- coding: utf-8 -*-
# v5: 用 shader reflection（D3D11 也能拿到变量名）找 _CharacterShadowmapTex / SSShadowMask，
#     找到就把绑定的纹理存 DDS+PNG。可一次扫多个 capture。
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_scan_log.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
HINTS = ('charshadow', 'character shadow', 'shadowmap', 'ssshadow', 'screenspaceshadow', 'shadow mask')


def log(*a):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(x) for x in a) + '\n')
    except Exception:
        pass


def safe(s):
    return ''.join(c if (c.isalnum() or c in '._-') else '_' for c in s)[:70]


def save(ctrl, rid, name, png=False):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    ext = '.png' if png else '.dds'
    path = os.path.join(OUT_DIR, safe(name) + ext)
    try:
        ts = rd.TextureSave()
        ts.resourceId = rid
        ts.destType = rd.FileType.PNG if png else rd.FileType.DDS
        ctrl.SaveTexture(ts, path)
        log('   saved', path)
    except Exception as e:
        log('   save error', name, e)


def walk(actions, out):
    for a in actions:
        out.append(a)
        if len(a.children) > 0:
            walk(a.children, out)


def scan(path):
    log('--- capture:', os.path.basename(path))
    cap = rd.OpenCaptureFile()
    r = cap.OpenFile(path, '', None)
    if r != rd.ResultCode.Succeeded:
        log('   open failed', r)
        return False
    status, ctrl = cap.OpenCapture(rd.ReplayOptions(), None)
    if ctrl is None:
        log('   no controller')
        return False
    hit = False
    try:
        ap = ctrl.GetAPIProperties()
        acts = []
        walk(ctrl.GetRootActions(), acts)
        draws = [a for a in acts if a.flags & rd.ActionFlags.Drawcall]
        log('   api=%s draws=%d textures=%d' % (ap.pipelineType, len(draws), len(ctrl.GetTextures())))

        names_seen = set()
        for a in draws[:600]:
            try:
                ctrl.SetFrameEvent(a.eventId, False)
                pipe = ctrl.GetPipelineState()
            except Exception:
                continue
            for stage in (rd.ShaderStage.Pixel, rd.ShaderStage.Vertex):
                try:
                    refl = pipe.GetShaderReflection(stage)
                except Exception:
                    continue
                if refl is None:
                    continue
                for res in refl.readOnlyResources:
                    nm = res.name or ''
                    if not nm:
                        continue
                    if any(h in nm.lower() for h in HINTS):
                        names_seen.add(nm)
                        bound = pipe.GetReadOnlyResources(stage, False)
                        for br in bound:
                            if br.bindPoint.bind == res.fixedBindNumber:
                                rid = getattr(br, 'resource', None) or getattr(br, 'resourceId', None)
                                try:
                                    d = ctrl.GetTexture(rid)
                                    info = '%dx%d a=%d %s' % (d.width, d.height, d.arraysize, str(d.format.Name()))
                                except Exception:
                                    info = 'n/a'
                                log('   HIT %s (t%d) at event %d %s' % (nm, res.fixedBindNumber, a.eventId, info))
                                save(ctrl, rid, '%s_ev%d_t%d' % (nm, a.eventId, res.fixedBindNumber))
                                save(ctrl, rid, '%s_ev%d_t%d' % (nm, a.eventId, res.fixedBindNumber), png=True)
                                hit = True
        if names_seen:
            log('   shadow-ish resources seen:', sorted(names_seen)[:12])
    finally:
        try:
            ctrl.Shutdown()
        except Exception:
            pass
        try:
            cap.Shutdown()
        except Exception:
            pass
    return hit


def main():
    lst = os.environ.get('RDC_LIST', '')
    paths = [p for p in lst.split(';') if p]
    log('=== v5 start, %d captures ===' % len(paths))
    for p in paths:
        try:
            if scan(p):
                log('   >>> HIT found in', os.path.basename(p))
        except Exception:
            log('   FATAL', traceback.format_exc())
    log('=== done ===')


try:
    main()
except Exception:
    log('FATAL', traceback.format_exc())
