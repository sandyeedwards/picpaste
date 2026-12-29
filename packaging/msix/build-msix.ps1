<#
  Builds PicPaste as a signed MSIX package plus a PicPaste.appinstaller file, the same way the other Prologue apps
  (Decap Wizard and others) are shipped. Optionally publishes both to the office share.

    # Build and sign only (nothing is copied anywhere):
    powershell -ExecutionPolicy Bypass -File packaging\msix\build-msix.ps1 -Version 1.0.3

    # Build, sign and publish to the share (coworkers then get it / get the update):
    powershell -ExecutionPolicy Bypass -File packaging\msix\build-msix.ps1 -Version 1.0.3 -Publish

  Needs: the .NET 10 SDK, the Windows SDK (MakeAppx.exe + SignTool.exe), and the "CN=Prologue Systems" code-signing
  certificate with its private key in Cert:\CurrentUser\My (the one the other Prologue MSIX apps use).
  Coworker PCs must trust that certificate; they already do if they can install the other Prologue apps.

  Output: packaging\msix\out\  (PicPaste_<version>_x64.msix, PicPaste.appinstaller, .sha256.txt)
#>
[CmdletBinding()]
param(
    # PicPaste version, e.g. 1.0.3. Defaults to the newest git tag (v1.0.3 -> 1.0.3).
    [string]$Version = "",
    [string]$Publisher = "CN=Prologue Systems",
    [string]$PackageName = "PrologueSystems.PicPaste",
    # Where coworkers install from (a UNC path, not a mapped drive, so it works for everyone). Defaults to the
    # "installerRoot" in packaging\msix\office.json, which is NOT committed: this repository is public, and the
    # office's internal share address shouldn't be.
    [string]$InstallerRoot = "",
    [string]$CertificateThumbprint = "",
    [switch]$Publish
)

$ErrorActionPreference = "Stop"
$Repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Here = $PSScriptRoot

if (-not $InstallerRoot) {
    $officeFile = Join-Path $Here "office.json"
    if (Test-Path $officeFile) { $InstallerRoot = (Get-Content $officeFile -Raw | ConvertFrom-Json).installerRoot }
    if (-not $InstallerRoot) {
        throw "Set the share to publish to: create packaging\msix\office.json containing {""installerRoot"": ""\\\\server\\share\\PicPaste""} (see office.sample.json), or pass -InstallerRoot."
    }
}
$Out = Join-Path $Here "out"
$Stage = Join-Path $Out "stage"
$UpdateRoot = Join-Path $InstallerRoot "Updates"

# Keep NuGet's downloaded packages inside the repo folder (.packages, not committed) instead of the user profile,
# so everything the build touches stays in the build folder.
if (-not $env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $Repo ".packages" }

function Find-SdkTool([string]$Name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    $tool = Get-ChildItem $kits -Filter $Name -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $tool) { throw "$Name not found. Install the Windows 10/11 SDK (it includes MakeAppx and SignTool)." }
    $tool.FullName
}

function XmlEscape([string]$Value) { [System.Security.SecurityElement]::Escape($Value) }

# ---- version ------------------------------------------------------------------------------
if (-not $Version) {
    $tag = (& git -C $Repo describe --tags --abbrev=0 2>$null)
    if (-not $tag) { throw "No -Version given and no git tag found." }
    $Version = $tag.Trim().TrimStart('v')
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.0.3 (got '$Version')." }
$MsixVersion = "$Version.0"   # MSIX versions have four parts

# ---- signing certificate ------------------------------------------------------------------
$cert = if ($CertificateThumbprint) {
    Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint" -ErrorAction Stop
} else {
    Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
}
if (-not $cert) { throw "No valid '$Publisher' code-signing certificate with a private key in Cert:\CurrentUser\My." }
if ($cert.Subject -ne $Publisher) { throw "Certificate subject '$($cert.Subject)' must equal the Publisher '$Publisher'." }
Write-Host "Signing with: $($cert.Subject)  [$($cert.Thumbprint)]  valid until $($cert.NotAfter.ToString('d MMM yyyy'))"

$MakeAppx = Find-SdkTool "makeappx.exe"
$SignTool = Find-SdkTool "signtool.exe"

# ---- build the app (a normal folder build: no single-file unpacking needed inside a package) -----
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $Stage "Assets") -Force | Out-Null

