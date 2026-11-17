import os
import sys
import traceback

try:
    import renderdoc as rd
except Exception:
    rd = None

LOG_PATH = r'F:\桌面\3\endfield-re\yaml\rdc_dump_log.txt'
OUT_DIR = r'F:\桌面\3\endfield-re\yaml\rdc_tex'
TARGET_HINTS = ('CharacterShadow', 'charshadow', 'ShadowAtlas', 'SSShadow', 'ScreenSpaceShadow')


def log(*args):
    try:
        with open(LOG_PATH, 'a', encoding='utf-8') as f:
            f.write(' '.join(str(a) for a in args) + '\n')
            f.flush()
    except Exception:
        pass


def walk(actions, out):
    for a in actions:
        out.append(a)
        if len(a.children) > 0:
            walk(a.children, out)


def save(controller, res_id, name):
    os.makedirs(OUT_DIR, exist_ok=True)
    safe = ''.join(c if c.isalnum() or c in '._-' else '_' for c in name)[:80]
    path = os.path.join(OUT_DIR, safe + '.dds')
    ok = False
    try:
        ok = rd.SaveTexture(controller, res_id, path)
    except Exception as e:
        log('SaveTexture failed', name, e)
    log('SAVED' if ok else 'save-failed', path)
    return ok


def main():
    log('=== rdc_dump start ===')
    log('renderdoc module:', rd)
    if rd is None:
        log('no renderdoc module')
        return

    controller = None
    try:
        controller = pyrenderdoc.CurCapture()
    except Exception:
        log('CurCapture error', traceback.format_exc())

    if controller is None:
        p = os.environ.get('RDC_PATH', '')
        log('CurCapture is None, trying LoadCapture', p)
        try:
            pyrenderdoc.LoadCapture(p, rd.ReplayOptions(), p)
            controller = pyrenderdoc.CurCapture()
        except Exception:
            log('LoadCapture error', traceback.format_exc())

    if controller is None:
        log('no controller, abort')
        return

    log('capture loaded, driver =', controller.GetDriverName())
    texs = controller.GetTextures()
    log('texture count =', len(texs))

    interesting = []
    for t in texs:
        d = t
        desc = '%dx%d depth=%d array=%d mips=%d fmt=%s id=%s' % (
            d.width, d.height, d.depth, d.arraysize, d.mips, str(d.format.Name()), str(t.resourceId))
        if d.arraysize >= 8 or (d.width >= 1024 and d.height >= 1024):
            interesting.append((t, desc))
    log('candidate textures:', len(interesting))
    for _, desc in interesting[:60]:
        log('   tex', desc)

    # 找角色 drawcall，抓它绑定的 SRV，按名字匹配 shadow 相关
    actions = []
    walk(controller.GetRootActions(), actions)
    draws = [a for a in actions if a.flags & rd.ActionFlags.Drawcall]
    log('total actions =', len(actions), ' drawcalls =', len(draws))

    hits = {}
    scanned = 0
    for a in draws:
        scanned += 1
        if scanned > 4000:
            break
        try:
            controller.SetFrameEvent(a.eventId, False)
            pipe = controller.GetPipelineState()
        except Exception:
            continue
        for stage in (rd.ShaderStage.Pixel, rd.ShaderStage.Vertex):
            try:
                bound = pipe.GetReadOnlyResources(stage, False)
            except Exception:
                continue
            for br in bound:
                try:
                    nm = br.name
                except Exception:
                    nm = ''
                if not nm:
                    continue
                if any(h.lower() in nm.lower() for h in TARGET_HINTS):
                    rid = br.resourceId
                    if rid not in hits:
                        hits[rid] = (nm, a.eventId)
                        log('HIT', nm, 'event', a.eventId, 'stage', stage, 'res', rid)

    log('matched resources =', len(hits))
    for rid, (nm, ev) in hits.items():
        save(controller, rid, nm)

    # 没命中就把最大的几张纹理存下来，人工挑
    if not hits:
        log('no name match, dumping largest textures')
        ranked = sorted(interesting, key=lambda x: x[0].width * x[0].height, reverse=True)[:12]
        for t, desc in ranked:
            save(controller, t.resourceId, 'cand_%dx%d_%d' % (t.width, t.height, t.resourceId))

    log('=== done ===')


try:
    main()
except Exception:
    log('FATAL', traceback.format_exc())
