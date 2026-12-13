<#
.SYNOPSIS
    Builds Essentials, runs the unit tests and the static checks.

.DESCRIPTION
    Needs the Space Engineers Dedicated Server and Magnetar, found automatically or set in
    Directory.Build.props.user (see README.md).

    The shell scripts are linted with shellcheck: the installed tool when there is one, else the public
    koalaman/shellcheck-alpine image through Docker, else a warning that the lint was skipped.

.PARAMETER Configuration
    The build configuration, Debug or Release.

.EXAMPLE
    ./scripts/test.ps1
    ./scripts/test.ps1 -Configuration Release
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$RepositoryRoot = Split-Path -Path $PSScriptRoot -Parent
Set-Location -Path $RepositoryRoot

# Scripts without the .sh extension.
$ExtensionlessShellScripts = @('tests/docker/scripts/e2e-prepare')
$ShellcheckImage = 'koalaman/shellcheck-alpine:v0.11.0'

function Invoke-Step {
    <#
    .SYNOPSIS
        Runs one program and throws when it exits with a code other than 0.

    .PARAMETER Name
        The name of the step, shown in the output and in the error.

    .PARAMETER Program
        The program to run.

    .PARAMETER Arguments
        The arguments of the program.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string] $Name,

        [Parameter(Mandatory = $true)]
        [string] $Program,

        [string[]] $Arguments = @()
    )

    Write-Output "== $Name"
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed with exit code $LASTEXITCODE"
    }
}

function Get-ShellScript {
    <#
    .SYNOPSIS
        Returns the shell scripts of the repository, relative to its root, with forward slashes.
    #>
    [CmdletBinding()]
    param()

    $skipped = '[\\/](\.git|node_modules|bin|obj|artifacts)[\\/]'
    $found = Get-ChildItem -Path $RepositoryRoot -Recurse -File -Filter '*.sh' |
        Where-Object { $_.FullName -notmatch $skipped } |
        ForEach-Object { $_.FullName.Substring($RepositoryRoot.Length + 1).Replace('\', '/') } |
        Sort-Object
    return @($found) + $ExtensionlessShellScripts
}

function Invoke-ShellCheck {
    <#
    .SYNOPSIS
        Lints the shell scripts with shellcheck, through Docker when it is not installed.

    .DESCRIPTION
        Uses shellcheck from PATH when present, else runs the public shellcheck image with Docker, else
        writes a warning that the lint was skipped. A skipped lint is never silent.
    #>
    [CmdletBinding()]
    param()

    $files = Get-ShellScript
    Write-Output '== shellcheck'
    if (Get-Command -Name 'shellcheck' -ErrorAction SilentlyContinue) {
        & shellcheck @files
    }
    elseif (Get-Command -Name 'docker' -ErrorAction SilentlyContinue) {
        & docker version --format '{{.Server.Os}}' 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning 'shellcheck is not installed and Docker does not answer; the shell lint was SKIPPED.'
            return
        }

        & docker run --rm -v "${RepositoryRoot}:/mnt" -w /mnt $ShellcheckImage shellcheck @files
    }
    else {
        Write-Warning 'shellcheck is not installed and Docker is not available; the shell lint was SKIPPED.'
        return
    }

    if ($LASTEXITCODE -ne 0) {
        throw "shellcheck reported findings (exit code $LASTEXITCODE)"
    }
}

Invoke-ShellCheck
Invoke-Step -Name 'build' -Program 'dotnet' -Arguments @('build', 'Essentials.sln', '-c', $Configuration)
Invoke-Step -Name 'unit tests' -Program 'dotnet' -Arguments @(
    'test', 'tests/Essentials.Tests/Essentials.Tests.csproj', '-c', $Configuration, '--no-build'
)
Invoke-Step -Name 'region tests' -Program 'dotnet' -Arguments @(
    'test', 'tests/regions/Regions.Tests.csproj', '-c', $Configuration
)
Invoke-Step -Name 'static checks' -Program 'python' -Arguments @('scripts/static_checks.py')

if (Get-Command ruff -ErrorAction SilentlyContinue) {
    Invoke-Step -Name 'ruff' -Program 'ruff' -Arguments @('check', 'tests', 'scripts', 'setup.py')
}
else {
    Write-Warning 'ruff is not installed; the Python lint was skipped.'
}

Write-Output 'All steps passed.'
