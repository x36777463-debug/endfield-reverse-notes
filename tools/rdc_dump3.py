# -*- coding: utf-8 -*-
# v3: D3D11 capture -> locate draws whose PS uses _CharacterShadowmapTex / SS shadow,
#     then dump every pixel SRV of those draws + all array textures.
import os
import sys
import traceback

import renderdoc as rd

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'


def log(*args):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(a) for a in args) + '\n')
    except Exception:
        pass


def safe_name(s):
    return ''.join(c if (c.isalnum() or c in '._-') else '_' for c in s)[:80]


def save(ctrl, res_id, name):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    path = os.path.join(OUT_DIR, safe_name(name) + '.dds')
    try:
        ts = rd.TextureSave()
        ts.resourceId = res_id
        ts.destType = rd.FileType.DDS
        ok = ctrl.SaveTexture(ts, path)
    except Exception as e:
        log('  save error', name, e)
        return False
    log('  saved', path, ok)
    return ok


def walk(actions, out):
    for a in actions:
        out.append(a)
        if len(a.children) > 0:
            walk(a.children, out)


def main():
    rdc_path = os.environ.get('RDC_PATH') or (sys.argv[1] if len(sys.argv) > 1 else '')
    log('=== v3 start ===')
    log('rdc:', rdc_path)
    cap = rd.OpenCaptureFile()
    res = cap.OpenFile(rdc_path, '', None)
    log('OpenFile:', res)
    opts = rd.ReplayOptions()
    status, ctrl = cap.OpenCapture(opts, None)
    if ctrl is None:
        log('no controller')
        return
    try:
        ap = ctrl.GetAPIProperties()
        log('api:', ap.pipelineType)
        texs = ctrl.GetTextures()
        log('textures:', len(texs))

        # 1) 先按形状把可疑的导出来（15 层数组 = 15 个灯）
        for t in texs:
            if t.arraysize >= 8:
                save(ctrl, t.resourceId, 'arr_%dx%d_a%d_f%s' % (t.width, t.height, t.arraysize, safe_name(str(t.format.Name()))))
        for t in texs:
            nm = safe_name(str(t.format.Name()))
            if t.width >= 2048 and t.height >= 2048 and ('R8_UNORM' in nm or 'R16' in nm):
                save(ctrl, t.resourceId, 'big_%dx%d_%s' % (t.width, t.height, nm))

        # 2) 找用了 shadow 相关 sampler 的 draw
        acts = []
        walk(ctrl.GetRootActions(), acts)
        draws = [a for a in acts if a.flags & rd.ActionFlags.Drawcall]
        log('draws:', len(draws))

        shader_cache = {}
        found_draws = []
        for a in draws:
            try:
                ctrl.SetFrameEvent(a.eventId, False)
                pipe = ctrl.GetPipelineState()
                sid = pipe.GetShader(rd.ShaderStage.Pixel)
            except Exception:
                continue
            if sid == rd.ResourceId.Null():
                continue
            key = str(sid)
            if key not in shader_cache:
                txt = ''
                try:
                    refl = pipe.GetShaderReflection(rd.ShaderStage.Pixel)
                    txt = ctrl.DisassembleShader(pipe, refl, '')
                except Exception as e:
                    txt = ''
                shader_cache[key] = txt
            txt = shader_cache[key]
            if ('CharacterShadowmap' in txt) or ('SSShadow' in txt) or ('ScreenSpaceShadow' in txt):
                found_draws.append(a.eventId)

        sample_len = [len(v) for v in list(shader_cache.values())[:5]]
        log('shader count:', len(shader_cache), 'disasm lengths sample:', sample_len)
        log('draws using shadow symbols:', len(found_draws), found_draws[:10])
        if found_draws:
            ev = found_draws[len(found_draws) // 2]
            ctrl.SetFrameEvent(ev, False)
            pipe = ctrl.GetPipelineState()
            bound = pipe.GetReadOnlyResources(rd.ShaderStage.Pixel, False)
            log('dumping %d pixel SRVs at event %d' % (len(bound), ev))
            for br in bound:
                try:
                    d = ctrl.GetTexture(br.resourceId)
                    info = '%dx%d a=%d %s' % (d.width, d.height, d.arraysize, str(d.format.Name()))
                except Exception:
                    info = 'n/a'
                log('   t%d %s' % (br.bindPoint.bind, info))
                if br.resourceId != rd.ResourceId.Null():
                    save(ctrl, br.resourceId, 'ev%d_t%d' % (ev, br.bindPoint.bind))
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
