import pefile, capstone, struct
path=r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe"
pe=pefile.PE(path); data=bytes(pe.__data__)
iat={}
for d in pe.DIRECTORY_ENTRY_IMPORT:
    for i in d.imports:
        if i.name:
            iat[i.address]=d.dll.decode()+"!"+i.name.decode()
for a in sorted(iat)[:5]: print(hex(a), iat[a])
text=[s for s in pe.sections if s.Name.startswith(b".text")][0]
tva=text.VirtualAddress; base=0x400000; buf=data[text.PointerToRawData:]
md=capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32); md.detail=True

# scan for call/jmp dword ptr [iat]
targets=("VirtualAlloc","VirtualProtect","CreateThread","CreateProcessA","WinExec","ShellExecuteA","WriteFile","CreateFileA","OpenProcess","GetProcAddress","LoadLibraryA","SetFileAttributesA","DeleteFileA","ReadFile","GetModuleFileNameA","CreateToolhelp32Snapshot","Process32First","AdjustTokenPrivileges","RegSetValueExA","GetTempPathA","GlobalAlloc","HeapAlloc","ResumeThread","WaitForSingleObject","GetTickCount","GetVolumeInformationA","SystemParametersInfoA","SetWindowsHookExA","GetKeyState")
found={t:[] for t in targets}
for ins in md.disasm(buf, base+tva):
    if ins.mnemonic in ("call","jmp") and "dword ptr [" in ins.op_str:
        try:
            addr=int(ins.op_str.split("[")[1].rstrip("]"),16)
        except Exception:
            continue
        name=iat.get(addr)
        if not name: continue
        fn=name.split("!")[1]
        if fn in found: found[fn].append(ins.address)
for t in targets:
    print(f"{t:26s} {len(found[t]):3d}  {[hex(x) for x in found[t][:12]]}")
