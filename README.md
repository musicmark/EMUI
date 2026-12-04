# EMUI (Embedded-style Modular UI)

**EMUI**는 A Dance of Fire and Ice (ADOFAI) **MelonLoader (Mono)** 모드를 위한 경량 모듈형 UI 라이브러리 및 비주얼 UI 제작기(`EMUI Studio`) 프로젝트입니다. 런타임 UI 툴킷은 [`O5Kit`](https://github.com/modlist-org/O5Kit)을 기반으로 하며, 라이브러리 생태계(배포·업데이트·등록 API) 설계는 [`EditorTabLib`](https://github.com/tjwogud/EditorTabLib)을 참고합니다.

## 핵심 목표

1. **다중 모드 설정 창 통합 및 충돌 제거**: EMUI를 사용하는 모든 모드의 설정 진입점을 중앙 런처 바(트레이)에 모으고, 각 모드 설정을 공유 `WindowManager` 위의 독립 플로팅 창으로 열어 **성능·입력·z-order 충돌 없이** 동시에 사용할 수 있게 합니다.
2. **성능 & 메모리 절약 (LVGL 모델)**: 모든 위젯과 서브시스템은 기본 비활성화(`false`) 상태이며, `emui.conf` 프리셋/개별 제어, 정적 코드젠(Source Generator), 창별 중첩 Canvas 격리, 이벤트 드리븐 더티 틱, 지연 마운트/언마운트를 통해 용량과 메모리를 절약합니다.
3. **제작 편의성 (`EMUI Studio` & ID 직접 매칭)**: **Svelte + Tauri + NSIS** 기반의 비주얼 UI 제작기(포맷 처리는 C# `EMUI.Format` 단일 구현을 사이드카로 사용)로 TOML 서브셋 기반 자체 포맷(`.emui`)을 구성하고, C# 코드에서 `[EmuiBind("id")]` / `[EmuiAction("id")]`로 컴파일 타임 검증된 ID 직접 매칭을 제공합니다. Studio는 별도 저장소 [`musicmark/EMUI-Studio`](https://github.com/musicmark/EMUI-Studio)에서 개발합니다.

---

## 기획 및 명세 문서 목록

### 아키텍처 & 로드맵 (`docs/`)
- **[아키텍처 설계서 (`docs/ARCHITECTURE.md`)](docs/ARCHITECTURE.md)** — 확정된 전체 설계 결정, Hybrid 1+2 구조, 중앙 런처 바 & 멀티 윈도우 UX, `EMUI Studio` 설계, 참고 프로젝트 정책, 모노레포 구조
- **[단계별 구현 로드맵 (`docs/ROADMAP.md`)](docs/ROADMAP.md)** — Phase 0~4 마일스톤, 작업 분해, 측정 가능한 완료 기준(Exit Criteria)
- **[런타임 기술 불변식 & 규정 체크리스트 (`docs/RUNTIME_AND_COMPLIANCE.md`)](docs/RUNTIME_AND_COMPLIANCE.md)** — Mono(`netstandard2.1`) 기술 규칙, 단일 Host 버전 정책, 7BG 모딩 규정 검증 체크리스트, 라이선스 & 출처 관리

### 자체 포맷 & 설정 명세 (`spec/`)
- **[`.emui` / `.emuib` 포맷 명세 (`spec/EMUI_FORMAT.md`)](spec/EMUI_FORMAT.md)** — TOML 1.0 서브셋 문법, 형제 순서 규칙, 위젯/레이아웃 스키마, 조건식 타입 규칙, `@key` 다국어, `@color.*` 시맨틱 테마 토큰, 린터 진단 코드, `.emuib` 바이너리 레이아웃 & 바이트코드
- **[`emui.conf` & 피처/최적화 명세 (`spec/EMUI_CONFIG.md`)](spec/EMUI_CONFIG.md)** — 기본 전체 비활성화 규칙, 프리셋 테이블, 개별 플래그, 최적화 옵션(빌드 타임 / 창별 힌트 / Host 전역), `EMUI.Build` MSBuild 해석 파이프라인 & csproj 프로퍼티
- **샘플 파일**: [`spec/examples/settings.emui`](spec/examples/settings.emui) · [`spec/examples/emui.conf`](spec/examples/emui.conf)

---

## 라이선스 및 안내

- **라이선스**: **[LGPL-3.0-or-later](LICENSE)** (`SPDX-License-Identifier: LGPL-3.0-or-later`). EMUI 런타임은 같은 라이선스의 `O5Kit`을 기반으로 하며, `O5Kit` 원작자는 공동 개발자로 표기합니다 (상세: [`docs/RUNTIME_AND_COMPLIANCE.md` §6](docs/RUNTIME_AND_COMPLIANCE.md)).
  - LGPL-3.0은 GPL-3.0에 추가 허가를 더한 형태이므로 [`LICENSE`](LICENSE)(LGPL-3.0)와 [`COPYING`](COPYING)(GPL-3.0)을 함께 배포합니다. EMUI DLL을 배포하는 모드는 두 파일과 EMUI 소스 링크를 함께 제공해야 합니다. EMUI를 참조만 하는 모드는 자체 라이선스를 자유롭게 정할 수 있습니다.
  - MIT 전환은 보류 중입니다. 추후 `O5Kit` 저작권자 전원의 서면 허락을 받으면 재검토합니다.
  - O5Kit 안의 `UniverseLib` 파생 입력 코드(LGPL-2.1-or-later)도 같은 조건으로 포함됩니다 ([`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)).
  - 번들 폰트(OFL-1.1)·에셋의 고지는 [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)에 기록하며, 릴리스 패키지에 함께 포함합니다.
- **참고 저장소**: [`repo/`](repo)는 로컬 참고용이며 EMUI 저장소·릴리스에 **포함하지 않습니다** (`.gitignore`로 제외).
- **AI 도구 사용 고지**: 본 프로젝트의 문서와 코드 일부는 AI 도구의 도움을 받아 작성되며, 공개 전 사람이 검토합니다 (7BG UGC 규정의 AI 생성물 고지 항목).
- **모딩 안정성 안내**: 서드파티 모드 및 모드 로더는 게임 크래시를 일으키거나 안정성에 영향을 줄 수 있습니다. **ADOFAI가 업데이트되면 모드 로더를 삭제**하고, 호환 버전이 확인된 뒤 다시 설치하세요. EMUI와 이를 사용하는 모드는 7th Beat Games와 무관하며, 7th Beat Games는 이로 인한 문제에 책임지지 않습니다.

---

## 빌드

```powershell
git clone --recurse-submodules https://github.com/musicmark/EMUI
cd EMUI
copy Directory.Build.props.user.example Directory.Build.props.user   # GamePath를 ADOFAI 설치 경로로 수정
dotnet build EMUI.sln -c Release
dotnet test EMUI.sln -c Release   # 포맷·설정·Generator 테스트
```

- 필요: .NET SDK 9 이상, ADOFAI(Mono) + MelonLoader 0.7.x 설치본(참조 어셈블리용).
- 배포: `EMUI.Bridge.1.dll`·`EMUI.Core.dll` → `UserLibs/`, `EMUI.Host.dll`(+ 샘플 모드) → `Mods/`. `Directory.Build.props.user`에서 `EmuiDeploy=true`면 빌드 후 자동 복사합니다.
- 배포 zip: `powershell -File tools/pack.ps1` → `artifacts/EMUI-<버전>.zip` (DLL + 라이선스 + 설치 안내).
- 모드에서 생성 창 등록: `new MySettings().RegisterWindow();` (예: [`samples/EMUI.Sample.SpeedMod`](samples/EMUI.Sample.SpeedMod)).
- `.emui` + C# 바인딩 사용 예: [`samples/EMUI.Sample.Settings`](samples/EMUI.Sample.Settings) (`EmuiEnable=true` 프로젝트는 `EMUI.Build` 태스크와 `EMUI.Generator`가 자동 적용, 게임 설치 불필요).
- 런처 열기: `Ctrl+G` (EMUI 설정에서 변경). 테스트용 실행 인자: `--emui-perf`(성능 로그), `--emui-open-all`(모든 창 자동 열기), `--emui-phase3-test`(Phase 3 시스템 자동 확인). 개발자 모드(EMUI 설정)에서는 프로파일러 창과 `UserData/EMUI/HotReload/<ModId>.emui` 핫리로드가 켜집니다.
- 모드 단축키(계약 1.1): `EmuiHotkeys.Register(modId, "id", "표시 이름", "Ctrl+Shift+S", () => ...)`. 충돌 감지·재지정(EMUI 설정)·입력칸 타이핑 중 차단은 Host가 처리합니다.
- 소스 내장형(source-embedded): `emui.conf`에 `mode = "source-embedded"`를 두고, 모드 초기화 때 `<RootNamespace>.Emui.EmuiEmbedded.Start(settings, "Ctrl+Shift+M")`를 부릅니다. 켠 위젯만 모드 DLL에 들어가고, EMUI가 설치돼 있으면 런처에 합류, 없으면 단독 창으로 동작합니다. 이 모드는 `EMUI.Bridge`를 참조하지 않습니다 (예: [`samples/EMUI.Sample.Embedded`](samples/EMUI.Sample.Embedded)).
- 확장 기능 (`rich` 프리셋): `virtual_list`(셀 풀링, 항목은 `IEmuiListSource<T>` + `IEmuiListItem`), `profiles`(창 위쪽 프로필 바, 클립보드 내보내기/가져오기), `undo_redo`(`Ctrl+Z` / `Ctrl+Y`), `tween`(EMUI 설정 "애니메이션"). `[optimize] binary_layout = true`면 `.emui` 대신 컴파일된 `.emuib`를 넣습니다 (예: [`samples/EMUI.Sample.Showcase`](samples/EMUI.Sample.Showcase)). 인게임 자동 확인: `--emui-ext-test`.
- 게임 API 호환 검사: `dotnet test`가 EMUI 런타임 DLL이 쓰는 표준 라이브러리 API가 게임 `Managed/`에 있는지 확인합니다(게임 경로가 설정된 경우).

### NuGet 패키지로 모드 만들기 (저장소 밖)

```powershell
dotnet pack packaging/EMUI -c Release -o artifacts   # artifacts/EMUI.<버전>.nupkg
```

모드 프로젝트에 로컬 피드(`artifacts`)를 추가하고 `<PackageReference Include="EMUI" Version="0.4.0" />` 하나만 넣으면 됩니다. 빌드 태스크·소스 생성기·도구가 함께 들어 있어 별도 설정이 필요 없습니다.
- hub-linked(기본): `EMUI.Bridge.1.dll`을 컴파일 전용으로 자동 참조합니다 (게임에는 EMUI Host가 설치). `MelonLoader` 참조는 모드가 가집니다.
- source-embedded(`emui.conf`의 `mode = "source-embedded"`): Bridge를 참조하지 않고 EMUI·O5Kit 소스를 모드 DLL에 함께 컴파일합니다. Unity 참조(UnityEngine 모듈, UI, TextMeshPro)는 모드가 가집니다 ([`samples/embedded.unity-refs.props`](samples/embedded.unity-refs.props) 목록 참고).
- 패키지에는 O5Kit 소스(LGPL-3.0)와 라이선스 파일이 포함됩니다.
