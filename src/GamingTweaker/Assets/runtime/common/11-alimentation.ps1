# ---- Alimentation -----------------------------------------------------------

function Get-GTActiveScheme {
    $o = (& powercfg.exe /getactivescheme) -join ' '
    if ($o -match '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})') { return $Matches[1] }
    throw 'Plan d''alimentation actif introuvable.'
}

function ConvertFrom-GTPowerQuery([string[]]$Lines) {
    # Independant de la langue : les deux dernieres valeurs hexadecimales du bloc sont AC puis DC.
    $vals = @()
    foreach ($l in $Lines) {
        $m = [regex]::Match([string]$l, ':\s*0x([0-9a-fA-F]+)\s*$')
        if ($m.Success) { $vals += [Convert]::ToInt64($m.Groups[1].Value, 16) }
    }
    if ($vals.Count -lt 2) { throw 'Valeur d''alimentation illisible.' }
    return @{ AC = $vals[$vals.Count - 2]; DC = $vals[$vals.Count - 1] }
}

function Get-GTPowerValue([string]$Scheme, [string]$Sub, [string]$Setting) {
    # /qh : inclut les reglages caches (ex. CPMINCORES), que /query n'affiche pas.
    $o = & powercfg.exe /qh $Scheme $Sub $Setting
    if ($LASTEXITCODE -ne 0) { throw ('powercfg /qh a échoué pour ' + $Sub + ' ' + $Setting) }
    return (ConvertFrom-GTPowerQuery ([string[]]@($o)))
}

function Set-GTPowerValue([string]$Scheme, [string]$Sub, [string]$Setting, $Ac, $Dc) {
    & powercfg.exe /setacvalueindex $Scheme $Sub $Setting ([string]$Ac) | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'powercfg /setacvalueindex a échoué.' }
    & powercfg.exe /setdcvalueindex $Scheme $Sub $Setting ([string]$Dc) | Out-Null; if ($LASTEXITCODE -ne 0) { throw 'powercfg /setdcvalueindex a échoué.' }
    # Reappliquer le plan actif pour prise d'effet ; ne jamais changer de plan.
    if ((Get-GTActiveScheme) -ieq $Scheme) { & powercfg.exe /setactive $Scheme | Out-Null }
}

function Set-TweakPower {
    param([Parameter(Mandatory)][string]$Sub, [Parameter(Mandatory)][string]$Setting, [Parameter(Mandatory)][int]$Value)
    $scheme = Get-GTActiveScheme
    $cur = Get-GTPowerValue $scheme $Sub $Setting
    Write-GTJournal 'power' ($scheme + '|' + $Sub + '|' + $Setting) $true @($cur.AC, $cur.DC) @($Value, $Value)
    Set-GTPowerValue $scheme $Sub $Setting $Value $Value
}

# $null si le reglage n'existe pas dans ce plan (reglage cache absent de certaines machines).
function Get-GTPowerValueOrNull([string]$Scheme, [string]$Sub, [string]$Setting) {
    try { return (Get-GTPowerValue $Scheme $Sub $Setting) } catch { return $null }
}

# Idempotent : ne journalise ni ne modifie si AC et DC valent deja la valeur. Renvoie $false si le reglage est absent.
function Set-TweakPowerIfNeeded {
    param([Parameter(Mandatory)][string]$Sub, [Parameter(Mandatory)][string]$Setting, [Parameter(Mandatory)][int]$Value)
    $cur = Get-GTPowerValueOrNull (Get-GTActiveScheme) $Sub $Setting
    if ($null -eq $cur) { return $false }
    if (($cur.AC -ne $Value) -or ($cur.DC -ne $Value)) { Set-TweakPower -Sub $Sub -Setting $Setting -Value $Value }
    return $true
}

# 'Applied' si le reglage existe dans le plan actif et vaut la valeur en secteur et sur batterie, sinon 'NotApplied'.
function Get-GTPowerState {
    param([Parameter(Mandatory)][string]$Sub, [Parameter(Mandatory)][string]$Setting, [Parameter(Mandatory)][int]$Value)
    $cur = Get-GTPowerValueOrNull (Get-GTActiveScheme) $Sub $Setting
    if ($null -eq $cur) { return 'NotApplied' }
    if (($cur.AC -eq $Value) -and ($cur.DC -eq $Value)) { return 'Applied' }
    return 'NotApplied'
}

