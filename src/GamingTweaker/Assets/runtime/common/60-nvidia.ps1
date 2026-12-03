# ---- Pilote NVIDIA : recherche et installation -------------------------------------------------------

function Invoke-GTHttpText([string]$Url) {
    Enable-GTTls
    $ProgressPreference = 'SilentlyContinue'
    $r = Invoke-WebRequest -UseBasicParsing -Uri $Url -TimeoutSec 30
    return [string]$r.Content
}

function Get-GTNvidiaSmi {
    foreach ($c in @((Join-Path $env:SystemRoot 'System32\nvidia-smi.exe'), (Join-Path $env:ProgramFiles 'NVIDIA Corporation\NVSMI\nvidia-smi.exe'))) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    $g = Get-Command nvidia-smi.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($g) { return [string]$g.Source }
    return $null
}

# Noms a chercher dans la liste NVIDIA : nom exact (sans « NVIDIA »), puis sans suffixe de portable (« Laptop GPU », « with Max-Q Design »,
# « Max-Q ») si le nom en a un, car la liste ne reprend pas toujours le nom renvoye par le pilote.
function Get-GTNvidiaNameCandidates([string]$GpuName) {
    $nom = ($GpuName -replace '^\s*NVIDIA\s+', '').Trim()
    if (-not $nom) { return @() }
    $court = $nom
    while ($court -match '\s+(Laptop\s+GPU|with\s+Max-Q\s+Design|Max-Q)\s*$') { $court = ($court -replace '\s+(Laptop\s+GPU|with\s+Max-Q\s+Design|Max-Q)\s*$', '').Trim() }
    if ($court -and $court -ine $nom) { return @($nom, $court) }
    return @($nom)
}

# Produits NVIDIA (@{ Psid; Pfid }) dont le nom est celui du GPU, d'apres la reponse XML de lookupValueSearch.
# Leve une exception si le XML est illisible ; renvoie un tableau vide si le GPU n'y figure pas.
function Find-GTNvidiaProducts([string]$Xml, [string]$GpuName) {
    $doc = [xml]$Xml
    $valeurs = @($doc.SelectNodes('//LookupValue'))
    foreach ($candidat in (Get-GTNvidiaNameCandidates $GpuName)) {
        $res = @()
        foreach ($v in $valeurs) {
            $n = $v.SelectSingleNode('Name'); $val = $v.SelectSingleNode('Value')
            if ($null -eq $n -or $null -eq $val -or $n.InnerText.Trim() -ine $candidat) { continue }
            $psid = $v.GetAttribute('ParentID'); $pfid = $val.InnerText.Trim()
            if ($psid -notmatch '^\d+$' -or $pfid -notmatch '^\d+$') { continue }
            $res += @{ Psid = $psid; Pfid = $pfid }
        }
        if ($res.Count -gt 0) { return ,$res }
    }
    return ,@()
}

