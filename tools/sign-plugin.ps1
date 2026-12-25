#requires -Version 7
# Signs the plugin so the closed-source account program accepts it (docs/account-program.md).
# The private key only comes from the environment: a command line is visible to other programs
# and ends up in build logs.
param(
    [Parameter(Mandatory = $true)] [string] $Assembly,
    [Parameter(Mandatory = $true)] [string] $Output
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:DACT_PLUGIN_SIGNING_KEY)) { throw 'DACT_PLUGIN_SIGNING_KEY is not set.' }
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportFromPem($env:DACT_PLUGIN_SIGNING_KEY)
    $signature = $key.SignData([IO.File]::ReadAllBytes($Assembly), [Security.Cryptography.HashAlgorithmName]::SHA256)
    [IO.File]::WriteAllText($Output, [Convert]::ToBase64String($signature))
} finally {
    $key.Dispose()
}
Write-Host "Signed $([IO.Path]::GetFileName($Assembly))."
