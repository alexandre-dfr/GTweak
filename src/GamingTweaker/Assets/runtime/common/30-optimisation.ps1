# ---------------------------------------------------------------------------
# Aides du menu Optimisation.
# ---------------------------------------------------------------------------

function Get-GTWindowsBuild {
    $v = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name 'CurrentBuildNumber' -ErrorAction Stop).CurrentBuildNumber
    return [int]$v
}

# Convention des listes ($Selection) : « * » = tous les elements autorises, « !x » = exclusion de x, sinon noms explicites.
# Seuls les noms de -Allowed peuvent etre retenus. Names : elements a traiter (ordre de -Allowed) ;
# Unknown : noms explicites hors de -Allowed (le script appelant doit alors abandonner l'option, sans rien modifier).
function Resolve-GTListSelection {
    param([string[]]$Selection = @(), [string[]]$Allowed = @())
    $sel = @($Selection | Where-Object { $_ })
    $all = [bool]($sel -contains '*')
    $excluded = @($sel | Where-Object { $_.StartsWith('!') } | ForEach-Object { $_.Substring(1) })
    $explicit = @($sel | Where-Object { ($_ -ne '*') -and -not $_.StartsWith('!') })
    $names = @(); $unknown = @()
    foreach ($a in $Allowed) {
        $isExplicit = (@($explicit | Where-Object { $_ -ieq $a }).Count -gt 0)
        $isExcluded = (@($excluded | Where-Object { $_ -ieq $a }).Count -gt 0)
        if (($isExplicit -or $all) -and -not $isExcluded) { $names += $a }
    }
    foreach ($x in $explicit) {
        if (@($Allowed | Where-Object { $_ -ieq $x }).Count -eq 0) { $unknown += $x }
    }
    return @{ Names = [string[]]$names; Unknown = [string[]]$unknown }
}

# ---- Souris : SPI_SETMOUSE ----------------------------------------------------

function ConvertTo-GTMouseSpiArgs($Threshold1, $Threshold2, $Speed) {
    $r = New-Object 'int[]' 3
    $vals = @($Threshold1, $Threshold2, $Speed)
    for ($i = 0; $i -lt 3; $i++) {
        $n = 0
        if ([int]::TryParse([string]$vals[$i], [ref]$n)) { $r[$i] = $n }
    }
    return ,$r
}

# Applique a la session en cours les valeurs du registre (sans attendre la prochaine ouverture de session). Echec ignore.
function Update-GTMouseParams {
    try {
        $k = Get-ItemProperty -LiteralPath 'HKCU:\Control Panel\Mouse' -ErrorAction Stop
        $a = ConvertTo-GTMouseSpiArgs $k.MouseThreshold1 $k.MouseThreshold2 $k.MouseSpeed
        if (-not ('GTNative.Spi' -as [type])) {
            Add-Type -Namespace 'GTNative' -Name 'Spi' -MemberDefinition '[DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);'
        }
        [void][GTNative.Spi]::SystemParametersInfo(4, 0, $a, 0)
    } catch { }
}

# ---- Programmes lances au demarrage (StartupApproved) ---------------------------------

# Cle d'une entree : portee:type:nom (meme format que StartupKey.Make cote C#).
function Get-GTStartupKey([string]$Scope, [string]$Kind, [string]$Name) { return ($Scope + ':' + $Kind + ':' + $Name) }

# Windows note « desactive » par un premier octet impair (3, 7), « active » par un octet pair (2, 6) ou l'absence de valeur.
function Test-GTStartupDisabled($Bytes) {
    if ($null -eq $Bytes) { return $false }
    $b = [byte[]]@($Bytes)
    return (($b.Length -gt 0) -and (($b[0] -band 1) -eq 1))
}

function New-GTStartupDisabledValue {
    $b = New-Object 'byte[]' 12
    $b[0] = 3
    [Array]::Copy([BitConverter]::GetBytes([DateTime]::UtcNow.ToFileTimeUtc()), 0, $b, 4, 8)
    return ,$b
}

# Entrees de securite jamais proposees ni desactivees (meme regle que StartupSecurity cote C#).
function Test-GTStartupSecurity([string]$Name) {
    return [bool]($Name -match '^(SecurityHealth\w*|MSASCui\w*|Windows ?Defender\w*|WindowsSecurity\w*|Sophos\b.*|Avast\b.*|AVG\b.*|Bitdefender\b.*|Kaspersky\b.*|Norton\b.*|McAfee\b.*|ESET\b.*|Malwarebytes\b.*)$')
}

