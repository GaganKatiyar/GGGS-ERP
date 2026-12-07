<#
.SYNOPSIS
    Builds a release folder that New-CustomerSite.ps1 and Update-CustomerSites.ps1 install from.

.DESCRIPTION
    One release serves every customer (ADR-14): the same binaries, the same migration bundle, with
    each installation's own appsettings.Production.json kept beside them on the server.

        <Output>\api\           Gggs.Api, with the Angular app in wwwroot (IIS, in-process)
        <Output>\worker\        Gggs.Worker (a Windows service)
        <Output>\migrations\    efbundle.exe: the EF migrations, runnable with no SDK on the server
        <Output>\release.json   version and build date

    Run from the repository root on a build machine with the .NET SDK and Node.js. It builds one
    project at a time, so it is slow but does not exhaust a small machine's memory.

.PARAMETER Output
    Where to put the release. Emptied first.

.PARAMETER Version
    Recorded in release.json. Defaults to the current commit's short hash.

.EXAMPLE
    .\infra\iis\Publish-Release.ps1 -Output D:\PeopleOS\releases\2026-12-07
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Output,

    [string] $Version
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$api = Join-Path $repo 'backend\Host\Gggs.Api\Gggs.Api.csproj'
$worker = Join-Path $repo 'backend\Host\Gggs.Worker\Gggs.Worker.csproj'
$migrations = Join-Path $repo 'backend\Data\Gggs.Data.Migrations\Gggs.Data.Migrations.csproj'

function Write-Step([string] $Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

function Invoke-Checked([string] $Description, [scriptblock] $Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Description failed (exit code $LASTEXITCODE)." }
}

if (-not $Version) {
    $Version = (git -C $repo rev-parse --short HEAD).Trim()
}

if (Test-Path $Output) {
    Remove-Item -Recurse -Force (Join-Path $Output '*')
}
New-Item -ItemType Directory -Force -Path $Output | Out-Null

Write-Step 'Publishing the API'
Invoke-Checked 'dotnet publish (API)' { dotnet publish $api -c Release -o (Join-Path $Output 'api') -nodeReuse:false -m:1 }

Write-Step 'Publishing the worker'
Invoke-Checked 'dotnet publish (worker)' { dotnet publish $worker -c Release -o (Join-Path $Output 'worker') -nodeReuse:false -m:1 }

Write-Step 'Building the Angular app'
Push-Location (Join-Path $repo 'frontend')
try {
    Invoke-Checked 'nx build' { npx nx build hrms-web --configuration production }
}
finally {
    Pop-Location
}

$browser = Join-Path $repo 'frontend\dist\apps\hrms-web\browser'
$wwwroot = Join-Path $Output 'api\wwwroot'
New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
Copy-Item -Recurse -Force (Join-Path $browser '*') $wwwroot

Write-Step 'Bundling the migrations'
New-Item -ItemType Directory -Force -Path (Join-Path $Output 'migrations') | Out-Null
Push-Location (Join-Path $repo 'backend')
try {
    Invoke-Checked 'dotnet tool restore' { dotnet tool restore }
    Invoke-Checked 'migrations bundle' {
        dotnet tool run dotnet-ef migrations bundle `
            --project $migrations --startup-project $migrations --context AppDbContext `
            --self-contained -r win-x64 --force `
            --output (Join-Path $Output 'migrations\efbundle.exe')
    }
}
finally {
    Pop-Location
}

@{ version = $Version; builtOn = (Get-Date).ToString('s') } |
    ConvertTo-Json | Set-Content -Path (Join-Path $Output 'release.json') -Encoding utf8

Write-Step "Release $Version is ready in $Output"
