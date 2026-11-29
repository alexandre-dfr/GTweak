# ---- BCD --------------------------------------------------------------------

function Get-GTBcdValue([string[]]$Lines, [string]$Name) {
    # Renvoie la valeur de l'element dans la sortie de « bcdedit /enum {current} », ou $null s'il est absent.
    foreach ($l in $Lines) {
        if ($l -match ('^\s*' + [regex]::Escape($Name) + '\s+(.+?)\s*$')) { return $Matches[1] }
    }
    return $null
}

function ConvertTo-GTBcdCanonical([string]$Value) {
    # Les booleens s'affichent traduits (Yes/Oui/Ja/Si/Sim, No/Non/Nein/Nao...) : on les ramene a yes/no.
    # Une autre valeur n'est acceptee que si c'est un mot ASCII simple (non traduit par bcdedit) ; sinon erreur.
    $d = $Value.Normalize([Text.NormalizationForm]::FormD)
    $plain = (($d.ToCharArray() | Where-Object { [Globalization.CharUnicodeInfo]::GetUnicodeCategory($_) -ne 'NonSpacingMark' }) -join '').ToLowerInvariant()
    if (@('yes', 'oui', 'ja', 'si', 'sim', 'true') -contains $plain) { return 'yes' }
    if (@('no', 'non', 'nein', 'nao', 'nee', 'false') -contains $plain) { return 'no' }
    if ($Value -match '^[A-Za-z0-9_{}\-.:,]+$') { return $Value }
    throw ('Valeur BCD « ' + $Value + ' » non reconnue : modification refusée.')
}

function Set-TweakBcd {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Value)
    $lines = & bcdedit.exe /enum '{current}' 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('bcdedit /enum a échoué, aucune modification faite : ' + ($lines -join ' ')) }
    $shown = Get-GTBcdValue ([string[]]@($lines)) $Name
    $cur = $null; if ($null -ne $shown) { $cur = ConvertTo-GTBcdCanonical $shown }
    Write-GTJournal 'bcd' $Name ($null -ne $cur) $cur $Value
    $out = & bcdedit.exe /set $Name $Value 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('bcdedit /set a échoué : ' + ($out -join ' ')) }
}

# Valeur actuelle d'un element du BCD ({current}) ramenee a une forme canonique, ou $null s'il est absent.
function Get-GTBcdCurrent([string]$Name) {
    $lines = & bcdedit.exe /enum '{current}' 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('bcdedit /enum a échoué : ' + ($lines -join ' ')) }
    $shown = Get-GTBcdValue ([string[]]@($lines)) $Name
    if ($null -eq $shown) { return $null }
    return (ConvertTo-GTBcdCanonical $shown)
}

# Idempotent : ne journalise ni ne modifie si l'element a deja la valeur.
function Set-TweakBcdIfNeeded {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Value)
    $cur = Get-GTBcdCurrent $Name
    if (($null -ne $cur) -and ($cur -eq $Value)) { return }
    Set-TweakBcd -Name $Name -Value $Value
}

# Supprime un element du BCD s'il existe (l'annulation le remet a sa valeur d'origine). Rien si absent.
function Remove-TweakBcd {
    param([Parameter(Mandatory)][string]$Name)
    $cur = Get-GTBcdCurrent $Name
    if ($null -eq $cur) { return }
    Write-GTJournal 'bcd' $Name $true $cur $null
    $out = & bcdedit.exe /deletevalue $Name 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('bcdedit /deletevalue a échoué : ' + ($out -join ' ')) }
}

# Retour au defaut (scripts revert, sans journal) : supprime l'element s'il existe.
function Reset-GTBcdValue([string]$Name) {
    if ($null -eq (Get-GTBcdCurrent $Name)) { return }
    $out = & bcdedit.exe /deletevalue $Name 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('bcdedit /deletevalue a échoué : ' + ($out -join ' ')) }
}

# ---- Fichier hosts ----------------------------------------------------------

$script:GT_HostsMarker = '# GamingTweaker'

function Get-GTHostsDefault { return (Join-Path $env:SystemRoot 'System32\drivers\etc\hosts') }

function Add-GTHostsLines([string]$HostsPath, [string[]]$NewLines) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    $existing = @(); if (Test-Path -LiteralPath $HostsPath) { $existing = @([IO.File]::ReadAllLines($HostsPath)) }
    [IO.File]::WriteAllLines($HostsPath, [string[]]($existing + $NewLines), $enc)
}

