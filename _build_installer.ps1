$ErrorActionPreference = 'Stop'
$root = 'C:\Users\Administrator\Desktop\88\dola-pool'
$dist = Join-Path $root 'dist'
$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$ico  = Join-Path $root 'assets\dola-pool.ico'
$zip  = Join-Path $dist 'dola-pool-portable.zip'
$un   = Join-Path $dist '_uninstall.exe'
$stub = Join-Path $dist '_setup-stub.exe'
$out  = Join-Path $dist 'dola-pool-setup.exe'

Write-Output 'Compiling uninstaller...'
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    ('/win32icon:' + $ico) `
    ('/out:' + $un) `
    ('/r:' + (Join-Path $fw 'System.Windows.Forms.dll')) `
    ('/r:' + (Join-Path $fw 'System.Drawing.dll')) `
    (Join-Path $root 'uninstaller.cs')
if ($LASTEXITCODE -ne 0) { throw 'UNINSTALLER_CSC_FAILED' }
Write-Output ('UNINSTALLER_BYTES=' + (Get-Item $un).Length)

Write-Output 'Compiling installer...'
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    ('/win32icon:' + $ico) `
    ('/out:' + $stub) `
    ('/resource:' + $un + ',DolaUninstaller.exe') `
    ('/r:' + (Join-Path $fw 'System.Windows.Forms.dll')) `
    ('/r:' + (Join-Path $fw 'System.Drawing.dll')) `
    ('/r:' + (Join-Path $fw 'System.IO.Compression.dll')) `
    ('/r:' + (Join-Path $fw 'System.IO.Compression.FileSystem.dll')) `
    (Join-Path $root 'installer.cs')
if ($LASTEXITCODE -ne 0) { throw 'INSTALLER_CSC_FAILED' }
Write-Output ('STUB_BYTES=' + (Get-Item $stub).Length)

Write-Output 'Assembling setup exe...'
$py = Join-Path $root '.venv-build\Scripts\python.exe'
& $py (Join-Path $root '_assemble_single.py') $stub $zip $out
if ($LASTEXITCODE -ne 0) { throw 'ASSEMBLE_FAILED' }

$item = Get-Item $out
Write-Output ('SETUP_BYTES=' + $item.Length)
Write-Output ('SETUP_MB=' + [math]::Round($item.Length / 1MB, 1))
Write-Output ('SHA256=' + (Get-FileHash $out -Algorithm SHA256).Hash)
