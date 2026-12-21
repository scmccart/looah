# Builds the PUC-Rio Lua 5.1.5 reference interpreter (lua.org source, checksum-verified) with MSVC,
# then regenerates the reference fixtures (*.puc) for corpus/conformance, corpus/tables, corpus/tailcalls, corpus/bench and corpus/frames:
#   pwsh spikes/mini-vm/tools/puc-lua.ps1
# Output goes to .puc/ (git-ignored). Needs Visual Studio Build Tools (C++). Lua is not needed at test time.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $root '.puc'
$sha = '2640fc56a795f29d28ef15e13c34a47e223960b0240e8cb0a82d9b0738695333'
New-Item -ItemType Directory -Force $work | Out-Null
$tgz = Join-Path $work 'lua-5.1.5.tar.gz'
if (-not (Test-Path $tgz)) { Invoke-WebRequest 'https://www.lua.org/ftp/lua-5.1.5.tar.gz' -OutFile $tgz }
if ((Get-FileHash $tgz -Algorithm SHA256).Hash.ToLower() -ne $sha) { throw "checksum mismatch for $tgz" }
$lua = Join-Path $work 'lua.exe'
if (-not (Test-Path $lua)) {
    tar -xzf $tgz -C $work
    $src = Join-Path $work 'lua-5.1.5/src'
    $vs = & "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products * -property installationPath
    $vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'
    $files = (Get-ChildItem $src -Filter *.c | Where-Object { $_.Name -notin 'luac.c', 'print.c' } | ForEach-Object { '"' + $_.FullName + '"' }) -join ' '
    cmd /c "`"$vcvars`" >nul && cd /d `"$work`" && cl /nologo /O2 /MD /W0 /Fe:lua.exe $files" | Out-Null
    if (-not (Test-Path $lua)) { throw 'build failed' }
}
# Scripts print their output; stdout is the fixture (an uncaught error goes to stderr and is not recorded).
foreach ($dir in 'conformance', 'tables', 'tailcalls') {
    foreach ($f in Get-ChildItem (Join-Path $root "corpus/$dir") -Filter *.lua) {
        $out = [IO.Path]::ChangeExtension($f.FullName, '.puc')
        & $lua $f.FullName 2>$null | Out-File -Encoding utf8NoBOM $out
        Write-Host "wrote $out"
    }
}
# Benchmark scripts define bench(); the fixture is its result with all 17 significant digits.
foreach ($f in Get-ChildItem (Join-Path $root 'corpus/bench') -Filter *.lua) {
    $out = [IO.Path]::ChangeExtension($f.FullName, '.puc')
    $path = $f.FullName.Replace('\', '/')
    & $lua -e "dofile('$path') print(string.format('%.17g', bench()))" | Out-File -Encoding utf8NoBOM $out
    Write-Host "wrote $out"
}
# Frame workloads define init(), frame(dt) and checksum(); the fixture is the checksum after 300 frames at 60 Hz.
# Scripts without init() are plain scripts, recorded as printed.
foreach ($f in Get-ChildItem (Join-Path $root 'corpus/frames') -Filter *.lua) {
    $out = [IO.Path]::ChangeExtension($f.FullName, '.puc')
    $path = $f.FullName.Replace('\', '/')
    if ((Get-Content $f.FullName -Raw) -match 'function init\(') {
        & $lua -e "dofile('$path') init() for i = 1, 300 do frame(1/60) end print(string.format('%.17g', checksum()))" | Out-File -Encoding utf8NoBOM $out
    } else {
        & $lua $f.FullName | Out-File -Encoding utf8NoBOM $out
    }
    Write-Host "wrote $out"
}
