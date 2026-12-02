# Analyse statique des scripts PowerShell de l'appli (fonctions communes, scripts du catalogue) et des outils.
#   - règles de tools/PSScriptAnalyzerSettings.psd1 : bloquantes (code de sortie 1 et annotations ::error) ;
#   - autres règles (avertissements et erreurs par défaut de PSScriptAnalyzer) : décompte par règle dans le résumé, sans bloquer.
# Usage : pwsh -File tools/analyse-ps.ps1 [-Resume <fichier markdown>]
param([string]$Resume)

$ErrorActionPreference = 'Stop'
$version = '1.23.0'
if (-not (Get-Module -ListAvailable PSScriptAnalyzer | Where-Object { $_.Version -eq [version]$version })) {
    # Certaines images Windows de GitHub n'enregistrent plus PSGallery pour PowerShellGet : on passe par PSResourceGet s'il est là,
    # sinon on réenregistre le dépôt par défaut avant Install-Module.
    if (Get-Command Install-PSResource -ErrorAction SilentlyContinue) {
        if (-not (Get-PSResourceRepository -Name PSGallery -ErrorAction SilentlyContinue)) { Register-PSResourceRepository -PSGallery }
        Install-PSResource -Name PSScriptAnalyzer -Version $version -Scope CurrentUser -Repository PSGallery -TrustRepository -Quiet
    } else {
        if (-not (Get-PSRepository -Name PSGallery -ErrorAction SilentlyContinue)) { Register-PSRepository -Default }
        Install-Module PSScriptAnalyzer -RequiredVersion $version -Scope CurrentUser -Force -Repository PSGallery
    }
}
Import-Module PSScriptAnalyzer -RequiredVersion $version

$racine = Split-Path -Parent $PSScriptRoot
$reglages = Join-Path $PSScriptRoot 'PSScriptAnalyzerSettings.psd1'
$fichiers = @(
    Get-ChildItem (Join-Path $racine 'src/GamingTweaker/Assets') -Recurse -Filter *.ps1
    Get-ChildItem $PSScriptRoot -Recurse -Filter *.ps1
)

$bloquants = @(); $info = @()
foreach ($f in $fichiers) {
    $bloquants += @(Invoke-ScriptAnalyzer -Path $f.FullName -Settings $reglages)
    $info += @(Invoke-ScriptAnalyzer -Path $f.FullName -Severity Warning, Error)
}
$info = @($info | Where-Object { $bloquants.RuleName -notcontains $_.RuleName })

function Rel([string]$p) { return [IO.Path]::GetRelativePath($racine, $p) -replace '\\', '/' }

foreach ($b in $bloquants) { Write-Host ("::error file=" + (Rel $b.ScriptPath) + ",line=" + $b.Line + "::" + $b.RuleName + " : " + $b.Message) }

$lignes = @("## Analyse PowerShell : $($fichiers.Count) fichiers, $($bloquants.Count) défaut(s) bloquant(s), $($info.Count) remarque(s)")
foreach ($b in $bloquants | Select-Object -First 50) { $lignes += ('- **' + $b.RuleName + '** ' + (Rel $b.ScriptPath) + ':' + $b.Line + ' : ' + $b.Message) }
if ($info.Count -gt 0) {
    $lignes += '', '| Règle (non bloquante) | Nombre |', '|---|---|'
    foreach ($g in $info | Group-Object RuleName | Sort-Object Count -Descending) { $lignes += ('| ' + $g.Name + ' | ' + $g.Count + ' |') }
}
$lignes | ForEach-Object { Write-Host $_ }
if ($Resume) { $lignes | Add-Content -LiteralPath $Resume -Encoding utf8 }

if ($bloquants.Count -gt 0) { exit 1 }
exit 0
