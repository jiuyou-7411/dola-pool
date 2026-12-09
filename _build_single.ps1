$ErrorActionPreference = 'Stop'
$root = 'C:\Users\Administrator\Desktop\88\dola-pool'
$dist = Join-Path $root 'dist'
$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$src  = Join-Path $root 'bootstrap.cs'
$ico  = Join-Path $root 'assets\dola-pool.ico'
$boot = Join-Path $dist 'dola-pool-bootstrap.exe'
$zip  = Join-Path $dist 'dola-pool-portable.zip'
$out  = Join-Path $dist 'dola-pool.exe'

Write-Output 'Compiling bootstrap...'
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    ('/win32icon:' + $ico) `
    ('/out:' + $boot) `
    ('/r:' + (Join-Path $fw 'System.Windows.Forms.dll')) `
    ('/r:' + (Join-Path $fw 'System.Drawing.dll')) `
    ('/r:' + (Join-Path $fw 'System.IO.Compression.dll')) `
    ('/r:' + (Join-Path $fw 'System.IO.Compression.FileSystem.dll')) `
    $src
if ($LASTEXITCODE -ne 0) { throw 'CSC_FAILED' }
Write-Output ('BOOTSTRAP_BYTES=' + (Get-Item $boot).Length)

Write-Output 'Assembling single exe...'
$py = Join-Path $root '.venv-build\Scripts\python.exe'
& $py (Join-Path $root '_assemble_single.py') $boot $zip $out
if ($LASTEXITCODE -ne 0) { throw 'ASSEMBLE_FAILED' }

$item = Get-Item $out
Write-Output ('SINGLE_BYTES=' + $item.Length)
Write-Output ('SINGLE_MB=' + [math]::Round($item.Length / 1MB, 1))
Write-Output ('SHA256=' + (Get-FileHash $out -Algorithm SHA256).Hash)
