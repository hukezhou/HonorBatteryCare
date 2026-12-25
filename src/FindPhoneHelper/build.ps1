param(
    [string]$AndroidSdk = ""
)
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($AndroidSdk)) {
    if (-not [string]::IsNullOrWhiteSpace($env:ANDROID_SDK_ROOT)) { $AndroidSdk = $env:ANDROID_SDK_ROOT }
    elseif (-not [string]::IsNullOrWhiteSpace($env:ANDROID_HOME)) { $AndroidSdk = $env:ANDROID_HOME }
    elseif (Test-Path "D:\Android\Sdk") { $AndroidSdk = "D:\Android\Sdk" }
    else { throw "Android SDK not found. Set ANDROID_SDK_ROOT or pass -AndroidSdk." }
}

$here = $PSScriptRoot
$bin = Join-Path $here "bin"
$buildTools = Join-Path $AndroidSdk "build-tools\34.0.0"
$androidJar = Join-Path $AndroidSdk "platforms\android-34\android.jar"
$aapt2 = Join-Path $buildTools "aapt2.exe"
$d8 = Join-Path $buildTools "d8.bat"
$zipalign = Join-Path $buildTools "zipalign.exe"
$apksigner = Join-Path $buildTools "apksigner.bat"
foreach ($tool in @($aapt2, $d8, $zipalign, $apksigner, $androidJar)) {
    if (-not (Test-Path $tool)) { throw "Missing Android build tool: $tool" }
}
$javac = Get-Command javac.exe -ErrorAction SilentlyContinue
$keytool = Get-Command keytool.exe -ErrorAction SilentlyContinue
if (-not $javac) { throw "javac.exe not found in PATH." }
$keytoolPath = if ($keytool) { $keytool.Source } else { "keytool.exe" }

# Android build tools can fail on non-ASCII project paths; stage in an ASCII temp path.
$stage = Join-Path ([IO.Path]::GetTempPath()) "BatteryCareFindPhoneBuild"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item (Join-Path $here "AndroidManifest.xml") (Join-Path $stage "AndroidManifest.xml") -Force
Copy-Item (Join-Path $here "res") (Join-Path $stage "res") -Recurse -Force
Copy-Item (Join-Path $here "src") (Join-Path $stage "src") -Recurse -Force

$obj = Join-Path $stage "obj"
$gen = Join-Path $obj "gen"
$classes = Join-Path $obj "classes"
$dexDir = Join-Path $obj "dex"
foreach ($dir in @($gen, $classes, $dexDir)) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
}

try {
    $resZip = Join-Path $obj "res.zip"
    $resourceApk = Join-Path $obj "resources.apk"
    Write-Host "Compiling Android resources..."
    & $aapt2 compile --dir (Join-Path $stage "res") -o $resZip
    if ($LASTEXITCODE -ne 0) { throw "aapt2 compile failed" }

    Write-Host "Linking Android resources..."
    & $aapt2 link -o $resourceApk -I $androidJar --manifest (Join-Path $stage "AndroidManifest.xml") --java $gen --auto-add-overlay -0 wav $resZip
    if ($LASTEXITCODE -ne 0) { throw "aapt2 link failed" }

    Write-Host "Compiling Java..."
    $javaSources = @((Join-Path $gen "com\batterycare\findphone\R.java"))
    $javaSources += Get-ChildItem (Join-Path $stage "src") -Recurse -Filter "*.java" |
        ForEach-Object { $_.FullName }
    & $javac.Source -encoding UTF-8 -source 8 -target 8 -classpath $androidJar -d $classes @javaSources
    if ($LASTEXITCODE -ne 0) { throw "javac failed" }

    Write-Host "Converting to DEX..."
    $classFiles = Get-ChildItem $classes -Recurse -Filter "*.class" | ForEach-Object { $_.FullName }
    if ($classFiles.Count -eq 0) { throw "No class files produced by javac" }
    & $d8 --release --min-api 24 --lib $androidJar --output $dexDir @classFiles
    if ($LASTEXITCODE -ne 0) { throw "d8 failed" }
    $dexFile = Join-Path $dexDir "classes.dex"
    if (-not (Test-Path $dexFile)) { throw "classes.dex not generated" }

    Write-Host "Packaging APK..."
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($resourceApk, [System.IO.Compression.ZipArchiveMode]::Update)
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip, $dexFile, "classes.dex", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    $zip.Dispose()

    $aligned = Join-Path $obj "aligned.apk"
    & $zipalign -f 4 $resourceApk $aligned
    if ($LASTEXITCODE -ne 0) { throw "zipalign failed" }

    $keystore = Join-Path $env:USERPROFILE ".android\debug.keystore"
    if (-not (Test-Path $keystore)) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $keystore) -Force | Out-Null
        & $keytoolPath -genkeypair -v -keystore $keystore -storepass android -alias androiddebugkey -keypass android -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=Android Debug,O=Android,C=US"
        if ($LASTEXITCODE -ne 0) { throw "keytool failed" }
    }

    $stageApk = Join-Path $obj "FindPhoneHelper.apk"
    Write-Host "Signing APK..."
    & $apksigner sign --ks $keystore --ks-pass pass:android --ks-key-alias androiddebugkey --key-pass pass:android --out $stageApk $aligned
    if ($LASTEXITCODE -ne 0) { throw "apksigner sign failed" }
    $verifyOut = & $apksigner verify --verbose $stageApk 2>&1
    if ($LASTEXITCODE -ne 0) { throw "apksigner verify failed" }
    $verifyOut | Select-Object -First 6 | ForEach-Object { Write-Host $_ }

    if (-not (Test-Path $bin)) { New-Item -ItemType Directory -Path $bin -Force | Out-Null }
    $outApk = Join-Path $bin "FindPhoneHelper.apk"
    Copy-Item $stageApk $outApk -Force
    $size = (Get-Item $outApk).Length
    Write-Host "Built: $outApk ($size bytes)"
}
finally {
    if (Test-Path $stage) {
        try { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
}
