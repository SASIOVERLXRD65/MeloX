param([string]$Output = "$PSScriptRoot/../out")
$ErrorActionPreference="Stop"
New-Item -ItemType Directory -Force $Output | Out-Null
$fxc = Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/bin/*/x64/fxc.exe" | Sort-Object FullName | Select-Object -Last 1
& $fxc.FullName /nologo /T cs_5_0 /E main /O3 /Fo "$Output/Lens.cso" "$PSScriptRoot/Lens.hlsl"
if ($LASTEXITCODE) { throw "HLSL compilation failed" }
clang++ -std=c++20 -O2 -shared -Xlinker "/IMPLIB:$PSScriptRoot/../MeloLens.lib" "$PSScriptRoot/Lens.cpp" -o "$Output/MeloLens.dll" -ld3d11
if ($LASTEXITCODE) { throw "D3D build failed" }
Copy-Item "$PSScriptRoot/*.txt" $Output
