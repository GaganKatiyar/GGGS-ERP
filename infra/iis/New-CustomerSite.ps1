<#
.SYNOPSIS
    Creates one customer's installation on this server: database, IIS site, worker service and
    settings, then sets it up and invites its first administrator (ADR-14).

.DESCRIPTION
    Safe to run again: each step checks what is already there and only adds what is missing, and the
    generated database password is kept in the installation's settings, never changed. Run it as a
    Windows administrator who is also a sysadmin on the SQL Server (Windows authentication).

    Before running it:
      - add the customer in the platform console (its code is -CustomerCode), with a plan;
      - build a release with Publish-Release.ps1;
      - install the ASP.NET Core Hosting Bundle (the .NET 10 runtime and the IIS module);
      - import a TLS certificate for -HostName and a token-signing certificate into
        LocalMachine\My, and give "IIS AppPool\PeopleOS-<code>" read access to the token-signing
        certificate's private key (certlm.msc > the certificate > All Tasks > Manage Private Keys).

    What it creates, for customer code "acme" and -Root D:\PeopleOS:
        D:\PeopleOS\acme\api        the site (IIS site and app pool "PeopleOS-acme")
        D:\PeopleOS\acme\worker     the worker (Windows service "PeopleOS-Worker-acme")
        D:\PeopleOS\acme\files      uploaded documents
        D:\PeopleOS\acme\keys       the Data Protection key ring both processes share
        D:\PeopleOS\acme\secrets    the encrypted secret store
        D:\PeopleOS\acme\customer.json   what Update-CustomerSites.ps1 needs to upgrade it
        SQL database peopleos_acme, with login acme_app (read/write only)

.PARAMETER CustomerCode
    The customer's code in the platform register: lower-case letters, digits and hyphens.

.PARAMETER HostName
    The address people use, for example acme.nutsandbolts.example.

.PARAMETER SqlServer
    The SQL Server instance, for example sql01 or sql01\HR.

.PARAMETER AdministratorEmail
    The customer's first administrator, who is emailed an invitation.

.PARAMETER PlatformConnectionString
    The connection to the GGGSPlatform database for the gggs_tenant login (docs/gggs-database-contract.md).

.PARAMETER TlsCertificateThumbprint
    The certificate for the https binding. Without it the site gets an http binding only, which is
    for a test server behind a TLS-terminating proxy.

.PARAMETER TokenCertificateThumbprint
    The certificate the site signs its OpenID Connect tokens with.

.PARAMETER Release
    The folder Publish-Release.ps1 produced.

.PARAMETER Root
    Where installations live on this server.

.EXAMPLE
    .\New-CustomerSite.ps1 -CustomerCode acme -HostName acme.nutsandbolts.example -SqlServer sql01 `
        -AdministratorEmail owner@acme.example -PlatformConnectionString $nab `
        -TlsCertificateThumbprint 1A2B... -TokenCertificateThumbprint 3C4D... -Release D:\PeopleOS\releases\current
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-z0-9][a-z0-9-]{1,31}$')]
    [string] $CustomerCode,

    [Parameter(Mandatory = $true)]
    [string] $HostName,

    [Parameter(Mandatory = $true)]
    [string] $SqlServer,

    [Parameter(Mandatory = $true)]
    [string] $AdministratorEmail,

    [Parameter(Mandatory = $true)]
    [string] $PlatformConnectionString,

    [string] $TlsCertificateThumbprint,

    [Parameter(Mandatory = $true)]
    [string] $TokenCertificateThumbprint,

    [Parameter(Mandatory = $true)]
    [string] $Release,

    [string] $Root = 'D:\PeopleOS'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'CustomerSite.Common.ps1')

Assert-Administrator
Import-Module WebAdministration

$site = Get-CustomerPaths -Root $Root -CustomerCode $CustomerCode
$database = "peopleos_$($CustomerCode.Replace('-', '_'))"
$appLogin = "$($CustomerCode.Replace('-', '_'))_app"
$publicUrl = if ($TlsCertificateThumbprint) { "https://$HostName" } else { "http://$HostName" }

foreach ($required in 'api', 'worker', 'migrations\efbundle.exe') {
    if (-not (Test-Path (Join-Path $Release $required))) {
        throw "$Release has no $required. Build it with Publish-Release.ps1."
    }
}

# --- The customer must be in the register first -----------------------------------------------

