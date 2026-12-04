# EMUI Implementation Roadmap

EMUI는 가장 위험한 런타임 가정(여러 모드가 한 런처를 공유하는 구조)을 **Phase 0에서 먼저 실제 ADOFAI로 검증**한 뒤, 포맷/컴파일러 계층, 런타임 완성, 위젯/생태계 모듈, `EMUI Studio` 순으로 구축합니다.

- **코어(필수)**: Phase 0 ~ Phase 2, Phase 3의 기본·입력 위젯과 `ConditionalUI`/`AutoPersist`/`HotkeyManager`/`I18n`.
- **확장(Stretch)**: `.emuib` 바이너리, `VirtualList`, `MathEval`, `Profiles`, `UndoRedo`, `Tween`, `EMUI Studio`. 코어 완료 후 실제 수요를 보고 착수합니다.
- 완료 기준의 수치 목표는 **초기 목표**이며, Phase 0에서 측정한 기준선으로 확정합니다.

---

## Phase 0 — 워킹 스켈레톤 & 사전 준비

> **목표**: 포맷·Generator 없이 손으로 짠 최소 Host와 더미 모드로 "여러 모드 → 하나의 런처" 구조가 실제 ADOFAI에서 동작함을 확인하고, 라이선스·규정 전제를 확정합니다.

### 주요 작업
- [x] **라이선스 확정**: LGPL-3.0-or-later (O5Kit과 동일), O5Kit 원작자 공동 개발자 표기. MIT 전환은 보류 (`RUNTIME_AND_COMPLIANCE.md` §6)
- [x] 저장소 스캐폴딩: `.gitignore`(`repo/` 제외), `LICENSE`(LGPL-3.0), `COPYING`(GPL-3.0), `THIRD_PARTY_NOTICES.md`
- [x] O5Kit 기반 최소 `EMUI.Bridge` + `EMUI.Host`(런처 바 + 루트 Canvas + 창 1종) 수작업 구현
- [x] 더미 모드 2개(토글·버튼 창 1개씩)가 단일 런처 바에 등록·해제
- [x] Host 초기화 시 `Player.log`에 modded 표기 1줄 출력 (`RUNTIME_AND_COMPLIANCE.md` §5)
- [x] 성능 기준선 측정: 창 0/3개 유휴 시 프레임당 EMUI CPU 시간 (창 10개·할당량은 Phase 2로 이월, [`PHASE0_RESULTS.md`](PHASE0_RESULTS.md))

### 완료 기준 (Exit Criteria)
- 실제 ADOFAI(MelonLoader, Mono)에서 더미 모드 2개가 **하나의 런처 바**에 함께 표시되고 각 창이 열리고 닫힘.
- `Player.log`에서 modded 표기 확인.
- 런처와 모드 창이 메뉴와 레벨 플레이 중 모두 열리고 동작함(수동 테스트 기록).
- 성능 기준선이 문서에 기록됨.

---

## Phase 1 — 포맷 & 컴파일러 기반 (`EMUI.Format` + `EMUI.Build` + `EMUI.Generator`)

> **목표**: Unity 의존성 없이 `.emui` / `emui.conf` 파싱, 린트, 피처 해석, 정적 코드 생성을 단위 테스트로 완성합니다.

### 주요 작업
- [x] 모노레포 솔루션(`EMUI.sln`), `Directory.Build.props` (Phase 0에서 생성)
- [x] `EMUI.Format`:
  - [x] TOML 1.0 서브셋 파서 (소스 순서 보존, 서브셋 위반 `EMUI000`) — `.emui` / `emui.conf` 공용
  - [x] `.emui` DOM / AST 모델 (Window, Layout, Widget, 형제 순서 `(order, 소스 위치)`, i18n 평면 키, Semantic Theme Token `@color.*`)
  - [x] 조건식 파서 & 타입 검사기 (위젯별 식 타입, 순환 감지, 스택 깊이 검사)
  - [x] `.emui` 호환성 린터 (`EMUI000`~`EMUI018`)
  - [x] `emui.conf` 프리셋 전개기 (`none`/`minimal`/`standard`/`rich`/`full` + 3-상태 개별 override + csproj 프로퍼티 + `auto_detect_from_emui`)
  - [x] *(확장, Phase 3에서 완료)* `.emuib` 인코더 & 디코더 (FORMAT §6 v1: 헤더·문자열·i18n·바이트코드 + 일반 속성 목록, 라운드트립 테스트)
