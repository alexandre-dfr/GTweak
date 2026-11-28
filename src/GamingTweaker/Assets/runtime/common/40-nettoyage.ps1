# ---------------------------------------------------------------------------
# Aides du menu Nettoyage.
# Remove-TweakPath ne supprime que dans $AllowedRoots (chemins resolus, sans tenir compte de la casse, avec separateur : « C:\a » n'autorise pas « C:\ab »).
# Il ne suit jamais une jonction ni un lien symbolique, ignore les fichiers verrouilles (en les comptant), ne touche pas aux donnees personnelles
# (dossiers utilisateur, fichiers de profil des navigateurs) et conserve le dossier racine sauf -RemoveRoot. Aucune suppression n'est journalisee :
# les options de nettoyage sont definitives (sauf les orphelins Windows Installer, deplaces en quarantaine, et le registre, exporte).
# ---------------------------------------------------------------------------

function Format-GTSize([long]$Bytes) {
    if ($Bytes -lt 1024) { return ([string]$Bytes + ' o') }
    $fr = [Globalization.CultureInfo]::GetCultureInfo('fr-FR')
    $v = [double]$Bytes; $u = @('Ko', 'Mo', 'Go', 'To'); $i = -1
    while ($v -ge 1024 -and $i -lt 3) { $v = $v / 1024; $i++ }
    return ($v.ToString('0.0', $fr) + ' ' + $u[$i])
}

# Noms (a n'importe quel niveau du chemin) qui ne sont jamais supprimes, meme dans un dossier autorise.
$script:GT_ProtectedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($gtName in @('Downloads', 'Documents', 'Desktop', 'Pictures', 'Videos', 'Music', 'Saved Games', 'Favorites', 'Contacts',
                      'Login Data', 'Login Data For Account', 'Local State', 'History', 'Cookies', 'Bookmarks', 'Web Data')) { [void]$script:GT_ProtectedSet.Add($gtName) }

