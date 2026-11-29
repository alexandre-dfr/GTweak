# Règles BLOQUANTES de l'analyse statique des scripts PowerShell (tools/analyse-ps.ps1, étape de la CI).
# Choisies pour leur fiabilité : une violation est un vrai défaut (exécution de texte, secret en clair, opérateur trompeur).
# Les autres règles de PSScriptAnalyzer sont rapportées dans le résumé de la CI, sans bloquer.
@{
    IncludeRules = @(
        'PSAvoidUsingInvokeExpression',
        'PSAvoidUsingPlainTextForPassword',
        'PSAvoidUsingConvertToSecureStringWithPlainText',
        'PSAvoidUsingUsernameAndPasswordParams',
        'PSAvoidUsingComputerNameHardcoded',
        'PSAvoidAssignmentToAutomaticVariable',
        'PSMisleadingBacktick',
        'PSPossibleIncorrectUsageOfRedirectionOperator',
        'PSReservedCmdletChar',
        'PSReservedParams'
    )
}
