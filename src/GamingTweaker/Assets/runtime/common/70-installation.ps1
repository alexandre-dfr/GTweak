# ---- Installation d'applications (menu Installation) -----------------------------------------------
# $GT_AppCatalog : contenu de applis-list.json, ecrit par ScriptBuilder dans le script des qu'une option du menu Installation est choisie.
# Pour chaque application choisie : ignoree si deja installee ; sinon winget (paquet officiel, empreinte verifiee par winget) ;
# sinon telechargement direct (https, taille bornee, dossier reserve aux administrateurs, fichier verrouille, signature Authenticode valide
# et delivree a l'un des signataires attendus, sinon supprime) puis installation silencieuse ; sans lien direct, la page officielle est indiquee dans le rapport.

function Get-GTAppCatalog {
    if ($null -eq $GT_AppCatalog) { throw 'Catalogue des applications absent du script.' }
    return @($GT_AppCatalog)
}

# Noms affiches (DisplayName) des programmes installes, machine (64 et 32 bits) et utilisateur. $GT_InstalledApps : remplacement pour les tests.
function Get-GTInstalledDisplayNames {
    if ($null -ne $GT_InstalledApps) { return @($GT_InstalledApps) }
    $names = @()
    foreach ($k in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')) {
        if (-not (Test-Path -LiteralPath $k)) { continue }
        foreach ($s in @(Get-ChildItem -LiteralPath $k -ErrorAction SilentlyContinue)) {
            $n = $s.GetValue('DisplayName')
            if ($n) { $names += [string]$n }
        }
    }
    # Paquets du Microsoft Store, sous la forme « appx:<nom du paquet> » (nom complet avant le premier « _ »).
    foreach ($k in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications',
                     'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages')) {
        if (-not (Test-Path -LiteralPath $k)) { continue }
        foreach ($s in @(Get-ChildItem -LiteralPath $k -ErrorAction SilentlyContinue)) { $names += ('appx:' + ($s.PSChildName -split '_')[0]) }
    }
    return $names
}

