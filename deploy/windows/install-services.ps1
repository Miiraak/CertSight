<#
.SYNOPSIS
    Installe ou met à jour les services Windows de CertSight (Web et Worker).

.DESCRIPTION
    Procédure complète : docs/deployment.md §4.
    À exécuter dans une console PowerShell administrateur, après avoir extrait l'archive dans -InstallDir,
    défini les variables d'environnement machine (§4.2) et appliqué les migrations (§4.3).
    Le script est réexécutable : il met à jour les services existants et leur recopie la configuration
    machine (variables contenant « __ », ASPNETCORE_* et DOTNET_*) ; le réexécuter après toute modification
    de ces variables. Les deux services redémarrent seuls
    après un arrêt inattendu.

.PARAMETER InstallDir
    Dossier contenant web\ et worker\ (par défaut C:\CertSight).

.PARAMETER Urls
    Adresses d'écoute de CertSight Web (par défaut https://0.0.0.0:443).

.PARAMETER Uninstall
    Arrête et supprime les deux services ; les fichiers et la base de données sont conservés.

.PARAMETER PreserveConfiguration
    Conserve l'environnement et les adresses d'écoute des services existants, modifiés depuis l'application locale.

.PARAMETER MigrationBundle
    Exécute uniquement le bundle de migration. Avec PreserveConfiguration, utilise la base effective du service Web.

.EXAMPLE
    .\install-services.ps1 -InstallDir C:\CertSight -Urls https://0.0.0.0:443
#>
[CmdletBinding()]
param(
    [string] $InstallDir = 'C:\CertSight',
    [string] $Urls = 'https://0.0.0.0:443',
    [switch] $Uninstall,
    [switch] $PreserveConfiguration,
    [string] $MigrationBundle
)

$ErrorActionPreference = 'Stop'

$principal = [Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Ce script doit être exécuté dans une console PowerShell administrateur.'
}

if ($MigrationBundle) {
    if ($PreserveConfiguration -and (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSightWeb')) {
        $serviceEnvironment = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSightWeb' -Name Environment).Environment
        $connection = @($serviceEnvironment | Where-Object { $_ -like 'ConnectionStrings__CertSight=*' })
        if ($connection.Count -ne 1 -or [string]::IsNullOrWhiteSpace($connection[0].Split('=', 2)[1])) {
            throw 'Connexion PostgreSQL absente ou ambiguë dans la configuration du service Web.'
        }
        $env:ConnectionStrings__CertSight = $connection[0].Split('=', 2)[1]
    }
    & $MigrationBundle
    if ($LASTEXITCODE -ne 0) {
        throw "Échec de la migration (code $LASTEXITCODE)."
    }
    return
}

$services = @(
    @{ Name = 'CertSightWeb'; DisplayName = 'CertSight Web'; Exe = Join-Path $InstallDir 'web\CertSight.Web.exe'; Arguments = "--urls $Urls" },
    @{ Name = 'CertSightWorker'; DisplayName = 'CertSight Worker'; Exe = Join-Path $InstallDir 'worker\CertSight.Worker.exe'; Arguments = '' }
)

function Invoke-Sc {
    & sc.exe @args | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe $($args -join ' ') a échoué (code $LASTEXITCODE)."
    }
}

if ($Uninstall) {
    foreach ($service in $services) {
        if (Get-Service -Name $service.Name -ErrorAction SilentlyContinue) {
            Stop-Service -Name $service.Name -ErrorAction SilentlyContinue
            Invoke-Sc delete $service.Name
            Write-Host "Service $($service.Name) supprimé."
        }
    }
    return
}

if (-not [Environment]::GetEnvironmentVariable('ConnectionStrings__CertSight', 'Machine')) {
    throw 'Variable machine ConnectionStrings__CertSight absente : voir docs/deployment.md §4.2.'
}

$keysPath = [Environment]::GetEnvironmentVariable('DataProtection__KeysPath', 'Machine')
if ([string]::IsNullOrWhiteSpace($keysPath) -or $keysPath -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\]+\\[^\\]+(?:\\|$))' -or -not (Test-Path -LiteralPath $keysPath -PathType Container)) {
    throw 'DataProtection__KeysPath doit désigner un dossier existant par un chemin absolu : voir docs/deployment.md §4.2.'
}

# Services see machine variables defined after boot only after a reboot: copy the configuration
# (names with "__", ASPNETCORE_*, DOTNET_*) into each service's own environment.
$configuration = @([Environment]::GetEnvironmentVariables('Machine').GetEnumerator() |
    Where-Object { $_.Key -match '^[A-Za-z][A-Za-z0-9]*__' -or $_.Key -match '^(ASPNETCORE|DOTNET)_' } |
    Sort-Object Key |
    ForEach-Object { '{0}={1}' -f $_.Key, $_.Value })

foreach ($service in $services) {
    if (-not (Test-Path $service.Exe)) {
        throw "Fichier introuvable : $($service.Exe). Extraire l'archive dans $InstallDir."
    }

    $binaryPath = ('"{0}" {1}' -f $service.Exe, $service.Arguments).Trim()
    $existing = Get-Service -Name $service.Name -ErrorAction SilentlyContinue
    if ($existing) {
        Stop-Service -Name $service.Name -ErrorAction SilentlyContinue
        # Registry rather than sc.exe: Windows PowerShell 5.1 does not escape the quotes of the path for native commands.
        if ($PreserveConfiguration -and $service.Name -eq 'CertSightWeb') {
            $previousPath = (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($service.Name)" -Name ImagePath).ImagePath
            if ($previousPath -match ' --urls (.+)$') {
                $binaryPath = '"{0}" --urls {1}' -f $service.Exe, $Matches[1]
            }
        }
        Set-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($service.Name)" -Name ImagePath -Value $binaryPath
        Set-Service -Name $service.Name -DisplayName $service.DisplayName -StartupType Automatic
        Write-Host "Service $($service.Name) mis à jour."
    }
    else {
        New-Service -Name $service.Name -DisplayName $service.DisplayName -StartupType Automatic -BinaryPathName $binaryPath | Out-Null
        Write-Host "Service $($service.Name) créé."
    }

    if (-not ($existing -and $PreserveConfiguration)) {
        New-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($service.Name)" -Name Environment `
            -PropertyType MultiString -Value $configuration -Force | Out-Null
    }

    # Reprise : redémarrage après 5 s après un plantage ou un arrêt avec code non nul (redémarrage du Worker).
    Invoke-Sc failure $service.Name reset= 86400 actions= restart/5000/restart/5000/restart/5000
    Invoke-Sc failureflag $service.Name 1

    Start-Service -Name $service.Name
}

Get-Service -Name ($services | ForEach-Object { $_.Name }) | Format-Table -AutoSize Name, Status, StartType
