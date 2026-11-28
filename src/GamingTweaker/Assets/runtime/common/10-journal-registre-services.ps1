# ---------------------------------------------------------------------------
# Journal d'annulation (journal.jsonl, une ligne JSON compacte par entree) et fonctions Set-Tweak*.
# Chaque fonction ecrit puis vide son entree sur disque AVANT de modifier : si l'ecriture echoue, elle leve
# une erreur et ne change rien. Kinds : registry, service, task, power, bcd, hosts, app, quarantine, regkey, regkeynew, nvdrs.
# ---------------------------------------------------------------------------

function Add-GTJournalLine([string]$Line) {
    # Ajoute une ligne et la force sur disque. Un fragment final sans saut de ligne final (ecriture interrompue) est tronque d'abord :
    # il precede toujours la modification, donc n'a jamais ete applique.
    try {
        $dir = Split-Path -Parent $GT_JournalPath
        if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($Line + "`n")
        $fs = New-Object System.IO.FileStream($GT_JournalPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::Read)
        try {
            if ($fs.Length -gt 0) {
                $all = New-Object byte[] ([int]$fs.Length)
                $fs.Position = 0
                $got = 0
                while ($got -lt $all.Length) { $n = $fs.Read($all, $got, $all.Length - $got); if ($n -le 0) { break }; $got += $n }
                if ($all[$all.Length - 1] -ne 10) { $fs.SetLength([long]([Array]::LastIndexOf($all, [byte]10) + 1)) }
            }
            $fs.Position = $fs.Length
            $fs.Write($bytes, 0, $bytes.Length)
            $fs.Flush($true)
        } finally { $fs.Dispose() }
    } catch {
        throw ('Écriture du journal impossible, aucune modification faite : ' + $_.Exception.Message)
    }
}

function Write-GTJournal([string]$Kind, [string]$Target, [bool]$Existed, $Before, $After, [string]$ValueType) {
    if ([string]::IsNullOrEmpty($GT_JournalPath)) { throw 'Journal d''annulation non configuré.' }
    if ([string]::IsNullOrEmpty([string]$script:GT_CurrentItem)) { throw 'Option courante inconnue : écriture au journal refusée, aucune modification faite.' }
    $e = [ordered]@{
        item    = [string]$script:GT_CurrentItem
        kind    = $Kind
        target  = $Target
        existed = $Existed
        before  = $Before
        after   = $After
    }
    if ($ValueType) { $e['valueType'] = $ValueType }
    Add-GTJournalLine (ConvertTo-Json -InputObject $e -Compress -Depth 5)
}

function Write-GTUndoneMarker([string]$Item) {
    Add-GTJournalLine (ConvertTo-Json -InputObject ([ordered]@{ item = $Item; kind = 'undone' }) -Compress)
}

# ---- Registre -------------------------------------------------------------

function Get-GTRegValue([string]$Path, [string]$Name) {
    # Renvoie @{ Existed; Type; Value } avec Value dans la forme JSON du journal.
    $k = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
    if (-not $k -or ($k.GetValueNames() -notcontains $Name)) { return @{ Existed = $false; Type = $null; Value = $null } }
    $kind = $k.GetValueKind($Name).ToString()
    $v = $k.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    switch ($kind) {
        'DWord'       { $v = [uint32][BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$v), 0) }
        'QWord'       { $v = [int64]$v }
        'Binary'      { $v = [Convert]::ToBase64String([byte[]]$v) }
        'MultiString' { $v = [string[]]@($v) }
    }
    return @{ Existed = $true; Type = $kind; Value = $v }
}

function ConvertTo-GTRegData([string]$Type, $Value) {
    switch ($Type) {
        'DWord'       { return [int][BitConverter]::ToInt32([BitConverter]::GetBytes([uint32]$Value), 0) }
        'QWord'       { return [int64]$Value }
        'Binary'      { if ($Value -is [string]) { return ,[byte[]][Convert]::FromBase64String($Value) } else { return ,[byte[]]@($Value) } }
        'MultiString' { return ,[string[]]@($Value) }
        default       { return [string]$Value }
    }
}

function Set-GTRegRaw([string]$Path, [string]$Name, [string]$Type, $Data) {
    if (-not (Test-Path -LiteralPath $Path)) { New-Item -Path $Path -Force | Out-Null }
    New-ItemProperty -LiteralPath $Path -Name $Name -PropertyType $Type -Value $Data -Force | Out-Null
}

