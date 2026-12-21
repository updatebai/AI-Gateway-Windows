param(
    [string]$Version = '1.10.0',
    [string]$GradleBin = '',
    [string]$WorkDir = '',
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

# AI Gateway (aigw-desktop) build + package script. ASCII only on purpose:
# Windows PowerShell 5.1 reads BOM-less .ps1 as ANSI and breaks on Chinese text.
#
# Outputs (in <repo>\dist):
#   AI-Gateway-Setup-<ver>.exe              single-file per-user installer (payload embedded)
#   AI-Gateway-<ver>-win-x64-portable.zip   portable folder (unzip, run "AI Gateway.exe")
#   SHA256SUMS.txt
#
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -GradleBin "D:\tools\gradle-8.11.1\bin\gradle.bat"
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SkipTests
#
# Notes:
# - Requires JDK 17+ (JAVA_HOME or java.exe on PATH), .NET Framework 4.x csc.exe, Node is NOT needed.
# - Gradle test workers fail to load classes when the project path contains non-ASCII characters,
#   so when <repo> has non-ASCII characters the script mirrors sources to %SystemDrive%\aigw-build\aigw-desktop
#   and builds there. Final artifacts are always written back to <repo>\dist.

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Dist = Join-Path $Root 'dist'
New-Item -ItemType Directory -Path $Dist -Force | Out-Null

function Write-Step([string]$msg) { Write-Host ('==> ' + $msg) }
function Fail([string]$msg) { throw $msg }

# ---------------------------------------------------------------- 1. JDK
function Resolve-JavaHome {
    if ($env:JAVA_HOME -and (Test-Path (Join-Path $env:JAVA_HOME 'bin\jlink.exe'))) { return $env:JAVA_HOME }
    $java = Get-Command java.exe -ErrorAction SilentlyContinue
    if ($java) {
        $h = Split-Path -Parent (Split-Path -Parent $java.Source)
        if (Test-Path (Join-Path $h 'bin\jlink.exe')) { return $h }
    }
    throw 'JDK 17+ with jlink/javac not found. Set JAVA_HOME.'
}
$JavaHome = Resolve-JavaHome
$env:JAVA_HOME = $JavaHome
Write-Step ("JDK: " + $JavaHome)

# Gradle test workers cannot load classes when GRADLE_USER_HOME contains non-ASCII characters
# (e.g. a Windows user profile with CJK characters). Force an ASCII Gradle home in that case.
$guh = $env:GRADLE_USER_HOME
if (-not $guh -or ($guh -match '[^\x00-\x7F]')) {
    if ($guh) { Write-Step 'GRADLE_USER_HOME is non-ASCII; switching to an ASCII Gradle home' }
    $guh = Join-Path (Split-Path -Qualifier $Root) 'aigw-build\gradle-home'
    $env:GRADLE_USER_HOME = $guh
    New-Item -ItemType Directory -Path $guh -Force | Out-Null
}
Write-Step ("GRADLE_USER_HOME: " + $env:GRADLE_USER_HOME)

# ---------------------------------------------------------------- 2. version check
$engineHost = Join-Path $Root 'server\src\main\kotlin\dev\aigw\server\EngineHost.kt'
if (Test-Path $engineHost) {
    $m = Select-String -Path $engineHost -Pattern 'const val APP_VERSION = "([^"]+)"' | Select-Object -First 1
    if ($m -and $m.Matches[0].Groups[1].Value -ne $Version) {
        Fail ("version mismatch: EngineHost APP_VERSION=" + $m.Matches[0].Groups[1].Value + " but -Version=" + $Version)
    }
}

# ---------------------------------------------------------------- 3. ASCII work dir
if (-not $WorkDir) {
    if ($Root -match '[^\x00-\x7F]') {
        $WorkDir = Join-Path (Split-Path -Qualifier $Root) 'aigw-build\aigw-desktop'
    } else {
        $WorkDir = $Root
    }
}
$rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
$workFull = [IO.Path]::GetFullPath($WorkDir).TrimEnd('\')
if ($workFull -ne $rootFull) {
    Write-Step ("mirror sources -> " + $workFull)
    New-Item -ItemType Directory -Path $workFull -Force | Out-Null
    # NOTE: exclude ONLY the repo-root dist (build output). Excluding the bare name 'dist' would also
    # skip web\dist (the prebuilt frontend) and silently ship a stale UI.
    $rc = Start-Process robocopy -ArgumentList @("`"$rootFull`"", "`"$workFull`"", '/E', '/XD', 'build', '.git', "`"$rootFull\dist`"", '/NFL', '/NDL', '/NJH', '/NJS', '/NP') -Wait -PassThru -NoNewWindow
    if ($rc.ExitCode -ge 8) { Fail ("robocopy failed: " + $rc.ExitCode) }
} else {
    $workFull = $rootFull
}
Write-Step ("work dir: " + $workFull)

# ---------------------------------------------------------------- 4. gradle
$tasks = @(':server:installDist')
if (-not $SkipTests) {
    $tasks = @(':core:test', ':server:test', ':server:installDist')
    # Upstream removed the Antigravity OAuth client id/secret from the repo (secret scanning),
    # so 7 of its unit tests only run when some credential strings are present. They are dummies
    # for the in-process fake upstream and never leave this build process.
    if (-not $env:AIGW_ANTIGRAVITY_CLIENT_ID) { $env:AIGW_ANTIGRAVITY_CLIENT_ID = 'test-client-id' }
    if (-not $env:AIGW_ANTIGRAVITY_CLIENT_SECRET) { $env:AIGW_ANTIGRAVITY_CLIENT_SECRET = 'test-client-secret' }
}
$g = $GradleBin
if (-not $g) {
    $wrapper = Join-Path $Root 'gradlew.bat'
    if (Test-Path $wrapper) { $g = $wrapper } else { $g = 'gradle' }
}
Write-Step ("gradle: " + ($tasks -join ' '))
Push-Location $workFull
try {
    & $g @tasks '--console=plain' '--no-daemon'
    if ($LASTEXITCODE -ne 0) { Fail ("gradle failed: " + $LASTEXITCODE) }
} finally {
    Pop-Location
}

# ---------------------------------------------------------------- 5. staging dir
$Stage = Join-Path $workFull 'build\release-web'
if (Test-Path $Stage) { Remove-Item $Stage -Recurse -Force }
$AppDir = Join-Path $Stage 'app'
$WebDir = Join-Path $Stage 'web'
$RuntimeDir = Join-Path $Stage 'runtime'
New-Item -ItemType Directory -Path $AppDir -Force | Out-Null
New-Item -ItemType Directory -Path $WebDir -Force | Out-Null

# ---------------------------------------------------------------- 6. jlink runtime
Write-Step 'jlink runtime'
$modules = 'java.base,java.compiler,java.desktop,java.sql,java.logging,jdk.crypto.ec,jdk.unsupported'
& (Join-Path $JavaHome 'bin\jlink.exe') --add-modules $modules --output $RuntimeDir --strip-debug --compress=2 --no-header-files --no-man-pages
if ($LASTEXITCODE -ne 0) { Fail 'jlink failed' }
if (-not (Test-Path (Join-Path $RuntimeDir 'bin\javaw.exe'))) { Fail 'runtime\bin\javaw.exe missing after jlink' }

# ---------------------------------------------------------------- 7. backend jars
Write-Step 'backend jars'
$libs = Join-Path $workFull 'server\build\install\aigw-server\lib'
if (-not (Test-Path (Join-Path $libs 'server.jar'))) { Fail ("server.jar not found under " + $libs) }
Copy-Item (Join-Path $libs '*.jar') $AppDir -Force
Move-Item (Join-Path $AppDir 'server.jar') (Join-Path $AppDir 'aigw-server.jar') -Force

# ---------------------------------------------------------------- 8. web ui
Write-Step 'web ui'
Copy-Item (Join-Path $workFull 'web\dist\*') $WebDir -Recurse -Force
if (-not (Test-Path (Join-Path $WebDir 'index.html'))) { Fail 'web\index.html missing' }

# ---------------------------------------------------------------- 9. WebView2 shell
Write-Step 'WebView2 shell (csc.exe)'
Push-Location (Join-Path $workFull 'shell')
try {
    & cmd.exe /c 'build-shell.bat release'
    if ($LASTEXITCODE -ne 0) { Fail 'shell build failed' }
} finally {
    Pop-Location
}
$shellOut = Join-Path $workFull 'shell\out\release'
if (-not (Test-Path (Join-Path $shellOut 'AiGatewayWeb.exe'))) { Fail 'AiGatewayWeb.exe not produced' }
Copy-Item (Join-Path $shellOut 'AiGatewayWeb.exe') (Join-Path $Stage 'AI Gateway.exe') -Force
foreach ($dll in @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')) {
    if (-not (Test-Path (Join-Path $shellOut $dll))) { Fail ("shell dll missing: " + $dll) }
    Copy-Item (Join-Path $shellOut $dll) (Join-Path $Stage $dll) -Force
}
Copy-Item $shellOut (Join-Path $Stage 'shell') -Recurse -Force

# ---------------------------------------------------------------- 10. notices
$notices = Join-Path $PSScriptRoot 'THIRD_PARTY_NOTICES.txt'
if (Test-Path $notices) { Copy-Item $notices (Join-Path $Stage 'THIRD_PARTY_NOTICES.txt') -Force }

# ---------------------------------------------------------------- 11. installer + uninstaller
if (-not $SkipInstaller) {
    Write-Step 'installer exe'
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
    if (-not (Test-Path $csc)) { Fail 'csc.exe (.NET Framework 4.x) not found' }
    $fw = Split-Path -Parent $csc
    $refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.IO.Compression.dll') |
        ForEach-Object { '/r:' + (Join-Path $fw $_) }
    $verCs = Join-Path $workFull 'build\SetupVersion.cs'
    New-Item -ItemType Directory -Path (Split-Path -Parent $verCs) -Force | Out-Null
    Set-Content -Path $verCs -Encoding ASCII -Value ('internal static class AppInfo { public const string Version = "' + $Version + '"; }')
    $setupCs = Join-Path $PSScriptRoot 'Setup.cs'
    $manifest = Join-Path $PSScriptRoot 'setup.manifest'
    $icon = Join-Path $Root 'shell\app.ico'
    $commonArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001', ('/win32icon:' + $icon), ('/win32manifest:' + $manifest))

    Write-Step '  uninstall.exe'
    & $csc @commonArgs ('/out:' + (Join-Path $Stage 'uninstall.exe')) @refs $setupCs $verCs
    if ($LASTEXITCODE -ne 0) { Fail 'csc (uninstall.exe) failed' }

    Write-Step '  payload.zip + setup exe'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $payload = Join-Path $workFull 'build\payload.zip'
    if (Test-Path $payload) { Remove-Item $payload -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($Stage, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $setupExe = Join-Path $Dist ("AI-Gateway-Setup-{0}.exe" -f $Version)
    if (Test-Path $setupExe) { Remove-Item $setupExe -Force }
    & $csc @commonArgs ('/out:' + $setupExe) @refs ('/resource:' + $payload + ',payload.zip') $setupCs $verCs
    if ($LASTEXITCODE -ne 0) { Fail 'csc (setup.exe) failed' }
}

# ---------------------------------------------------------------- 12. portable zip
Write-Step 'portable zip'
try { Add-Type -AssemblyName System.IO.Compression.FileSystem } catch { }
$portable = Join-Path $Dist ("AI-Gateway-{0}-win-x64-portable.zip" -f $Version)
if (Test-Path $portable) { Remove-Item $portable -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($Stage, $portable, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# ---------------------------------------------------------------- 13. hashes
Get-ChildItem $Dist -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name | ForEach-Object {
    $h = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
    '{0}  {1}' -f $h, $_.Name
} | Set-Content -Path (Join-Path $Dist 'SHA256SUMS.txt') -Encoding ASCII

Write-Host ''
Write-Host 'DONE. artifacts in dist:'
Get-ChildItem $Dist -File | Sort-Object Name | ForEach-Object { '{0,-52} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