- [x] `EMUI.Build` (MSBuild 태스크 + `build/EMUI.targets`):
  - [x] `CoreCompile` 이전에 `EMUI.Format`으로 최종 피처 집합 확정 → `obj/emui.resolved.json` 기록
  - [x] `source-embedded` 모드에서만 `DefineConstants`에 `EMUI_USE_*` / `EMUI_OPT_*` 추가
  - [x] `*.emui`·`emui.resolved.json`을 `AdditionalFiles`로 자동 등록
- [x] `EMUI.Generator` (Roslyn Incremental Source Generator, 게이팅 결정 없음):
  - [x] `[EmuiWindow]`, `[EmuiBind]`, `[EmuiAction]`, `[EmuiValidate]`, `[EmuiOnChanged]` 분석 (허용 시그니처: `ARCHITECTURE.md` §4.1)
  - [x] `emui.resolved.json` 기반 피처 사용 검증(`EMUI003`, `EMUI013`, `EMUI019`) 및 디스크립터(사용 선언 + 창별 최적화 힌트) 생성
  - [x] `Ids` 상수(PascalCase, `EMUI021`), 정적 바인딩 코드, `.emui` 기준 `ResetAllToDefaults()`(`EMUI020`), `OnDynamicBind` 선언·호출, 조건 평가 함수 생성
- [x] `tests/EMUI.Format.Tests` & `tests/EMUI.Generator.Tests` + `spec/test-vectors/` (입력 `.emui` → 기대 진단 / 기대 생성 코드. `.emuib` 골든 파일은 확장 착수 시) — 결과: [`PHASE1_RESULTS.md`](PHASE1_RESULTS.md)

### 완료 기준 (Exit Criteria)
- 진단 코드 `EMUI000`~`EMUI021` 각각에 대해 발생 케이스·미발생 케이스 테스트가 최소 1개씩 있고 모두 통과.
- `spec/examples/settings.emui`가 진단 0건(Info 제외)으로 해석되고, 형제 순서가 파일 순서와 일치함을 테스트로 확인.
- 골든 파일 대비 생성 코드 스냅샷 테스트 통과. *(확장 착수 시)* `.emuib` 인코드→디코드 라운드트립이 원본 AST와 일치.

---

## Phase 2 — 코어 런타임 & 중앙 허브 (`EMUI.Bridge` + `EMUI.Core` + `EMUI.Host`)

> **목표**: Phase 0 스켈레톤을 O5Kit 기반의 완성된 Mono(`netstandard2.1`) 런타임으로 확장하고, 여러 모드의 창을 충돌 없이 띄우고 관리하는 런처/윈도우 코어를 구축합니다.

### 주요 작업
- [x] `EMUI.Bridge`:
  - [x] major 단위 어셈블리 네이밍(`EMUI.Bridge.{major}`, `AssemblyName` = 파일명) 및 추가 전용 ABI 규칙
  - [x] 최소 ABI 계약(`IEmuiHost`, `IEmuiWindowProvider`, `EmuiModDescriptor` + `RequiredContract` 버전 협상, `RegisterWindow`/`UnregisterWindow` 대칭 API)
  - [x] 공개 API 변경 검사(`api/EMUI.Bridge.1.txt` 기준선 + 테스트로 삭제·시그니처 변경 차단)
  - [x] Mono 참조 구성(게임 `Managed/` 직접 참조, `netstandard2.1`)
  - [x] 게임 `Managed/`에 실제 존재하는 BCL API만 사용하는지 자동 검증 (Phase 3에서 완료)
- [x] `EMUI.Core` (O5Kit 기반) — Host 런타임에서 구현:
  - [x] 루트 Canvas
  - [x] *(Phase 3에서 완료)* **창별 중첩 `Canvas` 격리**(`sub_canvas_per_window`): Phase 2에서는 정렬 재정의 없이 넣어 클릭 판정 순서가 깨져 껐고, Phase 3에서 정렬 순서 직접 관리 방식으로 재도입
  - [x] *(O5Kit `O5ColorSpace` 사용, 인게임 색 육안 확인 필요)* Linear / Gamma 색공간 보정 엔진 (`CanvasRenderer.SetColor` + 사용 가능 시 `vertexColorAlwaysGammaSpace`)
  - [x] `EMUIWindowManager` (스마트 캐스케이드 배치, 경계 클램핑, `BringToFront`, `ESC` 포커스 스택, 일괄 정렬 Cascade/Tile/Close All)
  - [x] `DirtyScheduler`: 열린 창이 없으면 틱 0회. *(Phase 3에서 완료)* 창이 열려 있어도 입력이 없으면 컨트롤 틱 0회, 할당 측정 (`PHASE3_RESULTS.md`)
  - [x] `LazyMountController` (지연 마운트 & 닫힘 시 언마운트. 풀 반환·닫힘 시 유지 힌트는 Phase 3)
  - [x] `SharedResourceCache` (단일 O5Context가 폰트·셰이프·아이콘 공유) (단일 폰트·프로시저럴 9-slice 셰이프·아이콘 아틀라스 공유)
  - [x] `FaultIsolationGuard` (창별 `try/catch` 샌드박스 & 폴백 에러 패널)
  - [x] 시맨틱 테마 엔진(`@color.*` 토큰 해석, Dark/Light/Overlayer. High-Contrast는 Phase 3)