function Set-TweakRegistry {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Name,
          [Parameter(Mandatory)][ValidateSet('DWord','QWord','String','ExpandString','MultiString','Binary')][string]$Type,
          [Parameter(Mandatory)]$Value)
    $cur = Get-GTRegValue $Path $Name
    $data = ConvertTo-GTRegData $Type $Value
    # La valeur journalisee « after » a la meme forme que « before » (relue apres ecriture dans la meme representation).
    $afterJson = switch ($Type) {
        'DWord'  { [uint32][BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$data), 0) }
        'Binary' { [Convert]::ToBase64String([byte[]]$data) }
        default  { $data }
    }
    Write-GTJournal 'registry' ($Path + '|' + $Name) $cur.Existed $cur.Value $afterJson $(if ($cur.Existed) { $cur.Type } else { $Type })
    Set-GTRegRaw $Path $Name $Type $data
}

# ---- Cles de registre entieres ------------------------------------------------------------

function ConvertTo-GTNativeKey([string]$Path) {
    # « HKCU:\x » -> « HKEY_CURRENT_USER\x » (format de reg.exe et de [Registry]::SetValue).
    if ($Path -match '^HKCU:\\?(.*)$') { return ('HKEY_CURRENT_USER\' + $Matches[1]) }
    if ($Path -match '^HKLM:\\?(.*)$') { return ('HKEY_LOCAL_MACHINE\' + $Matches[1]) }
    throw ('Chemin de registre non pris en charge : ' + $Path)
}

# reg.exe ecrit parfois son message de reussite sur la sortie d'erreur : sans ErrorActionPreference = Continue, 2>&1 leverait une erreur.
function Invoke-GTRegExe([string[]]$Arguments) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $o = & reg.exe @Arguments 2>&1 } finally { $ErrorActionPreference = $old }
    return $o
}

function Export-GTRegistryKey([string]$Path, [string]$File) {
    $o = Invoke-GTRegExe @('export', (ConvertTo-GTNativeKey $Path), $File, '/y')
    if (($LASTEXITCODE -ne 0) -or -not (Test-Path -LiteralPath $File)) { throw ('Export de la clé ' + $Path + ' impossible : ' + ($o -join ' ')) }
}

function Import-GTRegistryFile([string]$File) {
    $o = Invoke-GTRegExe @('import', $File)
    if ($LASTEXITCODE -ne 0) { throw ('Import de ' + $File + ' impossible : ' + ($o -join ' ')) }
}

function Remove-GTRegistryKey([string]$Path) {
    Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
}

# Vrai si la cle existe et possede une valeur par defaut.
function Test-GTRegistryKeyDefault([string]$Path) {
    $k = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
    if (-not $k) { return $false }
    return [bool]($k.GetValueNames() -contains '')
}

# Supprime une cle entiere apres l'avoir exportee (.reg) dans le dossier de la session ; l'annulation la reimporte.
# Renvoie $true si la cle existait (et a ete supprimee), $false sinon (rien n'est journalise).
function Remove-TweakRegistryKey {
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    if ([string]::IsNullOrEmpty($GT_JournalPath)) { throw 'Journal d''annulation non configuré.' }
    $dir = Split-Path -Parent $GT_JournalPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $file = Join-Path $dir ('regkey-' + [Guid]::NewGuid().ToString('N') + '.reg')
    Export-GTRegistryKey $Path $file
    try { Write-GTJournal 'regkey' $Path $true $file $null }
    catch { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue; throw }
    Remove-GTRegistryKey $Path
    return $true
}

# Cree une cle (et ses parents) avec une valeur par defaut vide. L'annulation retire la cle la plus haute creee,
# ou seulement la valeur par defaut si la cle existait deja sans elle.
# Renvoie $true si quelque chose a ete cree, $false si la cle avait deja sa valeur par defaut.
function Add-TweakRegistryKey {
    param([Parameter(Mandatory)][string]$Path)
    if (Test-GTRegistryKeyDefault $Path) { return $false }
    $existed = Test-Path -LiteralPath $Path
    $target = $Path
    if (-not $existed) {
        # Plus haut ancetre absent : c'est lui qu'il faudra supprimer pour revenir a l'etat d'origine.
        $cur = $Path
        while ($true) {
            $parent = Split-Path -Parent $cur
            if ((-not $parent) -or ($parent -match '^HK(CU|LM):\\?$') -or (Test-Path -LiteralPath $parent)) { $target = $cur; break }
            $cur = $parent
        }
    }
    Write-GTJournal 'regkeynew' $target $existed $null $Path
    [Microsoft.Win32.Registry]::SetValue((ConvertTo-GTNativeKey $Path), '', '', [Microsoft.Win32.RegistryValueKind]::String)
    return $true
}

# ---- Services ---------------------------------------------------------------

function Get-GTServiceStart([string]$Name) {
    # Automatic / AutomaticDelayed / Manual / Disabled (lu dans le registre : Start + DelayedAutostart).
    $k = Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $Name) -ErrorAction SilentlyContinue
    if (-not $k) { return $null }
    switch ([int]$k.Start) {
        2 { if ([int]$k.DelayedAutostart -eq 1) { return 'AutomaticDelayed' } else { return 'Automatic' } }
        3 { return 'Manual' }
        4 { return 'Disabled' }
        0 { return 'Boot' }
        1 { return 'System' }
    }
    return $null
}

function Set-GTServiceStart([string]$Name, [string]$StartType) {
    $map = @{ Automatic = 'auto'; AutomaticDelayed = 'delayed-auto'; Manual = 'demand'; Disabled = 'disabled'; Boot = 'boot'; System = 'system' }
    if (-not $map.ContainsKey($StartType)) { throw ('Type de démarrage inconnu : ' + $StartType) }
    $out = & sc.exe config $Name start= $map[$StartType] 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('sc.exe config a échoué pour ' + $Name + ' : ' + ($out -join ' ')) }
}

