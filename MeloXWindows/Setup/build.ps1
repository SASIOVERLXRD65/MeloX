param([string]$Label="C6.1",[switch]$IncludeUpgradeFixture)
$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
    Add-Type -AssemblyName PresentationCore,WindowsBase
    New-Item -ItemType Directory -Force obj | Out-Null
    $drawing = [Windows.Media.DrawingVisual]::new()
    $ctx=$drawing.RenderOpen()
    $ctx.DrawRoundedRectangle([Windows.Media.Brushes]::Crimson,$null,[Windows.Rect]::new(0,0,64,64),15,15)
    $ctx.DrawGeometry([Windows.Media.Brushes]::White,$null,[Windows.Media.Geometry]::Parse('M18,15 L50,9 Q53,8 53,12 L53,43 C53,54 36,56 36,47 Q36,41 47,40 L47,20 L24,24 L24,49 C24,60 7,63 7,53 Q7,47 18,46 Z'))
    $ctx.Close()
    $img=[Windows.Media.Imaging.RenderTargetBitmap]::new(64,64,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $img.Render($drawing)
    $png=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($img))
    $buf=[IO.MemoryStream]::new()
    $png.Save($buf)
    $file=[IO.BinaryWriter]::new([IO.File]::Create("$PWD/obj/mark.ico"))
    $file.Write([byte[]]@(0,0,1,0,1,0,64,64,0,0,1,0,32,0))
    $file.Write([int]$buf.Length)
    $file.Write([int]22)
    $file.Write($buf.ToArray())
    $file.Dispose()
    $buf.Dispose()
    dotnet build Setup.csproj -c Release -p:Removal=true -p:BuildLabel=Maintenance
    if($LASTEXITCODE) { throw "Remove build failed" }
    $payload="$PWD/obj/content"
    if(Test-Path $payload) { throw "Clean Setup/obj/content before packaging" }
    Copy-Item ../out $payload -Recurse
    Copy-Item bin/Release/net48/Remove.exe,obj/mark.ico,../../LICENSE $payload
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