# Retour a une valeur par defaut (scripts revert, sans journal), sur le plan actif.
function Reset-GTPowerValue([string]$Sub, [string]$Setting, [int]$Ac, [int]$Dc) {
    $scheme = Get-GTActiveScheme
    if ($null -eq (Get-GTPowerValueOrNull $scheme $Sub $Setting)) { return }
    Set-GTPowerValue $scheme $Sub $Setting $Ac $Dc
}

# ---- Plans d'alimentation ----------------------------------------------------

function ConvertFrom-GTPowerSchemeList([string[]]$Lines) {
    # Sortie de « powercfg /list » (toute langue) : une ligne par plan, GUID puis nom entre parentheses, « * » pour le plan actif.
    $res = @()
    foreach ($l in $Lines) {
        $m = [regex]::Match([string]$l, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*(?:\((.*)\))?\s*(\*)?\s*$')
        if ($m.Success) { $res += ,@{ Guid = $m.Groups[1].Value.ToLowerInvariant(); Name = $m.Groups[2].Value; Active = $m.Groups[3].Success } }
    }
    return $res
}

function Test-GTSchemeInList([string[]]$Lines, [string]$Guid) {
    foreach ($s in @(ConvertFrom-GTPowerSchemeList $Lines)) { if ($s.Guid -eq $Guid.ToLowerInvariant()) { return $true } }
    return $false
}

function Get-GTSchemeLines { return [string[]]@(& powercfg.exe /list) }

# Vrai si le plan existe, y compris caché (absent de « powercfg /list » mais lisible par « powercfg /query »). Lecture seule.
function Test-GTSchemeExiste([string]$Guid) {
    if (Test-GTSchemeInList (Get-GTSchemeLines) $Guid) { return $true }
    $null = & powercfg.exe /query $Guid.ToLowerInvariant() 2>&1
    return ($LASTEXITCODE -eq 0)
}

function Set-GTActiveScheme([string]$Guid) {
    & powercfg.exe /setactive $Guid | Out-Null
    if ($LASTEXITCODE -ne 0) { throw ('powercfg /setactive a échoué pour le plan ' + $Guid + '.') }
}

# Change le plan actif ; l'annulation remet le plan precedent. Idempotent : rien si le plan est deja actif.
function Set-TweakActiveScheme {
    param([Parameter(Mandatory)][string]$Guid)
    $cur = Get-GTActiveScheme
    if ($cur -ieq $Guid) { return }
    if (-not (Test-GTSchemeInList (Get-GTSchemeLines) $Guid)) { throw ('Plan d''alimentation ' + $Guid + ' introuvable sur cette machine.') }
    Write-GTJournal 'powerplan' 'ActiveScheme' $true $cur $Guid.ToLowerInvariant()
    Set-GTActiveScheme $Guid
}

# Cree un plan d'alimentation systeme (High performance, Ultimate Performance...) sous son GUID d'origine, independant de la langue,
# s'il n'existe pas encore ; sinon le reutilise. La creation est journalisee (kind powerscheme) mais n'est pas supprimee a l'annulation :
# le plan reste disponible pour la prochaine application.
function Initialize-GTScheme {
    param([Parameter(Mandatory)][string]$Guid, [string]$Source)
    # Plan visible : rien à créer. Sinon, copie du modèle $Source (par défaut le plan lui-même) sous l'identifiant $Guid.
    if (Test-GTSchemeInList (Get-GTSchemeLines) $Guid) { return }
    $g = $Guid.ToLowerInvariant()
    $src = if ([string]::IsNullOrEmpty($Source)) { $g } else { $Source.ToLowerInvariant() }
    Write-GTJournal 'powerscheme' $g $false $null $g
    $out = & powercfg.exe -duplicatescheme $src $g 2>&1
    if (($LASTEXITCODE -ne 0) -and -not (Test-GTSchemeInList (Get-GTSchemeLines) $g)) {
        throw ('Le plan d''alimentation ' + $g + ' n''est pas disponible sur cette machine : ' + ($out -join ' '))
    }
}

# ---- Veille prolongee ---------------------------------------------------------

function ConvertTo-GTHibernateEnabled($RegValue) {
    if ($null -eq $RegValue) { return $false }
    try { return ([int64]$RegValue -ne 0) } catch { return $false }
}

# Valeur lue ($null si absente) : repli sur HibernateEnabledDefault, puis consideree activee (l'application se poursuit).
function Resolve-GTHibernateEnabled($Enabled, $Default) {
    if ($null -ne $Enabled) { return (ConvertTo-GTHibernateEnabled $Enabled) }
    if ($null -ne $Default) { return (ConvertTo-GTHibernateEnabled $Default) }
    return $true
}

# Lu dans le registre (HibernateEnabled) : independant de la langue de « powercfg /a ». Ne leve jamais d'erreur.
function Get-GTHibernateEnabled {
    $p = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -ErrorAction SilentlyContinue
    if (-not $p) { return $true }
    return (Resolve-GTHibernateEnabled $p.HibernateEnabled $p.HibernateEnabledDefault)
}

function Set-GTHibernate([bool]$Enabled) {
    $arg = 'off'; if ($Enabled) { $arg = 'on' }
    $out = & powercfg.exe /hibernate $arg 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('powercfg /hibernate ' + $arg + ' a échoué : ' + ($out -join ' ')) }
}