- [x] `EMUI.Host`:
  - [x] MelonLoader 진입점, 중앙 런처 바(트레이, 검색, Pin, 열림 상태 뱃지)
  - [x] `Player.log` modded 표기
  - [x] 전역 EMUI 설정 창(스케일, 테마, 언어, 단축키, Host 전역 최적화 옵션, **개발자 모드 토글**)
  - [x] **개발자 모드 전용** 내장 경량 UI 프로파일러 (창별 GameObject·컨트롤 수 · 프레임당 EMUI 시간 · 틱 생략 비율 · 활성 모듈) 및 인게임 핫리로드 파일 감시 (리빌드 ms·GC 할당량·IPC는 Phase 3/Studio)
  - [x] 배포 패키지 `tools/pack.ps1` (`Mods/EMUI.Host.dll`, `UserLibs/EMUI.Bridge.{major}.dll`, `UserLibs/EMUI.Core.dll`, 라이선스·소스 링크). MelonLoader에는 Repository.json 자동 업데이트가 없어 제외
- [x] `tests/EMUI.Core.Tests` (배치·설정·텍스트·핫리로드 호환 + Bridge API 기준선) — 결과: [`PHASE2_RESULTS.md`](PHASE2_RESULTS.md)

### 완료 기준 (Exit Criteria)
- `Release` (Mono) 빌드 성공 및 실제 ADOFAI(MelonLoader)에서 로드 확인.
- 더미 모드 3개를 동시에 열어 드래그/포커스/닫기/예외 격리 테스트 통과.
- 창 3개를 연 채 60초 유휴: 프로파일러 기준 **EMUI 더티 틱 0회, EMUI 어셈블리 GC 할당 0 B**.
- 창 10개를 연 채 유휴: 프레임당 EMUI CPU 시간 **0.1 ms 미만** (초기 목표, Phase 0 기준선으로 확정).

---

## Phase 3 — 모듈형 위젯 & 생태계 시스템 (`EMUI.Controls` + `EMUI.Systems`)

> **목표**: 위젯과 생태계 모듈을 기본 비활성화 원칙으로 구현하고(Host에는 전체 포함 + 지연 활성화, Source-Embedded는 `#if EMUI_USE_*`), Hub-Linked & Source-Embedded 샘플 모드 2종으로 검증합니다.

### 주요 작업
> 결과: `docs/PHASE3_RESULTS.md`
- [x] 위젯 (`EMUI.Controls` 별도 어셈블리 대신 O5Kit 기반 EMUI.Core + `.emui` 런타임 구성으로 제공):
  - [x] 기본 위젯: `Label`, `Button`, `Toggle`, `Separator`, `Card` (`collapsible`/`default_open` 포함)
  - [x] 입력 위젯: `Slider`, `InputField`, `Dropdown`, `MultiDropdown`, `Segmented`, `ColorPicker`
  - [x] *(확장)* `VirtualList` (셀 풀링 기반 가상 스크롤, `template` 레이아웃, 항목 값은 Bridge 1.2 `IEmuiListItem`)
  - [x] 레이아웃 컨테이너: `Row`, `Column`, `Grid`, `ScrollView`
- [x] 창별 중첩 `Canvas` 재도입 (`sortingOrder` 직접 관리, 툴팁·색 선택 팝업은 팝업 레이어. Phase 2에서 이월)
- [x] 시스템 (`EMUI.Systems` 별도 어셈블리 대신 Host `Systems/`·`Logic/`):
  - [x] `ConditionalUI` (`enable_if` / `visible_if` 정적 평가기, 유효성 검증 롤백)
  - [x] `I18n` (`@key` 조회 + ADOFAI 언어 자동 동기화, 읽기 전용 조회)
  - [x] `AutoPersist` (디바운스 JSON 저장/로드)
  - [x] `HotkeyManager` (중앙 단축키 테이블 = Bridge 1.1 `EmuiHotkeys`, 충돌 감지/재바인딩, 입력 포커스 시 키 차단 — 최소 Harmony 패치)
  - [x] *(확장)* `MathEval` (O5Kit `Eval` 기반, 숫자 입력칸 수식 & 상수 `PI`)
  - [x] *(확장)* `Profiles` (Import/Export), `UndoRedo` (`Ctrl+Z`/`Ctrl+Y`), `Tween` 옵션 (source-embedded에서 끄면 트윈 엔진 제외, Host는 전역 "애니메이션" 설정)
