<#
.SYNOPSIS
    Upgrades every customer installation on this server (or the ones named) to a release.

.DESCRIPTION
    One customer at a time, so a failure stops before it reaches the next one:
      1. back up the customer's database (unless -SkipBackup);
      2. take the site offline (app_offline.htm) and stop the worker service;
      3. apply the release's migrations;
      4. copy the release in, keeping the installation's appsettings.Production.json;
      5. run setup again (Gggs.Worker --init, without an administrator) so new modules get their
         defaults - every seeder is idempotent;
      6. start the worker, bring the site back and check /health/ready.

    Installations are found by their customer.json, written by New-CustomerSite.ps1. Run it as a
    Windows administrator who is also a sysadmin on the SQL Server.

.PARAMETER Release
    The folder Publish-Release.ps1 produced.

.PARAMETER Root
    Where installations live on this server.

.PARAMETER CustomerCode
    Only these customers. All of them when omitted.

.PARAMETER BackupFolder
    Where the SQL Server writes the pre-upgrade backups (a path on the SQL Server host).

.PARAMETER SkipBackup
    Upgrades without a backup. Only for a test server.

.EXAMPLE
    .\Update-CustomerSites.ps1 -Release D:\PeopleOS\releases\2026-12-07 -BackupFolder E:\Backups
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [string] $Release,

    [string] $Root = 'D:\PeopleOS',

    [string[]] $CustomerCode,

    [string] $BackupFolder,

    [switch] $SkipBackup
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'CustomerSite.Common.ps1')

Assert-Administrator
Import-Module WebAdministration

if (-not $SkipBackup -and -not $BackupFolder) {
    throw 'Give -BackupFolder (on the SQL Server host), or -SkipBackup on a test server.'
}

$installations = Get-ChildItem -Path $Root -Directory |
    Where-Object { Test-Path (Join-Path $_.FullName 'customer.json') } |
    ForEach-Object { Get-Content (Join-Path $_.FullName 'customer.json') -Raw | ConvertFrom-Json } |
    Where-Object { -not $CustomerCode -or $CustomerCode -contains $_.customerCode }

if (-not $installations) {
    throw "No installations found under $Root."
}

$version = (Get-Content (Join-Path $Release 'release.json') -Raw | ConvertFrom-Json).version
Write-Step "Upgrading $(@($installations).Count) installation(s) to $version"

foreach ($installation in $installations) {
    $site = Get-CustomerPaths -Root $Root -CustomerCode $installation.customerCode
    $owner = "Server=$($installation.sqlServer);Database=$($installation.database);Integrated Security=True;TrustServerCertificate=True"
    $offline = Join-Path $site.Api 'app_offline.htm'

    Write-Step "$($installation.customerCode): $($installation.publicUrl)"
    if (-not $PSCmdlet.ShouldProcess($installation.customerCode, "Upgrade to $version")) {
        continue
    }

    if (-not $SkipBackup) {
        $file = Join-Path $BackupFolder "$($installation.database)-$(Get-Date -Format 'yyyyMMdd-HHmmss').bak"
        Write-Host "    backing up to $file" -ForegroundColor DarkGray
        Invoke-SqlNonQuery -ConnectionString $owner -Sql "BACKUP DATABASE [$($installation.database)] TO DISK = N'$file' WITH COPY_ONLY, INIT, COMPRESSION"
    }

    Write-Host '    stopping' -ForegroundColor DarkGray
    Set-Content -Path $offline -Value '<!doctype html><title>Upgrading</title><p>Nuts and Bolts is being upgraded. Please try again in a few minutes.</p>' -Encoding utf8
    Stop-Service -Name $site.Service -ErrorAction SilentlyContinue

    try {
        Write-Host '    migrating' -ForegroundColor DarkGray
        Invoke-MigrationBundle -Release $Release -ConnectionString $owner

        Write-Host '    copying the release' -ForegroundColor DarkGray
        Copy-Release -Release $Release -Site $site
        Grant-InstallationAccess -Site $site

        Write-Host '    running setup for new defaults' -ForegroundColor DarkGray
        Invoke-WorkerInit -Site $site -AdministratorEmail ''
    }
    catch {
        Write-Warning "$($installation.customerCode) was left offline: $($_.Exception.Message)"
        throw
    }

    Write-Host '    starting' -ForegroundColor DarkGray
    Start-Service -Name $site.Service
    Remove-Item -Path $offline -Force
    Test-Ready -PublicUrl $installation.publicUrl
}

Write-Step "Done: every installation is on $version."