function Test-GTProtectedName([string]$Name) {
    if ([string]::IsNullOrEmpty($Name)) { return $false }
    if ($script:GT_ProtectedSet.Contains($Name)) { return $true }
    if ($Name.StartsWith('OneDrive', [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $i = $Name.IndexOf('-')    # « History-journal », « Login Data-journal »
    return ($i -gt 0 -and $script:GT_ProtectedSet.Contains($Name.Substring(0, $i)))
}

function Test-GTProtectedPath([string]$FullPath) {
    foreach ($seg in $FullPath.Split('\')) { if (Test-GTProtectedName $seg) { return $true } }
    return $false
}

function Get-GTFullPath([string]$Path) {
    $f = [IO.Path]::GetFullPath($Path)
    if ($f.Length -gt 3) { $f = $f.TrimEnd('\') }
    return $f
}

# Une racine autorisee peut contenir « * » dans un segment (« Profile * », « webcache* ») : ce segment se compare par motif, les autres a l'identique.
function Test-GTUnderRoot([string]$Full, [string]$Root) {
    if ($Root.IndexOf('*') -lt 0) { return ($Full -ieq $Root -or $Full.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)) }
    $f = $Full.Split('\'); $r = $Root.Split('\')
    if ($f.Count -lt $r.Count) { return $false }
    for ($i = 0; $i -lt $r.Count; $i++) {
        if ($r[$i].IndexOf('*') -ge 0) { if ($f[$i] -notlike $r[$i]) { return $false } }
        elseif ($f[$i] -ine $r[$i]) { return $false }
    }
    return $true
}

function Test-GTPathAllowed([string]$Path) {
    try { $full = Get-GTFullPath $Path } catch { return $false }
    if (Test-GTProtectedPath $full) { return $false }
    foreach ($r in @($AllowedRoots)) {
        if ([string]::IsNullOrWhiteSpace($r)) { continue }
        # GetFullPath refuse « * » : une racine a motif est deja absolue (construite par Join-Path), on la prend telle quelle.
        if ($r.IndexOf('*') -ge 0) { $root = $r.TrimEnd([char]92) } else { try { $root = Get-GTFullPath $r } catch { continue } }
        if ($root.Length -le 3) { continue }   # jamais une racine de disque
        if (Test-GTUnderRoot $full $root) { return $true }
    }
    return $false
}

# Dossier de Steam (registre, repli sur Program Files (x86)) ; $null s'il est introuvable.
function Get-GTSteamDir {
    $p = $null
    try { $p = [string](Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -Name 'SteamPath' -ErrorAction Stop).SteamPath } catch { }
    if (-not $p) { $pf = ${env:ProgramFiles(x86)}; if ($pf) { $p = Join-Path $pf 'Steam' } }
    if (-not $p) { return $null }
    try { return (Get-GTFullPath $p) } catch { return $null }
}

# Dossier temporaire de l'utilisateur du bureau. $env:TEMP du processus est le dossier Run de l'outil (environnement reconstruit par
# PowerShellLanceur) : il ne doit jamais servir au nettoyage. GT_USERTEMP vient de ProfileList, sinon LOCALAPPDATA\Temp ; $null si inconnu.
function Get-GTUserTemp {
    if ($env:GT_USERTEMP) { return [string]$env:GT_USERTEMP }
    if ($env:LOCALAPPDATA) { return (Join-Path $env:LOCALAPPDATA 'Temp') }
    return $null
}

function Get-GTDefaultAllowedRoots {
    $roots = New-Object System.Collections.Generic.List[string]
    $sr = [string]$env:SystemRoot; $la = [string]$env:LOCALAPPDATA; $ap = [string]$env:APPDATA; $pd = [string]$env:ProgramData; $up = [string]$env:USERPROFILE
    # Dossier temporaire deregle (profil, racine d'un disque) : ignore. Un dossier temporaire s'appelle Temp ou Tmp (ou en est un sous-dossier : Temp\1).
    $tmp = [string](Get-GTUserTemp)
    if ($tmp) {
        try {
            $t = Get-GTFullPath $tmp
            $leaf = Split-Path -Leaf $t
            $parent = Split-Path -Leaf (Split-Path -Parent $t)
            if ($t.Length -gt 3 -and ($t -ine $up) -and (($leaf -match '^(?i:temp|tmp)$') -or ($parent -match '^(?i:temp|tmp)$'))) { $roots.Add($t) }
        } catch { }
    }
    if ($sr) {
        foreach ($s in @('Temp', 'SoftwareDistribution\Download', 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache',
                         'Minidump', 'MEMORY.DMP', 'Logs\CBS', 'Logs\DISM', 'Logs\WindowsUpdate', 'Traces\WindowsUpdate', 'Prefetch')) { $roots.Add((Join-Path $sr $s)) }
    }
    $sd = [string]$env:SystemDrive
    if ($sd) { $roots.Add($sd + '\Windows.old') }
    if ($pd) {
        foreach ($s in @('Microsoft\Windows\WER', 'Microsoft\VSApplicationInsights', 'vstelemetry')) { $roots.Add((Join-Path $pd $s)) }
    }
    if ($la) {
        # Uniquement les dossiers de cache reellement nettoyes (« * » : un segment quelconque, voir Test-GTUnderRoot).
        foreach ($s in @('Microsoft\Windows\Explorer', 'CrashDumps', 'D3DSCache', 'NVIDIA\DXCache', 'NVIDIA\GLCache', 'AMD\DxCache',
                         'Microsoft\Windows\INetCache\IE', 'EpicGamesLauncher\Saved\webcache*', 'Microsoft\VSCommon\*\SQM', 'Microsoft\VSApplicationInsights')) { $roots.Add((Join-Path $la $s)) }
        foreach ($b in @('Google\Chrome\User Data', 'Microsoft\Edge\User Data')) {
            foreach ($prof in @('Default', 'Profile *')) {
                foreach ($c in @('Cache', 'Code Cache', 'GPUCache')) { $roots.Add((Join-Path $la ($b + '\' + $prof + '\' + $c))) }
            }
            $roots.Add((Join-Path $la ($b + '\Crashpad\reports')))
        }
        $roots.Add((Join-Path $la 'Mozilla\Firefox\Profiles\*\cache2'))
    }
    if ($ap) {
        foreach ($s in @('Microsoft\Windows\Recent', 'Sun\Java\Deployment\cache', 'vstelemetry')) { $roots.Add((Join-Path $ap $s)) }
    }
    if ($up) { $roots.Add((Join-Path $up '.dotnet\TelemetryStorageService')) }
    $steam = Get-GTSteamDir
    if ($steam) { foreach ($s in @('appcache\httpcache', 'dumps')) { $roots.Add((Join-Path $steam $s)) } }
    return $roots.ToArray()
}

$AllowedRoots = @(Get-GTDefaultAllowedRoots)

# Cumul par option du resultat des nettoyages (la note affichee dans le rapport).
function Update-GTCleanNote($Stats, [string]$Detail) {
    if ($script:GT_CleanItem -ne $script:GT_CurrentItem -or $null -eq $script:GT_CleanTotals) {
        $script:GT_CleanItem = $script:GT_CurrentItem
        $script:GT_CleanTotals = @{ Files = 0; Bytes = [long]0; Locked = 0; Links = 0 }
        $script:GT_CleanDetails = @()
    }
    $t = $script:GT_CleanTotals
    if ($Stats) { $t.Files += $Stats.Files; $t.Bytes += [long]$Stats.Bytes; $t.Locked += $Stats.Locked; $t.Links += $Stats.Links }
    if ($Detail) { $script:GT_CleanDetails += $Detail }
    $parts = @()
    if ($t.Files -gt 0) { $parts += ((Format-GTSize $t.Bytes) + ' libérés (' + $t.Files + ' fichier' + $(if ($t.Files -gt 1) { 's' } else { '' }) + ')') }
    $parts += @($script:GT_CleanDetails)
    if ($parts.Count -eq 0 -and $t.Locked -eq 0) { $parts += 'Rien à supprimer' }
    if ($t.Locked -gt 0) { $parts += ([string]$t.Locked + $(if ($t.Locked -gt 1) { ' fichiers verrouillés ignorés' } else { ' fichier verrouillé ignoré' })) }
    if ($t.Links -gt 0) { $parts += ([string]$t.Links + $(if ($t.Links -gt 1) { ' liens ou jonctions non suivis' } else { ' lien ou jonction non suivi' })) }
    Set-GTItemNote ($parts -join ' ; ')
}

function Add-GTCleanDetail([string]$Detail) { Update-GTCleanNote $null $Detail }

# Suppression par poignee (outil eleve dans des dossiers ou l'utilisateur peut ecrire : Temp, caches) :
# l'element est ouvert sans suivre un lien final (FILE_FLAG_OPEN_REPARSE_POINT), son chemin reel est lu sur la poignee
# (GetFinalPathNameByHandle) et doit rester sous le chemin reel de la racine, puis il est supprime par cette meme poignee
# (FileDispositionInfo). Un dossier parent remplace par une jonction, ou un lien du gestionnaire d'objets, entre l'enumeration
# et la suppression, fait sortir le chemin reel de la racine : rien n'est supprime.
$script:GT_SafeFsSource = @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GTNative
{
    public static class SafeFs
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder buf, uint len, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathNameW(string shortPath, StringBuilder buf, uint len);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle h, out ByHandleInfo info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, ref BasicInfo info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, ref DispositionInfo info, uint size);

        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleInfo
        {
            public uint Attributes, C1, C2, A1, A2, W1, W2, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicInfo
        {
            public long Creation, LastAccess, LastWrite, Change;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DispositionInfo
        {
            public byte Delete;
        }

        private const uint DeleteAccess = 0x00010000, ReadAttributes = 0x80, WriteAttributes = 0x100;
        private const uint ShareAll = 7, OpenExisting = 3, OpenReparsePoint = 0x00200000, BackupSemantics = 0x02000000;
        private const uint AttrReadOnly = 0x1, AttrDirectory = 0x10, AttrNormal = 0x80, AttrReparse = 0x400;

        private static string Prefixe(string path)
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return path;
            return @"\\?\" + path;
        }

        private static string SansPrefixe(string path)
        {
            if (path == null) return null;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
            return path;
        }

        private static SafeFileHandle Ouvrir(string path, uint access)
        {
            return CreateFileW(Prefixe(path), access, ShareAll, IntPtr.Zero, OpenExisting, OpenReparsePoint | BackupSemantics, IntPtr.Zero);
        }

        private static string CheminFinal(SafeFileHandle h)
        {
            var sb = new StringBuilder(1024);
            uint n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
            if (n == 0) return null;
            if (n >= sb.Capacity)
            {
                sb = new StringBuilder((int)n + 1);
                n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n >= sb.Capacity) return null;
            }
            return SansPrefixe(sb.ToString()).TrimEnd('\\');
        }

        /// <summary>Chemin long (sans noms courts 8.3) ; le chemin tel quel si l'API echoue.</summary>
        public static string CheminLong(string path)
        {
            var sb = new StringBuilder(1024);
            uint n = GetLongPathNameW(Prefixe(path), sb, (uint)sb.Capacity);
            if (n == 0 || n >= sb.Capacity) return path.TrimEnd('\\');
            return SansPrefixe(sb.ToString()).TrimEnd('\\');
        }

        public static bool EstSous(string full, string root)
        {
            if (string.IsNullOrEmpty(full) || string.IsNullOrEmpty(root)) return false;
            return full.Length > root.Length + 1 && full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Chemin reel d'un dossier ordinaire (ni jonction ni lien), ou null. Avec attendu : null aussi si le chemin reel differe
        /// du chemin attendu (un dossier parent redirige par un lien). Attendu vide : PowerShell passe $null comme chaine vide.
        /// </summary>
        public static string DossierReel(string dir, string attendu)
        {
            using (var h = Ouvrir(dir, ReadAttributes))
            {
                if (h.IsInvalid) return null;
                ByHandleInfo i;
                if (!GetFileInformationByHandle(h, out i)) return null;
                if ((i.Attributes & AttrReparse) != 0 || (i.Attributes & AttrDirectory) == 0) return null;
                var reel = CheminFinal(h);
                if (reel == null) return null;
                if (!string.IsNullOrEmpty(attendu) && !string.Equals(reel, CheminLong(attendu), StringComparison.OrdinalIgnoreCase)) return null;
                return reel;
            }
        }

        /// <summary>
        /// Supprime un element sous la racine reelle. 0 : supprime ; 1 : echec (verrouille, acces refuse, dossier non vide) ;
        /// 2 : chemin reel hors de la racine (lien ou redirection), rien n'est supprime ; 3 : type inattendu, rien n'est supprime.
        /// lien : l'element attendu est une jonction ou un lien symbolique (seul le lien est retire).
        /// </summary>
        public static int Supprimer(string path, string racineReelle, bool dossier, bool lien)
        {
            if (string.IsNullOrEmpty(racineReelle)) return 2;
            var h = Ouvrir(path, DeleteAccess | ReadAttributes | WriteAttributes);
            if (h.IsInvalid) { h.Dispose(); h = Ouvrir(path, DeleteAccess | ReadAttributes); }
            using (h)
            {
                if (h.IsInvalid) return 1;
                ByHandleInfo i;
                if (!GetFileInformationByHandle(h, out i)) return 1;
                bool estLien = (i.Attributes & AttrReparse) != 0, estDossier = (i.Attributes & AttrDirectory) != 0;
                if (estLien != lien) return 3;
                if (!lien && estDossier != dossier) return 3;
                if (!EstSous(CheminFinal(h), racineReelle)) return 2;
                if ((i.Attributes & AttrReadOnly) != 0)
                {
                    uint a = i.Attributes & ~AttrReadOnly;
                    var b = new BasicInfo { Attributes = a == 0 ? AttrNormal : a };
                    SetFileInformationByHandle(h, 0, ref b, (uint)Marshal.SizeOf(typeof(BasicInfo)));
                }
                var d = new DispositionInfo { Delete = 1 };
                return SetFileInformationByHandle(h, 4, ref d, (uint)Marshal.SizeOf(typeof(DispositionInfo))) ? 0 : 1;
            }
        }
    }
}
'@

function Initialize-GTSafeFs {
    if ('GTNative.SafeFs' -as [type]) { return }
    Add-Type -TypeDefinition $script:GT_SafeFsSource -Language CSharp
}

# Vrai si l'element est (ou ne peut pas etre prouve ne pas etre) une jonction ou un lien symbolique.
function Test-GTReparse([string]$Path) {
    try { return [bool]([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) } catch { return $true }
}

# Propriete et droits aux administrateurs, sur cet element seulement (jamais /r ni /t ; /L : l'element lui-meme) et jamais sur un lien.
function Grant-GTOwnership([string]$Path) {
    if (Test-GTReparse $Path) { return }
    $null = Invoke-GTNative 'takeown.exe' @('/f', $Path, '/a')
    $null = Invoke-GTNative 'icacls.exe' @($Path, '/grant', '*S-1-5-32-544:F', '/c', '/q', '/L')
}

# Parcours commun a la suppression et a l'estimation. $Stats : table (Files, Bytes, Locked, Links, Protected).
# $Own : prise de possession element par element, seulement quand un acces est refuse ($GT_OwnAlways : test, la fait avant chaque element).
# $GT_WalkHook : test, appele avant de descendre dans un sous-dossier.
# $Real : chemin reel de la racine (suppression uniquement) ; chaque suppression est verifiee contre lui (GTNative.SafeFs).
function Invoke-GTWalk([string]$Dir, [string]$Filter, [bool]$Recurse, [bool]$Delete, [bool]$RemoveLinks, $Stats, $Exclude, [bool]$Own = $false, [string]$Real = $null) {
    if ($Own -and $GT_OwnAlways) { Grant-GTOwnership $Dir }
    $entries = $null
    try { $entries = (New-Object IO.DirectoryInfo($Dir)).GetFileSystemInfos() } catch {
        if ($Own) { Grant-GTOwnership $Dir; try { $entries = (New-Object IO.DirectoryInfo($Dir)).GetFileSystemInfos() } catch { } }
    }
    if ($null -eq $entries) { $Stats.Locked++; return }
    foreach ($e in $entries) {
        $full = $e.FullName
        if ($null -ne $Exclude -and $Exclude.Contains($full)) { continue }
        if (Test-GTProtectedName $e.Name) { $Stats.Protected++; continue }
        $attr = $e.Attributes
        if ($attr -band [IO.FileAttributes]::Directory) {
            if (-not ($attr -band [IO.FileAttributes]::ReparsePoint)) {
                if (-not $Recurse) { continue }
                if ($GT_WalkHook) { & $GT_WalkHook $full }
            }
            # Verification juste avant de descendre : le dossier a pu devenir un lien depuis l'enumeration.
            if ((Test-GTReparse $full) -or ($attr -band [IO.FileAttributes]::ReparsePoint)) {
                # Jonction ou lien symbolique : jamais suivi. Seul le lien est retire, et seulement sur demande.
                $Stats.Links++
                if ($Delete -and $RemoveLinks) { $null = [GTNative.SafeFs]::Supprimer($full, $Real, $true, $true) }
                continue
            }
            # Suppression : le dossier doit encore etre, par son chemin reel, sous la racine (sinon il a ete redirige : non suivi).
            if ($Delete -and -not [GTNative.SafeFs]::EstSous([GTNative.SafeFs]::DossierReel($full, $null), $Real)) { $Stats.Links++; continue }
            Invoke-GTWalk $full $Filter $Recurse $Delete $RemoveLinks $Stats $Exclude $Own $Real
            # Un dossier vide est retire (jamais le dossier racine) ; un dossier non vide (fichiers verrouilles) reste.
            if ($Delete -and $Filter -eq '*') {
                if (([GTNative.SafeFs]::Supprimer($full, $Real, $true, $false) -eq 1) -and $Own) {
                    Grant-GTOwnership $full; $null = [GTNative.SafeFs]::Supprimer($full, $Real, $true, $false)
                }
            }
        } else {
            if ($e.Name -notlike $Filter) { continue }
            if (-not $Delete) { $Stats.Files++; $Stats.Bytes += [long]$e.Length; continue }
            $len = [long]$e.Length
            if ($Own -and $GT_OwnAlways) { Grant-GTOwnership $full }
            $done = $false; $code = 1
            $isLink = [bool]($attr -band [IO.FileAttributes]::ReparsePoint)
            for ($try = 0; $try -lt 2 -and -not $done; $try++) {
                $code = [GTNative.SafeFs]::Supprimer($full, $Real, $false, $isLink)
                if ($code -eq 0) { $done = $true }
                elseif ($code -eq 1 -and $Own -and $try -eq 0) { Grant-GTOwnership $full }
                else { break }
            }
            if ($done) { $Stats.Files++; $Stats.Bytes += $len } elseif ($code -ge 2) { $Stats.Links++ } else { $Stats.Locked++ }
        }
    }
}

function New-GTCleanStats { return @{ Files = 0; Bytes = [long]0; Locked = 0; Links = 0; Protected = 0 } }

function ConvertTo-GTExcludeSet([string[]]$ExcludePath) {
    if (-not $ExcludePath -or $ExcludePath.Count -eq 0) { return $null }
    $set = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($x in $ExcludePath) { if ($x) { [void]$set.Add((Get-GTFullPath $x)) } }
    return $set
}

# Verifie tous les chemins avant de toucher a quoi que ce soit. Renvoie les chemins resolus.
# Une racine, ou l'un de ses dossiers parents, qui est une jonction ou un lien symbolique est refusee.
function Assert-GTCleanPaths([string[]]$Path) {
    $res = @()
    foreach ($p in $Path) {
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        if (-not (Test-GTPathAllowed $p)) { throw ('Chemin refusé (hors des dossiers autorisés ou protégé) : ' + $p) }
        $full = Get-GTFullPath $p
        if ([IO.Directory]::Exists($full) -and ([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint)) {
            throw ('Dossier refusé (jonction ou lien symbolique, non suivi) : ' + $p)
        }
        $anc = Split-Path -Parent $full
        while ($anc -and $anc.Length -gt 3) {
            if ([IO.Directory]::Exists($anc) -and ([IO.File]::GetAttributes($anc) -band [IO.FileAttributes]::ReparsePoint)) {
                throw ('Dossier refusé (un dossier parent est une jonction ou un lien symbolique : ' + $anc + ') : ' + $p)
            }
            $anc = Split-Path -Parent $anc
        }
        $res += $full
    }
    return $res
}

function Remove-TweakPath {
    param([string[]]$Path = @(), [string]$Filter = '*', [switch]$NoRecurse, [switch]$RemoveRoot, [switch]$RemoveLinks,
          [switch]$TakeOwnership, [string[]]$ExcludePath = @())
    $roots = @(Assert-GTCleanPaths $Path)
    if ($TakeOwnership) {
        foreach ($r in $roots) { if ((Split-Path -Leaf $r) -ine 'Windows.old') { throw ('-TakeOwnership est réservé à Windows.old : ' + $r) } }
    }
    $exclude = ConvertTo-GTExcludeSet $ExcludePath
    $stats = New-GTCleanStats
    Initialize-GTSafeFs
    foreach ($root in $roots) {
        if ([IO.File]::Exists($root)) {
            try { [IO.File]::SetAttributes($root, [IO.FileAttributes]::Normal); $len = (New-Object IO.FileInfo($root)).Length; [IO.File]::Delete($root); $stats.Files++; $stats.Bytes += [long]$len }
            catch { $stats.Locked++ }
            continue
        }
        if (-not [IO.Directory]::Exists($root)) { continue }
        if ($TakeOwnership) {
            # Les fichiers de Windows.old appartiennent a TrustedInstaller : propriete et droits repris element par element
            # (racine ici, puis chaque element non lie lors du parcours, quand l'acces est refuse). Jamais recursif : une jonction n'est pas traversee.
            Grant-GTOwnership $root
        }
        # Chemin reel de la racine, relu sur une poignee : la racine ou un dossier parent devenu lien depuis la verification est refuse.
        $real = [GTNative.SafeFs]::DossierReel($root, $root)
        if (-not $real) { throw ('Dossier refusé (jonction, lien symbolique ou dossier parent redirigé) : ' + $root) }
        Invoke-GTWalk $root $Filter (-not $NoRecurse) $true ([bool]$RemoveLinks) $stats $exclude ([bool]$TakeOwnership) $real
        if ($RemoveRoot) {
            try { [IO.Directory]::Delete($root, $false) } catch { Add-GTCleanDetail ('Le dossier ' + $root + ' n''a pas pu être supprimé entièrement') }
        }
    }
    Update-GTCleanNote $stats
    return [pscustomobject]@{ Files = $stats.Files; Bytes = $stats.Bytes; Locked = $stats.Locked; Links = $stats.Links; Protected = $stats.Protected }
}

# Taille (octets) de ce que Remove-TweakPath supprimerait avec les memes parametres. Lecture seule.
function Get-TweakPathSize {
    param([string[]]$Path = @(), [string]$Filter = '*', [switch]$NoRecurse, [string[]]$ExcludePath = @())
    $roots = @(Assert-GTCleanPaths $Path)
    $exclude = ConvertTo-GTExcludeSet $ExcludePath
    $stats = New-GTCleanStats
    foreach ($root in $roots) {
        if ([IO.File]::Exists($root)) { $stats.Bytes += [long](New-Object IO.FileInfo($root)).Length; continue }
        if (-not [IO.Directory]::Exists($root)) { continue }
        Invoke-GTWalk $root $Filter (-not $NoRecurse) $false $false $stats $exclude
    }
    return [long]$stats.Bytes
}

# Lance un programme natif sans que la sortie d'erreur ne leve d'exception. Renvoie ExitCode et Output (lignes).
function Invoke-GTNative([string]$Exe, [string[]]$Arguments = @()) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $o = & $Exe @Arguments 2>&1; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ ExitCode = $code; Output = @($o | ForEach-Object { [string]$_ }) }
}

# ---- DISM ----------------------------------------------------------------------------------

# $GT_DismPath : remplacement pour les tests. 0 et 3010 (redemarrage conseille) sont des reussites.
function Invoke-GTDism([string[]]$Arguments) {
    $exe = if ($GT_DismPath) { $GT_DismPath } else { Join-Path $env:SystemRoot 'System32\dism.exe' }
    $r = Invoke-GTNative $exe $Arguments
    if ($r.ExitCode -ne 0 -and $r.ExitCode -ne 3010) {
        $tail = @($r.Output | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' '
        throw ('DISM a échoué (code ' + $r.ExitCode + ') : ' + $tail)
    }
    return [pscustomobject]@{ ExitCode = $r.ExitCode; RebootRequired = ($r.ExitCode -eq 3010); Output = $r.Output }
}

# ---- Orphelins de Windows Installer ------------------------------------------------------------

# Acces COM : fonctions separees pour pouvoir les remplacer dans les tests.
function New-GTInstallerObject { return (New-Object -ComObject WindowsInstaller.Installer) }
function Read-GTInstallerValue($Obj, [string]$Name, $Argv) {
    return $Obj.GetType().InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Obj, $Argv)
}
# LocalPackage d'un produit ou correctif. Une lecture qui echoue leve une erreur si $Required (produit installe : le fichier existe forcement),
# sinon la propriete est consideree comme absente (aucun fichier reference).
function Get-GTInstallerPackageProp($Obj, [string]$Name, $Argv, [bool]$Required) {
    try { return [string](Read-GTInstallerValue $Obj $Name $Argv) }
    catch {
        if ($Required) { throw ('lecture de LocalPackage impossible pour un produit installé : ' + $_.Exception.Message) }
        return ''
    }
}

# Chemins (LocalPackage) de tous les .msi et .msp references par Windows Installer : produits et correctifs de tous les contextes
# (par machine, par utilisateur, geres), pour tous les utilisateurs. Leve une erreur si l'enumeration echoue, ou si la lecture du
# LocalPackage d'un produit installe echoue : sans cela, son fichier serait deplace a tort.
function Get-GTInstallerReferencedPackages {
    $inst = New-GTInstallerObject
    $res = New-Object System.Collections.Generic.List[string]
    # s-1-1-0 (tout le monde) et contexte 7 (par utilisateur gere + non gere + machine) : necessite les droits administrateur
    # ($GT_InstallerUserSid : remplacement pour les tests non eleves).
    $sidAll = if ($null -ne $GT_InstallerUserSid) { [string]$GT_InstallerUserSid } else { 's-1-1-0' }
    $products = @(Read-GTInstallerValue $inst 'ProductsEx' @('', $sidAll, 7))
    foreach ($p in $products) {
        $code = [string](Read-GTInstallerValue $p 'ProductCode' $null)
        $sid = [string](Read-GTInstallerValue $p 'UserSid' $null)
        $ctx = [int](Read-GTInstallerValue $p 'Context' $null)
        # Produit annonce mais non installe (ProductState 1 ou 2) : pas de LocalPackage, la lecture peut echouer sans consequence.
        $pstate = 5
        try { $pstate = [int](Read-GTInstallerValue $inst 'ProductState' @($code)) } catch { }
        $lp = Get-GTInstallerPackageProp $p 'InstallProperty' @('LocalPackage') ($pstate -ne 1 -and $pstate -ne 2)
        if ($lp) { $res.Add($lp) }
        foreach ($pt in @(Read-GTInstallerValue $inst 'PatchesEx' @($code, $sid, $ctx, 15))) {
            $lpp = Get-GTInstallerPackageProp $pt 'PatchProperty' @('LocalPackage') $false
            if ($lpp) { $res.Add($lpp) }
        }
    }
    # Ancienne API (produits du contexte courant) : union, pour ne rien oublier.
    foreach ($code in @(Read-GTInstallerValue $inst 'Products' $null)) {
        $state = 5
        try { $state = [int](Read-GTInstallerValue $inst 'ProductState' @([string]$code)) } catch { }   # illisible : traite comme installe
        $lp = Get-GTInstallerPackageProp $inst 'ProductInfo' @([string]$code, 'LocalPackage') ($state -ne 1 -and $state -ne 2)
        if ($lp) { $res.Add($lp) }
        foreach ($pc in @(Read-GTInstallerValue $inst 'Patches' @([string]$code))) {
            $lpp = Get-GTInstallerPackageProp $inst 'PatchInfo' @([string]$pc, 'LocalPackage') $false
            if ($lpp) { $res.Add($lpp) }
        }
    }
    return $res.ToArray()
}

# $GT_InstallerDir et $GT_InstallerEnumerator : remplacements pour les tests. Seuls les .msi et .msp a la racine du dossier sont examines
# (jamais $PatchCache$ ni un autre sous-dossier). Si la lecture echoue ou ne renvoie rien alors que le dossier contient des paquets : erreur, rien n'est deplace.
function Find-OrphanInstallerFiles {
    $dir = if ($GT_InstallerDir) { [string]$GT_InstallerDir } else { Join-Path $env:SystemRoot 'Installer' }
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) { throw ('Dossier Windows Installer introuvable : ' + $dir) }
    $files = @(Get-ChildItem -LiteralPath $dir -File -Force | Where-Object { $_.Extension -ieq '.msi' -or $_.Extension -ieq '.msp' })
    try {
        if ($GT_InstallerEnumerator) { $ref = @(& $GT_InstallerEnumerator) } else { $ref = @(Get-GTInstallerReferencedPackages) }
    } catch {
        throw ('Lecture de Windows Installer impossible, aucun fichier déplacé : ' + $_.Exception.Message)
    }
    $ref = @($ref | Where-Object { $_ })
    if ($ref.Count -eq 0) {
        if ($files.Count -gt 0) { throw 'Windows Installer ne renvoie aucun paquet alors que le dossier en contient : aucun fichier déplacé.' }
        return @()
    }
    $used = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($r in $ref) { try { [void]$used.Add([IO.Path]::GetFullPath([string]$r)) } catch { } }
    return @($files | Where-Object { -not $used.Contains($_.FullName) } | ForEach-Object { $_.FullName })
}

# ---- Anciens pilotes -----------------------------------------------------------------------------

function ConvertTo-GTVersion([string]$Text) {
    try { return [version]$Text } catch { return [version]'0.0' }
}

# Parmi des pilotes publies (objets de Get-WindowsDriver : Driver, OriginalFileName, ProviderName, ClassName, Version, Date, BootCritical),
# ceux qu'on peut retirer : dans chaque groupe (meme fichier .inf d'origine, meme editeur, meme classe), tous sauf le plus recent
# (date, version, puis numero oemN) et sauf ceux utilises ($InUse : noms oemN.inf). Un pilote critique pour le demarrage est toujours garde.
function Select-GTOldDrivers {
    param($Drivers, [string[]]$InUse = @())
    $use = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($u in $InUse) { if ($u) { [void]$use.Add($u) } }
    $groups = @($Drivers | Where-Object { $_.Driver } | Group-Object { ([string](Split-Path -Leaf ([string]$_.OriginalFileName))).ToLowerInvariant() + '|' + $_.ProviderName + '|' + $_.ClassName })
    foreach ($g in $groups) {
        $sorted = @($g.Group | Sort-Object -Descending @{ Expression = { [datetime]$_.Date } }, @{ Expression = { ConvertTo-GTVersion ([string]$_.Version) } }, @{ Expression = { [int]('0' + [regex]::Match([string]$_.Driver, '\d+').Value) } })
        for ($i = 1; $i -lt $sorted.Count; $i++) {
            $d = $sorted[$i]
            if ($use.Contains([string]$d.Driver)) { continue }
            if ($d.BootCritical) { continue }
            $d
        }
    }
}

# ---- Registre : valeurs journalisees et listes d'historique ------------------------------------------------

# Supprime une valeur apres l'avoir journalisee (l'annulation la remet). Renvoie $true si elle existait.
function Remove-TweakRegistryValue {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Name)
    $cur = Get-GTRegValue $Path $Name
    if (-not $cur.Existed) { return $false }
    Write-GTJournal 'registry' ($Path + '|' + $Name) $true $cur.Value $null $cur.Type
    Remove-ItemProperty -LiteralPath $Path -Name ([WildcardPattern]::Escape($Name)) -ErrorAction Stop
    return $true
}

# Vide les valeurs d'une cle HKCU (listes de fichiers recents, historiques). Definitif, sans journal. -Recurse : sous-cles comprises (les cles restent).
function Clear-GTRegistryValues {
    param([Parameter(Mandatory)][string]$Path, [switch]$Recurse)
    if ($Path -notmatch '^HKCU:\\') { throw ('Clear-GTRegistryValues est limitée à HKCU : ' + $Path) }
    if (-not (Test-Path -LiteralPath $Path)) { return 0 }
    $n = 0
    foreach ($name in (Get-Item -LiteralPath $Path).GetValueNames()) {
        if ($name -eq '') { continue }
        Remove-ItemProperty -LiteralPath $Path -Name ([WildcardPattern]::Escape($name)) -ErrorAction Stop
        $n++
    }
    if ($Recurse) {
        foreach ($c in @(Get-ChildItem -LiteralPath $Path -ErrorAction SilentlyContinue)) {
            $n += (Clear-GTRegistryValues -Path ($Path.TrimEnd('\') + '\' + $c.PSChildName) -Recurse)
        }
    }
    return $n
}
