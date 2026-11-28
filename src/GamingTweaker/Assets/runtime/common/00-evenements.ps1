# Fonctions communes injectees dans chaque script genere (apres l'en-tete de ScriptBuilder).
# Protocole : une ligne par evenement : ##GT|start|id, ##GT|ok|id, ##GT|fail|id|message, ##GT|skip|id|raison.

function Format-GTText([string]$Text) {
    if ($null -eq $Text) { return '' }
    return (($Text -replace '\|', '/') -replace '\s*[\r\n]+\s*', ' ').Trim()
}

function Write-GTEvent([string]$Kind, [string]$Id, [string]$Message) {
    $line = '##GT|' + $Kind + '|' + $Id
    if ($PSBoundParameters.ContainsKey('Message')) { $line += '|' + (Format-GTText $Message) }
    [Console]::Out.WriteLine($line)
    [Console]::Out.Flush()
}

# Utilisable depuis un script d'application : abandonne l'option sans erreur (##GT|skip).
function Skip-GTItem([string]$Reason) {
    throw ('GTSKIP:' + $Reason)
}

# Utilisable depuis un script d'application : joint une note au succes de l'option (##GT|ok|id|note), affichee dans le rapport.
function Set-GTItemNote([string]$Note) {
    $script:GT_ItemNote = $Note
}

# Execute une option : start / ok / fail / skip. $Apply s'execute dans sa propre portee.
function Invoke-GTItem([string]$Id, [scriptblock]$Apply) {
    $script:GT_CurrentItem = $Id
    $script:GT_ItemNote = $null
    Write-GTEvent 'start' $Id
    try {
        & $Apply
        if ([string]::IsNullOrWhiteSpace([string]$script:GT_ItemNote)) { Write-GTEvent 'ok' $Id }
        else { Write-GTEvent 'ok' $Id ([string]$script:GT_ItemNote) }
    } catch {
        $msg = [string]$_.Exception.Message
        if ($msg.StartsWith('GTSKIP:')) { Write-GTEvent 'skip' $Id $msg.Substring(7) }
        else { Write-GTEvent 'fail' $Id $msg }
    }
}
