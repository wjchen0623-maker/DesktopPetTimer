param(
    [string]$Toolchain = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'tmp\pet-android-toolchain'),
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$KeyStore = '',
    [string]$KeyAlias = 'pet-android'
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROOT = Join-Path $Toolchain 'dotnet'
$env:DOTNET_CLI_HOME = Join-Path $Toolchain 'cli-home'
$env:NUGET_PACKAGES = Join-Path $Toolchain 'nuget'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$sdk = Join-Path $Toolchain 'android-sdk'
$jdk = Join-Path $Toolchain 'jdk'
$project = Join-Path $PSScriptRoot 'DesktopPetTimer.Android.csproj'
if (!(Test-Path $dotnet)) { throw "Missing .NET SDK: $dotnet" }
if (!(Test-Path (Join-Path $jdk 'bin\javac.exe'))) { throw "Missing JDK: $jdk" }
if (!(Test-Path (Join-Path $sdk 'platforms'))) { throw "Missing Android SDK: $sdk" }
& (Join-Path $PSScriptRoot 'PrepareAssets.ps1')

# Use the regular Android debug signing key for local builds unless a release key is explicitly supplied.
$arguments = @('build', $project, '-c', $Configuration, "-p:AndroidSdkDirectory=$sdk", "-p:JavaSdkDirectory=$jdk", '-p:AndroidPackageFormats=apk')
if ($KeyStore) {
    if (!(Test-Path $KeyStore)) { throw 'The requested signing key does not exist.' }
    if (!$env:PET_ANDROID_STORE_PASSWORD -or !$env:PET_ANDROID_KEY_PASSWORD) { throw 'Set PET_ANDROID_STORE_PASSWORD and PET_ANDROID_KEY_PASSWORD before release signing.' }
    $arguments += @('-p:AndroidKeyStore=true', "-p:AndroidSigningKeyStore=$KeyStore", "-p:AndroidSigningKeyAlias=$KeyAlias", '-p:AndroidSigningStorePass=env:PET_ANDROID_STORE_PASSWORD', '-p:AndroidSigningKeyPass=env:PET_ANDROID_KEY_PASSWORD')
}
& $dotnet @arguments
if ($LASTEXITCODE) { throw "Android build failed ($LASTEXITCODE)." }
$apk = Get-ChildItem (Join-Path $PSScriptRoot "bin\$Configuration") -Recurse -File -Filter '*-Signed.apk' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$apk) { throw 'No signed APK was found.' }
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.ApplicationDisplayVersion
$destination = Join-Path $dist "SweetDreamPet-$version.apk"
Copy-Item -LiteralPath $apk.FullName -Destination $destination -Force
Get-Item -LiteralPath $destination | Select-Object FullName,Length
