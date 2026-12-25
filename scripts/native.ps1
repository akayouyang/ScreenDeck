param([Parameter(Mandatory)][string]$OutputDir)
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Force $OutputDir).FullName
Push-Location "$PSScriptRoot/../native/ScreenDeck.Native"
try {
    $file = Join-Path $dir ScreenDeck.Native.dll
    if (Get-Command cl.exe -ErrorAction SilentlyContinue) {
        & cl.exe /nologo /std:c++17 /EHsc /MT /O2 /LD bridge.cpp "/Fo$dir\bridge.obj" "/Fe$file" /link user32.lib "/IMPLIB:$dir\bridge.lib"
    } else {
        # Explicit imports also work with older MinGW-w64 import libraries.
        foreach ($lib in "user","kernel") {
            & dlltool.exe -d "$lib.def" -l "$dir/$lib.a"
            if ($LASTEXITCODE) {throw "dlltool failed"}
        }
        & g++.exe -std=c++14 -shared -static -O2 bridge.cpp "$dir/user.a" "$dir/kernel.a" -o $file -lsetupapi -lcfgmgr32 -luser32
    }
    if ($LASTEXITCODE) { throw "Native compilation failed ($LASTEXITCODE)" }
} finally { Pop-Location }

