"""解析 Unity TypeTree + raw，输出 Light/Camera/Transform 关键字段"""
import json, struct, glob, os, sys

def load(meta_path):
    j = json.load(open(meta_path, 'r', encoding='utf-8'))
    nodes = None
    try:
        nodes = j["serialized_type"]["m_Type"]["m_Nodes"]
    except Exception:
        for k in ('nodes','type_tree','m_Nodes','tree'):
            if k in j and isinstance(j[k], list): nodes = j[k]; break
    return j, nodes

PRIM = {'SInt8':1,'UInt8':1,'char':1,'bool':1,
        'SInt16':2,'UInt16':2,'short':2,'unsigned short':2,
        'SInt32':4,'UInt32':4,'int':4,'unsigned int':4,'float':4,'Type*':4,
        'SInt64':8,'UInt64':8,'long long':8,'unsigned long long':8,'double':8,'FileSize':8}

def walk(nodes, data, want):
    """按 AssetStudio 规则走树，收集 want 里字段的 (offset,type)"""
    out = {}
    pos = 0

    def rec(i, end_level):
        nonlocal pos
        node = nodes[i]
        lvl = node.get('m_Level', 0)
        typ = node.get('m_Type', '')
        name = node.get('m_Name', '')
        size = node.get('m_ByteSize', 0)
        meta = node.get('m_MetaFlag', 0)
        is_leaf = (i+1 >= len(nodes)) or (nodes[i+1].get('m_Level', 0) <= lvl)

        if typ == 'string':
            if name in want: out[name] = ('string', pos)
            # 长度前缀
            ln = struct.unpack_from('<i', data, pos)[0] if pos+4 <= len(data) else 0
            pos += 4 + max(0, ln)
            if meta & 0x4000: pos = (pos + 3) & ~3
            return i+1
        if typ == 'Array':
            if name in want: out[name] = ('array', pos)
            # 数组：先 Array 节点(a size)，再下一层节点
            inner = i+1
            if inner < len(nodes) and nodes[inner].get('m_Name') == 'size':
                ln = struct.unpack_from('<i', data, pos)[0] if pos+4 <= len(data) else 0
                pos += 4
                if nodes[inner].get('m_MetaFlag',0) & 0x4000: pos = (pos + 3) & ~3
                elem = inner + 1
                if elem < len(nodes):
                    et = nodes[elem].get('m_Type','')
                    esz = nodes[elem].get('m_ByteSize',1)
                    if et in PRIM:
                        if nodes[elem].get('m_MetaFlag',0) & 0x4000: pos = (pos + 3) & ~3
                        pos += esz * ln
                        return elem + 1
                    else:
                        for _ in range(ln):
                            j = rec(elem, nodes[elem].get('m_Level',0))
                        return j
            return inner + 1
        if typ in PRIM:
            if name in want: out[name] = (typ, pos)
            pos += size
            if meta & 0x4000: pos = (pos + 3) & ~3
            return i+1

        # 复合类型（struct）
        if name in want: out[name] = ('struct', pos)
        j = i + 1
        while j < len(nodes) and nodes[j].get('m_Level',0) > lvl:
            j = rec(j, lvl)
        if meta & 0x4000: pos = (pos + 3) & ~3
        return j

    i = 0
    while i < len(nodes):
        i = rec(i, -1)
    return out

WANT = {
 'Light': ['m_Type','m_Color','m_Intensity','m_Range','m_SpotAngle','m_InnerSpotAngle','m_UseColorTemperature','m_ColorTemperature','m_Shadows','m_CullingMask'],
 'Camera': ['m_ClearFlags','m_BackGroundColor','field of view','m_FieldOfView','near clip plane','far clip plane','m_NearClip','m_FarClip','m_Orthographic','m_NormalizedViewPortRect'],
 'Transform': ['m_LocalRotation','m_LocalPosition','m_LocalScale'],
}

def show(meta_path, raw_path):
    j, nodes = load(meta_path)
    if not nodes: return None
    data = open(raw_path,'rb').read()
    cls = j.get('type','')
    wanted = WANT.get(cls, list(WANT['Transform']))
    loc = walk(nodes, data, wanted)
    res = {}
    def f4(off): return struct.unpack_from('<f', data, off)[0]
    def i4(off): return struct.unpack_from('<i', data, off)[0]
    for name, (typ, off) in loc.items():
        try:
            if typ == 'float': res[name] = round(f4(off), 5)
            elif typ in ('int','unsigned int','SInt32','UInt32'): res[name] = i4(off)
            elif typ == 'struct':
                if 'Color' in name or name == 'm_BackGroundColor':
                    res[name] = [round(f4(off+k*4),4) for k in range(4)]
                elif name == 'm_LocalRotation':
                    res[name] = [round(f4(off+k*4),5) for k in range(4)]
                elif name in ('m_LocalPosition','m_LocalScale'):
                    res[name] = [round(f4(off+k*4),5) for k in range(3)]
        except Exception:
            pass
    return j.get('parent_asset_path',''), cls, res

if __name__ == '__main__':
    root = r"G:\ef\gacha_cam"
    for meta in sorted(glob.glob(os.path.join(root,'**','*.metadata.json'), recursive=True)):
        raw = meta.replace('.metadata.json','.raw')
        if not os.path.exists(raw): continue
        try:
            r = show(meta, raw)
        except Exception as e:
            print(f"  ! {os.path.basename(meta)}: {e}"); continue
        if not r: continue
        parent, cls, res = r
        if not res: continue
        print(f"\n=== {cls} ===")
        if parent: print(f"    {parent.split('/')[-1]}")
        for k, v in res.items():
            print(f"    {k} = {v}")