- [x] Source-Embedded 모드 (`src/EMUI.Source`: 위젯별 선택 컴파일, Host 합류 또는 단독 실행, `bundled_fonts` 선택)
- [x] 샘플: Hub-Linked = `EMUI.Sample.SpeedMod`, Source-Embedded = `EMUI.Sample.Embedded` (+ 크기 비교용 `EmbeddedFull`), 빌드 크기 측정
- [x] 게임 `Managed/`에 실제 존재하는 BCL API만 쓰는지 자동 검사 (Phase 2에서 이월, `GameApiCompatTests`)
- [x] 고대비 테마, 모두 최소화, `unmount_on_close = false` (Phase 2에서 이월)
- [x] NuGet 패키지 `EMUI` (`packaging/EMUI`): 저장소 밖 모드가 `PackageReference` 하나로 hub-linked / source-embedded 사용 (빌드 태스크·생성기·도구·소스 포함)

### 완료 기준 (Exit Criteria)
- ~~Source-Embedded 모드: `Minimal` 프리셋 DLL이 `Full` 프리셋 DLL 크기의 50% 이하~~ — **폐지** (2026-12-05). 크기는 측정값만 기록하고, 크기 최적화(`tween` 엔진 제외, `.emuib`)는 적용.
- Hub-Linked 모드: 사용 선언이 `minimal`인 모드만 등록됐을 때 Host가 미선언 모듈을 활성화하지 않음을 확인하고, `full` 선언 모드 등록 시와의 런타임 메모리 차이를 기록.
- Hub-Linked 모드와 Source-Embedded 모드가 동일 프로세스 중앙 런처 바에 공존하며 정상 동작.
- 서로 다른 Bridge minor(예: 1.0, 1.1)로 빌드된 모드들이 **단일 Host·단일 런처 바**에 함께 등록되고, 요구 버전이 더 높은 모드는 "EMUI 업데이트 필요"로 표시됨.

---

## Phase 4 — *(확장)* `EMUI Studio` (`Svelte + Tauri + NSIS` + `emui-cli`)

> **목표**: 모드 개발자가 드래그&드롭으로 `.emui`와 `emui.conf`를 시각적으로 구성하고 ADOFAI에서 실시간 프리뷰할 수 있는 데스크톱 도구를 완성합니다. 포맷 로직은 C# `EMUI.Format` 단일 구현을 재사용합니다.
>
> **저장소**: [`musicmark/EMUI-Studio`](https://github.com/musicmark/EMUI-Studio)로 분리 (2026-12-05). 아래 경로(`studio/src` → `src`, `studio/src-tauri` → `src-tauri`, `tools/emui-cli` → `cli/emui-cli`)는 그 저장소 기준이며, 진행 상황도 그쪽에서 관리합니다.

### 주요 작업
- [ ] `emui-cli` (C#, NativeAOT): `lint`, `compile`, `resolve-config`, `format`, `snippet` 명령 (JSON 입출력)
- [ ] `studio/src` (Svelte):
  - [ ] 위젯 팔레트(`emui.conf` 활성 상태 연동)
  - [ ] WYSIWYG 레이아웃 캔버스 (실시간 드래그&드롭, 해상도/DPI/테마 토큰 프리뷰)
  - [ ] 속성 & ID 매칭 인스펙터 + `enable_if`/`visible_if` 비주얼 조건 빌더
  - [ ] i18n 다국어 테이블 편집기 (누락 키 하이라이트)
  - [ ] `emui.conf` 프리셋 & 최적화 플래그 비주얼 편집기
- [ ] `studio/src-tauri` (Tauri + NSIS):
  - [ ] `emui-cli` 사이드카 실행, 로컬 프로젝트 파일 읽기/쓰기 & 파일 감시/IPC 인게임 핫리로드 브리지
  - [ ] NSIS Windows 인스톨러 구성 (`emui-cli` 포함, `.emui` 파일 확장자 연결)

### 완료 기준 (Exit Criteria)
- `EMUI Studio`에서 기존 `.emui`의 레이아웃·텍스트를 수정해 저장하면 ADOFAI 개발자 모드에서 2초 이내 핫리로드되고, ID를 추가하면 "리빌드 필요"가 표시됨.
- Studio가 표시하는 진단이 `dotnet build`의 진단과 같음(동일 `EMUI.Format` 사용).
- NSIS 설치 패키지로 클린 Windows 환경에서 설치 및 실행 검증 완료.
