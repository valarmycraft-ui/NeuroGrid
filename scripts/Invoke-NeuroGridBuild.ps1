[CmdletBinding()]
param(
    [ValidateSet('Test', 'Build', 'Validate')]
    [string]$Action = 'Validate',

    [ValidateSet('Editor', 'Batch')]
    [string]$Mode = 'Editor',

    [string]$CliPath = $env:NEUROGRID_UNITY_CLI,
    [string]$UnityPath = $env:NEUROGRID_UNITY_EDITOR,

    [ValidateRange(1, 120)]
    [int]$BuildTimeoutMinutes = 30
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$project = Split-Path -Parent $PSScriptRoot
$assembly = 'NeuroGrid.Tests.EditMode'
$startupScene = 'Assets/NeuroGrid/Scenes/XRTestScene.unity'
$exitCode = 1
$runLock = $null

function Invoke-EditorCommand {
    param([string]$Log, [string[]]$ArgumentList)

    # Windows PowerShell can surface redirected native stderr as an error record.
    $ErrorActionPreference = 'Continue'
    $lines = & $cli --no-banner --format ndjson command --project-path $project @ArgumentList 2>> $cliErrors
    $nativeCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    [IO.File]::WriteAllLines($Log, [string[]]@($lines))
    if ($nativeCode -ne 0) {
        $script:exitCode = $nativeCode
        throw "Unity CLI exit $nativeCode. See '$Log' and '$cliErrors'."
    }
    $lines | Where-Object { $_ -match '\S' } | ForEach-Object { $_ | ConvertFrom-Json } |
        Where-Object { $_.type -ne 'progress' }
}

function Invoke-BatchEditor {
    param([string]$Log, [string[]]$ArgumentList)

    if (Test-Path -LiteralPath (Join-Path $project 'Temp/UnityLockfile')) {
        throw 'UnityLockfile exists. Use Editor mode for the open project, or close Unity normally before retrying Batch.'
    }
    $ErrorActionPreference = 'Continue'
    & $editor -batchmode -projectPath $project -buildTarget win64 -standaloneBuildSubtarget Player -logFile $Log @ArgumentList 2>> "$Log.stderr" | Out-Null
    $nativeCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($nativeCode -ne 0) {
        $script:exitCode = $nativeCode
        throw "Unity Editor exit $nativeCode. See '$Log' and '$Log.stderr'."
    }
    if (-not (Test-Path -LiteralPath $Log -PathType Leaf)) {
        throw "Unity did not produce the expected log '$Log'."
    }
}

try {
    if ($Mode -eq 'Batch') {
        if (Test-Path -LiteralPath (Join-Path $project 'Temp/UnityLockfile')) {
            throw 'UnityLockfile exists. Use Editor mode for the open project, or close Unity normally before retrying Batch.'
        }
        if (-not $UnityPath) {
            throw 'Specify Unity.exe with -UnityPath or NEUROGRID_UNITY_EDITOR.'
        }
        $editor = (Get-Command -Name $UnityPath -CommandType Application).Source
    } else {
        if (-not $CliPath) {
            $CliPath = 'unity'
        }
        $cli = (Get-Command -Name $CliPath -CommandType Application).Source
    }

    $playerSettings = Get-Content -Raw -LiteralPath (Join-Path $project 'ProjectSettings/ProjectSettings.asset')
    if ($playerSettings -notmatch '(?m)^  productName: NeuroGrid\r?$' -or
        $playerSettings -notmatch '(?m)^  bundleVersion: (?<version>[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)\r?$') {
        throw 'Expected product NeuroGrid and a major.minor.patch version with an optional prerelease suffix in Player Settings.'
    }
    $version = $Matches.version
    $runId = [guid]::NewGuid().ToString('N')
    $logRoot = Join-Path $project 'BuildLogs'
    [IO.Directory]::CreateDirectory($logRoot) | Out-Null
    $runLock = [IO.File]::Open((Join-Path $logRoot 'automation.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    $logDir = Join-Path $logRoot "$version/$runId"
    [IO.Directory]::CreateDirectory($logDir) | Out-Null
    $cliErrors = Join-Path $logDir 'cli.stderr.log'
    Write-Host "Logs: $logDir"

    if ($Action -ne 'Build') {
        $resultsDir = Join-Path $project "TestResults/$version/$runId"
        [IO.Directory]::CreateDirectory($resultsDir) | Out-Null
        if ($Mode -eq 'Editor') {
            $testLog = Join-Path $resultsDir 'editmode.ndjson'
            $results = @(Invoke-EditorCommand $testLog @('test', 'run', '--mode', 'editor',
                    '--filter', $assembly, '--filter-type', 'Assembly'))
            $passed = @($results | Where-Object { $_.status -eq 'Passed' }).Count
            $total = $results.Count
        } else {
            $testLog = Join-Path $resultsDir 'editmode.xml'
            Invoke-BatchEditor (Join-Path $logDir 'editmode.log') @('-runTests', '-testPlatform', 'EditMode',
                '-assemblyNames', $assembly, '-testResults', $testLog)
            [xml]$results = Get-Content -Raw -LiteralPath $testLog
            $summary = $results.DocumentElement
            if ($summary.Name -ne 'test-run' -or $summary.GetAttribute('result') -ne 'Passed') {
                throw "Unity did not report a passing EditMode run. See '$testLog'."
            }
            $passed = [int]$summary.GetAttribute('passed')
            $total = [int]$summary.GetAttribute('total')
        }
        if ($total -eq 0 -or $total -ne $passed) {
            throw "EditMode validation failed ($passed/$total passed). See '$testLog'."
        }
        Write-Host "EditMode passed: $passed/$total. Results: $testLog"
    }

    if ($Action -ne 'Test') {
        $windowsRoot = Join-Path $project 'Builds/Windows'
        $destination = Join-Path $windowsRoot $version
        if (Test-Path -LiteralPath $destination) {
            throw "Build directory already exists. Move it before rebuilding: '$destination'."
        }
        $pending = Join-Path $windowsRoot ".pending-$version-$runId"
        [IO.Directory]::CreateDirectory($pending) | Out-Null
        $player = Join-Path $pending 'NeuroGrid.exe'
        if ($Mode -eq 'Editor') {
            $settings = Invoke-EditorCommand (Join-Path $logDir 'player-settings.ndjson') @('settings.player', 'get')
            if ($settings.values.'product-name' -ne 'NeuroGrid' -or $settings.values.'bundle-version' -ne $version) {
                throw 'Live Player Settings do not match the project on disk.'
            }
            $buildArgs = @('build', 'run', '--target', 'StandaloneWindows64', '--output-path', $player)
            $preview = Invoke-EditorCommand (Join-Path $logDir 'build-preview.ndjson') ($buildArgs + @('--dry-run', 'true'))
            if (-not $preview.valid -or @($preview.scenes).Count -ne 1 -or $preview.scenes[0] -ne $startupScene) {
                throw "Expected only '$startupScene' in the build. Check the active Build Profile."
            }
            $request = Invoke-EditorCommand (Join-Path $logDir 'build-request.ndjson') ($buildArgs + @('--confirm', 'true'))
            if ($request.status -ne 'queued' -or -not $request.buildId) {
                throw 'The Editor did not return a queued build ID.'
            }
            $reportPath = Join-Path $logDir 'build-status.ndjson'
            $deadline = [DateTime]::UtcNow.AddMinutes($BuildTimeoutMinutes)
            do {
                Start-Sleep -Seconds 2
                $report = Invoke-EditorCommand $reportPath @('build', 'status')
                if ($report.buildId -ne $request.buildId) {
                    throw "Unity returned a different build ID. See '$reportPath'."
                }
                if ($report.status -eq 'completed') {
                    break
                }
                if ($report.status -notin @('queued', 'building') -or [DateTime]::UtcNow -ge $deadline) {
                    throw "Unity build did not complete as expected. Check 'build status' before retrying. See '$reportPath'."
                }
            } while ($true)
            if ($report.result -ne 'Succeeded' -or $report.platform -ne 'StandaloneWindows64' -or
                $report.totalErrors -ne 0 -or [IO.Path]::GetFullPath($report.outputPath) -ne $player) {
                throw "Windows x86-64 build failed validation. See '$reportPath'."
            }
        } else {
            $sceneSettings = Get-Content -Raw -LiteralPath (Join-Path $project 'ProjectSettings/EditorBuildSettings.asset')
            $enabledScenes = [regex]::Matches($sceneSettings, '(?m)^  - enabled: 1\r?\n    path: ([^\r\n]+)\r?$')
            if ($enabledScenes.Count -ne 1 -or $enabledScenes[0].Groups[1].Value -ne $startupScene) {
                throw "Expected only '$startupScene' enabled in EditorBuildSettings."
            }
            Invoke-BatchEditor (Join-Path $logDir 'build.log') @('-buildWindows64Player', $player, '-quit')
        }

        foreach ($file in @('NeuroGrid.exe', 'UnityPlayer.dll', 'NeuroGrid_Data/globalgamemanagers',
                'NeuroGrid_Data/level0')) {
            $artifact = Get-Item -LiteralPath (Join-Path $pending $file)
            if ($artifact.PSIsContainer -or $artifact.Length -le 0) {
                throw "Missing or empty player file '$file' in '$pending'."
            }
        }
        [IO.Directory]::Move($pending, $destination)
        Write-Host "Windows x86-64 build succeeded: $(Join-Path $destination 'NeuroGrid.exe')"
    }
    exit 0
} catch {
    [Console]::Error.WriteLine("NeuroGrid automation: $($_.Exception.Message)")
    exit $exitCode
} finally {
    if ($null -ne $runLock) {
        $runLock.Dispose()
    }
}