function Get-GTStartupEntries {
    $cv = '\SOFTWARE\Microsoft\Windows\CurrentVersion'
    $res = @()
    $sources = @(
        @('HKCU', 'Run', ('HKCU:' + $cv + '\Run')),
        @('HKLM', 'Run', ('HKLM:' + $cv + '\Run')),
        @('HKLM', 'Run32', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run')
    )
    foreach ($s in $sources) {
        $k = Get-Item -LiteralPath $s[2] -ErrorAction SilentlyContinue
        if (-not $k) { continue }
        foreach ($n in $k.GetValueNames()) {
            if ($n -and -not (Test-GTStartupSecurity $n)) { $res += [pscustomobject]@{ Key = (Get-GTStartupKey $s[0] $s[1] $n); Scope = $s[0]; Kind = $s[1]; Name = $n; ApprovedPath = ($s[0] + ':' + $cv + '\Explorer\StartupApproved\' + $s[1]) } }
        }
    }
    foreach ($f in @(@('HKCU', [Environment]::GetFolderPath('Startup')), @('HKLM', [Environment]::GetFolderPath('CommonStartup')))) {
        if (-not $f[1] -or -not (Test-Path -LiteralPath $f[1])) { continue }
        foreach ($file in @(Get-ChildItem -LiteralPath $f[1] -File -Force -ErrorAction SilentlyContinue)) {
            if (($file.Name -ieq 'desktop.ini') -or (Test-GTStartupSecurity $file.Name)) { continue }
            $res += [pscustomobject]@{ Key = (Get-GTStartupKey $f[0] 'StartupFolder' $file.Name); Scope = $f[0]; Kind = 'StartupFolder'; Name = $file.Name; ApprovedPath = ($f[0] + ':' + $cv + '\Explorer\StartupApproved\StartupFolder') }
        }
    }
    return $res
}

function Get-GTStartupApproved($Entry) {
    $v = Get-GTRegValue $Entry.ApprovedPath $Entry.Name
    if (-not $v.Existed -or $v.Type -ne 'Binary') { return $null }
    return ,[Convert]::FromBase64String([string]$v.Value)
}

# Desactive une entree (journalise par Set-TweakRegistry ; l'annulation retablit la valeur d'origine). Idempotent.
function Set-TweakStartupDisabled {
    param([Parameter(Mandatory)]$Entry)
    if (Test-GTStartupDisabled (Get-GTStartupApproved $Entry)) { return }
    Set-TweakRegistry -Path $Entry.ApprovedPath -Name $Entry.Name -Type Binary -Value (New-GTStartupDisabledValue)
}

# 'Applied' si au moins une entree existe et que toutes sont desactivees.
function Get-GTStartupState {
    $e = @(Get-GTStartupEntries)
    if ($e.Count -eq 0) { return 'NotApplied' }
    foreach ($x in $e) { if (-not (Test-GTStartupDisabled (Get-GTStartupApproved $x))) { return 'NotApplied' } }
    return 'Applied'
}

# ---- Taches planifiees des applications (opt.tasks-tierces) -------------------
# Taches hors de \Microsoft\ et de \GamingTweaker\, sans les antivirus (meme regle que Test-GTStartupSecurity).
# Cle de profil : chemin sans « \ » initial, « \ » -> « : » (interdit dans les noms de taches), accolades et crochets -> parentheses,
# tout autre caractere refuse par les profils -> « _ ». Meme regle que TachesTierces.Cle (C#).
function Get-GTTaskKey([string]$Path) {
    if (-not $Path) { return $null }
    $s = $Path.TrimStart('\') -replace '\\', ':'
    $s = $s -replace '[\{\[]', '(' -replace '[\}\]]', ')'
    $s = [regex]::Replace($s, "[^\p{L}\p{M}\p{N} _.\-+():',&\u00AE\u2122]", '_')
    if ($s -notmatch '^[\p{L}\p{N}]') { return $null }
    return $s
}

function Test-GTTaskTierce([string]$Path) {
    if (-not $Path -or $Path -like '\Microsoft\*' -or $Path -like '\GamingTweaker\*') { return $false }
    $nom = $Path.Substring($Path.LastIndexOf('\') + 1)
    $dossier = @($Path.TrimStart('\') -split '\\')[0]
    return -not ((Test-GTStartupSecurity $nom) -or (Test-GTStartupSecurity $dossier))
}

function Get-GTThirdPartyTasks {
    $res = @()
    foreach ($t in @(Get-ScheduledTask -ErrorAction Stop)) {
        $p = [string]$t.TaskPath + [string]$t.TaskName
        if (-not (Test-GTTaskTierce $p)) { continue }
        $k = Get-GTTaskKey $p
        if ($k) { $res += [pscustomobject]@{ Key = $k; Path = $p } }
    }
    return $res
}

# 'Applied' si au moins une tache d'application existe et que toutes sont desactivees.
function Get-GTThirdPartyTasksState {
    $t = @(Get-GTThirdPartyTasks)
    if ($t.Count -eq 0) { return 'NotApplied' }
    foreach ($x in $t) { if (Get-GTTaskEnabled $x.Path) { return 'NotApplied' } }
    return 'Applied'
}
