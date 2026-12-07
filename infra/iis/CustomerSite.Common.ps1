# Helpers shared by New-CustomerSite.ps1 and Update-CustomerSites.ps1. Dot-sourced, not run.

function Write-Step([string] $Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

function Assert-Administrator {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this from an elevated PowerShell (Run as administrator).'
    }
}

# Every name one installation uses, derived from its code so the scripts can never disagree.
function Get-CustomerPaths([string] $Root, [string] $CustomerCode) {
    $installation = Join-Path $Root $CustomerCode
    [pscustomobject]@{
        Code           = $CustomerCode
        Home           = $installation
        Api            = Join-Path $installation 'api'
        Worker         = Join-Path $installation 'worker'
        Files          = Join-Path $installation 'files'
        Keys           = Join-Path $installation 'keys'
        Secrets        = Join-Path $installation 'secrets'
        Manifest       = Join-Path $installation 'customer.json'
        ApiSettings    = Join-Path $installation 'api\appsettings.Production.json'
        WorkerSettings = Join-Path $installation 'worker\appsettings.Production.json'
        AppPool        = "PeopleOS-$CustomerCode"
        SiteName       = "PeopleOS-$CustomerCode"
        Service        = "PeopleOS-Worker-$CustomerCode"
    }
}

function Invoke-SqlNonQuery([string] $ConnectionString, [string] $Sql) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
    $connection.Open()
    try {
        $command = $connection.CreateCommand()
        $command.CommandTimeout = 0
        $command.CommandText = $Sql
        $command.ExecuteNonQuery() | Out-Null
    }
    finally {
        $connection.Close()
    }
}

function Invoke-SqlScalar([string] $ConnectionString, [string] $Sql, [hashtable] $Parameters = @{}) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
    $connection.Open()
    try {
        $command = $connection.CreateCommand()
        $command.CommandText = $Sql
        foreach ($name in $Parameters.Keys) {
            $command.Parameters.AddWithValue("@$name", $Parameters[$name]) | Out-Null
        }
        return $command.ExecuteScalar()
    }
    finally {
        $connection.Close()
    }
}

# Letters and digits only, so it never needs escaping in a connection string or in JSON.
function New-Password([int] $Length = 32) {
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
    $bytes = New-Object byte[] $Length
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
}

function Read-InstallationSettings([string] $Path) {
    if (Test-Path $Path) { return Get-Content $Path -Raw | ConvertFrom-Json }
    return $null
}

function Invoke-MigrationBundle([string] $Release, [string] $ConnectionString) {
    & (Join-Path $Release 'migrations\efbundle.exe') --connection $ConnectionString
    if ($LASTEXITCODE -ne 0) { throw "The migration bundle failed (exit code $LASTEXITCODE)." }
}

# Mirrors the release into the site, leaving the installation's own settings and app_offline.htm.
function Copy-Release([string] $Release, $Site) {
    foreach ($pair in @(@('api', $Site.Api), @('worker', $Site.Worker))) {
        & robocopy (Join-Path $Release $pair[0]) $pair[1] /MIR /NFL /NDL /NJH /NJS /NP `
            /XF appsettings.Production.json app_offline.htm | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copying $($pair[0]) to $($pair[1]) failed (robocopy $LASTEXITCODE)." }
    }
    $global:LASTEXITCODE = 0
}

# The installation's settings, the same in both processes but for each one's secret file.
function Write-InstallationSettings($Site, [string] $CustomerCode, [string] $PublicUrl, [string] $AppDb,
    [string] $PlatformDb, [string] $TokenCertificateThumbprint) {
    foreach ($process in @(@('api', $Site.ApiSettings), @('worker', $Site.WorkerSettings))) {
        $settings = [ordered]@{
            ConnectionStrings = [ordered]@{ AppDb = $AppDb; PlatformDb = $PlatformDb; Redis = '' }
            Gggs              = [ordered]@{
                Installation   = [ordered]@{ CustomerCode = $CustomerCode; PublicUrl = $PublicUrl }
                Platform       = [ordered]@{ DeploymentProfile = 'OnPremise' }
                Storage        = [ordered]@{ FileSystem = [ordered]@{ RootPath = $Site.Files } }
                DataProtection = [ordered]@{ KeysPath = $Site.Keys }
                Secrets        = [ordered]@{ File = [ordered]@{ FilePath = (Join-Path $Site.Secrets "$($process[0])-secrets.protected.json") } }
                Notifications  = [ordered]@{ AppBaseUrl = $PublicUrl }
                Sso            = [ordered]@{ PublicOrigin = $PublicUrl }
                Identity       = [ordered]@{ Tokens = [ordered]@{ Issuer = "$PublicUrl/"; SigningCertificateThumbprint = $TokenCertificateThumbprint } }
            }
        }
        $settings | ConvertTo-Json -Depth 10 | Set-Content -Path $process[1] -Encoding utf8
    }
}

function Grant-InstallationAccess($Site) {
    $pool = "IIS AppPool\$($Site.AppPool)"
    $service = "NT SERVICE\$($Site.Service)"

    & icacls $Site.Api /grant "${pool}:(OI)(CI)RX" /T /Q | Out-Null
    & icacls $Site.Worker /grant "${service}:(OI)(CI)RX" /T /Q | Out-Null
    foreach ($folder in $Site.Files, $Site.Keys, $Site.Secrets) {
        & icacls $folder /grant "${pool}:(OI)(CI)M" "${service}:(OI)(CI)M" /T /Q | Out-Null
    }

    # The settings hold the database password: readable by the one process that needs them.
    & icacls $Site.ApiSettings /inheritance:r /grant:r 'Administrators:F' 'SYSTEM:F' "${pool}:R" /Q | Out-Null
    & icacls $Site.WorkerSettings /inheritance:r /grant:r 'Administrators:F' 'SYSTEM:F' "${service}:R" /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Granting access to $($Site.Home) failed." }
}

# Gggs.Worker --init: every module's defaults, and an invitation to the first administrator.
function Invoke-WorkerInit($Site, [string] $AdministratorEmail) {
    $previous = $env:DOTNET_ENVIRONMENT
    Push-Location $Site.Worker
    try {
        $env:DOTNET_ENVIRONMENT = 'Production'
        & (Join-Path $Site.Worker 'Gggs.Worker.exe') --init $AdministratorEmail
        if ($LASTEXITCODE -ne 0) { throw 'Setup reported failures (see above). Fix them and run the script again.' }
    }
    finally {
        Pop-Location
        $env:DOTNET_ENVIRONMENT = $previous
    }
}

function Test-Ready([string] $PublicUrl) {
    for ($attempt = 1; $attempt -le 10; $attempt++) {
        try {
            $response = Invoke-WebRequest -Uri "$PublicUrl/health/ready" -UseBasicParsing -TimeoutSec 30
            if ($response.StatusCode -eq 200) {
                Write-Host "    $PublicUrl/health/ready answered 200" -ForegroundColor DarkGray
                return
            }
        }
        catch {
            Start-Sleep -Seconds 6
        }
    }
    Write-Warning "$PublicUrl/health/ready did not answer. Check DNS for the host name, the binding and the site's event log."
}
