<#
.SYNOPSIS
    Starts Quasar with Essentials from this working copy, so the Essentials page can be opened in your own browser.

.DESCRIPTION
    Uses the images and volumes of the Docker end-to-end suite (tests/docker/README.md) with the override
    compose.preview.yaml, which publishes Quasar's UI on http://127.0.0.1:<Port>. The image is rebuilt from the
    working copy, the volumes are prepared and Quasar is started in the background; the test runner is not
    started. The world and data of an earlier run are kept unless -Fresh is given.

    Run it again after a change to the page to rebuild and restart. Stop it with -Stop.

.PARAMETER Port
    The host port of Quasar's UI. Default 8090, so it does not collide with a Quasar installed on this machine.

.PARAMETER Fresh
    Removes the data volume first, for a fresh world and the default config.

.PARAMETER Pull
    Fetches the newest Quasar and Magnetar images and clones the Quasar source again before the build.

.PARAMETER Stop
    Stops and removes the containers (the volumes stay) and exits.

.PARAMETER QuasarSource
    A local Quasar git checkout (default: the environment variable QUASAR_SOURCE). Its checked-out commit, with the
    uncommitted changes of tracked files, is exported into artifacts/e2e/quasar-local together with the NuGet packages
    of ../diagnostics-artifacts/packages beside it. The Essentials Quasar plugin is then compiled against it, and the
    Quasar of the image is replaced by a build of it, so the host runs that Quasar (QUASAR_FROM=local in the
    Dockerfile). Nothing is cloned from GitHub for the contract. Empty means the published Quasar image.

.EXAMPLE
    ./tests/docker/preview.ps1

.EXAMPLE
    ./tests/docker/preview.ps1 -QuasarSource ../quasar

.EXAMPLE
    ./tests/docker/preview.ps1 -Stop
#>
[CmdletBinding()]
param(
    [int] $Port = 8090,
    [switch] $Fresh,
    [switch] $Pull,
    [switch] $Stop,
    [string] $QuasarSource = $env:QUASAR_SOURCE
)

$ErrorActionPreference = 'Stop'
$DataVolume = 'essentials-e2e-data'
$StopSeconds = 180
$ComposeFile = Join-Path -Path $PSScriptRoot -ChildPath 'compose.yaml'
$PreviewFile = Join-Path -Path $PSScriptRoot -ChildPath 'compose.preview.yaml'
$RepositoryRoot = Split-Path -Path (Split-Path -Path $PSScriptRoot -Parent) -Parent
$Artifacts = Join-Path -Path (Join-Path -Path $RepositoryRoot -ChildPath 'artifacts') -ChildPath 'e2e'
$HealthTimeoutSeconds = 900

function Invoke-Compose {
    <#
    .SYNOPSIS
        Runs docker compose on the suite's compose file and the preview override and returns its exit code.

    .PARAMETER Arguments
        The arguments after "docker compose -f <file> -f <override>".

    .PARAMETER LogFile
        A file that also receives the output. Empty means the console only.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string[]] $Arguments,

        [string] $LogFile = ''
    )

    # Compose writes its progress to stderr. Windows PowerShell 5.1 turns redirected stderr into an error record,
    # which the script-wide 'Stop' would make fatal; PowerShell 7 does not, so this only matters for 5.1.
    $ErrorActionPreference = 'Continue'
    if ($LogFile -ne '') {
        & docker compose -f $ComposeFile -f $PreviewFile @Arguments 2>&1 | Tee-Object -FilePath $LogFile | Out-Host
    }
    else {
        & docker compose -f $ComposeFile -f $PreviewFile @Arguments | Out-Host
    }

    return $LASTEXITCODE
}

function Export-QuasarSource {
    <#
    .SYNOPSIS
        Exports a local Quasar checkout and its local NuGet packages into a build context folder.

    .PARAMETER Source
        The Quasar git checkout.

    .PARAMETER Destination
        The folder that receives quasar/ and diagnostics-artifacts/packages/. It is emptied first.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string] $Source,

        [Parameter(Mandatory = $true)]
        [string] $Destination
    )

    $Source = (Resolve-Path -LiteralPath $Source).Path
    if (-not (Test-Path -LiteralPath (Join-Path -Path $Source -ChildPath 'Quasar.Plugin.Abstractions'))) {
        throw "$Source is not a Quasar checkout (no Quasar.Plugin.Abstractions folder)."
    }

    # A commit of the working tree when tracked files are changed, the checked-out commit otherwise. Neither touches
    # the checkout: "git stash create" only writes an unreferenced commit object.
    $revision = (& git -C $Source stash create)
    if ($LASTEXITCODE -ne 0) {
        throw "git could not read $Source."
    }
    if ([string]::IsNullOrWhiteSpace($revision)) {
        $revision = 'HEAD'
    }
    $commit = (& git -C $Source rev-parse --short HEAD)
    $branch = (& git -C $Source branch --show-current)

    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
    $tree = Join-Path -Path $Destination -ChildPath 'quasar'
    New-Item -ItemType Directory -Path $tree -Force | Out-Null
    $archive = Join-Path -Path $Destination -ChildPath 'quasar.tar'
    & git -C $Source archive --format=tar -o $archive $revision
    if ($LASTEXITCODE -ne 0) {
        throw "git archive of $Source failed."
    }
    & tar -xf $archive -C $tree
    if ($LASTEXITCODE -ne 0) {
        throw "Extracting $archive failed."
    }
    Remove-Item -LiteralPath $archive
    # Quasar's own .dockerignore lets nothing in; this folder is a build context of its own.
    Remove-Item -LiteralPath (Join-Path -Path $tree -ChildPath '.dockerignore') -ErrorAction SilentlyContinue

    # Quasar's NuGet.Config reads CometWorks.Diagnostics from ../diagnostics-artifacts/packages.
    $packages = Join-Path -Path (Split-Path -Path $Source -Parent) -ChildPath 'diagnostics-artifacts\packages'
    $packagesTarget = Join-Path -Path $Destination -ChildPath 'diagnostics-artifacts\packages'
    New-Item -ItemType Directory -Path $packagesTarget -Force | Out-Null
    if (Test-Path -LiteralPath $packages) {
        Copy-Item -Path (Join-Path -Path $packages -ChildPath '*') -Destination $packagesTarget -Recurse
    }
    else {
        Write-Warning "$packages does not exist; the Quasar build needs CometWorks.Diagnostics from there."
    }

    $dirty = if ($revision -eq 'HEAD') { '' } else { ' with uncommitted changes' }
    Write-Output "== local Quasar: $Source ($branch $commit$dirty)"
}