function Remove-GTHostsLines([string]$HostsPath, [string[]]$Lines) {
    if (-not (Test-Path -LiteralPath $HostsPath)) { return }
    $enc = New-Object System.Text.UTF8Encoding($false)
    $left = New-Object System.Collections.Generic.List[string]
    $toRemove = New-Object System.Collections.Generic.List[string]; $toRemove.AddRange([string[]]@($Lines))
    foreach ($l in [IO.File]::ReadAllLines($HostsPath)) {
        $i = $toRemove.IndexOf($l)
        if ($i -ge 0) { $toRemove.RemoveAt($i) } else { $left.Add($l) }
    }
    [IO.File]::WriteAllLines($HostsPath, $left.ToArray(), $enc)
}

function Add-TweakHosts {
    param([Parameter(Mandatory)][string[]]$Domains, [string]$HostsPath)
    if (-not $HostsPath) { $HostsPath = Get-GTHostsDefault }
    $existing = @(); if (Test-Path -LiteralPath $HostsPath) { $existing = @([IO.File]::ReadAllLines($HostsPath)) }
    $new = @()
    foreach ($d in $Domains) {
        $line = '0.0.0.0 ' + $d + ' ' + $script:GT_HostsMarker
        if (($existing -notcontains $line) -and ($new -notcontains $line)) { $new += $line }
    }
    if ($new.Count -eq 0) { return }
    Write-GTJournal 'hosts' $HostsPath $true $null $new
    Add-GTHostsLines $HostsPath $new
}

# ---- Applications -----------------------------------------------------------

# Paquets jamais retires, meme si un script le demande : Store, WebView2, superpositions Xbox, winget, bibliotheques, panneaux GPU/audio.
function Test-GTProtectedApp([string]$Name) {
    if ([string]::IsNullOrEmpty($Name)) { return $true }
    if ($Name -match 'WebView') { return $true }
    return [bool]($Name -match '(?i)^(Microsoft\.WindowsStore|Microsoft\.StorePurchaseApp|Microsoft\.Services\.Store|Microsoft\.DesktopAppInstaller|Microsoft\.Winget|Microsoft\.VCLibs|Microsoft\.UI\.Xaml|Microsoft\.NET\.Native|Microsoft\.WindowsAppRuntime|Microsoft\.WinAppRuntime|MicrosoftCorporationII\.WinAppRuntime|Microsoft\.Xbox(GamingOverlay|IdentityProvider|GameCallableUI|SpeechToTextOverlay|GameOverlay)|Microsoft\.Xbox\.TCUI|Microsoft\.GamingServices|Microsoft\.MicrosoftEdge|NVIDIACorp\.|AdvancedMicroDevicesInc|RealtekSemiconductorCorp|Realtek|AppUp\.Intel)')
}

# -StoreId : identifiant Microsoft Store, ecrit dans le journal (champ after) pour la reinstallation a l'annulation.
function Remove-TweakApp {
    param([Parameter(Mandatory)][string]$Package, [string]$StoreId)
    if (Test-GTProtectedApp $Package) { throw ('Application protégée, jamais retirée : ' + $Package) }
    $pk = @(Get-AppxPackage -Name $Package -AllUsers -ErrorAction SilentlyContinue)
    $prov = @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq $Package })
    if ($pk.Count -eq 0 -and $prov.Count -eq 0) { Skip-GTItem ('Application ' + $Package + ' absente de cette machine.') }
    $after = $null; if (-not [string]::IsNullOrWhiteSpace($StoreId)) { $after = $StoreId }
    foreach ($p in $pk) {
        Write-GTJournal 'app' $p.PackageFullName $true $p.PackageFullName $after
        Remove-AppxPackage -Package $p.PackageFullName -AllUsers
    }
    foreach ($q in $prov) {
        # Image provisionnee : retiree pour que l'application ne revienne pas aux nouveaux comptes.
        if ($pk.Count -eq 0) { Write-GTJournal 'app' $q.PackageName $true $q.PackageName $after }
        Remove-AppxProvisionedPackage -Online -PackageName $q.PackageName | Out-Null
    }
}

# ---- Quarantaine ------------------------------------------------------------

function Move-TweakQuarantine {
    param([Parameter(Mandatory)][string]$File)
    if ([string]::IsNullOrEmpty($GT_QuarantineDir)) { throw 'Dossier de quarantaine non configuré.' }
    if (-not (Test-Path -LiteralPath $File)) { Skip-GTItem ('Fichier ' + $File + ' absent.') }
    $dest = Join-Path $GT_QuarantineDir ([Guid]::NewGuid().ToString('N') + '_' + (Split-Path -Leaf $File))
    Write-GTJournal 'quarantine' $File $true $File $dest
    New-Item -ItemType Directory -Force -Path $GT_QuarantineDir | Out-Null
    Move-Item -LiteralPath $File -Destination $dest -Force
}

# ---- Annulation -------------------------------------------------------------

