# ---------------------------------------------------------------------------
# Aides des menus Bloatware et Mises a jour.
# ---------------------------------------------------------------------------

# ---- winget --------------------------------------------------------------------------------

# $GT_WingetPath : chemin de winget.exe vérifié par l'outil (paquet DesktopAppInstaller sous Program Files\WindowsApps), écrit dans l'en-tête
# de chaque script ; remplacé dans les tests. Jamais cherché dans le PATH (réduit aux dossiers système, l'alias WindowsApps n'y est pas).
# Renvoie $null si winget est absent.
function Get-GTWingetPath {
    if ($GT_WingetPath) { return $GT_WingetPath }
    return $null
}

# 0 = reussite ; -1978335135 (0x8A150061) = deja installe ; -1978335189 (0x8A15002B) = aucune mise a jour applicable.
# 0x8A15010D (-1978334963) = l'operation a abouti mais un redemarrage est requis : succes, avec une note de redemarrage.
function Test-GTWingetOk([int]$Code) {
    return ($Code -eq 0 -or $Code -eq -1978335135 -or $Code -eq -1978335189 -or (Test-GTWingetReboot $Code))
}

function Test-GTWingetReboot([int]$Code) { return ($Code -eq -1978334963) }

# Code acceptable pour la LISTE « winget upgrade » : 0, aucune mise a jour applicable ou aucun paquet trouve (meme regle que WingetProvider.CodeListeAcceptable).
function Test-GTWingetListOk([int]$Code) { return ($Code -eq 0 -or $Code -eq -1978335189 -or $Code -eq -1978335212) }

