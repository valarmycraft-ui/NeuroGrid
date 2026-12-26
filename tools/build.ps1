# Prepares and builds NeuroGrid. -Test runs the tests of the file logic inside Unity instead.
param([switch]$Test, [string]$Out = "$PSScriptRoot\..\Builds\NeuroGrid\NeuroGrid.exe")
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot\..").Path
$version = [regex]::Match((Get-Content "$project\ProjectSettings\ProjectVersion.txt" -Raw), 'm_EditorVersion: (\S+)').Groups[1].Value
$unity = if ($env:UNITY) { $env:UNITY } else { "$env:ProgramFiles\Unity\Hub\Editor\$version\Editor\Unity.exe" }
if (-not (Test-Path $unity)) { Write-Host "Unity $version fehlt: $unity"; exit 1 }
$env:NEUROGRID_OUT = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force "$project\Logs" | Out-Null

function Invoke-Unity([string]$Name, [string[]]$More) {
  $log = "$project\Logs\$Name.log"
  $arguments = @('-batchmode', '-projectPath', "`"$project`"", '-buildTarget', 'Win64', '-logFile', "`"$log`"") + $More
  $run = Start-Process $unity -ArgumentList $arguments -PassThru -WindowStyle Hidden
  $null = $run.Handle
  $run.WaitForExit()
  if ($run.ExitCode -eq 0) { return }
  Get-Content $log | Select-String 'error CS|Exception:|Shader error|Error building|another Unity instance' | Select-Object -ExpandProperty Line -Unique | Select-Object -First 25
  Write-Host "Unity ist gescheitert ($($run.ExitCode)). Einzelheiten: $log"
  if ($Name -ne 'Test') { exit 1 }
}

if ($Test) {
  Invoke-Unity Test @('-runTests', '-testPlatform', 'EditMode', '-testResults', "`"$project\Logs\Test.xml`"")
  $run = ([xml](Get-Content "$project\Logs\Test.xml" -Raw)).'test-run'
  "$($run.passed) von $($run.total) Tests bestanden"
  Select-Xml -Path "$project\Logs\Test.xml" -XPath "//test-case[@result='Failed']" | ForEach-Object { "FEHLER $($_.Node.fullname): $($_.Node.failure.message.InnerText)" }
  exit [int]($run.failed -ne '0')
}
'Prepare', 'Build' | ForEach-Object { Write-Host "$_ ..."; Invoke-Unity $_ @('-quit', '-executeMethod', "NeuroGrid.Editor.AppBuild.$_") }
Write-Host "Fertig: $env:NEUROGRID_OUT"
