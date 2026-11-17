import pefile
p=r"F:\ek_dump\acemeta\GameAssembly.dll"
pe=pefile.PE(p, fast_load=True)
pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_RESOURCE']])
print("有资源目录:", hasattr(pe,'DIRECTORY_ENTRY_RESOURCE'))
if hasattr(pe,'DIRECTORY_ENTRY_RESOURCE'):
    for t in pe.DIRECTORY_ENTRY_RESOURCE.entries:
        tn = pefile.RESOURCE_TYPE.get(t.struct.Id, str(t.struct.Id))
        ids = [e.id for e in t.directory.entries]
        print(f"  类型 {tn} ({t.struct.Id}): id={ids[:10]}")