# Derniere version du pilote pour ce GPU (branche GameReady ou Studio) : @{ Version; Url }, ou @{ Echec; Message } si la recherche echoue.
# Echec : 'Reseau' (site injoignable), 'Reponse' (reponse inattendue), 'GpuInconnu' (absent de la liste NVIDIA) ou 'Introuvable' (aucun pilote
# de cette branche). $Get remplace le telechargement dans les tests.
function Get-GTNvidiaLatest([string]$GpuName, [string]$Branch, [scriptblock]$Get = { param($u) Invoke-GTHttpText $u }, [int]$OsId = 0) {
    $os = if ($OsId -gt 0) { $OsId } elseif ((Get-GTWindowsBuild) -ge 22000) { 135 } else { 57 }
    $crd = if ($Branch -eq 'Studio') { 1 } else { 0 }
    try { $xml = [string](& $Get 'https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3') }
    catch { return @{ Echec = 'Reseau'; Message = ('site NVIDIA injoignable : ' + $_.Exception.Message) } }
    try { $produits = Find-GTNvidiaProducts $xml $GpuName }
    catch { return @{ Echec = 'Reponse'; Message = ('liste des produits NVIDIA illisible : ' + $_.Exception.Message) } }
    if ($produits.Count -eq 0) { return @{ Echec = 'GpuInconnu'; Message = ('« ' + $GpuName + ' » ne figure pas dans la liste des produits NVIDIA') } }
    $illisible = $false
    foreach ($p in $produits) {
        try {
            $json = [string](& $Get ('https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=' + $p.Psid + '&pfid=' + $p.Pfid +
                '&osID=' + $os + '&languageCode=1033&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=' + $crd + '&qnf=0&sort1=1&numberOfResults=1'))
        } catch { return @{ Echec = 'Reseau'; Message = ('site NVIDIA injoignable : ' + $_.Exception.Message) } }
        $info = ConvertFrom-GTNvidiaLookup $json
        if ($info) { return $info }
        try { $null = ConvertFrom-Json -InputObject $json -ErrorAction Stop } catch { $illisible = $true }
    }
    if ($illisible) { return @{ Echec = 'Reponse'; Message = 'réponse inattendue du site NVIDIA (le service a probablement changé)' } }
    return @{ Echec = 'Introuvable'; Message = ('aucun pilote ' + $Branch + ' publié par NVIDIA pour ce GPU sur cette version de Windows') }
}

# Dossier de telechargement reserve aux administrateurs : %ProgramFiles%\GamingTweaker\Telechargements, ou un utilisateur standard
# ne peut rien pre-creer ($GT_DownloadRoot le remplace dans les tests).
function Get-GTDownloadRoot {
    if ($GT_DownloadRoot) { return $GT_DownloadRoot }
    return (Join-Path $env:ProgramFiles 'GamingTweaker\Telechargements')
}