# Reinstalle un paquet. Renvoie $false si winget est absent (reinstallation a faire a la main), leve une erreur si winget echoue.
function Install-GTWingetPackage([string]$Id, [string]$Source) {
    $exe = Get-GTWingetPath
    if (-not $exe) { return $false }
    $r = Invoke-GTNative $exe @('install', '--source', $Source, '--id', $Id, '--exact', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity', '--silent')
    if (-not (Test-GTWingetOk $r.ExitCode)) {
        $tail = @($r.Output | Where-Object { $_.Trim() } | Select-Object -Last 2) -join ' '
        throw ('winget a échoué pour ' + $Id + ' (code ' + $r.ExitCode + ') : ' + $tail)
    }
    return $true
}

# Analyse la sortie de « winget upgrade » par la position des colonnes lues sur la ligne d'en-tete, au-dessus des tirets
# (independant de la langue). Meme algorithme que WingetProvider.Parse. Renvoie des objets Id / Name / Version / Available / Source.
function ConvertFrom-GTWingetUpgrade([string[]]$Lines) {
    $clean = @()
    foreach ($l in @($Lines)) {
        $t = [string]$l
        $cr = $t.LastIndexOf([char]13)
        if ($cr -ge 0) { $t = $t.Substring($cr + 1) }
        $clean += $t.TrimStart([char]0xFEFF).TrimEnd()
    }
    $sep = -1
    for ($i = 1; $i -lt $clean.Count; $i++) {
        if ($clean[$i] -match '^-{5,}$' -and $clean[$i - 1].Trim().Length -gt 0) { $sep = $i; break }
    }
    if ($sep -lt 0) { return @() }
    $header = $clean[$sep - 1]
    $starts = @()
    for ($p = 0; $p -lt $header.Length; $p++) {
        if ($header[$p] -ne ' ' -and ($p -eq 0 -or ($header[$p - 1] -eq ' ' -and ($p -eq 1 -or $header[$p - 2] -eq ' ')))) { $starts += $p }
    }
    if ($starts.Count -lt 3) { return @() }
    $res = @()
    for ($i = $sep + 1; $i -lt $clean.Count; $i++) {
        $row = $clean[$i]
        if ($row.Trim().Length -eq 0) { break }
        $ok = $true
        for ($k = 1; $k -lt $starts.Count; $k++) { if ($row.Length -gt $starts[$k] - 1 -and $row[$starts[$k] - 1] -ne ' ') { $ok = $false } }
        if (-not $ok -or $row.Length -le $starts[1]) { continue }
        $cells = @()
        for ($k = 0; $k -lt $starts.Count; $k++) {
            $from = $starts[$k]
            $to = if ($k + 1 -lt $starts.Count) { $starts[$k + 1] } else { $row.Length }
            if ($from -ge $row.Length) { $cells += ''; continue }
            $cells += $row.Substring($from, [Math]::Min($to, $row.Length) - $from).Trim()
        }
        $id = $cells[1]
        if ($id -notmatch '^[A-Za-z0-9][A-Za-z0-9._+\-]*$') { continue }
        $res += [pscustomobject]@{
            Id = $id; Name = $cells[0]; Version = $cells[2]
            Available = $(if ($cells.Count -gt 3) { $cells[3] } else { '' }); Source = $(if ($cells.Count -gt 4) { $cells[4] } else { '' })
        }
    }
    return $res
}

# ---- Applications : DISM ----------------------------------------------------------------------

function Get-GTOptionalFeatureState([string]$Name) {
    $f = Get-WindowsOptionalFeature -Online -FeatureName $Name -ErrorAction SilentlyContinue
    if ($null -eq $f) { return $null }
    return [string]$f.State
}

# Fonctionnalite facultative desactivee (journalisee). Renvoie $false si elle est absente ou deja desactivee.
function Set-TweakDismFeatureOff {
    param([Parameter(Mandatory)][string]$Name)
    if ((Get-GTOptionalFeatureState $Name) -ne 'Enabled') { return $false }
    Write-GTJournal 'dismfeature' $Name $true 'Enabled' 'Disabled'
    $r = Invoke-GTDism -Arguments @('/Online', '/Disable-Feature', ('/FeatureName:' + $Name), '/NoRestart')
    if ($r.RebootRequired) { $script:GT_DismReboot = $true }
    return $true
}

# Nom sans le suffixe de version (« App.StepsRecorder~~~~0.0.1.0 » -> « App.StepsRecorder »).
function Get-GTCapabilityBaseName([string]$Name) { return ($Name -replace '~~~~.*$', '') }

# Noms complets (avec suffixe de version) des fonctionnalites a la demande installees dont le nom commence par $Prefix.
function Get-GTCapabilityInstalled([string]$Prefix) {
    if ($null -eq $script:GT_CapabilityCache) {
        $script:GT_CapabilityCache = @(Get-WindowsCapability -Online -ErrorAction SilentlyContinue | Where-Object { [string]$_.State -eq 'Installed' } | ForEach-Object { [string]$_.Name })
    }
    return @($script:GT_CapabilityCache | Where-Object { $_ -like ($Prefix + '~~~~*') })
}

# Fonctionnalite a la demande retiree (journalisee). Renvoie le nombre de fonctionnalites retirees.
function Set-TweakDismCapabilityOff {
    param([Parameter(Mandatory)][string]$Prefix)
    $n = 0
    foreach ($name in @(Get-GTCapabilityInstalled $Prefix)) {
        Write-GTJournal 'dismcapability' $name $true 'Installed' 'NotPresent'
        $r = Invoke-GTDism -Arguments @('/Online', '/Remove-Capability', ('/CapabilityName:' + $name))
        if ($r.RebootRequired) { $script:GT_DismReboot = $true }
        $n++
    }
    return $n
}

# ---- Pilote NVIDIA -------------------------------------------------------------------------------

# Vrai si la signature est valide ET delivree a NVIDIA Corporation : nom commun (CN) exactement « NVIDIA Corporation »
# (un sujet qui ne fait que contenir ce texte, comme « CN=Not NVIDIA Corporation », est refuse).
function Test-GTNvidiaSignature($Signature) {
    if ($null -eq $Signature) { return $false }
    if ([string]$Signature.Status -ne 'Valid') { return $false }
    $subject = ''
    if ($null -ne $Signature.SignerCertificate) { $subject = [string]$Signature.SignerCertificate.Subject }
    return [bool]($subject -match '(?i)(^|,)\s*CN\s*=\s*"?NVIDIA Corporation"?\s*(,|$)')
}

# Verifie l'installateur telecharge ; sinon le supprime et leve une erreur. -Signature : remplacement pour les tests.
function Confirm-GTNvidiaInstaller {
    param([Parameter(Mandatory)][string]$Path, $Signature)
    if ($null -eq $Signature) { $Signature = Get-AuthenticodeSignature -LiteralPath $Path }
    if (-not (Test-GTNvidiaSignature $Signature)) {
        Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
        throw 'La signature de l''installateur téléchargé n''est pas celle de NVIDIA Corporation : fichier supprimé, rien n''a été installé.'
    }
}

# Adresse de telechargement acceptee : https, domaine nvidia.com.
function Test-GTNvidiaUrl([string]$Url) {
    return [bool]($Url -match '^https://([a-z0-9\-]+\.)*nvidia\.com/[^\s]+$')
}

# JSON de DriverManualLookup -> @{ Version; Url } ou $null (reponse inconnue, echec ou adresse refusee).
function ConvertFrom-GTNvidiaLookup([string]$Json) {
    try {
        $o = ConvertFrom-Json -InputObject $Json -ErrorAction Stop
        if ([string]$o.Success -ne '1') { return $null }
        $d = @($o.IDS)[0].downloadInfo
        if ($null -eq $d -or [string]$d.Success -ne '1') { return $null }
        $v = [string]$d.Version; $u = [string]$d.DownloadURL
        if ([string]::IsNullOrWhiteSpace($v) -or -not (Test-GTNvidiaUrl $u)) { return $null }
        return @{ Version = $v.Trim(); Url = $u.Trim() }
    } catch { return $null }
}

# Compare deux versions de pilote (« 621.01 », « 32.0.16.2101 ») ; renvoie -1, 0 ou 1.
function Compare-GTDriverVersion([string]$A, [string]$B) {
    $pa = @($A -split '\.' | ForEach-Object { [int64]($_ -replace '\D', '0') })
    $pb = @($B -split '\.' | ForEach-Object { [int64]($_ -replace '\D', '0') })
    $n = [Math]::Max($pa.Count, $pb.Count)
    for ($i = 0; $i -lt $n; $i++) {
        $x = if ($i -lt $pa.Count) { $pa[$i] } else { 0 }
        $y = if ($i -lt $pb.Count) { $pb[$i] } else { 0 }
        if ($x -lt $y) { return -1 }
        if ($x -gt $y) { return 1 }
    }
    return 0
}

# ---- OneDrive ----------------------------------------------------------------------------------

# Cree un fichier vide absent (et son dossier au besoin) apres l'avoir journalise (kind newfile ; before = dossier cree par nous).
# L'annulation supprime le fichier. Renvoie $true si le fichier a ete cree, $false s'il existait deja (rien n'est alors journalise ni supprime plus tard).
function New-TweakEmptyFile {
    param([Parameter(Mandatory)][string]$Path)
    if (Test-Path -LiteralPath $Path) { return $false }
    $dir = Split-Path -Parent $Path
    $dirNew = -not (Test-Path -LiteralPath $dir)
    Write-GTJournal 'newfile' $Path $false $dirNew $null
    if ($dirNew) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    New-Item -ItemType File -Force -Path $Path | Out-Null
    return $true
}

# Desinstalle OneDrive par son programme officiel. Les dossiers de l'utilisateur ne sont jamais touches.
# Annulation : reinstallation par winget (Microsoft.OneDrive).
# OneDriveSetup.exe reste dans Windows apres la desinstallation : la detection se fait sur OneDrive.exe installe (par utilisateur ou pour la machine).
function Get-GTOneDriveExePaths {
    $res = @()
    foreach ($pair in @(@($env:LOCALAPPDATA, 'Microsoft\OneDrive\OneDrive.exe'), @($env:ProgramFiles, 'Microsoft OneDrive\OneDrive.exe'), @(${env:ProgramFiles(x86)}, 'Microsoft OneDrive\OneDrive.exe'))) {
        if (-not [string]::IsNullOrEmpty($pair[0])) { $res += (Join-Path $pair[0] $pair[1]) }
    }
    return $res
}

function Test-GTOneDriveInstalled {
    foreach ($p in @(Get-GTOneDriveExePaths)) { if (Test-Path -LiteralPath $p) { return $true } }
    return $false
}

# $GT_OneDriveSetupRoot : remplacement du dossier Windows dans les tests (SystemRoot ne doit jamais etre modifie : .NET en depend).
function Remove-TweakOneDrive {
    if (-not (Test-GTOneDriveInstalled)) { Skip-GTItem 'OneDrive absent de cette machine (installation du profil de l''utilisateur courant).' }
    $racine = if ($GT_OneDriveSetupRoot) { [string]$GT_OneDriveSetupRoot } else { [string]$env:SystemRoot }
    $exe = Join-Path $racine 'SysWOW64\OneDriveSetup.exe'
    if (-not (Test-Path -LiteralPath $exe)) { $exe = Join-Path $racine 'System32\OneDriveSetup.exe' }
    if (-not (Test-Path -LiteralPath $exe)) { throw 'Le désinstalleur de OneDrive (OneDriveSetup.exe) est introuvable.' }
    Write-GTJournal 'wingetapp' 'Microsoft.OneDrive' $true 'winget' $null
    Get-Process -Name 'OneDrive' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    # Borne (Wait-GTInstaller) : -Wait attendait aussi les processus enfants laisses ouverts, jusqu'a la limite de l'option.
    $p = Start-Process -FilePath $exe -ArgumentList '/uninstall' -PassThru
    $code = Wait-GTInstaller $p $script:GT_InstallerTimeoutSec
    if ($code -ne 0) { throw ('Le désinstalleur de OneDrive a échoué (code ' + $code + ').') }
}