function Set-TweakHibernate {
    param([Parameter(Mandatory)][bool]$Enabled)
    $cur = Get-GTHibernateEnabled
    if ($cur -eq $Enabled) { return }
    Write-GTJournal 'hibernate' 'Hibernate' $true $cur $Enabled
    Set-GTHibernate $Enabled
    # Vérification : sans prise en charge de la veille prolongée (machine virtuelle, certains PC), powercfg réussit sans rien changer.
    if ((Get-GTHibernateEnabled) -ne $Enabled) { Skip-GTItem 'La veille prolongée n''est pas prise en charge par ce PC : rien n''a changé.' }
}

# ---- Gestion d'alimentation des peripheriques (MSPower_DeviceEnable) ---------------

# Enumeration de toute la classe WMI. Remplacee dans les tests.
function Get-GTPowerDevicesWmi {
    return @(Get-CimInstance -Namespace 'root\wmi' -ClassName 'MSPower_DeviceEnable' -ErrorAction Stop |
        ForEach-Object { [pscustomobject]@{ InstanceName = [string]$_.InstanceName; Enable = [bool]$_.Enable } })
}

# Une seule instance, lue par sa cle (GetInstance) : ne passe pas par l'enumeration de la classe.
function Get-GTPowerInstance([string]$InstanceName) {
    $k = New-CimInstance -Namespace 'root\wmi' -ClassName 'MSPower_DeviceEnable' -Key 'InstanceName' -Property @{ InstanceName = $InstanceName } -ClientOnly
    return (Get-CimInstance -InputObject $k -ErrorAction Stop)
}

# Identifiants PnP des cartes reseau physiques.
function Get-GTPhysicalNicIds {
    return @(Get-CimInstance -ClassName 'Win32_NetworkAdapter' -Filter 'PhysicalAdapter=True' -ErrorAction SilentlyContinue | ForEach-Object { [string]$_.PNPDeviceID } | Where-Object { $_ })
}

# Candidats du repli : peripheriques USB presents et cartes reseau physiques.
function Get-GTPowerCandidateIds {
    $ids = @(Get-CimInstance -ClassName 'Win32_PnPEntity' -Filter "PNPDeviceID LIKE 'USB\\%'" -ErrorAction SilentlyContinue | ForEach-Object { [string]$_.PNPDeviceID })
    $ids += @(Get-GTPhysicalNicIds)
    return @($ids | Where-Object { $_ } | Select-Object -Unique)
}

# Peripheriques a gestion d'alimentation, mis en cache par processus ; cache vide apres chaque modification (Set-GTDevicePower).
# Un seul pilote qui renvoie une instance defectueuse fait echouer l'enumeration entiere (« Objet non valide ») : chaque peripherique
# candidat est alors lu par sa cle (identifiant PnP + « _0 »), et ceux qui ne repondent pas sont ignores.
function Get-GTPowerDevices {
    if ($null -eq $script:GT_PowerDevicesCache) {
        try { $script:GT_PowerDevicesCache = @(Get-GTPowerDevicesWmi) }
        catch {
            $list = @()
            foreach ($id in @(Get-GTPowerCandidateIds)) {
                try {
                    $i = Get-GTPowerInstance ($id + '_0')
                    if ($i) { $list += [pscustomobject]@{ InstanceName = [string]$i.InstanceName; Enable = [bool]$i.Enable } }
                } catch { }
            }
            $script:GT_PowerDevicesCache = $list
        }
    }
    return $script:GT_PowerDevicesCache
}

function Select-GTUsbInstances([string[]]$InstanceNames) {
    return @($InstanceNames | Where-Object { $_ -match '^USB\\' })
}