Write-Host "Building PicPaste $Version..."
& dotnet publish (Join-Path $Repo "src\PicPaste\PicPaste.csproj") -c Release -o $Stage `
    -p:Version=$Version -p:PublishSingleFile=false -p:EnableCompressionInSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=false -p:UpdateUrl= --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }
Get-ChildItem $Stage -Filter *.pdb -Recurse | Remove-Item -Force

# Sign the exe itself too (not only the package), so it carries Prologue's signature wherever it ends up.
& $SignTool sign /fd SHA256 /sha1 $cert.Thumbprint /q (Join-Path $Stage "PicPaste.exe") (Join-Path $Stage "PicPaste.dll")
if ($LASTEXITCODE -ne 0) { throw "Signing PicPaste.exe failed ($LASTEXITCODE). If the file is missing, antivirus may have removed it." }

Copy-Item (Join-Path $Here "Assets\*.png") (Join-Path $Stage "Assets") -Force
$manifest = (Get-Content (Join-Path $Here "AppxManifest.template.xml") -Raw).
    Replace('__PACKAGE_NAME__', (XmlEscape $PackageName)).
    Replace('__PUBLISHER__', (XmlEscape $Publisher)).
    Replace('__PACKAGE_VERSION__', $MsixVersion)
[System.IO.File]::WriteAllText((Join-Path $Stage "AppxManifest.xml"), $manifest, [System.Text.UTF8Encoding]::new($false))

# ---- package and sign -----------------------------------------------------------------------
$MsixName = "PicPaste_${MsixVersion}_x64.msix"
$Msix = Join-Path $Out $MsixName
& $MakeAppx pack /o /h SHA256 /d $Stage /p $Msix | Out-Null
if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed ($LASTEXITCODE)." }

& $SignTool sign /fd SHA256 /sha1 $cert.Thumbprint /q $Msix
if ($LASTEXITCODE -ne 0) { throw "SignTool failed ($LASTEXITCODE)." }
$signature = Get-AuthenticodeSignature $Msix
if (-not $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
    throw "The package doesn't carry the expected signature."
}

$hash = (Get-FileHash $Msix -Algorithm SHA256).Hash
Set-Content -Encoding ASCII "$Msix.sha256.txt" $hash

$appInstaller = (Get-Content (Join-Path $Here "PicPaste.appinstaller.template") -Raw).
    Replace('__PACKAGE_NAME__', (XmlEscape $PackageName)).
    Replace('__PUBLISHER__', (XmlEscape $Publisher)).
    Replace('__PACKAGE_VERSION__', $MsixVersion).
    Replace('__APPINSTALLER_URI__', (XmlEscape (Join-Path $InstallerRoot "PicPaste.appinstaller"))).
    Replace('__MSIX_URI__', (XmlEscape (Join-Path $UpdateRoot $MsixName)))
$AppInstallerFile = Join-Path $Out "PicPaste.appinstaller"
[System.IO.File]::WriteAllText($AppInstallerFile, $appInstaller, [System.Text.UTF8Encoding]::new($false))
Remove-Item $Stage -Recurse -Force

Write-Host ""
Write-Host "Built and signed:"
Write-Host "  $Msix  ($([math]::Round((Get-Item $Msix).Length / 1MB, 1)) MB)"
Write-Host "  $AppInstallerFile"

# ---- publish ------------------------------------------------------------------------------
if (-not $Publish) {
    Write-Host ""
    Write-Host "Not published. Run again with -Publish to copy it to $InstallerRoot"
    return
}

New-Item -ItemType Directory -Path $UpdateRoot -Force | Out-Null
$published = Join-Path $UpdateRoot $MsixName
Copy-Item $Msix $published -Force
if ((Get-FileHash $published -Algorithm SHA256).Hash -ne $hash) {
    throw "The copy on the share doesn't match the build. PicPaste.appinstaller was NOT updated."
}
Copy-Item "$Msix.sha256.txt" "$published.sha256.txt" -Force

# Older packages move to Updates\Archive (kept, in case a version needs to be re-published).
$archive = Join-Path $UpdateRoot "Archive"
Get-ChildItem $UpdateRoot -Filter "PicPaste_*_x64.msix*" -File | Where-Object { $_.Name -notlike "$MsixName*" } | ForEach-Object {
    New-Item -ItemType Directory -Path $archive -Force | Out-Null
    Move-Item $_.FullName (Join-Path $archive $_.Name) -Force
}

# Point installers at the new version last, so nobody is sent to a package that isn't there yet.
$target = Join-Path $InstallerRoot "PicPaste.appinstaller"
Copy-Item $AppInstallerFile "$target.tmp" -Force
Move-Item "$target.tmp" $target -Force

# The public half of the certificate, for IT (never the private key).
$certDir = Join-Path $InstallerRoot "Certificates"
New-Item -ItemType Directory -Path $certDir -Force | Out-Null
Export-Certificate -Cert $cert -FilePath (Join-Path $certDir "Prologue-Systems-MSIX-Signing.cer") -Force | Out-Null

Write-Host ""
Write-Host "Published PicPaste $Version. Coworkers install (or get the update) from:"
Write-Host "  $target"
