<#
.SYNOPSIS
    Runs the Docker end-to-end suite of Essentials: a headless Dedicated Server under Quasar and Magnetar.

.DESCRIPTION
    Needs only Docker with Linux containers (Docker Desktop on Windows). Builds the images, prepares the
    volumes, starts Quasar and the runner, and stops everything again. Logs and results go to
    artifacts/e2e. Nothing here starts a game client, opens a window on your desktop or sends input to it;
    see tests/docker/README.md for what the first run downloads.

    Every run tests the newest published Quasar and Magnetar: the images are built with --pull and the Quasar
    source is cloned again. Pin a version with the environment variables QUASAR_VERSION, MAGNETAR_VERSION
    and QUASAR_REF. E2E_WORLD names the world template ('Empty World' by default).

    The data volume (essentials-e2e-data) is removed first, so every run starts from a fresh world, unless
    -KeepData is given. The Dedicated Server and SteamCMD volumes are kept, and they are not removed by this
    script.

.PARAMETER Update
    Installs or updates the Dedicated Server in its volume before the run. Without it an installed
    Dedicated Server is used as it is.

.PARAMETER Filter
    A pytest -k expression that selects the tests to run, for example 'economy or permissions'.

.PARAMETER KeepData
    Keeps the data volume of the previous run instead of starting from a fresh world.

.PARAMETER NoPull
    Does not fetch the newest Quasar and Magnetar images and the Quasar source: builds from what is installed.
    For offline use.

.PARAMETER NoUi
    Skips the browser tests of the Essentials page (pytest -m 'not ui').

.EXAMPLE
    ./tests/docker/run.ps1

.EXAMPLE
    ./tests/docker/run.ps1 -Filter 'economy' -KeepData -NoUi
#>
[CmdletBinding()]
param(
    [switch] $Update,
    [string] $Filter = '',
    [switch] $KeepData,
    [switch] $NoPull,
    [switch] $NoUi
)

$ErrorActionPreference = 'Stop'
$DataVolume = 'essentials-e2e-data'
$StopSeconds = 180
$ComposeFile = Join-Path -Path $PSScriptRoot -ChildPath 'compose.yaml'
$RepositoryRoot = Split-Path -Path (Split-Path -Path $PSScriptRoot -Parent) -Parent
$Artifacts = Join-Path -Path (Join-Path -Path $RepositoryRoot -ChildPath 'artifacts') -ChildPath 'e2e'

function Invoke-Compose {
    <#
    .SYNOPSIS
        Runs docker compose on the suite's compose file and returns its exit code.

    .PARAMETER Arguments
        The arguments after "docker compose -f <file>".

    .PARAMETER LogFile
        A file that also receives the output. Empty means the console only.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string[]] $Arguments,

        [string] $LogFile = ''
    )

    if ($LogFile -ne '') {
        & docker compose -f $ComposeFile @Arguments 2>&1 | Tee-Object -FilePath $LogFile | Out-Host
    }
    else {
        & docker compose -f $ComposeFile @Arguments | Out-Host
    }

    return $LASTEXITCODE
}

function Test-DockerReady {
    <#
    .SYNOPSIS
        Stops the script with a clear message unless Docker, Docker Compose and Linux containers are available.
    #>
    [CmdletBinding()]
    param()

    if (-not (Get-Command -Name 'docker' -ErrorAction SilentlyContinue)) {
        throw 'Docker is not installed. Get Docker Desktop from https://docs.docker.com/get-docker/ (Linux containers).'
    }

    & docker version --format '{{.Server.Os}}' 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'The Docker daemon does not answer. Start Docker Desktop and run this script again.'
    }

    $serverOs = (& docker version --format '{{.Server.Os}}').Trim()
    if ($serverOs -ne 'linux') {
        throw "Docker runs $serverOs containers. Switch Docker Desktop to Linux containers."
    }

    & docker compose version 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'Docker Compose v2 is missing. Update Docker Desktop (https://docs.docker.com/compose/install/).'
    }
}

Test-DockerReady
New-Item -ItemType Directory -Path $Artifacts -Force | Out-Null

$env:E2E_FILTER = $Filter
$env:E2E_DS_UPDATE = '0'
if ($Update) {
    $env:E2E_DS_UPDATE = '1'
}
$env:E2E_MARKERS = ''
if ($NoUi) {
    $env:E2E_MARKERS = 'not ui'
}

if ($NoPull) {
    Write-Output '== build the images from what is installed (-NoPull)'
    Remove-Item -Path 'Env:E2E_SOURCE_STAMP' -ErrorAction SilentlyContinue
    $buildArguments = @('build')
}
else {
    # A new stamp makes Docker clone the Quasar source again instead of reusing the layer of an earlier build.
    $env:E2E_SOURCE_STAMP = [string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $quasarVersion = if ($env:QUASAR_VERSION) { $env:QUASAR_VERSION } else { 'latest' }
    $magnetarVersion = if ($env:MAGNETAR_VERSION) { $env:MAGNETAR_VERSION } else { 'latest' }
    Write-Output "== build the images (Quasar $quasarVersion and Magnetar $magnetarVersion, pulled)"
    $buildArguments = @('build', '--pull')
}

if ((Invoke-Compose -Arguments $buildArguments) -ne 0) {
    throw 'docker compose build failed.'
}

if (-not $KeepData) {
    Write-Output "== remove the data volume $DataVolume for a fresh world"
    Invoke-Compose -Arguments @('down', '-t', "$StopSeconds") | Out-Null
    & docker volume rm $DataVolume 2>$null | Out-Null
}

Write-Output '== prepare the volumes (the first run downloads SteamCMD and the Dedicated Server)'
$prepareLog = Join-Path -Path $Artifacts -ChildPath 'prepare.log'
if ((Invoke-Compose -Arguments @('run', '--rm', '--no-deps', 'prepare') -LogFile $prepareLog) -ne 0) {
    throw 'e2e-prepare failed. See artifacts/e2e/prepare.log.'
}

Write-Output '== run the suite'
$status = Invoke-Compose -Arguments @(
    'up', '--no-deps', '--abort-on-container-exit', '--exit-code-from', 'tests', 'quasar', 'tests'
)

Write-Output '== collect the container logs'
$quasarLog = Join-Path -Path $Artifacts -ChildPath 'quasar-container.log'
$testsLog = Join-Path -Path $Artifacts -ChildPath 'tests-container.log'
Invoke-Compose -Arguments @('logs', '--no-color', 'quasar') -LogFile $quasarLog | Out-Null
Invoke-Compose -Arguments @('logs', '--no-color', 'tests') -LogFile $testsLog | Out-Null

Write-Output '== stop and remove the containers (the volumes stay)'
Invoke-Compose -Arguments @('down', '-t', "$StopSeconds") | Out-Null

if ($status -ne 0) {
    Write-Output "The suite failed (exit code $status). Logs and results are in $Artifacts."
}
else {
    Write-Output "The suite passed. Logs and results are in $Artifacts."
}
exit $status
