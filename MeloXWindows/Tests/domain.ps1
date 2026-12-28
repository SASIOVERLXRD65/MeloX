$ErrorActionPreference = 'Stop'
$src = "../vendor/AudioStreaming/Sources/MeloDSP"
clang -std=c11 -O2 -shared -I "$src/include" "$src/MeloDSP.c" -Xlinker /DEF:Audio/MeloDSP.def -o MeloDSP.dll
if ($LASTEXITCODE) { throw "MeloDSP build failed" }
$previous = $env:PATH
try {
    $env:PATH = "$PWD;$previous"
    dotnet run --project Tests/Domain
    if ($LASTEXITCODE) { throw "Domain tests failed" }
} finally { $env:PATH = $previous }
