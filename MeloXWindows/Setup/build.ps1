param([string]$Label="C8-preview-x64",[switch]$IncludeUpgradeFixture)
$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force obj | Out-Null
    Copy-Item ../App/mark.ico obj/mark.ico
    $src="../../vendor/AudioStreaming/Sources/MeloDSP"
    clang -std=c11 -O2 -shared -I "$src/include" "$src/MeloDSP.c" -Xlinker /DEF:../Audio/MeloDSP.def -o ../out/MeloDSP.dll
    if($LASTEXITCODE) { throw "MeloDSP build failed" }
    dotnet build Setup.csproj -c Release -p:Removal=true -p:BuildLabel=Maintenance
    if($LASTEXITCODE) { throw "Remove build failed" }
    $payload="$PWD/obj/content"
    if(Test-Path $payload) { throw "Clean Setup/obj/content before packaging" }
    Copy-Item ../out $payload -Recurse
    Copy-Item bin/Release/net48/Remove.exe,../../LICENSE $payload
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,"$PWD/obj/package.zip")
    function Build-Setup([string]$version,[string]$outFile) {
        dotnet build Setup.csproj -c Release --no-restore "-p:BuildLabel=$version"
        if($LASTEXITCODE) { throw "Setup build failed" }
        Copy-Item "bin/Release/net48/MeloX Setup.exe" $outFile
    }
    if($IncludeUpgradeFixture) { Build-Setup "$Label-preview" "obj/preview.exe" }
    Build-Setup $Label "obj/MeloX Setup.exe"
    Get-FileHash "obj/MeloX Setup.exe" -Algorithm SHA256 | Format-List
} finally {Pop-Location}
