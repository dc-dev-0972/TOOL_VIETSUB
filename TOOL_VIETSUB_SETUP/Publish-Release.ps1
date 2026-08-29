[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ManifestPrivateKeyPath,

    [string]$Version = "1.0.0",
    [string]$Configuration = "Release",
    [string]$Channel = "stable",
    [string]$Platform = "win-x64",
    [string]$MinimumVersion = "",
    [string]$ReleaseNotesFile = "",
    [string]$CertificateThumbprint = "",
    [string]$InnoSetupCompiler = "",
    [string]$SignToolPath = "",
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$Mandatory,
    [switch]$AllowUnsignedInstaller
)

$ErrorActionPreference = "Stop"
$setupDirectory = Split-Path -Parent $PSCommandPath
$workspaceDirectory = Split-Path -Parent $setupDirectory
$setupProject = Join-Path $setupDirectory "TOOL_VIETSUB_SETUP.csproj"
$privateKey = (Resolve-Path -LiteralPath $ManifestPrivateKeyPath).Path

if ([string]::IsNullOrWhiteSpace($InnoSetupCompiler)) {
    $InnoSetupCompiler = Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"
}
if (-not (Test-Path -LiteralPath $InnoSetupCompiler)) {
    throw "Inno Setup 6 was not found. Pass -InnoSetupCompiler with the path to ISCC.exe."
}
if ([string]::IsNullOrWhiteSpace($CertificateThumbprint) -and -not $AllowUnsignedInstaller) {
    throw "A code-signing certificate thumbprint is required. Use -AllowUnsignedInstaller only for local development."
}

& dotnet build $setupProject -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Could not build TOOL_VIETSUB_SETUP." }

$releaseTool = Join-Path $setupDirectory "bin\$Configuration\net10.0-windows\TOOL_VIETSUB_SETUP.exe"
$generatedDirectory = Join-Path $workspaceDirectory "artifacts\release-work"
$publicKeyPath = Join-Path $generatedDirectory "update-public-key.pem"
& $releaseTool public-key --private-key $privateKey --output $publicKeyPath
if ($LASTEXITCODE -ne 0) { throw "Could not export the update public key." }

$msbuildArgs = @(
    "msbuild",
    $setupProject,
    "/t:BuildInstaller",
    "/p:Configuration=$Configuration",
    "/p:ToolVietSubVersion=$Version",
    "/p:InnoSetupCompiler=$InnoSetupCompiler",
    "/p:UpdatePublicKeyPath=$publicKeyPath"
)
& dotnet @msbuildArgs
if ($LASTEXITCODE -ne 0) { throw "Could not create the installer." }

$installerDirectory = Join-Path $workspaceDirectory "artifacts\installer"
$installerName = "TOOL_VIETSUB_Setup_${Version}_win-x64.exe"
$installerPath = Join-Path $installerDirectory $installerName
if (-not (Test-Path -LiteralPath $installerPath)) {
    throw "Expected installer was not created: $installerPath"
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    if ([string]::IsNullOrWhiteSpace($SignToolPath)) {
        $SignToolPath = (Get-Command signtool.exe -ErrorAction Stop).Source
    }
    & $SignToolPath sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $installerPath
    if ($LASTEXITCODE -ne 0) { throw "Authenticode signing failed." }
    & $SignToolPath verify /pa /all $installerPath
    if ($LASTEXITCODE -ne 0) { throw "Authenticode verification failed." }
}

$releaseDirectory = Join-Path $workspaceDirectory "TOOL_VIETSUB\Releases\$Channel\$Platform"
New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
$publishedInstaller = Join-Path $releaseDirectory $installerName
Copy-Item -LiteralPath $installerPath -Destination $publishedInstaller -Force
$manifestPath = Join-Path $releaseDirectory "latest.json"

$manifestArgs = @(
    "manifest",
    "--installer", $publishedInstaller,
    "--output", $manifestPath,
    "--private-key", $privateKey,
    "--version", $Version,
    "--channel", $Channel,
    "--platform", $Platform,
    "--mandatory", $Mandatory.IsPresent.ToString().ToLowerInvariant()
)
if (-not [string]::IsNullOrWhiteSpace($MinimumVersion)) {
    $manifestArgs += @("--minimum-version", $MinimumVersion)
}
if (-not [string]::IsNullOrWhiteSpace($ReleaseNotesFile)) {
    $manifestArgs += @("--notes-file", (Resolve-Path -LiteralPath $ReleaseNotesFile).Path)
}
if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    $manifestArgs += @("--signer-thumbprint", $CertificateThumbprint)
}
& $releaseTool @manifestArgs
if ($LASTEXITCODE -ne 0) { throw "Could not write the signed release manifest." }

Write-Host "Release is ready: $manifestPath"
