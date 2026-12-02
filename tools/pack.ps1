# SPDX-License-Identifier: LGPL-3.0-or-later
# EMUI 배포 패키지 생성: artifacts/EMUI-<version>.zip
#   Mods/EMUI.Host.dll, UserLibs/EMUI.Bridge.{major}.dll, UserLibs/EMUI.Core.dll
#   + LICENSE(LGPL-3.0), COPYING(GPL-3.0), THIRD_PARTY_NOTICES.md, OFL 원문, 설치 안내(소스 링크 포함)
# 사용: powershell -File tools/pack.ps1 [-Configuration Release]
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

dotnet build "$root/src/EMUI.Host/EMUI.Host.csproj" -c $Configuration -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "build failed" }

[xml]$props = Get-Content "$root/Directory.Build.props"
$version = $props.Project.PropertyGroup | ForEach-Object { $_.EmuiVersion } | Where-Object { $_ } | Select-Object -First 1
$bridge = Get-ChildItem "$root/src/EMUI.Bridge/bin/$Configuration" -Filter "EMUI.Bridge.*.dll" | Select-Object -First 1

$stage = Join-Path $root "artifacts/stage"
Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$stage/Mods", "$stage/UserLibs", "$stage/licenses" | Out-Null
Copy-Item "$root/src/EMUI.Host/bin/$Configuration/EMUI.Host.dll" "$stage/Mods/"
Copy-Item $bridge.FullName "$stage/UserLibs/"
Copy-Item "$root/src/EMUI.Core/bin/$Configuration/EMUI.Core.dll" "$stage/UserLibs/"
Copy-Item "$root/LICENSE", "$root/COPYING", "$root/THIRD_PARTY_NOTICES.md" "$stage/licenses/"
Copy-Item "$root/external/O5Kit/src/O5Kit/Asset/Font/OFL-*.txt" "$stage/licenses/"
Copy-Item "$root/external/O5Kit/src/O5Kit/ThirdParty/GTweens/LICENSE" "$stage/licenses/GTweens-LICENSE.txt"

@"
EMUI $version

설치: 이 압축의 Mods/ 와 UserLibs/ 폴더를 A Dance of Fire and Ice 설치 폴더(MelonLoader 0.7.x)에 덮어씁니다.
런처: Ctrl+Shift+F10 (EMUI 설정에서 변경)

주의: 모드와 모드 로더는 게임 크래시나 안정성 문제를 일으킬 수 있습니다.
ADOFAI가 업데이트되면 모드 로더를 삭제하고, 호환 버전이 확인된 뒤 다시 설치하세요.
EMUI는 7th Beat Games와 무관하며, 7th Beat Games는 이로 인한 문제에 책임지지 않습니다.

라이선스: LGPL-3.0-or-later (licenses/LICENSE, licenses/COPYING). O5Kit 기반 (modlist-org contributors).
소스 코드: https://github.com/musicmark/EMUI
제3자 고지: licenses/THIRD_PARTY_NOTICES.md
"@ | Set-Content -Encoding utf8 "$stage/README.txt"

$zip = Join-Path $root "artifacts/EMUI-$version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
Write-Host "EMUI package: $zip"