if (-not (Get-Command -Name 'docker' -ErrorAction SilentlyContinue)) {
    throw 'Docker is not installed. Get Docker Desktop from https://docs.docker.com/get-docker/ (Linux containers).'
}
& docker version --format '{{.Server.Os}}' 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw 'The Docker daemon does not answer. Start Docker Desktop and run this script again.'
}

$env:E2E_PREVIEW_PORT = [string]$Port

if ($Stop) {
    Write-Output '== stop and remove the containers (the volumes stay)'
    exit (Invoke-Compose -Arguments @('down', '-t', "$StopSeconds"))
}

New-Item -ItemType Directory -Path $Artifacts -Force | Out-Null
$env:E2E_DS_UPDATE = '0'

if ([string]::IsNullOrWhiteSpace($QuasarSource)) {
    Remove-Item -Path 'Env:E2E_QUASAR_FROM' -ErrorAction SilentlyContinue
    Remove-Item -Path 'Env:E2E_QUASAR_LOCAL' -ErrorAction SilentlyContinue
}
else {
    $quasarLocal = Join-Path -Path $Artifacts -ChildPath 'quasar-local'
    Export-QuasarSource -Source $QuasarSource -Destination $quasarLocal
    $env:E2E_QUASAR_FROM = 'local'
    $env:E2E_QUASAR_LOCAL = $quasarLocal
}

if ($Pull) {
    $env:E2E_SOURCE_STAMP = [string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    Write-Output '== build the Quasar image from the working copy (newest Quasar and Magnetar, pulled)'
    $buildArguments = @('build', '--pull', 'prepare')
}
else {
    Remove-Item -Path 'Env:E2E_SOURCE_STAMP' -ErrorAction SilentlyContinue
    Write-Output '== build the Quasar image from the working copy'
    $buildArguments = @('build', 'prepare')
}
if ((Invoke-Compose -Arguments $buildArguments) -ne 0) {
    throw 'docker compose build failed.'
}

Write-Output '== stop a running preview or suite'
Invoke-Compose -Arguments @('down', '-t', "$StopSeconds") | Out-Null

if ($Fresh) {
    Write-Output "== remove the data volume $DataVolume for a fresh world"
    & docker volume rm $DataVolume 2>$null | Out-Null
}

Write-Output '== prepare the volumes (the first run downloads SteamCMD and the Dedicated Server)'
$prepareLog = Join-Path -Path $Artifacts -ChildPath 'prepare.log'
if ((Invoke-Compose -Arguments @('run', '--rm', '--no-deps', 'prepare') -LogFile $prepareLog) -ne 0) {
    throw 'e2e-prepare failed. See artifacts/e2e/prepare.log.'
}

Write-Output '== start Quasar'
if ((Invoke-Compose -Arguments @('up', '-d', '--no-deps', 'quasar')) -ne 0) {
    throw 'Quasar did not start. See: docker compose -f tests/docker/compose.yaml logs quasar'
}

$base = "http://127.0.0.1:$Port"
Write-Output "== wait for $base/api/health"
$deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
$healthy = $false
while ((Get-Date) -lt $deadline) {
    try {
        Invoke-WebRequest -Uri "$base/api/health" -UseBasicParsing -TimeoutSec 5 | Out-Null
        $healthy = $true
        break
    }
    catch {
        Start-Sleep -Seconds 5
    }
}
if (-not $healthy) {
    throw "Quasar did not answer on $base within $HealthTimeoutSeconds seconds. See: docker compose -f tests/docker/compose.yaml logs quasar"
}

Write-Output ''
Write-Output "Quasar is up. Open the Essentials page: $base/essentials-test"
Write-Output 'The Dedicated Server may need a few more minutes before the page shows the server state.'
Write-Output 'Rebuild after a change: ./tests/docker/preview.ps1   Stop: ./tests/docker/preview.ps1 -Stop'