Write-Step "Checking that '$CustomerCode' is in the platform register"
$found = Invoke-SqlScalar -ConnectionString $PlatformConnectionString `
    -Sql 'SELECT COUNT(*) FROM platform.Tenant WHERE Code = @code' -Parameters @{ code = $CustomerCode }
if ($found -eq 0) {
    throw "Customer '$CustomerCode' is not in the platform register. Add it in the platform console first."
}

# --- Folders ------------------------------------------------------------------------------------

Write-Step "Creating $($site.Home)"
foreach ($folder in $site.Api, $site.Worker, $site.Files, $site.Keys, $site.Secrets) {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
}

# --- Database and login -------------------------------------------------------------------------

$master = "Server=$SqlServer;Database=master;Integrated Security=True;TrustServerCertificate=True"
$owner = "Server=$SqlServer;Database=$database;Integrated Security=True;TrustServerCertificate=True"

Write-Step "Creating database $database"
if ($PSCmdlet.ShouldProcess($database, 'Create database')) {
    Invoke-SqlNonQuery -ConnectionString $master -Sql "IF DB_ID(N'$database') IS NULL CREATE DATABASE [$database];"
}

# The password is generated once and lives only in the installation's settings.
$existing = Read-InstallationSettings -Path $site.ApiSettings
$appPassword = if ($existing) { ([System.Data.SqlClient.SqlConnectionStringBuilder]::new($existing.ConnectionStrings.AppDb)).Password } else { New-Password }

Write-Step "Creating login $appLogin (read/write only)"
if ($PSCmdlet.ShouldProcess($appLogin, 'Create login')) {
    Invoke-SqlNonQuery -ConnectionString $master -Sql @"
IF SUSER_ID(N'$appLogin') IS NULL
    CREATE LOGIN [$appLogin] WITH PASSWORD = N'$($appPassword.Replace("'", "''"))', DEFAULT_DATABASE = [$database], CHECK_POLICY = ON, CHECK_EXPIRATION = OFF;
"@
    Invoke-SqlNonQuery -ConnectionString $owner -Sql @"
IF DATABASE_PRINCIPAL_ID(N'$appLogin') IS NULL CREATE USER [$appLogin] FOR LOGIN [$appLogin];
ALTER ROLE [db_datareader] ADD MEMBER [$appLogin];
ALTER ROLE [db_datawriter] ADD MEMBER [$appLogin];
IF IS_ROLEMEMBER(N'db_owner', N'$appLogin') = 1 ALTER ROLE [db_owner] DROP MEMBER [$appLogin];
"@
}

Write-Step 'Applying migrations'
if ($PSCmdlet.ShouldProcess($database, 'Migrate')) {
    Invoke-MigrationBundle -Release $Release -ConnectionString $owner
}

# --- Binaries and settings ----------------------------------------------------------------------

Write-Step 'Copying the release'
if ($PSCmdlet.ShouldProcess($site.Home, 'Copy binaries')) {
    Copy-Release -Release $Release -Site $site
}

$appDb = "Server=$SqlServer;Database=$database;User ID=$appLogin;Password=$appPassword;TrustServerCertificate=True;Encrypt=True"
Write-InstallationSettings -Site $site -CustomerCode $CustomerCode -PublicUrl $publicUrl -AppDb $appDb `
    -PlatformDb $PlatformConnectionString -TokenCertificateThumbprint $TokenCertificateThumbprint

@{
    customerCode = $CustomerCode
    hostName     = $HostName
    sqlServer    = $SqlServer
    database     = $database
    publicUrl    = $publicUrl
    appPool      = $site.AppPool
    siteName     = $site.SiteName
    service      = $site.Service
} | ConvertTo-Json | Set-Content -Path $site.Manifest -Encoding utf8

# --- IIS ----------------------------------------------------------------------------------------

Write-Step "Creating app pool and site $($site.SiteName)"
if ($PSCmdlet.ShouldProcess($site.SiteName, 'Create IIS site')) {
    if (-not (Test-Path "IIS:\AppPools\$($site.AppPool)")) {
        New-WebAppPool -Name $site.AppPool | Out-Null
    }
    Set-ItemProperty "IIS:\AppPools\$($site.AppPool)" -Name managedRuntimeVersion -Value ''
    Set-ItemProperty "IIS:\AppPools\$($site.AppPool)" -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty "IIS:\AppPools\$($site.AppPool)" -Name startMode -Value 'AlwaysRunning'

    if (-not (Get-Website -Name $site.SiteName)) {
        if ($TlsCertificateThumbprint) {
            New-Website -Name $site.SiteName -PhysicalPath $site.Api -ApplicationPool $site.AppPool `
                -HostHeader $HostName -Port 443 -Ssl -SslFlags 1 | Out-Null
            (Get-WebBinding -Name $site.SiteName -Protocol https).AddSslCertificate($TlsCertificateThumbprint, 'My')
        }
        else {
            New-Website -Name $site.SiteName -PhysicalPath $site.Api -ApplicationPool $site.AppPool `
                -HostHeader $HostName -Port 80 | Out-Null
        }
    }
}

# --- Worker service -----------------------------------------------------------------------------

Write-Step "Creating Windows service $($site.Service)"
if ($PSCmdlet.ShouldProcess($site.Service, 'Create service')) {
    if (-not (Get-Service -Name $site.Service -ErrorAction SilentlyContinue)) {
        $exe = Join-Path $site.Worker 'Gggs.Worker.exe'
        & sc.exe create $site.Service binPath= "`"$exe`"" start= delayed-auto obj= "NT SERVICE\$($site.Service)" DisplayName= "PeopleOS worker ($CustomerCode)" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Creating the service $($site.Service) failed." }
        & sc.exe failure $site.Service reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null
    }

    # Both processes read appsettings.Production.json.
    Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($site.Service)" -Name Environment `
        -Type MultiString -Value @('DOTNET_ENVIRONMENT=Production')
}

Write-Step 'Granting folder access'
Grant-InstallationAccess -Site $site

# --- Setup, then start --------------------------------------------------------------------------

Write-Step "Setting the installation up and inviting $AdministratorEmail"
if ($PSCmdlet.ShouldProcess($CustomerCode, 'Gggs.Worker --init')) {
    Invoke-WorkerInit -Site $site -AdministratorEmail $AdministratorEmail
}

Write-Step 'Starting'
if ($PSCmdlet.ShouldProcess($site.SiteName, 'Start')) {
    Start-Service -Name $site.Service
    Start-WebAppPool -Name $site.AppPool -ErrorAction SilentlyContinue
    Start-Website -Name $site.SiteName -ErrorAction SilentlyContinue
    Test-Ready -PublicUrl $publicUrl
}

Write-Step "Done. $publicUrl is $CustomerCode's site; $AdministratorEmail has been invited."
