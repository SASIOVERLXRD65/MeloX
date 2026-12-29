# Exercise visible buttons on a disposable public Windows CI runner.
$ErrorActionPreference="Stop"
$ProgressPreference="SilentlyContinue"
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {throw "Hosted test only"}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MeloX.Windows.Dev'
if(Test-Path $key) {throw "Existing user installation"}
function Invoke-InstallerWindow([string]$Path) {
    $p=Start-Process -FilePath $Path -ArgumentList '--review' -PassThru
    $watch=[Diagnostics.Stopwatch]::StartNew()
    foreach($name in @('confirm','finish')) {
        $button=$null
        while($watch.Elapsed.TotalSeconds -lt 80) {
            $p.Refresh()
            if($p.HasExited) {throw "Exited before $name, code $($p.ExitCode)"}
            if($p.MainWindowHandle -ne 0) {
                $window=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
                $byID=[Windows.Automation.AutomationElement]::AutomationIdProperty
                $scope=[Windows.Automation.TreeScope]::Descendants
                if ($window.FindFirst($scope,[Windows.Automation.PropertyCondition]::new($byID,"retry"))) {
                    $texts=$window.FindAll($scope,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Text))
                    foreach ($t in $texts) { Write-Host $t.Current.Name }
                    throw "Operation failed"
                }
                $button=$window.FindFirst($scope,[Windows.Automation.PropertyCondition]::new($byID,$name))
                if($button -and $button.Current.IsEnabled) {break}
            }
            Start-Sleep -Milliseconds 400
        }
        if(!$button){throw "Window button missing: $name"}
        Start-Sleep -Milliseconds 400
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    if(!$p.WaitForExit(10000) -or $p.ExitCode -ne 0) {throw "Window did not finish normally"}
}
$profileDir=Join-Path $env:LOCALAPPDATA 'MeloX'
New-Item -Type Directory -Force $profileDir | Out-Null
$probe=Join-Path $profileDir "fixture-$([guid]::NewGuid()).txt"
Set-Content $probe "settings"
$legacy="$PWD/Setup/obj/C13.exe"
curl.exe --fail --silent --show-error --location --retry 2 --max-time 90 --output $legacy 'https://github.com/SASIOVERLXRD65/MeloX/releases/download/windows-c13-test-20261229-886312d/MeloX-Setup-x64.exe'
if($LASTEXITCODE){throw 'C13 download failed'}
if((Get-FileHash $legacy).Hash -ne 'ed51f3dbf5a8f299e105a9d497a8bcb4830ae0d38f6cb43faf04a6059d0395eb'){throw "C13 digest mismatch"}
Invoke-InstallerWindow $legacy
$first=Get-ItemProperty $key
if($first.DisplayVersion -notlike 'C13*' -or !(Test-Path "$($first.InstallLocation)/MeloX.exe")) { throw "Missing first install" }
$data=Join-Path $first.InstallLocation 'keep-user-file.txt'
Set-Content $data 'untouched'
Invoke-InstallerWindow "$PWD/Setup/obj/MeloX Setup.exe"
$current=Get-ItemProperty $key
if($first.DisplayVersion -eq $current.DisplayVersion -or (Test-Path "$($first.InstallLocation)/MeloX.exe") -or (Get-Content $data) -ne 'untouched') {throw "Upgrade failed"}
if((Get-FileHash "$($current.InstallLocation)/MeloX.exe").Hash -ne (Get-FileHash ./out/MeloX.exe).Hash){throw "App hash"}
$entry=Join-Path ([Environment]::GetFolderPath('Programs')) 'MeloX.lnk'
$oldEntry=Join-Path ([Environment]::GetFolderPath('Programs')) ('MeloX ('+[char]0x6d4b+[char]0x8bd5+[char]0x7248+').lnk')
if(!(Test-Path -LiteralPath $entry) -or (Test-Path $oldEntry) -or $current.DisplayName -ne 'MeloX'){throw "Shortcut migration failed"}
$link=(New-Object -ComObject WScript.Shell).CreateShortcut($entry)
if($link.TargetPath -ne (Join-Path $current.InstallLocation 'MeloX.exe') -or
   (Get-FileHash $current.DisplayIcon).Hash -ne (Get-FileHash ./App/mark.ico).Hash){throw "Shortcut or icon mismatch"}
Write-Host "Visible install + upgrade $($first.DisplayVersion) -> $($current.DisplayVersion) passed"
$p=Start-Process -FilePath "$($current.InstallLocation)/MeloX.exe" -ArgumentList '--smoke','--signal','--public-playlists' -PassThru
if(!$p.WaitForExit(105000) -or $p.ExitCode -ne 0 -or !(Test-Path smoke.ok)) {
    if(Test-Path codec.result) {Get-Content codec.result}
    if(Test-Path smoke.error) {Get-Content smoke.error}
    if(Test-Path smoke.ok) {Get-Content smoke.ok}
    Write-Host "Smoke process exit $($p.ExitCode)"
    Get-WinEvent -FilterHashtable @{LogName='Application';Id=1000,1026;StartTime=(Get-Date).AddMinutes(-2)} -ErrorAction SilentlyContinue |
      Where-Object { $_.Message -like '*MeloX.exe*' } | ForEach-Object {Write-Host $_.Message}
    throw "Installed app start failed"
}
Get-Content smoke.ok
Get-Content media.result
Get-Content codec.result
if((Get-Content smoke.ok -Raw) -notmatch "drag-reverse-cancel=ok"){throw "Optics verification failed"}
$sentinel=Join-Path $current.InstallLocation 'LICENSE'
Add-Content $sentinel 'fixture-modified'
Invoke-InstallerWindow ($current.UninstallString.Trim('"'))
if((Test-Path -LiteralPath $entry) -or (Test-Path $key) -or (Test-Path "$($current.InstallLocation)/MeloX.exe") -or
    (Get-Content $data) -ne 'untouched' -or (Get-Content $probe) -ne 'settings' -or
    (Get-Content $sentinel -Tail 1) -ne 'fixture-modified') {throw "Uninstall preservation failed"}
Write-Host "Installed launch, visible uninstall, user settings, modified + foreign file preservation passed"