function Set-TweakService {
    param([Parameter(Mandatory)][string]$Name,
          [Parameter(Mandatory)][ValidateSet('Automatic','AutomaticDelayed','Manual','Disabled')][string]$StartType)
    $before = Get-GTServiceStart $Name
    if (-not $before) { Skip-GTItem ('Service ' + $Name + ' absent de cette machine.') }
    Write-GTJournal 'service' $Name $true $before $StartType
    Set-GTServiceStart $Name $StartType
}

# ---- Taches planifiees --------------------------------------------------------

function Split-GTTaskPath([string]$Path) {
    $i = $Path.LastIndexOf('\')
    $dir = $Path.Substring(0, $i + 1); if (-not $dir) { $dir = '\' }
    return @{ Dir = $dir; Name = $Path.Substring($i + 1) }
}

function Set-TweakTask {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][bool]$Enabled)
    $p = Split-GTTaskPath $Path
    $t = Get-ScheduledTask -TaskPath $p.Dir -TaskName $p.Name -ErrorAction SilentlyContinue
    if (-not $t) { Skip-GTItem ('Tâche planifiée ' + $Path + ' absente de cette machine.') }
    $before = [bool]($t.State -ne 'Disabled')
    Write-GTJournal 'task' $Path $true $before $Enabled
    try {
        if ($Enabled) { Enable-ScheduledTask -TaskPath $p.Dir -TaskName $p.Name -ErrorAction Stop | Out-Null }
        else { Disable-ScheduledTask -TaskPath $p.Dir -TaskName $p.Name -ErrorAction Stop | Out-Null }
    } catch {
        # Tâche protégée par Windows (accès refusé même en administrateur) : laissée telle quelle, signalée, et ignorée par la
        # détection ensuite ; le reste de l'option s'applique.
        if (-not (Test-GTAccesRefuse $_)) { throw }
        Add-GTTacheProtegee $Path
        Add-GTCleanDetail ('tâche protégée par Windows laissée telle quelle : ' + $p.Name)
    }
    Clear-GTTaskCache
}

function Test-GTAccesRefuse($ErrorRecord) {
    $e = $ErrorRecord.Exception
    while ($null -ne $e) {
        if ($e -is [UnauthorizedAccessException]) { return $true }
        if ($e.HResult -eq -2147024891) { return $true }   # 0x80070005 E_ACCESSDENIED
        $e = $e.InnerException
    }
    return [bool]([string]$ErrorRecord.Exception.Message -match '(?i)access is denied|accès refusé')
}

# Tâches que Windows refuse de modifier (même en administrateur) : HKLM\SOFTWARE\GamingTweaker\TachesProtegees, lu par la détection.
$script:GT_CleTachesProtegees = 'HKLM:\SOFTWARE\GamingTweaker\TachesProtegees'
function Add-GTTacheProtegee([string]$Path) {
    try {
        if (-not (Test-Path -LiteralPath $script:GT_CleTachesProtegees)) { New-Item -Path $script:GT_CleTachesProtegees -Force | Out-Null }
        New-ItemProperty -LiteralPath $script:GT_CleTachesProtegees -Name $Path -Value 1 -PropertyType DWord -Force | Out-Null
    } catch { }
}
function Test-GTTacheProtegee([string]$Path) {
    try { return ($null -ne (Get-ItemProperty -LiteralPath $script:GT_CleTachesProtegees -Name $Path -ErrorAction Stop)) } catch { return $false }
}