# Une instance WMI porte l'identifiant PnP suivi de « _ » et d'un numero.
function Select-GTInstancesByPnpIds([string[]]$InstanceNames, [string[]]$PnpIds) {
    $res = @()
    foreach ($n in $InstanceNames) {
        foreach ($p in $PnpIds) {
            if ($p -and ($n -match ('^' + [regex]::Escape($p) + '_\d+$'))) { $res += $n; break }
        }
    }
    return $res
}

function Get-GTDevicePowerTargets([ValidateSet('Usb', 'Nic')][string]$Kind) {
    $names = @(Get-GTPowerDevices | ForEach-Object { $_.InstanceName })
    if ($Kind -eq 'Usb') { return @(Select-GTUsbInstances $names) }
    return @(Select-GTInstancesByPnpIds $names @(Get-GTPhysicalNicIds))
}

function Set-GTDevicePower([string]$InstanceName, [bool]$Enabled) {
    $inst = $null
    try { $inst = Get-GTPowerInstance $InstanceName } catch { }
    if (-not $inst) { throw ('Périphérique ' + $InstanceName + ' introuvable.') }
    $inst.Enable = $Enabled
    Set-CimInstance -InputObject $inst -ErrorAction Stop
    $script:GT_PowerDevicesCache = $null
}

function Set-TweakDevicePower {
    param([Parameter(Mandatory)][string]$InstanceName, [Parameter(Mandatory)][bool]$Enabled)
    $cur = @(Get-GTPowerDevices | Where-Object { $_.InstanceName -eq $InstanceName })
    if ($cur.Count -eq 0) { Skip-GTItem ('Périphérique ' + $InstanceName + ' absent de cette machine.') }
    if ($cur[0].Enable -eq $Enabled) { return }
    Write-GTJournal 'devicepower' $InstanceName $true $cur[0].Enable $Enabled
    Set-GTDevicePower $InstanceName $Enabled
}

# Tous les peripheriques USB (-Kind Usb) ou toutes les cartes reseau physiques (-Kind Nic). Renvoie $false si aucun n'existe.
# Un peripherique en erreur n'empeche pas les suivants. Si certains ont ete regles, ceux dont le pilote refuse sont cites dans une note ;
# l'option n'echoue que si aucun n'a pu l'etre.
function Set-TweakDevicePowerKind {
    param([Parameter(Mandatory)][ValidateSet('Usb', 'Nic')][string]$Kind, [Parameter(Mandatory)][bool]$Enabled)
    $targets = @(Get-GTDevicePowerTargets $Kind)
    if ($targets.Count -eq 0) { return $false }
    $state = @{}; foreach ($d in (Get-GTPowerDevices)) { $state[$d.InstanceName] = $d.Enable }
    $errors = @(); $done = 0
    foreach ($t in $targets) {
        if ($state[$t] -eq $Enabled) { $done++; continue }
        try { Set-TweakDevicePower -InstanceName $t -Enabled $Enabled; $done++ }
        catch {
            # Peripherique debranche en cours d'execution : ignore (le marqueur de skip ne doit pas devenir un echec).
            if (-not ([string]$_.Exception.Message).StartsWith('GTSKIP:')) { $errors += ($t + ' : ' + $_.Exception.Message) }
        }
    }
    if ($errors.Count -gt 0) {
        if ($done -eq 0) { throw ($errors -join ' ; ') }
        Set-GTItemNote ($done.ToString() + ' périphérique(s) réglé(s) ; ' + $errors.Count + ' refusé(s) par leur pilote, inchangé(s) : ' + ($errors -join ' ; '))
    }
    return $true
}

function Get-GTDevicePowerState([ValidateSet('Usb', 'Nic')][string]$Kind) {
    $targets = @(Get-GTDevicePowerTargets $Kind)
    if ($targets.Count -eq 0) { return 'NotApplied' }
    $state = @{}; foreach ($d in (Get-GTPowerDevices)) { $state[$d.InstanceName] = $d.Enable }
    foreach ($t in $targets) { if ($state[$t]) { return 'NotApplied' } }
    return 'Applied'
}

# Retour au defaut (scripts revert, sans journal) : reactive la gestion d'alimentation de tous les peripheriques du type.
function Reset-GTDevicePowerKind {
    param([Parameter(Mandatory)][ValidateSet('Usb', 'Nic')][string]$Kind)
    $state = @{}; foreach ($d in (Get-GTPowerDevices)) { $state[$d.InstanceName] = $d.Enable }
    foreach ($t in @(Get-GTDevicePowerTargets $Kind)) { if (-not $state[$t]) { Set-GTDevicePower $t $true } }
}