function Read-GTJournal {
    # Entrees du journal (objets). Derniere ligne illisible ignoree ; ligne illisible au milieu : erreur.
    if (-not (Test-Path -LiteralPath $GT_JournalPath)) { return @() }
    $lines = @([IO.File]::ReadAllLines($GT_JournalPath, [Text.Encoding]::UTF8) | Where-Object { $_.Trim() })
    $res = @()
    for ($i = 0; $i -lt $lines.Count; $i++) {
        try { $res += ,(ConvertFrom-Json -InputObject $lines[$i]) }
        catch {
            if ($i -eq $lines.Count - 1) { continue }
            throw ('Journal corrompu (entrée ' + ($i + 1) + '), annulation impossible.')
        }
    }
    return $res
}

function Restore-GTEntry($E) {
    switch ($E.kind) {
        'registry' {
            $p = $E.target.IndexOf('|'); $path = $E.target.Substring(0, $p); $name = $E.target.Substring($p + 1)
            if ($E.existed) { Set-GTRegRaw $path $name $E.valueType (ConvertTo-GTRegData $E.valueType $E.before) }
            elseif ((Get-GTRegValue $path $name).Existed) { Remove-ItemProperty -LiteralPath $path -Name $name -ErrorAction Stop }
            if ($path -ieq 'HKCU:\Control Panel\Mouse') { Update-GTMouseParams }
        }
        'service'    { Set-GTServiceStart $E.target ([string]$E.before) }
        'task' {
            $p = Split-GTTaskPath $E.target
            $cur = Get-GTTaskEnabled $E.target
            # Déjà dans l'état d'origine (tâche protégée jamais modifiée, ou rétablie par Windows) : rien à faire.
            if ($null -ne $cur -and $cur -ne [bool]$E.before) {
                if ([bool]$E.before) { Enable-ScheduledTask -TaskPath $p.Dir -TaskName $p.Name | Out-Null }
                else { Disable-ScheduledTask -TaskPath $p.Dir -TaskName $p.Name | Out-Null }
            }
            Clear-GTTaskCache
        }
        'power' {
            $t = $E.target -split '\|'
            Set-GTPowerValue $t[0] $t[1] $t[2] @($E.before)[0] @($E.before)[1]
        }
        'bcd' {
            if ($E.existed) { $o = & bcdedit.exe /set $E.target ([string]$E.before) 2>&1 }
            else { $o = & bcdedit.exe /deletevalue $E.target 2>&1 }
            if ($LASTEXITCODE -ne 0) { throw ('bcdedit a échoué : ' + ($o -join ' ')) }
        }
        'powerplan' {
            if (-not (Test-GTSchemeExiste ([string]$E.before))) { throw ('Le plan d''alimentation d''origine ' + $E.before + ' n''existe plus.') }
            Set-GTActiveScheme ([string]$E.before)
        }
        'powerscheme' { }   # le plan cree reste disponible (reutilise a la prochaine application)
        'hibernate'   { if ((Get-GTHibernateEnabled) -ne [bool]$E.before) { Set-GTHibernate ([bool]$E.before) } }
        'devicepower' {
            # Un peripherique debranche depuis n'est plus a restaurer.
            if (@(Get-GTPowerDevices | Where-Object { $_.InstanceName -eq $E.target }).Count -gt 0) { Set-GTDevicePower $E.target ([bool]$E.before) }
        }
        'hosts'      { Remove-GTHostsLines $E.target ([string[]]@($E.after)) }
        'nvdrs' {
            $id = ConvertFrom-GTNvId ([string]$E.target)
            Initialize-GTNvDrs
            if ($E.existed) { $null = [GTNative.NvDrs]::Ecrire($id, [uint32][long]$E.before) } else { [GTNative.NvDrs]::Retirer($id) }
        }
        'quarantine' {
            if ((Test-Path -LiteralPath $E.before) -and -not (Test-Path -LiteralPath $E.after)) { return }  # deja restaure
            if (Test-Path -LiteralPath $E.before) { throw ('Impossible de restaurer ' + $E.before + ' : un fichier existe déjà à cet emplacement.') }
            $dir = Split-Path -Parent $E.before
            if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
            Move-Item -LiteralPath $E.after -Destination $E.before
        }
        'regkey' {
            # Cle supprimee : ce qui a pu etre recree depuis est remplace par la sauvegarde exportee.
            if (-not (Test-Path -LiteralPath $E.before)) { throw ('Sauvegarde du registre introuvable : ' + $E.before) }
            if (Test-Path -LiteralPath $E.target) { Remove-GTRegistryKey $E.target }
            Import-GTRegistryFile $E.before
        }
        'regkeynew' {
            if ($E.existed) {
                # La cle existait sans valeur par defaut : seule celle-ci est retiree.
                if (Test-GTRegistryKeyDefault $E.after) {
                    $hive = if ($E.after -match '^HKLM:') { [Microsoft.Win32.Registry]::LocalMachine } else { [Microsoft.Win32.Registry]::CurrentUser }
                    $sk = $hive.OpenSubKey(($E.after -replace '^HK(CU|LM):\\?', ''), $true)
                    try { $sk.DeleteValue('', $false) } finally { $sk.Dispose() }
                }
            }
            elseif (Test-Path -LiteralPath $E.target) { Remove-GTRegistryKey $E.target }
        }
        'app' { }
        'newfile' {
            # Fichier cree par l'application : supprime ; son dossier aussi s'il a ete cree par elle et qu'il est vide.
            if (Test-Path -LiteralPath $E.target) { Remove-Item -LiteralPath $E.target -Force -ErrorAction Stop }
            if ([bool]$E.before) {
                $d = Split-Path -Parent $E.target
                if ((Test-Path -LiteralPath $d) -and @(Get-ChildItem -LiteralPath $d -Force -ErrorAction SilentlyContinue).Count -eq 0) { Remove-Item -LiteralPath $d -Force -ErrorAction Stop }
            }
        }
        'wingetapp' {
            if (-not (Install-GTWingetPackage ([string]$E.target) ([string]$E.before))) { throw ('winget est introuvable : réinstallez ' + [string]$E.target + ' à la main (winget install ' + [string]$E.target + ').') }
        }
        'dismfeature' {
            if ((Get-GTOptionalFeatureState ([string]$E.target)) -ne 'Enabled') { Invoke-GTDism -Arguments @('/Online', '/Enable-Feature', ('/FeatureName:' + $E.target), '/NoRestart') | Out-Null }
        }
        'dismcapability' {
            if (@(Get-GTCapabilityInstalled (Get-GTCapabilityBaseName ([string]$E.target))).Count -eq 0) { Invoke-GTDism -Arguments @('/Online', '/Add-Capability', ('/CapabilityName:' + $E.target)) | Out-Null }
        }
        default { throw ('Type d''entrée de journal inconnu : ' + $E.kind) }
    }
}