# Vrai si un paquet Store installe (« appx:<nom> ») contient l'un des textes (sans tenir compte de la casse).
function Test-GTAppxInstalled([string[]]$Appx, [string[]]$Installed) {
    foreach ($x in @($Appx | Where-Object { $_ })) {
        foreach ($n in @($Installed)) {
            if ($n -and $n.StartsWith('appx:', [StringComparison]::OrdinalIgnoreCase) -and $n.IndexOf($x, 5, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
        }
    }
    return $false
}

# Vrai si un programme installe a un nom qui commence par l'un des prefixes (sans tenir compte de la casse).
function Test-GTAppInstalled([string[]]$Prefixes, [string[]]$Installed) {
    foreach ($p in @($Prefixes | Where-Object { $_ })) {
        foreach ($n in @($Installed)) { if ($n -and $n.StartsWith($p, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    }
    return $false
}

# Nom de signataire compare sans casse, virgules ni points, espaces reduits : « Epic Games, Inc. » = « epic games inc ».
function ConvertTo-GTSignerKey([string]$Name) {
    return ((($Name -replace '[,.]', ' ') -replace '\s+', ' ').Trim().ToLowerInvariant())
}

# Valeurs des champs CN et O d'un sujet de certificat (« CN="Electronic Arts, Inc.", O=... » : guillemets retires).
function Get-GTCertSubjectNames([string]$Subject) {
    $names = @()
    foreach ($m in [regex]::Matches([string]$Subject, '(?i)(?:^|,)\s*(?:CN|O)\s*=\s*("(?:[^"]|"")*"|[^,]*)')) {
        $v = $m.Groups[1].Value.Trim()
        if ($v.Length -ge 2 -and $v.StartsWith('"') -and $v.EndsWith('"')) { $v = $v.Substring(1, $v.Length - 2).Replace('""', '"') }
        if ($v) { $names += $v }
    }
    return $names
}

# Vrai si la signature est valide ET delivree a l'un des signataires attendus : le CN ou le O du sujet est EXACTEMENT l'un des noms
# (sans tenir compte de la casse, des virgules et des points). « Valve Corp. » accepte « CN=Valve Corp. » ; refuse « CN=Not Valve Corp. »,
# « CN=Valve Corp. Fans », un OU, une signature invalide ou absente.
function Test-GTAppSignature($Signature, [string[]]$Signataires) {
    $attendus = @(@($Signataires) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { ConvertTo-GTSignerKey $_ })
    if ($null -eq $Signature -or $attendus.Count -eq 0) { return $false }
    if ([string]$Signature.Status -ne 'Valid') { return $false }
    $subject = ''
    if ($null -ne $Signature.SignerCertificate) { $subject = [string]$Signature.SignerCertificate.Subject }
    foreach ($n in @(Get-GTCertSubjectNames $subject)) { if ($attendus -contains (ConvertTo-GTSignerKey $n)) { return $true } }
    return $false
}

# Vrai si tous les fichiers de detection existent (variables d'environnement developpees) ; faux sans fichier.
function Test-GTAppFiles([string[]]$Files) {
    $l = @(@($Files) | Where-Object { $_ })
    if ($l.Count -eq 0) { return $false }
    foreach ($f in $l) { if (-not (Test-Path -LiteralPath ([Environment]::ExpandEnvironmentVariables($f)) -PathType Leaf)) { return $false } }
    return $true
}

# Adresse acceptee pour un telechargement direct : https uniquement.
function Test-GTAppUrl([string]$Url) {
    return [bool]($Url -match '^https://[A-Za-z0-9.\-]+(:\d+)?/\S*$')
}

# Points de remplacement pour les tests (telechargement, signature, lancement de l'installateur).
function Save-GTAppDownload([string]$Url, [string]$Dest) { Save-GTDownload -Url $Url -Dest $Dest }
function Get-GTAppSignature([string]$Path) { return (Get-AuthenticodeSignature -LiteralPath $Path) }
# Attente maximale d'un installateur (les plus gros, Battle.net ou EA app, restent sous 10 min) : au-dela, il est arrete avec ses
# processus enfants et l'application suivante est installee, au lieu de bloquer toute la categorie jusqu'a la limite de l'option.
$script:GT_InstallerTimeoutSec = 900

function Start-GTAppInstaller([string]$Path, [string]$Type, [string]$Arguments) {
    if ($Type -eq 'msi') {
        $msiexec = Join-Path $env:SystemRoot 'System32\msiexec.exe'
        $p = Start-Process -FilePath $msiexec -ArgumentList @('/i', ('"' + $Path + '"'), '/qn', '/norestart') -PassThru
    } elseif ([string]::IsNullOrWhiteSpace($Arguments)) {
        # Un installateur qui s'affiche attendrait un clic, jusqu'a la limite de l'option (et sans personne devant l'ecran pour la routine).
        throw 'installation silencieuse inconnue pour cet installateur : rien n''a été lancé'
    } else {
        $p = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru
    }
    return (Wait-GTInstaller $p $script:GT_InstallerTimeoutSec)
}

# Code de sortie du processus, ou erreur s'il depasse $TimeoutSec (arrete avec ses enfants : taskkill /T).
function Wait-GTInstaller($Process, [int]$TimeoutSec) {
    # Poignee lue tout de suite : sans elle, ExitCode d'un processus lance par Start-Process -PassThru peut rester vide.
    $null = $Process.Handle
    if (-not $Process.WaitForExit($TimeoutSec * 1000)) {
        $taskkill = Join-Path $env:SystemRoot 'System32\taskkill.exe'
        & $taskkill /PID $Process.Id /T /F 2>&1 | Out-Null
        throw ('l''installateur ne s''est pas terminé en ' + [math]::Round($TimeoutSec / 60) + ' min : arrêté (une fenêtre attendait peut-être une réponse)')
    }
    [void]$Process.WaitForExit()
    return [int]$Process.ExitCode
}

# winget install, borne comme un installateur direct (winget attend l'installateur du paquet, qui peut rester bloque).
function Invoke-GTWingetInstall([string]$Winget, [string[]]$Arguments) {
    $p = Start-Process -FilePath $Winget -ArgumentList $Arguments -WindowStyle Hidden -PassThru
    return (Wait-GTInstaller $p $script:GT_InstallerTimeoutSec)
}

# 0 = reussite ; 3010 et 1641 = reussite, redemarrage necessaire (Windows Installer et Burn).
function Test-GTInstallerOk([int]$Code) { return ($Code -eq 0 -or $Code -eq 3010 -or $Code -eq 1641) }

# Telechargement direct puis installation. Renvoie $true si un redemarrage est necessaire ; leve une erreur sinon (fichier supprime).
function Install-GTAppDirect($App) {
    $url = [string]$App.url
    if (-not (Test-GTAppUrl $url)) { throw ('adresse de téléchargement refusée (https attendu)') }
    $signataires = @(@($App.signataires) | Where-Object { $_ } | ForEach-Object { [string]$_ })
    if ($signataires.Count -eq 0) { throw 'signataire attendu inconnu : téléchargement refusé' }
    $type = if ([string]$App.type -eq 'msi') { 'msi' } else { 'exe' }
    if ($type -eq 'exe' -and [string]::IsNullOrWhiteSpace([string]$App.args)) { throw 'installation silencieuse inconnue : téléchargement refusé' }
    if ([string]$App.id -notmatch '^[a-z0-9][a-z0-9\-]*$') { throw 'identifiant d''application invalide' }
    $dir = New-GTSecureDownloadDir
    $dest = Join-Path $dir ([string]$App.id + '-setup.' + $type)
    $lock = $null
    try {
        Save-GTAppDownload $url $dest
        if (-not (Test-Path -LiteralPath $dest)) { throw 'téléchargement vide' }
        $lock = Open-GTLockedFile $dest
        if (-not (Test-GTAppSignature (Get-GTAppSignature $dest) $signataires)) {
            $lock.Dispose(); $lock = $null
            Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
            throw ('signature absente ou différente de « ' + ($signataires -join ' » ou « ') + ' » : fichier supprimé, rien n''a été installé')
        }
        $code = Start-GTAppInstaller $dest $type ([string]$App.args)
        if (-not (Test-GTInstallerOk $code)) { throw ('l''installateur a échoué (code ' + $code + ')') }
        return ($code -ne 0)
    } finally {
        if ($null -ne $lock) { $lock.Dispose() }
        Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Installe les applications choisies d'une categorie (cles de applis-list.json ; seules celles du catalogue peuvent etre retenues).
function Install-GTAppSelection {
    param([Parameter(Mandatory)][string]$Categorie, [string[]]$Selection = @())
    $apps = @(Get-GTAppCatalog | Where-Object { $_.categorie -eq $Categorie })
    $r = Resolve-GTListSelection -Selection $Selection -Allowed @($apps | ForEach-Object { [string]$_.id })
    if ($r.Names.Count -eq 0) { Skip-GTItem 'Aucune application choisie.' }
    $installed = @(Get-GTInstalledDisplayNames)
    $winget = Get-GTWingetPath
    $ok = @(); $deja = @(); $manuel = @(); $errors = @(); $reboot = $false
    foreach ($id in $r.Names) {
        $app = $apps | Where-Object { [string]$_.id -eq $id } | Select-Object -First 1
        $nom = [string]$app.nom
        if (($app.installe -and (Test-GTAppInstalled @($app.installe) $installed)) -or ($app.appx -and (Test-GTAppxInstalled @($app.appx) $installed)) -or ($app.fichiers -and (Test-GTAppFiles @($app.fichiers)))) { $deja += $nom; continue }
        $fait = $false; $raison = ''
        if ($winget -and $app.winget) {
            $source = if ([string]$app.source -eq 'msstore') { 'msstore' } else { 'winget' }
            try {
                $code = Invoke-GTWingetInstall $winget @('install', '--id', [string]$app.winget, '--exact', '--source', $source, '--silent', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
                if (Test-GTWingetOk $code) { $fait = $true; if (Test-GTWingetReboot $code) { $reboot = $true } }
                else { $raison = 'winget code ' + $code }
            } catch { $raison = 'winget : ' + $_.Exception.Message }
        }
        if (-not $fait -and $app.url) {
            try { if (Install-GTAppDirect $app) { $reboot = $true }; $fait = $true }
            catch { $raison = (@($raison, ('téléchargement direct : ' + $_.Exception.Message)) | Where-Object { $_ }) -join ' ; ' }
        }
        if ($fait) { $ok += $nom; continue }
        if (-not $raison -and $app.page) { $manuel += ($nom + ' (' + [string]$app.page + ')'); continue }
        if (-not $raison) { $raison = 'winget absent et aucun lien direct' }
        if ($app.page) { $raison += ' ; page officielle : ' + [string]$app.page }
        $errors += ($nom + ' (' + $raison + ')')
    }
    $parts = @()
    if ($ok.Count -gt 0) { $parts += ($ok.Count.ToString() + ' installée(s) : ' + ($ok -join ', ')) }
    if ($deja.Count -gt 0) { $parts += ('déjà installée(s) : ' + ($deja -join ', ')) }
    if ($manuel.Count -gt 0) { $parts += ('à installer depuis la page officielle : ' + ($manuel -join ', ')) }
    if ($reboot) { $parts += 'un redémarrage est nécessaire pour terminer certaines installations' }
    $note = ($parts -join ' ; ') + '.'
    if ($errors.Count -gt 0) { throw ((@($parts + ('échec pour : ' + ($errors -join ', '))) -join ' ; ') + '.') }
    if ($ok.Count -eq 0) { Skip-GTItem $note }
    Set-GTItemNote $note
}
