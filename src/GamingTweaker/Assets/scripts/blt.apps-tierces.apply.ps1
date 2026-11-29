# Liste autorisée (nom de paquet = identifiant Microsoft Store, vide si inconnu) : même contenu que bloatware-list.json (test de cohérence).
$known = [ordered]@{
    'SpotifyAB.SpotifyMusic' = '9NCBCSZSJRSB'
    'king.com.CandyCrushSaga' = ''
    'king.com.CandyCrushSodaSaga' = ''
    'king.com.CandyCrushFriends' = ''
    'D5EA27B7.Duolingo-LearnLanguagesforFree' = ''
    'Flipboard.Flipboard' = ''
    'ShazamEntertainmentLtd.Shazam' = ''
    'A278AB0D.MarchofEmpires' = ''
    '9E2F88E3.Twitter' = ''
    'ClearChannelRadioDigital.iHeartRadio' = ''
    'PandoraMediaInc.29680B314EFC2' = ''
    'AdobeSystemsIncorporated.AdobePhotoshopExpress' = ''
    '46928bounde.EclipseManager' = ''
    'ActiproSoftwareLLC.562882FEEB491' = ''
    '5319275A.WhatsAppDesktop' = '9NKSQGP7F2NH'
    '7EE7776C.LinkedInforWindows' = '9WZDNCRFJ4Q7'
    'AdobeSystemsIncorporated.AdobeCreativeCloudExpress' = '9P94LH3Q1CP5'
    'Facebook.InstagramBeta' = '9NBLGGH5L9XT'
    'Facebook.Facebook' = ''
    'FACEBOOK.317180B0BB486' = '9WZDNCRF0083'
    'BytedancePte.Ltd.TikTok' = '9NH2GPH4JZS4'
    'AmazonVideo.PrimeVideo' = '9P6RC76MSMMJ'
    '4DF9E0F8.Netflix' = '9WZDNCRFJ3TJ'
    'Disney.37853FC22B2CE' = '9NXQXXLFST89'
    '2FE3CB00.PicsArt-PhotoStudio' = ''
    'Amazon.com.Amazon' = ''
    'HULULLC.HULUPLUS' = ''
}
if (@($Selection | Where-Object { $_ -eq '*' -or $_.StartsWith('!') }).Count -gt 0) { Skip-GTItem 'Choisissez les applications une à une : « Tout » n''est pas accepté pour ce menu (rien n''a été modifié).' }
$r = Resolve-GTListSelection -Selection $Selection -Allowed @($known.Keys)
if ($r.Unknown.Count -gt 0) { Skip-GTItem ('Applications refusées, hors de la liste autorisée (rien n''a été modifié) : ' + ($r.Unknown -join ', ')) }
if ($r.Names.Count -eq 0) { Skip-GTItem 'Aucune application sélectionnée.' }
$done = 0; $errors = @()
foreach ($n in $r.Names) {
    try {
        if ($n -eq 'OneDrive') { Remove-TweakOneDrive } else { Remove-TweakApp -Package $n -StoreId $known[$n] }
        $done++
    } catch {
        $m = [string]$_.Exception.Message
        if (-not $m.StartsWith('GTSKIP:')) { $errors += ($n + ' : ' + $m) }
    }
}
if ($errors.Count -gt 0) { throw ('Échec pour : ' + ($errors -join ' ; ')) }
if ($done -eq 0) { Skip-GTItem 'Aucune des applications choisies n''est présente sur cette machine.' }
Set-GTItemNote ($done.ToString() + ' application(s) tierce(s) retirée(s). Réinstallation possible depuis le Microsoft Store (annulation).')
