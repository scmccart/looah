# Builds LuaJIT 2.1 from its official repository with MSVC, then records its output for the corpus (*.luajit):
#   pwsh spikes/mini-vm/tools/luajit.ps1 [-Ref <branch, tag or commit>]
# LuaJIT 2.1 is a rolling release, so the commit that was built is written to .luajit/COMMIT and printed;
# pass it back as -Ref to rebuild exactly the same interpreter. Output goes to .luajit/ (git-ignored).
# Needs git and Visual Studio Build Tools (C++). LuaJIT is not needed at test time.
param([string]$Ref = 'v2.1')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $root '.luajit'
$src = Join-Path $work 'LuaJIT'
New-Item -ItemType Directory -Force $work | Out-Null
if (-not (Test-Path $src)) { git clone --quiet https://github.com/LuaJIT/LuaJIT.git $src }
git -C $src fetch --quiet origin
git -C $src checkout --quiet $Ref
if ($Ref -notmatch '^[0-9a-f]{40}$') { git -C $src pull --quiet --ff-only 2>$null }
$commit = (git -C $src rev-parse HEAD).Trim()
$exe = Join-Path $src 'src/luajit.exe'
$built = Join-Path $work 'COMMIT'
if (-not (Test-Path $exe) -or -not (Test-Path $built) -or (Get-Content $built) -ne $commit) {
    $vs = & "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products * -property installationPath
    $vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'
    cmd /c "`"$vcvars`" >nul && cd /d `"$src\src`" && msvcbuild.bat" | Out-Null
    if (-not (Test-Path $exe)) { throw 'build failed' }
    Set-Content $built $commit
}
Write-Host "LuaJIT commit $commit"
& $exe -v

# Same fixtures as puc-lua.ps1, so the two references can be compared script by script.
foreach ($dir in 'conformance', 'tables', 'tailcalls', 'luajit') {
    $d = Join-Path $root "corpus/$dir"
    if (-not (Test-Path $d)) { continue }
    foreach ($f in Get-ChildItem $d -Filter *.lua) {
        # LuaJIT's tracebacks differ from PUC-Rio's (no "(tail call)" lines) and print addresses, so they are not fixtures.
        if ((Get-Content $f.FullName -TotalCount 1) -like '-- oracle: traceback only*') { continue }
        $out = [IO.Path]::ChangeExtension($f.FullName, '.luajit')
        & $exe $f.FullName 2>$null | Out-File -Encoding utf8NoBOM $out
        Write-Host "wrote $out"
    }
}
foreach ($f in Get-ChildItem (Join-Path $root 'corpus/bench') -Filter *.lua) {
    $out = [IO.Path]::ChangeExtension($f.FullName, '.luajit')
    $path = $f.FullName.Replace('\', '/')
    & $exe -e "dofile('$path') print(string.format('%.17g', bench()))" | Out-File -Encoding utf8NoBOM $out
    Write-Host "wrote $out"
}
foreach ($f in Get-ChildItem (Join-Path $root 'corpus/frames') -Filter *.lua) {
    $out = [IO.Path]::ChangeExtension($f.FullName, '.luajit')
    $path = $f.FullName.Replace('\', '/')
    if ((Get-Content $f.FullName -Raw) -match 'function init\(') {
        & $exe -e "dofile('$path') init() for i = 1, 300 do frame(1/60) end print(string.format('%.17g', checksum()))" | Out-File -Encoding utf8NoBOM $out
    } else {
        & $exe $f.FullName | Out-File -Encoding utf8NoBOM $out
    }
    Write-Host "wrote $out"
}
