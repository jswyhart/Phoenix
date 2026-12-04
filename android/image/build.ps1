# Builds everything a system image (a GSI or other Android 16 image) needs to have Phoenix as its home screen, app
# switcher and navigation bar, signed with that image's platform key, laid out as the folders of the image:
#
#   out\system\priv-app\Phoenix\Phoenix.apk             Phoenix, with its home entry on from the first start
#   out\system\priv-app\Phoenix\lib\<arm64|x86_64>\     its native libraries (a system app's are not unpacked for it)
#   out\system\app\PhoenixRescue\PhoenixRescue.apk      the plain fallback home screen (android\rescue)
#   out\system\etc\permissions\privapp-permissions-phoenix.xml
#   out\product\overlay\PhoenixOverlay.apk              names Phoenix as the system's app switcher (overlay\)
#
# Copy "system" into the image's system folder and "product" into its product folder (system\product in a GSI).
# The image's own launcher (Launcher3, "Quickstep") should be left out of it, so that Phoenix is the only home app
# besides Rescue. Phoenix must be signed with the image's platform key: Android's interface only connects to an app
# switcher that is a system app, and the permissions it needs are given to the platform's own signature.
#
#   .\build.ps1 -Key platform.pk8 -Cert platform.x509.pem                  for an arm64 phone
#   .\build.ps1 -Key ... -Cert ... -Abi x86_64 -Install                    ... for the emulator, and put on it:
#
# -Install copies the folders onto the connected device and restarts it. That needs a device whose system can be
# written: an emulator started with -writable-system, or a userdebug phone ("adb root", "adb remount" must work).
param(
    [Parameter(Mandatory)][string]$Key,
    [Parameter(Mandatory)][string]$Cert,
    [ValidateSet('arm64-v8a', 'x86_64')][string]$Abi = 'arm64-v8a',
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { 'D:\android-sdk' }),
    [string]$Serial = '',
    [switch]$SkipBuild,     # use the Phoenix already built in Halcyon.App\bin\Release (it must have been built with -p:PhoenixHome=true)
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$Key = (Resolve-Path $Key).Path; $Cert = (Resolve-Path $Cert).Path
$tools = (Get-ChildItem "$Sdk\build-tools" -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.]', '') } | Select-Object -Last 1).FullName
$jar = "$((Get-ChildItem "$Sdk\platforms" -Directory | Sort-Object { [int]($_.Name -replace '\D', '') } | Select-Object -Last 1).FullName)\android.jar"
$out = "$here\out"; $tmp = "$out\tmp"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $tmp | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Run([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" }
}
function Sign([string]$from, [string]$to) {
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Run 'zipalign' { & "$tools\zipalign.exe" -f -p 4 $from "$tmp\aligned.apk" }
    Run 'apksigner' { & "$tools\apksigner.bat" sign --key $Key --cert $Cert --out $to "$tmp\aligned.apk" 2>$null }
    Remove-Item "$to.idsig", "$tmp\aligned.apk" -ErrorAction SilentlyContinue
}

# ---- Phoenix, built as a system's home screen
$app = "$here\..\Halcyon.App"
if (-not $SkipBuild) {
    # from nothing, every time: a build on top of an earlier one (above all one made without PhoenixHome) can come out
    # with parts that don't belong together, and such a Phoenix stops as it starts
    Remove-Item "$app\obj\Release", "$app\bin\Release" -Recurse -Force -ErrorAction SilentlyContinue
    Run 'building Phoenix' { & dotnet build "$app\Halcyon.App.csproj" -c Release -v q -nologo -p:PhoenixHome=true | Select-String -Pattern 'error|Error\(s\)' | Select-Object -First 10 | Out-Host }
}
$built = "$app\bin\Release\net10.0-android\com.halcyon.player.apk"
if (-not (Test-Path $built)) { throw "Phoenix hasn't been built: $built" }
# its native libraries go beside the package, where Android looks for a system app's (it doesn't unpack them), and
# out of the package itself, so the image doesn't carry them twice (nor the other kind of processor's at all)
$isa = @{ 'arm64-v8a' = 'arm64'; 'x86_64' = 'x86_64' }[$Abi]
$libs = "$out\system\priv-app\Phoenix\lib\$isa"
New-Item -ItemType Directory -Force $libs | Out-Null
Copy-Item $built "$tmp\phoenix.apk"
$zip = [System.IO.Compression.ZipFile]::OpenRead("$tmp\phoenix.apk")
$count = 0; $drop = @()
foreach ($entry in $zip.Entries) {
    if ($entry.FullName -like 'lib/*') {
        if ($entry.FullName -like "lib/$Abi/*") { [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, "$libs\$($entry.Name)", $true); $count++ }
        $drop += $entry.FullName
    }
    elseif ($entry.FullName -match '^META-INF/([^/]+\.(SF|RSA|DSA|EC)|MANIFEST\.MF)$') { $drop += $entry.FullName }
}
$zip.Dispose()
# taken out with Android's own tool, which leaves everything else in the package exactly as it was packed
for ($i = 0; $i -lt $drop.Count; $i += 40) {
    $some = $drop[$i..([Math]::Min($i + 39, $drop.Count - 1))]
    Run 'aapt remove' { & "$tools\aapt.exe" remove "$tmp\phoenix.apk" @some }
}
if ($count -eq 0) { throw "The Phoenix that was built has no libraries for $Abi." }
Sign "$tmp\phoenix.apk" "$out\system\priv-app\Phoenix\Phoenix.apk"

# ---- Phoenix Rescue, with the same key
Run 'building Phoenix Rescue' { & "$here\..\rescue\build.ps1" -Sdk $Sdk -Key $Key -Cert $Cert | Out-Host; $global:LASTEXITCODE = 0 }
New-Item -ItemType Directory -Force "$out\system\app\PhoenixRescue" | Out-Null
Copy-Item "$here\..\rescue\out\phoenix-rescue.apk" "$out\system\app\PhoenixRescue\PhoenixRescue.apk"

# ---- the overlay that names Phoenix as the app switcher
Run 'aapt2 compile' { & "$tools\aapt2.exe" compile --dir "$here\overlay\res" -o "$tmp\overlay-res.zip" }
Run 'aapt2 link' { & "$tools\aapt2.exe" link -o "$tmp\overlay.apk" --manifest "$here\overlay\AndroidManifest.xml" -I $jar --version-code 1 --version-name 1.0 --min-sdk-version 34 --target-sdk-version 36 "$tmp\overlay-res.zip" }
Sign "$tmp\overlay.apk" "$out\product\overlay\PhoenixOverlay.apk"

New-Item -ItemType Directory -Force "$out\system\etc\permissions" | Out-Null
Copy-Item "$here\privapp-permissions-phoenix.xml" "$out\system\etc\permissions\"
Remove-Item $tmp -Recurse -Force

"Laid out in ${out}:"
Get-ChildItem $out -Recurse -File | Where-Object { $_.DirectoryName -notlike '*\lib\*' } | ForEach-Object { "  {0}  ({1:N0} KB)" -f $_.FullName.Substring($out.Length + 1), ($_.Length / 1KB) }
"  system\priv-app\Phoenix\lib\$isa\  ($count libraries, {0:N0} MB)" -f ((Get-ChildItem $libs | Measure-Object Length -Sum).Sum / 1MB)

if ($Install) {
    $adb = "$Sdk\platform-tools\adb.exe"
    $dev = if ($Serial) { @('-s', $Serial) } else { @() }
    Run 'adb root' { & $adb @dev root | Out-Host }
    Start-Sleep 3
    Run 'adb remount' { & $adb @dev remount | Out-Host }
    # a Phoenix installed the ordinary way would sit on top of the system's: taken off first (its data stays if the key is the same)
    & $adb @dev shell "pm uninstall -k com.halcyon.player; pm uninstall -k com.halcyon.rescue; rm -rf /system/priv-app/Phoenix /system/app/PhoenixRescue" | Out-Null
    Run 'copying system' { & $adb @dev push "$out\system\." /system/ | Select-Object -Last 1 | Out-Host }
    Run 'copying product' { & $adb @dev push "$out\product\." /product/ | Select-Object -Last 1 | Out-Host }
    & $adb @dev shell "chmod -R a+rX /system/priv-app/Phoenix /system/app/PhoenixRescue /product/overlay/PhoenixOverlay.apk /system/etc/permissions/privapp-permissions-phoenix.xml" | Out-Null
    Run 'restarting' { & $adb @dev reboot }
    "Copied to the device, which is restarting."
}
