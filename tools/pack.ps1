# Makes one file to pass on from the built program: Release\NeuroGrid-Setup.exe. Run tools/build.ps1 first.
param([string]$Source = "$PSScriptRoot\..\Builds\NeuroGrid", [string]$Out = "$PSScriptRoot\..\Release\NeuroGrid-Setup.exe")
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot\..").Path
$Source = [IO.Path]::GetFullPath($Source)
$Out = [IO.Path]::GetFullPath($Out)
if (-not (Test-Path "$Source\NeuroGrid.exe")) { Write-Host 'Bitte zuerst tools\build.ps1 ausführen.'; exit 1 }

$places = @("${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe")
if ($env:NSIS) { $places = @($env:NSIS) + $places }
$makensis = $places | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $makensis) {
  $makensis = Get-ChildItem "$env:LOCALAPPDATA\electron-builder\Cache" -Recurse -Filter makensis.exe -ErrorAction SilentlyContinue | Where-Object { $_.Directory.Name -ne 'Bin' } | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $makensis) { Write-Host 'NSIS fehlt. Installieren mit: winget install NSIS.NSIS'; exit 1 }

$work = "$project\Logs\Installer"
New-Item -ItemType Directory -Force $work, (Split-Path $Out) | Out-Null
$utf8 = New-Object Text.UTF8Encoding $true

# The files directly in the folder of the program, for cleaning up.
$folders = Get-ChildItem $Source -Directory | Select-Object -ExpandProperty Name
$unknown = $folders | Where-Object { $_ -notin 'NeuroGrid_Data', 'MonoBleedingEdge', 'D3D12' }
if ($unknown) { Write-Host "Unbekannte Ordner im Programm, bitte in installer\NeuroGrid.nsi ergänzen: $unknown"; exit 1 }
$list = Get-ChildItem $Source -File | ForEach-Object { "Delete `"`$INSTDIR\$($_.Name)`"" }
[IO.File]::WriteAllLines("$work\files.nsh", [string[]]$list, $utf8)

# Licences of everything that is passed on with the program.
$cache = "$project\Library\PackageCache"
$text = New-Object Collections.Generic.List[string]
$text.Add('NeuroGrid enthält Bestandteile anderer Hersteller. Hier stehen deren Lizenzen.')
$text.Add('Erstellt mit Unity. Unity ist eine Marke von Unity Technologies.')
$parts = @([pscustomobject]@{ Name = 'Liberation Sans (Schrift)'; File = "$project\Assets\TextMesh Pro\Fonts\LiberationSans - OFL.txt" })
foreach ($package in 'com.unity.inputsystem', 'com.unity.nuget.newtonsoft-json', 'com.unity.ugui', 'com.unity.xr.core-utils', 'com.unity.xr.legacyinputhelpers', 'com.unity.xr.management', 'com.unity.xr.openxr') {
  $folder = Get-ChildItem $cache -Directory -Filter "$package@*" | Select-Object -First 1
  if (-not $folder) { Write-Host "Paket fehlt: $package"; exit 1 }
  foreach ($file in Get-ChildItem $folder.FullName -File | Where-Object { $_.Name -match '^(LICENSE|Third Party Notices)\.(md|txt)$' }) { $parts += [pscustomobject]@{ Name = "$package - $($file.BaseName)"; File = $file.FullName } }
}
$parts += [pscustomobject]@{ Name = 'Mono'; File = "$project\installer\Mono-Lizenz.txt" }, [pscustomobject]@{ Name = 'Apache License 2.0'; File = "$project\installer\Apache-2.0.txt" }
foreach ($part in $parts) { '', ('=' * 70), $part.Name, ('=' * 70), '', [IO.File]::ReadAllText($part.File) | ForEach-Object { $text.Add($_) } }
[IO.File]::WriteAllText("$work\Lizenzen.txt", (($text -join "`n") -replace "`r?`n", "`r`n"), $utf8)

$version = [regex]::Match((Get-Content "$project\ProjectSettings\ProjectSettings.asset" -Raw), 'bundleVersion: (\d+\.\d+\.\d+)').Groups[1].Value
$size = [int]((Get-ChildItem $Source -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
$log = "$work\makensis.log"
Push-Location "$project\installer"
& $makensis /INPUTCHARSET UTF8 /WX "/O$log" "/DVERSION=$version" "/DSIZE=$size" "/DSOURCE=$Source" "/DOUT=$Out" "/DFILES=$work\files.nsh" "/DLICENSES=$work\Lizenzen.txt" NeuroGrid.nsi
$code = $LASTEXITCODE
Pop-Location
if ($code -ne 0) { Get-Content $log -Tail 12; exit 1 }
Write-Host ("Fertig: {0} ({1:N0} MB)" -f $Out, ((Get-Item $Out).Length / 1MB))