# Restaure une option : ses entrees posterieures au dernier marqueur « undone », en ordre inverse.
# Un marqueur « undone » avec une cible (fichier restaure ou supprime depuis la quarantaine) n'ecarte que les entrees
# anterieures de cette cible. Une entree en echec n'empeche pas les suivantes ; l'option echoue a la fin (sans marqueur, donc rejouable).
function Restore-GTItem([Parameter(Mandatory)][string]$Item) {
    $all = @(Read-GTJournal | Where-Object { $_.item -eq $Item })
    if ($all.Count -eq 0) { Skip-GTItem 'Rien à annuler : aucune entrée de journal pour cette option.' }
    $lastMarker = -1
    for ($i = 0; $i -lt $all.Count; $i++) { if ($all[$i].kind -eq 'undone' -and [string]::IsNullOrEmpty([string]$all[$i].target)) { $lastMarker = $i } }
    $entries = @()
    for ($i = $lastMarker + 1; $i -lt $all.Count; $i++) {
        $e = $all[$i]
        if ($e.kind -eq 'undone') { continue }
        $cible = [string]$e.target
        $traitee = $false
        if (-not [string]::IsNullOrEmpty($cible)) {
            for ($k = $i + 1; $k -lt $all.Count; $k++) {
                if ($all[$k].kind -eq 'undone' -and [string]$all[$k].target -eq $cible) { $traitee = $true; break }
            }
        }
        if (-not $traitee) { $entries += ,$e }
    }
    if ($entries.Count -eq 0) { Skip-GTItem 'Option déjà annulée.' }
    [array]::Reverse($entries)
    $errors = @(); $manual = @()
    $storeDone = @()
    foreach ($e in $entries) {
        if ($e.kind -eq 'app') {
            # Reinstallation depuis le Store par winget si l'identifiant est connu, sinon message pour la faire a la main.
            $short = ([string]$e.target -split '_')[0]
            $sid = [string]$e.after
            if ([string]::IsNullOrWhiteSpace($sid)) { $manual += $short; continue }
            if ($storeDone -contains $sid) { continue }
            $storeDone += $sid
            try { if (-not (Install-GTWingetPackage $sid 'msstore')) { $manual += $short } }
            catch { $errors += ('app ' + $short + ' : ' + $_.Exception.Message) }
            continue
        }
        try { Restore-GTEntry $e } catch { $errors += ([string]$e.kind + ' ' + [string]$e.target + ' : ' + $_.Exception.Message) }
    }
    if ($errors.Count -gt 0) { throw ($errors -join ' ; ') }
    Write-GTUndoneMarker $Item
    if ($manual.Count -gt 0) { Skip-GTItem ('Réinstallation manuelle nécessaire (Microsoft Store) : ' + ($manual -join ', ')) }
}
