# 逐文件导出（可靠版）—— 放到 G:\ef_anim\run_perfile.ps1
# 用法: powershell -ExecutionPolicy Bypass -File G:\ef_anim\run_perfile.ps1 [起始索引]
param([int]$Start = 0)

$ErrorActionPreference = 'Continue'
$TSV    = 'F:\ek_dump\vfs_index\vfs_index.tsv'
$VFS    = 'E:\明日方舟终末地\Hypergryph Launcher\games\Endfield Game\Endfield_Data\StreamingAssets\VFS'
$EXE    = 'D:\ef\tools\AnimExport\bin\Release\net9.0\AnimExport.exe'
$OUT    = 'G:\ef_anim\acl_raw'
$TMP    = 'G:\ef_anim\_one'
$STATE  = 'G:\ef_anim\progress.txt'

New-Item -ItemType Directory -Force -Path $OUT,$TMP | Out-Null

Write-Host "[*] 建 chunk 索引..." -ForegroundColor Cyan
$chunks = @{}
Get-ChildItem $VFS -Recurse -Filter '*.chk' | ForEach-Object {
    $chunks[$_.BaseName.ToUpper()] = $_.FullName
}
Write-Host "[*] chunk: $($chunks.Count)"

Write-Host "[*] 读 vfs_index..." -ForegroundColor Cyan
$rows = Import-Csv $TSV -Delimiter "`t" | Where-Object { $_.name -like '*.ab' }
Write-Host "[*] .ab 总数: $($rows.Count)"

$i = $Start
$t0 = Get-Date
$ok = 0; $skip = 0

while ($i -lt $rows.Count) {
    $r = $rows[$i]
    $i++

    $src = $chunks[$r.chunk.ToUpper()]
    if (-not $src) { continue }

    # 切出单个 .ab
    $tmpFile = Join-Path $TMP ([IO.Path]::GetFileName($r.name))
    try {
        $fs = [IO.File]::OpenRead($src)
        $fs.Seek([int64]$r.off, 'Begin') | Out-Null
        $buf = New-Object byte[] ([int64]$r.len)
        $read = 0
        while ($read -lt $buf.Length) {
            $n = $fs.Read($buf, $read, $buf.Length - $read)
            if ($n -le 0) { break }
            $read += $n
        }
        $fs.Close()
        [IO.File]::WriteAllBytes($tmpFile, $buf)
    } catch { continue }

    # 单文件导出（带超时保护）
    $before = (Get-ChildItem $OUT -Directory -EA 0).Count
    $p = Start-Process -FilePath $EXE -ArgumentList @($tmpFile, $OUT) -PassThru -WindowStyle Hidden `
                       -RedirectStandardOutput "$TMP\out.txt" -RedirectStandardError "$TMP\err.txt"
    if (-not $p.WaitForExit(20000)) { try { $p.Kill() } catch {} }
    $after = (Get-ChildItem $OUT -Directory -EA 0).Count

    Remove-Item $tmpFile -Force -EA 0
    if ($after -gt $before) { $ok++ } else { $skip++ }

    Set-Content $STATE $i

    if ($i % 25 -eq 0) {
        $min = [math]::Round(((Get-Date)-$t0).TotalMinutes, 1)
        $rate = if ($min -gt 0) { [math]::Round(($i-$Start)/$min, 0) } else { 0 }
        $eta  = if ($rate -gt 0) { [math]::Round(($rows.Count-$i)/$rate, 0) } else { '?' }
        Write-Host "[$i/$($rows.Count)] 新clip=$ok 无动画=$skip  ${rate}/分  ETA ${eta}分" -ForegroundColor Gray
    }
}

Write-Host "`n[OK] 处理 $i 个, 新导出 clip $ok 个" -ForegroundColor Green
Write-Host "   下一步: powershell -File G:\ef_anim\run_batch.ps1" -ForegroundColor Green
