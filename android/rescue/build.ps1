# Builds Phoenix Rescue (android/rescue) into out\phoenix-rescue.apk with nothing but the Android SDK's own tools and a
# JDK: no Gradle, no .NET. That is the point of it: it must not share whatever might break a Phoenix build.
#
#   .\build.ps1                      build, signed with the .NET for Android debug key (the one Phoenix's own builds use)
#   .\build.ps1 -Install             ... and install it on the connected phone
#   .\build.ps1 -Keystore my.jks -KeyAlias me -StorePass ... -KeyPass ...     sign with your own key (for an image)
#   .\build.ps1 -Key platform.pk8 -Cert platform.x509.pem                     ... or with a key and certificate as Android's source keeps them
param(
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { 'D:\android-sdk' }),
    [string]$Keystore = "$env:LOCALAPPDATA\Xamarin\Mono for Android\debug.keystore",
    [string]$KeyAlias = 'androiddebugkey',
    [string]$StorePass = 'android',
    [string]$KeyPass = 'android',
    [string]$Key = '',
    [string]$Cert = '',
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$tools = Get-ChildItem "$Sdk\build-tools" -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.]', '') } | Select-Object -Last 1
$platform = Get-ChildItem "$Sdk\platforms" -Directory | Sort-Object { [int]($_.Name -replace '\D', '') } | Select-Object -Last 1
$jar = "$($platform.FullName)\android.jar"
if (-not (Test-Path $jar)) { throw "No Android platform found under $Sdk\platforms" }
$out = "$here\out"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$out\classes", "$out\dex" | Out-Null

function Run([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" }
}

# the manifest, packed (there are no resources of its own: the icon and theme are Android's)
Run 'aapt2 link' { & "$($tools.FullName)\aapt2.exe" link -o "$out\base.apk" --manifest "$here\AndroidManifest.xml" -I $jar --version-code 1 --version-name 1.0 }
# the two classes
$sources = Get-ChildItem "$here\src" -Recurse -Filter *.java | ForEach-Object FullName
Run 'javac' { & javac -nowarn -Xlint:-options -source 11 -target 11 -proc:none -classpath $jar -d "$out\classes" @sources }
$classes = Get-ChildItem "$out\classes" -Recurse -Filter *.class | ForEach-Object FullName
Run 'd8' { & "$($tools.FullName)\d8.bat" --release --min-api 26 --lib $jar --output "$out\dex" @classes }
# classes.dex goes into the package beside the manifest
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open("$out\base.apk", 'Update')
[void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$out\dex\classes.dex", 'classes.dex')
$zip.Dispose()
Run 'zipalign' { & "$($tools.FullName)\zipalign.exe" -f -p 4 "$out\base.apk" "$out\aligned.apk" }
if ($Key) { Run 'apksigner' { & "$($tools.FullName)\apksigner.bat" sign --key $Key --cert $Cert --out "$out\phoenix-rescue.apk" "$out\aligned.apk" } }
else { Run 'apksigner' { & "$($tools.FullName)\apksigner.bat" sign --ks $Keystore --ks-key-alias $KeyAlias --ks-pass "pass:$StorePass" --key-pass "pass:$KeyPass" --out "$out\phoenix-rescue.apk" "$out\aligned.apk" } }
Remove-Item "$out\base.apk", "$out\aligned.apk", "$out\classes", "$out\dex" -Recurse -Force
"Built $out\phoenix-rescue.apk ($([math]::Round((Get-Item "$out\phoenix-rescue.apk").Length / 1KB)) KB)"
if ($Install) { Run 'adb install' { & "$Sdk\platform-tools\adb.exe" install -r "$out\phoenix-rescue.apk" } }
