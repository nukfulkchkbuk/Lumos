# Run from PowerShell 7 with Python 3.12 x64, requirements-build.txt and .NET SDK 10.
param([string]$Python = "$PSScriptRoot\.venv\Scripts\python.exe", [switch]$NoRestore)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location -LiteralPath $PSScriptRoot
$Python = (Resolve-Path -LiteralPath $Python).Path
$job = Join-Path $PSScriptRoot ("build\" + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $job 'Lumos'
New-Item -ItemType Directory -Path "$stage\Licenses", "$job\spec" -Force | Out-Null
$env:PYINSTALLER_CONFIG_DIR = "$job\cache"
& $Python -m unittest -q
& $Python -m PyInstaller --noconfirm --log-level WARN --noupx --onedir --name Controller --distpath $stage --workpath "$job\work" --specpath "$job\spec" --collect-submodules tinytuya --collect-all tuya_sharing desktop.py
if (!(Test-Path "$stage\Controller\Controller.exe")) { throw 'Controller build failed.' }
if (!$NoRestore) { dotnet restore native/Lumos.csproj }
dotnet publish native/Lumos.csproj --no-restore -c Release -o "$job\app" -p:UseSharedCompilation=false
Copy-Item -LiteralPath "$job\app\Lumos.exe", 'LICENSE', 'README.md' -Destination $stage
& $Python notices.py "$stage\Licenses"
New-Item -ItemType Directory -Force -Path dist | Out-Null
$zip = Join-Path $PSScriptRoot 'dist\Lumos-win-x64.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($stage, "$job\Lumos-win-x64.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
Copy-Item -LiteralPath "$job\Lumos-win-x64.zip" -Destination $zip -Force
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  Lumos-win-x64.zip" | Set-Content -Encoding ascii "$zip.sha256"
Write-Host "Application folder $stage"
Write-Host "Download $zip"