# ACL en memoire : Administrateurs et SYSTEM en controle total, heritage coupe sans copie des droits herites (donc aucun droit pour les utilisateurs).
function New-GTAdminOnlyAcl {
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($sid in @('S-1-5-32-544', 'S-1-5-18')) {
        $id = New-Object System.Security.Principal.SecurityIdentifier($sid)
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($id, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')))
    }
    return $acl
}

# Cree le dossier avec cette ACL, ou l'applique a un dossier existant. Remplacee par un double dans les tests.
function Initialize-GTAdminDir([string]$Path) {
    $acl = New-GTAdminOnlyAcl
    if (Test-Path -LiteralPath $Path) { Set-Acl -LiteralPath $Path -AclObject $acl }
    else { [IO.Directory]::CreateDirectory($Path, $acl) | Out-Null }
}

# <racine>\<guid>, racine et sous-dossier reserves aux administrateurs : un utilisateur standard ne peut pas y remplacer l'installateur.
function New-GTSecureDownloadDir {
    $root = Get-GTDownloadRoot
    Initialize-GTAdminDir $root
    $dir = Join-Path $root ([Guid]::NewGuid().ToString('N'))
    Initialize-GTAdminDir $dir
    return $dir
}

# Ouvre le fichier en lecture en interdisant a tout autre d'y ecrire, de le renommer ou de le supprimer, jusqu'a Dispose().
function Open-GTLockedFile([string]$Path) {
    return (New-Object System.IO.FileStream($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read))
}

# Taille maximale d'un telechargement (pilote NVIDIA, installateurs d'applications) : au-dela, il est arrete et le fichier partiel supprime,
# pour qu'une reponse anormale ne remplisse pas le disque (2 Go par defaut ; les plus gros installateurs font moins de 1,5 Go).
# Protocoles TLS choisis par Windows (SystemDefault) : TLS 1.2 et, sur Windows 11, TLS 1.3. Forcer Tls12 seul excluait TLS 1.3 ;
# ajouter Tls13 a la main fait echouer la negociation sur un Windows 10 qui ne le gere pas.
function Enable-GTTls {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::SystemDefault
}

# Redirections suivies a la main : https uniquement a chaque etape (HttpWebRequest de .NET Framework suit une redirection vers http).
$script:GT_MaxRedirects = 5

# Adresse suivante d'une redirection, relative ou absolue ; refusee si elle n'est pas en https.
function Resolve-GTRedirect([string]$From, [string]$Location) {
    if ([string]::IsNullOrWhiteSpace($Location)) { throw 'redirection sans adresse' }
    $u = New-Object Uri((New-Object Uri($From)), $Location)
    if ($u.Scheme -ne 'https') { throw ('redirection refusée vers une adresse non https : ' + $u.GetLeftPart([UriPartial]::Authority)) }
    return $u.AbsoluteUri
}

# Telecharge $Url dans $Dest (nouveau fichier) en refusant plus de $MaxBytes octets, annonces (Content-Length) ou recus ;
# $TimeoutSec borne la duree totale. En cas d'erreur, le fichier partiel est supprime.
function Save-GTDownload {
    param([Parameter(Mandatory)][string]$Url, [Parameter(Mandatory)][string]$Dest, [long]$MaxBytes = 2GB, [int]$TimeoutSec = 3000)
    Enable-GTTls
    if ($Url -notmatch '^https://') { throw 'téléchargement refusé : adresse non https' }
    $limite = [DateTime]::UtcNow.AddSeconds($TimeoutSec)
    $resp = $null; $in = $null; $out = $null; $ok = $false
    try {
        $adresse = $Url
        for ($i = 0; ; $i++) {
            $req = [Net.HttpWebRequest]::Create($adresse)
            $req.UserAgent = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) WindowsPowerShell/5.1'
            $req.Timeout = 60000
            $req.ReadWriteTimeout = 60000
            $req.AllowAutoRedirect = $false
            try { $resp = $req.GetResponse() }
            catch [Net.WebException] { if ($null -ne $_.Exception.Response) { $resp = $_.Exception.Response } else { throw } }
            $code = [int]$resp.StatusCode
            if ($code -ge 300 -and $code -lt 400) {
                $suivante = $resp.Headers['Location']
                $resp.Dispose(); $resp = $null
                if ($i -ge $script:GT_MaxRedirects) { throw ('téléchargement refusé : plus de ' + $script:GT_MaxRedirects + ' redirections') }
                $adresse = Resolve-GTRedirect $adresse $suivante
                continue
            }
            if ($code -lt 200 -or $code -ge 300) { throw ('téléchargement refusé : réponse HTTP ' + $code) }
            break
        }
        if ($resp.ContentLength -gt $MaxBytes) { throw ('téléchargement refusé : ' + [math]::Floor($resp.ContentLength / 1MB) + ' Mo annoncés, ' + [math]::Floor($MaxBytes / 1MB) + ' Mo au plus') }
        $in = $resp.GetResponseStream()
        $out = New-Object System.IO.FileStream($Dest, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $buf = New-Object byte[] 1048576
        $total = [long]0
        while (($n = $in.Read($buf, 0, $buf.Length)) -gt 0) {
            $total += $n
            if ($total -gt $MaxBytes) { throw ('téléchargement arrêté : plus de ' + [math]::Floor($MaxBytes / 1MB) + ' Mo reçus') }
            if ([DateTime]::UtcNow -gt $limite) { throw ('téléchargement arrêté : plus de ' + $TimeoutSec + ' s') }
            $out.Write($buf, 0, $n)
        }
        $ok = $true
    } finally {
        if ($null -ne $out) { $out.Dispose() }
        if ($null -ne $in) { $in.Dispose() }
        if ($null -ne $resp) { $resp.Dispose() }
        if (-not $ok) { Remove-Item -LiteralPath $Dest -Force -ErrorAction SilentlyContinue }
    }
}

# Telecharge l'installateur dans un dossier reserve aux administrateurs, le verrouille (aucune ecriture possible), verifie sa signature
# (sinon suppression et erreur), l'installe en silencieux sans redemarrage, puis supprime le dossier. Le verrou est tenu de la verification au lancement.
function Install-TweakNvidiaDriver {
    param([Parameter(Mandatory)][string]$Url)
    if (-not (Test-GTNvidiaUrl $Url)) { throw 'Adresse de téléchargement refusée (ce n''est pas un domaine NVIDIA en https).' }
    $leaf = [IO.Path]::GetFileName(([Uri]$Url).AbsolutePath)
    if ($leaf -notmatch '^[A-Za-z0-9._\-]+\.exe$') { throw 'Nom de fichier du pilote inattendu.' }
    $dir = New-GTSecureDownloadDir
    $dest = Join-Path $dir $leaf
    $lock = $null
    try {
        Save-GTDownload -Url $Url -Dest $dest
        $lock = Open-GTLockedFile $dest
        Confirm-GTNvidiaInstaller -Path $dest
        # Borne comme les autres installateurs (Wait-GTInstaller : 15 min, puis arret avec ses enfants). -Wait attendait aussi
        # chaque processus enfant laisse ouvert, jusqu'a la limite de l'option.
        $p = Start-Process -FilePath $dest -ArgumentList '-s', '-noreboot' -PassThru
        $code = Wait-GTInstaller $p $script:GT_InstallerTimeoutSec
        if ($code -ne 0) { throw ('L''installateur NVIDIA a échoué (code ' + $code + ').') }
        return $code
    } finally {
        if ($null -ne $lock) { $lock.Dispose() }
        Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# ---- Reglages du pilote NVIDIA (profil global, API NVAPI DRS) --------------------------------------
# nvapi64.dll est installee avec le pilote (System32) : aucun outil externe. Les reglages vont dans le profil global courant
# (celui que modifie « Parametres globaux » du panneau NVIDIA). Chaque ecriture est journalisee (kind nvdrs, target = id en hexadecimal) :
# l'annulation remet la valeur d'avant, ou retire le reglage du profil (valeur par defaut du pilote) s'il n'y etait pas defini.
# Structure NVDRS_SETTING_V1 (12320 octets) manipulee par decalages : version 0, settingId 4100, settingType 4104,
# settingLocation 4108, u32CurrentValue 8220.
$script:GT_NvDrsSource = @'
using System;
using System.Runtime.InteropServices;

namespace GTNative
{
    public static class NvDrs
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr QueryInterface(uint id);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FCreate(out IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FSession(IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FProfile(IntPtr session, out IntPtr profile);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FGet(IntPtr session, IntPtr profile, uint id, IntPtr setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FSet(IntPtr session, IntPtr profile, IntPtr setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FDelete(IntPtr session, IntPtr profile, uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FEnumIds([Out] uint[] ids, ref uint count);

        public const int NotFound = -160;
        private const int Size = 12320;
        private const int Version = Size | (1 << 16);

        private static T F<T>(uint id) where T : class
        {
            IntPtr p = QueryInterface(id);
            if (p == IntPtr.Zero) throw new InvalidOperationException("Fonction NVAPI absente de ce pilote (0x" + id.ToString("X8") + ").");
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private static void Ok(int s, string quoi)
        {
            if (s != 0) throw new InvalidOperationException("NVAPI " + quoi + " a échoué (code " + s + ").");
        }

        private static IntPtr Ouvrir(out IntPtr profil)
        {
            Ok(F<FInit>(0x0150E828)(), "Initialize");
            IntPtr h;
            Ok(F<FCreate>(0x0694D52E)(out h), "DRS_CreateSession");
            try
            {
                Ok(F<FSession>(0x375DBD6B)(h), "DRS_LoadSettings");
                Ok(F<FProfile>(0x617BFF9F)(h, out profil), "DRS_GetCurrentGlobalProfile");
            }
            catch { F<FSession>(0xDAD9CFF8)(h); throw; }
            return h;
        }

        private static void Fermer(IntPtr h) { F<FSession>(0xDAD9CFF8)(h); }

        private static IntPtr Tampon()
        {
            IntPtr b = Marshal.AllocHGlobal(Size);
            Marshal.Copy(new byte[Size], 0, b, Size);
            Marshal.WriteInt32(b, 0, Version);
            return b;
        }

        /// <summary>{ defini dans le profil global (1/0), valeur effective (-1 si inconnue) }.</summary>
        public static long[] Lire(uint id)
        {
            IntPtr profil; IntPtr h = Ouvrir(out profil); IntPtr b = Tampon();
            try
            {
                int s = F<FGet>(0x73BF8338)(h, profil, id, b);
                if (s == NotFound) return new long[] { 0, -1 };
                Ok(s, "DRS_GetSetting");
                if (Marshal.ReadInt32(b, 4104) != 0) throw new InvalidOperationException("Réglage NVIDIA 0x" + id.ToString("X8") + " : type inattendu (pas un entier).");
                bool defini = Marshal.ReadInt32(b, 4108) == 0;
                return new long[] { defini ? 1 : 0, (long)(uint)Marshal.ReadInt32(b, 8220) };
            }
            finally { Marshal.FreeHGlobal(b); Fermer(h); }
        }

        /// <summary>Faux si le pilote ne connait pas ce reglage (NVAPI_SETTING_NOT_FOUND, -160) : rien n'est ecrit.</summary>
        public static bool Ecrire(uint id, uint valeur)
        {
            IntPtr profil; IntPtr h = Ouvrir(out profil); IntPtr b = Tampon();
            try
            {
                Marshal.WriteInt32(b, 4100, unchecked((int)id));
                Marshal.WriteInt32(b, 4104, 0);
                Marshal.WriteInt32(b, 8220, unchecked((int)valeur));
                int s = F<FSet>(0x577DD202)(h, profil, b);
                if (s == NotFound) return false;
                Ok(s, "DRS_SetSetting");
                Ok(F<FSession>(0xFCBC7E14)(h), "DRS_SaveSettings");
                return true;
            }
            finally { Marshal.FreeHGlobal(b); Fermer(h); }
        }

        /// <summary>Identifiants des reglages connus de ce pilote (NvAPI_DRS_EnumAvailableSettingIds).</summary>
        public static uint[] Connus()
        {
            Ok(F<FInit>(0x0150E828)(), "Initialize");
            uint n = 16384; uint[] ids = new uint[n];
            Ok(F<FEnumIds>(0xF020614A)(ids, ref n), "DRS_EnumAvailableSettingIds");
            if (n > ids.Length) n = (uint)ids.Length;
            uint[] r = new uint[n]; Array.Copy(ids, r, (int)n);
            return r;
        }

        /// <summary>Retire le reglage du profil global (le pilote reprend sa valeur par defaut).</summary>
        public static void Retirer(uint id)
        {
            IntPtr profil; IntPtr h = Ouvrir(out profil);
            try
            {
                int s = F<FDelete>(0xE4A26362)(h, profil, id);
                if (s == NotFound) return;
                Ok(s, "DRS_DeleteProfileSetting");
                Ok(F<FSession>(0xFCBC7E14)(h), "DRS_SaveSettings");
            }
            finally { Fermer(h); }
        }
    }
}
'@

function Initialize-GTNvDrs {
    if ('GTNative.NvDrs' -as [type]) { return }
    if (-not (Test-Path -LiteralPath (Join-Path $env:SystemRoot 'System32\nvapi64.dll'))) { Skip-GTItem 'Pilote NVIDIA introuvable (nvapi64.dll absent) : réglage ignoré.' }
    Add-Type -TypeDefinition $script:GT_NvDrsSource -Language CSharp
}

function Format-GTNvId([uint32]$Id) { return ('0x{0:X8}' -f $Id) }

function ConvertFrom-GTNvId([string]$Text) { return [Convert]::ToUInt32(($Text -replace '^0[xX]', ''), 16) }

# @{ Existed = defini dans le profil global ; Value = valeur effective ou $null si le pilote n'en donne pas }.
function Get-GTNvSetting([uint32]$Id) {
    Initialize-GTNvDrs
    $r = [GTNative.NvDrs]::Lire($Id)
    $v = $null; if ($r[1] -ge 0) { $v = [uint32]$r[1] }
    return @{ Existed = ($r[0] -eq 1); Value = $v }
}

# Vrai si le pilote connait le reglage. Liste lue une fois par processus ; illisible (ancien pilote) : tout est suppose connu.
function Test-GTNvKnown([uint32]$Id) {
    if ($null -eq $script:GT_NvKnown) {
        try { $script:GT_NvKnown = @([GTNative.NvDrs]::Connus()) } catch { $script:GT_NvKnown = @() }
    }
    if (@($script:GT_NvKnown).Count -eq 0) { return $true }
    return (@($script:GT_NvKnown) -contains $Id)
}

# Ecrit un reglage du profil global apres l'avoir journalise. Rien n'est ecrit ni journalise s'il y est deja defini a cette valeur.
# Reglage inconnu de ce pilote (retire d'une version recente, par exemple) : ignore et retenu dans $script:GT_NvUnsupported
# (Complete-GTNvOption le signale) au lieu de faire echouer l'option sur NVAPI_SETTING_NOT_FOUND (-160).
function Set-TweakNvSetting {
    param([Parameter(Mandatory)][uint32]$Id, [Parameter(Mandatory)][uint32]$Value)
    $cur = Get-GTNvSetting $Id
    if ($cur.Existed -and $cur.Value -eq $Value) { return }
    if ($null -eq $cur.Value -and -not (Test-GTNvKnown $Id)) { $script:GT_NvUnsupported = @($script:GT_NvUnsupported) + $Id; return }
    $before = $null; if ($cur.Existed) { $before = [long]$cur.Value }
    Write-GTJournal 'nvdrs' (Format-GTNvId $Id) ([bool]$cur.Existed) $before ([long]$Value)
    if (-not [GTNative.NvDrs]::Ecrire($Id, $Value)) { $script:GT_NvUnsupported = @($script:GT_NvUnsupported) + $Id }
}

# Fin d'un script d'application NVIDIA de $Total reglages : rien d'ecrit car tout est inconnu du pilote -> ignoree ;
# une partie inconnue -> note. Remet la liste a zero pour l'option suivante.
function Complete-GTNvOption([int]$Total) {
    $u = @(@($script:GT_NvUnsupported) | Where-Object { $null -ne $_ } | Select-Object -Unique)
    $script:GT_NvUnsupported = @()
    if ($u.Count -eq 0) { return }
    $ids = (@($u | ForEach-Object { Format-GTNvId $_ }) -join ', ')
    if ($u.Count -ge $Total) { Skip-GTItem ('Réglage(s) ' + $ids + ' inconnu(s) de ce pilote NVIDIA : rien n''a changé.') }
    Set-GTItemNote ('Réglage(s) ' + $ids + ' inconnu(s) de ce pilote NVIDIA : ignoré(s), les autres sont appliqués.')
}

# Annulation sans journal (« Tout restaurer ») : reglages retires du profil global, valeurs par defaut du pilote.
function Reset-GTNvSettings([uint32[]]$Ids) {
    Initialize-GTNvDrs
    foreach ($id in $Ids) { [GTNative.NvDrs]::Retirer($id) }
}

# 'Applied' si chaque reglage a la valeur voulue. $Pairs : @(@(id, valeur), ...).
# Un reglage sans valeur et inconnu du pilote n'est pas exige ; aucun reglage verifiable : 'NotApplied'.
function Get-GTNvState([object[]]$Pairs) {
    $verifies = 0
    foreach ($p in $Pairs) {
        $c = Get-GTNvSetting ([uint32]$p[0])
        if ($null -eq $c.Value -and -not (Test-GTNvKnown ([uint32]$p[0]))) { continue }
        if ($null -eq $c.Value -or $c.Value -ne [uint32]$p[1]) { return 'NotApplied' }
        $verifies++
    }
    if ($verifies -eq 0) { return 'NotApplied' }
    return 'Applied'
}
