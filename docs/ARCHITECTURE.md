# EMUI Architecture & Design Document

> **EMUI (Embedded-style Modular UI for ADOFAI Mods)**
> O5Kit-based, LVGL-inspired modular runtime UI library & visual studio for MelonLoader (Mono) mods. (License: LGPL-3.0-or-later.)

---

## 1. 확정된 핵심 설계 결정

| 영역 | 확정된 결정 |
|---|---|
| **타겟 런타임 / 로더** | MelonLoader 전용 — **Mono (`netstandard2.1`) 단일 타겟**. ADOFAI(PC, Unity 6000.3)는 Mono 빌드이므로 IL2CPP 타겟은 범위에서 제외 |
| **참고 프로젝트 & 라이선스** | **주 기반: `O5Kit`** (런타임 UI 툴킷 코드·구조·에셋), **생태계 참고: `EditorTabLib`** (배포·업데이트·등록 API 설계만, 코드 미사용). 라이선스는 **LGPL-3.0-or-later** + O5Kit 원작자 공동 개발자 표기 (MIT 전환은 보류, §8) |
| **코어 아키텍처** | **하이브리드 1+2**: 초경량 공용 허브/브리지(`EMUI.Bridge` / `EMUI.Host`) + LVGL식 피처 선택 (허브 연동 모드: 사용 선언 검증 + Host 지연 활성화 / 소스 내장형: `#if` 선택 컴파일) |
| **허브 & 다중 창 UX** | **독립 멀티 윈도우 + 런처 바(트레이)** — 런처가 모든 EMUI 모드를 한데 모으고, 각 모드 설정은 공용 `WindowManager` 위의 독립 플로팅 창으로 동시 실행 |
| **UI 적용 범위** | **모드 설정/도구용 플로팅 창 + 중앙 런처 바 전용** (인게임 HUD/오버레이 제외, ADOFAI 내부 UI 패치 없음 — 업데이트 내성 극대화) |
| **자체 포맷 & 파이프라인** | **TOML 1.0 서브셋 `.emui`** (원본) → 빌드 시 **Roslyn Source Generator**로 타입 안전 C# 코드 / 초경량 바이너리 **`.emuib`** 컴파일 + 개발자 모드 인게임 핫리로드 |
| **ID 직접 매칭 API** | **어트리뷰트 선언형 (`[EmuiBind]`, `[EmuiAction]`) 주력** + 동적 상황용 명령형 (`ui.Bind(Ids.*, ...)`) 병행 (컴파일 타임 ID 오타 검증, 무리플렉션) |
| **UI 제작기 (`EMUI Studio`)** | **Svelte + Tauri + NSIS** 네이티브 데스크톱 앱. 포맷 파서·린터·컴파일러는 C# `EMUI.Format`을 NativeAOT CLI 사이드카(`emui-cli`)로 호출해 **단일 구현** 유지 (Rust 재구현 없음) |
| **피처/최적화 제어** | 통합 구성: **`emui.conf`** (`.emui`와 같은 TOML 1.0 서브셋, `EMUI Studio` 편집 지원) + csproj MSBuild 프로퍼티 + `.emui` 위젯 자동 감지 옵션 (기본 전체 비활성화). 해석은 **`EMUI.Build` MSBuild 태스크**가 `CoreCompile` 전에 확정하고, Source Generator는 검증·코드 생성만 담당 |
| **최적화 4대 축** | ① 지연 마운트/닫힘 시 언마운트 ② 정적 코드젠/`.emuib` (유휴 프레임 EMUI 측 0 B 할당) ③ 공유 리소스 캐시/풀링 ④ 이벤트 드리븐 더티 틱 (+ 창별 중첩 Canvas 격리) |
| **선정된 Opt-in 생태계 모듈** | 모드별 크래시 격리 · 통합 단축키 충돌 감지/입력 차단 · 조건부 UI(`enable_if`/`visible_if`/검증 롤백) · 자동 설정 저장/프로필/Undo-Redo · 다국어(`@key` + ADOFAI 언어 동기화) · 가상 스크롤(`virtual_list`) · 수식 입력기(`math_eval`) · `.emui` 린터 & 시맨틱 테마 토큰(`@color.*`) |
| **개발자 모드 한정 기능** | 전역 설정의 **개발자 모드(Developer Mode)** 토글 ON 시에만 **내장 경량 UI 프로파일러** 및 **인게임 핫리로드 수신기** 활성화 (OFF 시 오버헤드 0) |
| **명시적 제외 범위** | ① 클릭 투과 인게임 HUD/오버레이 모드 (기존 오버레이 모드와 역할 중복) ② 최상위 공용 `PopupLayer` 포커스 스택 ③ 규정 안내용 강제 UI 배너. 단, 7BG 규정이 요구하는 **로그 modded 표기**는 Host가 수행 (`RUNTIME_AND_COMPLIANCE.md` §5) |
| **레벨 플레이 중 동작** | 런처와 EMUI 창은 레벨 플레이 중에도 그대로 동작함(의도된 동작). EMUI는 게임 입력을 주입하지 않음. Harmony 패치는 **EMUI 입력칸에 포커스가 있는 동안 게임 키 입력을 막는 용도 하나만** 씀 (§5.1, 2026-12-02 결정) |
| **저장소 구성** | EMUI 저장소 (`C# EMUI Lib + MSBuild Task + Roslyn Generator`) + 별도 Studio 저장소 [`musicmark/EMUI-Studio`](https://github.com/musicmark/EMUI-Studio) (Svelte/Tauri + `emui-cli`, EMUI를 git submodule로 참조). `repo/` 참고 저장소는 저장소·릴리스에서 제외 |

---

## 2. 전체 시스템 아키텍처 (Hybrid 1+2 Topology)

### 2.1 계층 다이어그램

```mermaid
flowchart TB
    subgraph BuildTime["Build & Authoring Time"]
        Studio["EMUI Studio (Svelte + Tauri + emui-cli sidecar)"]
        EmuiFile[".emui (TOML 1.0 subset UI Spec)"]
        ConfFile["emui.conf (Feature & Opt Flags)"]
        Build["EMUI.Build (MSBuild Task: Feature Resolution + DefineConstants)"]
        Gen["EMUI.Generator (Roslyn Source Generator: Bindings + Diagnostics)"]
        Studio -->|Read / Write| EmuiFile
        Studio -->|Edit Presets & Opts| ConfFile
        ConfFile --> Build
        EmuiFile -->|auto_detect scan| Build
        Build -->|emui.resolved.json| Gen
        EmuiFile --> Gen
    end

    subgraph ModA["Consumer Mod A (Hub-Linked)"]
        GenA["Generated Static Bindings + Ids + .emuib"]
        CodeA["Mod A Logic ([EmuiBind] / [EmuiAction])"]
        Gen --> GenA
        CodeA --> GenA
    end

    subgraph ModB["Consumer Mod B (Source-Embedded LVGL Mode)"]
        EmbB["Selectively Compiled EMUI Widgets (#if EMUI_USE_*)"]
        CodeB["Mod B Logic"]
        CodeB --> EmbB
    end
    Build -->|DefineConstants| EmbB

    subgraph SharedRuntime["Shared MelonLoader Runtime (Single Instance in Process)"]
        Bridge["EMUI.Bridge (Ultra-thin ABI Contract + Shared Behaviours)"]
        Host["EMUI.Host (Launcher Bar + WindowManager + Input/Hotkey Router + Shared Atlas/Font Cache + DirtyScheduler)"]
        Bridge <--> Host
    end

    GenA -->|Register Window & Bind| Host
    EmbB -->|Register Panel via Bridge| Bridge
    Studio -.->|Dev Mode Hot-Reload| Host
```

### 2.2 두 가지 배포 모드의 공존 원리 (Hybrid 1+2)

1. **`EMUI.Bridge.{major}.dll` (초경량 계약, `UserLibs/`)**
   - 모든 EMUI 기반 모드가 공유하는 최소 인터페이스(`IEmuiWindowProvider`, `IEmuiHost`, `EmuiModDescriptor`)와 공용 `MonoBehaviour` 컴포넌트를 담습니다.
   - **동일 major 안에서 ABI는 동결·추가 전용**입니다. 기존 타입/멤버 시그니처는 변경·삭제하지 않고, 기능 추가는 새 인터페이스(`IEmuiHost2` 등)로만 합니다. 따라서 1.0으로 빌드된 모드도 1.3 Bridge에 그대로 붙습니다 (자세한 규칙은 `RUNTIME_AND_COMPLIANCE.md` §4).
   - Mono에서는 커스텀 `MonoBehaviour`에 별도 타입 등록이 필요 없으므로, 소스 내장형(LVGL 모드) 모드가 여러 개 로드되어도 모드 전용 네임스페이스만 지키면 타입 충돌이 발생하지 않습니다.
2. **`EMUI.Host.dll` (공용 허브 런타임, `Mods/`의 단일 MelonMod)**
   - Host는 버전별 파일로 나뉘지 않는 **프로세스당 단일 인스턴스**입니다. 항상 설치된 최신 Host 하나만 로드되며, 지원하는 모든 Bridge major 계약을 직접 구현하거나 구 major용 어댑터로 수용합니다.
   - 프로세스당 단 1개의 루트 `Canvas`, `EMUIWindowManager`, `LauncherBar`, `SharedResourceCache`(폰트, 9-slice 프로시저럴 셰이프, 아이콘 아틀라스), `InputRouter`(단축키 충돌 감지 + 입력 포커스 차단), `DirtyScheduler`(이벤트 드리븐 틱)를 소유합니다.
   - 위젯 팩토리와 서브시스템은 **지연 초기화(Lazy Module Activation)** 되어 실제 사용하는 모드가 없을 경우 메모리에 올라가지 않습니다.
3. **소비자 모드의 2가지 빌드 토폴로지**
   - **Hub-Linked 모드 (표준)**: `EMUI.Host`의 공유 런타임을 사용하며, 모드 DLL에는 `.emui`에서 생성된 바인딩 코드·정수 ID·디스크립터만 컴파일됩니다. 여기서 피처 설정은 `#if` 게이팅이 아니라 **사용 선언**으로, 빌드 시 미선언 기능 사용을 차단하고 런타임에는 Host가 선언된 모듈만 지연 활성화합니다. `[optimize]` 옵션 중 창별 힌트는 디스크립터로 전달되어 해당 모드 창에만 적용되고, Host 전역 옵션은 전역 EMUI 설정을 따릅니다 (`spec/EMUI_CONFIG.md` §2, §5).
   - **Source-Embedded 모드 (순수 LVGL 스타일)**: `src/EMUI.Source`(`EMUI.Source.targets`)가 O5Kit 사본(켠 위젯의 파일만), `.emui` 해석·창 구성 코드(위젯 분기는 `#if EMUI_USE_*`), 임베디드 런타임을 **모드 전용 이름공간**(기본 `<RootNamespace>.Emui`)으로 옮겨 모드 DLL에 함께 컴파일하고, 생성 코드가 쓰는 Bridge 계약(`EMUI.Bridge`/`EMUI.Attributes`)은 사본으로 넣습니다. 모드는 실제 `EMUI.Bridge.1.dll`을 **컴파일 시점에 참조하지 않습니다**. 실행 중에 Bridge 어셈블리를 이름으로 찾아, 있으면 Bridge 인터페이스를 구현하는 어댑터를 Reflection.Emit으로 만들어 중앙 런처에 합류하고, 없거나 몇 초 안에 Host가 붙지 않으면 단독 창으로 폴백합니다. 정적 어댑터를 두지 않으므로 Bridge가 없어도 모드의 어떤 형식도 로드에 실패하지 않습니다(다른 모드의 `Assembly.GetTypes()` 스캔에도 안전). 번들 폰트(약 1.1 MB)는 `[optimize] bundled_fonts = true`일 때만 넣고, 기본은 OS 글꼴을 씁니다.

---

## 3. 다중 창 성능 충돌 방지 아키텍처

여러 모드의 설정 창을 동시에 열어 두어도 프레임 드랍이나 메모리 급증이 발생하지 않도록 4+1 계층 최적화를 적용합니다.

1. **창별 중첩 `Canvas` 격리 (`sub_canvas_per_window`)**
   - Unity uGUI에서 한 컨트롤을 조작할 때 동일 Canvas 전체의 Mesh가 Rebuild되는 현상을 방지합니다.
   - 공용 루트 Canvas 아래 **각 모드 창마다 독립 중첩 `Canvas` + `GraphicRaycaster`** 를 두어 Mod A의 UI 갱신이 Mod B~Z에 전혀 전파되지 않게 합니다.
2. **이벤트 드리븐 더티 스케줄러 (`event_driven_tick`)**
   - 매 프레임 모든 컨트롤을 순회하는 전역 `TickAll()`을 배제하고, **활성 애니메이션·드래그·디바운스 중인 컨트롤만 `ActiveTickSet`에 등록**합니다.
   - 창이 10개 열려 있어도 유휴 시 **EMUI 측 틱 작업 0회 / 0 B 할당**을 목표로 합니다. 단, 포인터가 UI 위에 있을 때의 `EventSystem` 레이캐스트와 Linear 색공간 보정 훅 등 Unity 자체 비용은 남으므로 개발자 모드 프로파일러로 측정합니다 (`ROADMAP.md` Phase 2 완료 기준).
3. **지연 마운트 & 닫힘 시 언마운트 (`lazy_mount` / `unmount_on_close`)**
   - 게임 기동 시 모드는 런처 메타데이터만 등록하고 Unity `GameObject`/`TMP_Text`는 생성하지 않습니다.
   - 창이 열릴 때 마운트하고, 닫히면 즉시 언마운트(또는 풀 반환)하여 플레이 중 RAM 점유를 최소화합니다.
4. **공유 리소스 캐시 & 셀 풀링 (`shared_resources` / `object_pool`)**
   - 폰트(`TMP_FontAsset`), 9-slice 프로시저럴 스프라이트, 아이콘 아틀라스를 허브에서 1벌만 생성해 모든 창이 공유합니다.
   - `virtual_list` 및 드롭다운 항목은 오브젝트 풀로 재사용합니다.
5. **정적 코드젠 & `.emuib` 바이너리 (`static_codegen` / `binary_layout`)**
   - 리플렉션 및 문자열 키 탐색을 컴파일 타임 정수 슬롯 및 정적 바인딩 코드로 치환합니다.
   - 할당 목표는 "유휴 프레임 0 B"입니다. 마운트 시 UI 문자열 생성, 동적 툴팁 람다 호출 등 사용자 상호작용에 따른 할당은 허용합니다.

---

## 4. ID 직접 매칭 C# 개발자 경험 (DX)

```csharp
using EMUI.Attributes;
using EMUI.Bridge;   // EmuiBindContext

[EmuiWindow("UI/settings.emui", ModId = "com.example.speedmod", DisplayName = "Speed Mod")]
public partial class SpeedModSettings
{
    [EmuiBind("tgl_enabled", Persist = true)]
    public bool Enabled { get; set; } = true;

    [EmuiBind("sld_speed", Persist = true)]
    public float Speed { get; set; } = 1.0f;

    [EmuiBind("dd_mode", Persist = true)]
    public SpeedMode Mode { get; set; } = SpeedMode.Normal;

    // 유효성 검사 실패 시 이전 값으로 자동 롤백
    [EmuiValidate("sld_speed")]
    private bool ValidateSpeed(float prevValue, float nextValue)
    {
        return nextValue is >= 0.5f and <= 2.0f;
    }

    [EmuiOnChanged("sld_speed")]
    private void OnSpeedChanged(float value)
    {
        SpeedController.Apply(value);
    }

    [EmuiAction("btn_reset")]
    private void OnResetClicked()
    {
        ResetAllToDefaults(); // Source Generator 자동 생성
    }

    // 동적 제어용 명령형 API 병행 가능
    partial void OnDynamicBind(EmuiBindContext ui)
    {
        ui.SetTooltip(Ids.SldSpeed, () => $"Current: {Speed:F2}x");
    }
}
```

### 4.1 생성 코드 규칙
- **`Ids` 이름 변환**: `.emui` ID(`snake_case`)를 `_` 기준으로 나눠 각 조각의 첫 글자를 대문자로 바꾼 PascalCase 상수로 생성합니다 (`sld_speed` → `Ids.SldSpeed`). 변환 후 이름이 겹치면(`a_1b`와 `a1b` → 둘 다 `A1b` 등) `EMUI021` 에러. `Ids`는 `[EmuiWindow]` 클래스 안의 중첩 정적 클래스로 창마다 생성됩니다.
- **기본값의 단일 출처**: 위젯 기본값은 `.emui`의 `default`가 기준이며, `ResetAllToDefaults()`와 최초 로드(저장값 없음)에 사용됩니다. C# 프로퍼티 초기화식은 `.emui` 로드 이전 값일 뿐이며, `.emui` 기본값과 다르면 `EMUI020` 경고.
- **허용 시그니처** (위반 시 `EMUI002`):

| 어트리뷰트 | 대상 | 허용 시그니처 (`T` = 위젯 바인딩 타입) |
|---|---|---|
| `[EmuiBind("id")]` | 프로퍼티 | `T Prop { get; set; }` (FORMAT §2.4의 바인딩 타입) |
| `[EmuiValidate("id")]` | 메서드 | `bool M(T prev, T next)` — `false` 반환 시 `prev`로 롤백 |
| `[EmuiOnChanged("id")]` | 메서드 | `void M(T value)` 또는 `void M()` |
| `[EmuiAction("id")]` | 메서드 | `void M()` (`button` 전용) |

- **`OnDynamicBind`**: Generator가 `partial void OnDynamicBind(EmuiBindContext ui);` 선언을 생성하고, **창이 마운트될 때마다 정적 바인딩 직후 1회** 호출합니다. 언마운트 시 `ui`로 등록한 콜백은 자동 해제됩니다.
- **`Persist = true`**: `auto_persist` 피처가 비활성이면 `EMUI019` 에러.
- **핫리로드 범위**: 개발자 모드 핫리로드는 **ID 집합과 위젯 타입이 그대로인 변경**(레이아웃·순서·스타일·텍스트·i18n·속성값)만 즉시 반영합니다. ID 추가·삭제·이름/타입 변경은 정적 바인딩과 맞지 않으므로 적용을 거부하고 "리빌드 필요"를 표시합니다(리플렉션 폴백 없음).

---

## 5. 중앙 런처 바 & 멀티 윈도우 UX

### 5.1 중앙 런처 바 (Tray)
- **단일 토글 단축키** (기본 `Ctrl+G`, 유저 재바인딩 가능). ADOFAI 레벨 에디터·메뉴 단축키(Ctrl+C/D/F/H/L/N/O/P/Q/S/U/V/X/Y/Z 등)와 UMM(`Ctrl+F10`)과 겹치지 않는 조합이며, 모드 단축키와 겹치면 설정 창에 ⚠로 표시합니다.
- **레벨 플레이 중 동작**: 런처 단축키와 EMUI 창은 메뉴·에디터·일시정지뿐 아니라 **레벨 플레이 중에도 동작**합니다(플레이 중 설정을 바꾸는 사용 사례를 위해 의도된 동작). ADOFAI는 대부분의 키·클릭을 탭 입력으로 받으므로, 플레이 중 단축키나 창 클릭이 판정에 들어갈 수 있다는 점을 사용자 안내에 적습니다. EMUI는 게임 입력을 주입하지 않습니다. 유일한 Harmony 패치는 입력 차단용으로, EMUI 입력칸에 포커스가 있는 동안에만 `UnityEngine.Input` 키 메서드와 ADOFAI `RDInput`·`AsyncInput` 등이 "안 눌림"을 돌려주게 합니다 (`src/EMUI.Host/Systems/InputGate.cs`). 게임 타입을 이름으로 찾으므로 게임 업데이트로 대상이 없어지면 그 패치만 건너뜁니다.
- **모드 탐색**: 등록된 모든 EMUI 모드 목록, 실시간 검색, 즐겨찾기(Pin), 창 열림 상태 뱃지.
- **멀티 윈도우 제어**:
  - 신규 창 오픈 시 기존 창과 겹치지 않는 스마트 캐스케이드 배치 + 화면 경계 클램핑.
  - 일괄 명령: `모두 닫기`, `모두 최소화`, `계단식 정렬(Cascade)`, `바둑판 정렬(Tile)`, `창 위치 초기화`.
  - 클릭 시 즉시 최상단 포커스(`BringToFront`), `ESC` 키로 최상단 활성 창부터 순차 닫기.
- **전역 EMUI 설정**:
  - 전역 UI 스케일(DPI), 전역 테마(Dark / Light / High-Contrast + `@color.*` 시맨틱 토큰), 언어(ADOFAI 자동 동기화 / 수동 고정), 단축키 충돌 관리.
  - **개발자 모드(Developer Mode) 토글**: ON 시에만 **내장 경량 UI 프로파일러**(창별 GameObject 수 · 리빌드 ms · 더티 틱 횟수)와 **인게임 핫리로드 수신기**가 활성화됩니다.

### 5.2 Opt-in 생태계 시스템 (`EMUI.Systems`)
- **모드별 크래시 격리 (`fault_isolation`)**: 창별 Mount/Bind/Callback/Tick을 `try/catch` 경계로 보호하여 특정 모드 예외 발생 시 해당 창 내부만 에러 카드(요약/스택 복사/재시도)로 전환, 허브와 타 모드는 무중단 유지.
- **통합 단축키 충돌 감지 & 입력 차단 (`hotkey_manager`)**: 모든 모드의 단축키를 중앙 등록해 충돌 즉시 감지/재바인딩 제공, `InputField` 포커스 중 게임 키 및 타 모드 단축키 차단. 입력 차단은 EMUI 입력칸에 포커스가 있을 때만 적용됩니다.
- **자동 설정 저장 · 프로필 · Undo/Redo (`auto_persist`, `profiles`, `undo_redo`)**: `UserData/EMUI/<ModId>/settings.json` 디바운스 자동 저장, 프로필 전환/클립보드 Import·Export, `Ctrl+Z`/`Ctrl+Y` 히스토리 스택.
- **다국어 & ADOFAI 언어 자동 동기화 (`i18n`)**: `@key` 정수 인덱스 조회, 게임 언어 변경 시 열려 있는 창 즉시 갱신(누락 키는 `default_lang` 폴백). 게임 언어는 읽기 전용으로만 조회합니다.
- **가상 스크롤 & 수식 입력기 (`virtual_list`, `math_eval`)**: 대량 리스트 셀 풀링 렌더링 및 숫자 입력칸 사칙연산(`1+2*PI`) 지원.

---

## 6. EMUI Studio (`Svelte + Tauri + NSIS` + `emui-cli` 사이드카)

> 별도 저장소: [`musicmark/EMUI-Studio`](https://github.com/musicmark/EMUI-Studio). `emui-cli`(`cli/emui-cli`)는 EMUI를 서브모듈(`external/EMUI`)로 받아 `EMUI.Format`을 참조합니다. 아래 경로는 그 저장소 기준입니다.

- **포맷 코어 = C# 단일 구현**
  - `.emui` / `emui.conf` 파서, 호환성 린터, 시맨틱 테마 토큰 검증기, `.emuib` 컴파일러는 C# `EMUI.Format` 하나만 존재합니다.
  - Studio는 이를 NativeAOT로 빌드한 **`emui-cli` 사이드카**(`lint`, `compile`, `resolve-config`, `format`, `snippet` 명령, JSON 입출력)로 호출합니다. 따라서 C#↔Rust 동작 일치 검증(파리티) 부담이 없습니다.
- **Tauri 백엔드 (`src-tauri`, Rust)**: 사이드카 실행, 로컬 프로젝트 파일 읽기/쓰기, 파일 감시/IPC 기반 **인게임 핫리로드 브리지** (ADOFAI 측 `Developer Mode` ON 시 반영, §4.1 핫리로드 범위 적용). 포맷 로직은 갖지 않습니다.
- **Svelte Frontend (`src`)**
  - 위젯 팔레트(`emui.conf` 활성 상태 연동), WYSIWYG 레이아웃 캔버스(해상도/스케일/테마 프리뷰), 속성·ID·`enable_if` 비주얼 인스펙터, `@color.*` 테마 토큰 선택기, i18n 테이블 편집기, `emui.conf` 프리셋/최적화 비주얼 매니저.
  - C# `[EmuiBind]` / `[EmuiAction]` 보일러플레이트 스니펫 표시(`emui-cli snippet`).
- **배포 패키징**: Tauri + **NSIS** Windows 인스톨러 (`emui-cli` 포함, `.emui` 파일 확장자 연결).

---

## 7. 모노레포 디렉터리 구조

```text
EMUI/
├── README.md
├── LICENSE                          # LGPL-3.0 (+ COPYING: GPL-3.0)
├── EMUI.sln
├── Directory.Build.props            # 공통 버전 / Mono 게임·참조 경로 설정
├── docs/                            # 아키텍처, 로드맵, 기술 불변식 & 규정 체크리스트
├── spec/                            # .emui / .emuib / emui.conf 공식 명세서 & 샘플
├── src/
│   ├── EMUI.Format/                 # 순수 .NET: .emui 파서, 린터, AST, .emuib 컴파일러, emui.conf 파서
│   ├── EMUI.Build/                  # MSBuild 태스크 + build/EMUI.targets (emui.conf 해석, DefineConstants, AdditionalFiles 등록)
│   ├── EMUI.Generator/              # Roslyn Source Generator (ID 상수, 정적 바인딩, 피처 검증)
│   ├── EMUI.Bridge/                 # 초경량 ABI 계약 + 공용 MonoBehaviour
│   ├── EMUI.Core/                   # Canvas, WindowManager, DirtyScheduler, ColorSpace, ResourceCache, FaultIsolation
│   ├── EMUI.Controls/               # 위젯 구현체 (Host에는 전체 빌드로 포함, Source-embedded에서는 #if EMUI_USE_* 선택 컴파일)
│   ├── EMUI.Systems/                # Opt-in 모듈 (i18n, AutoPersist, Profiles, UndoRedo, HotkeyManager, ConditionalUI, MathEval)
│   └── EMUI.Host/                   # MelonLoader 진입점, 중앙 런처 바, 전역 설정, 개발자 모드(프로파일러/핫리로드)
├── tests/
│   ├── EMUI.Format.Tests/           # .emui / .emuib / emui.conf / 린터 / 조건식 AST 단위 테스트
│   ├── EMUI.Generator.Tests/        # Roslyn Source Generator 스냅샷 & 진단 에러 테스트
│   └── EMUI.Core.Tests/             # 순수 .NET(Unity 미의존) 스케줄러/풀링/프로필/Undo/MathEval 단위 테스트
├── samples/
│   ├── SampleMod.HubLinked/         # 표준 허브 연동 샘플 모드
│   └── SampleMod.Embedded/          # 순수 LVGL 소스 내장형 샘플 모드
└── repo/                            # 로컬 참고 전용 (O5Kit, EditorTabLib) — .gitignore로 저장소·릴리스에서 제외
```

---

## 8. 참고 프로젝트 정책

### 8.1 `O5Kit` — 주 기반
- **기반으로 삼는 것**: 런타임 uGUI 툴킷 구조(`O5Context`/`O5WindowManager` 계열의 창·컨텍스트 모델), 컨트롤 구현, 테마, 9-slice 도형·아이콘 에셋, Mono 런타임 주의사항(BCL API 함정), Linear 색공간 보정 방식, 수식 평가(`Eval`) 설계.
- **포함 방식**: `external/O5Kit` 서브모듈(고정 커밋) 소스를 `EMUI.Core` 어셈블리로 그대로 컴파일합니다. 다른 모드가 쓰는 `O5Kit.{major}.{minor}.dll`과 정적 상태(`O5Object.TickAll`, 단축키 등)를 공유하지 않기 위해 어셈블리 이름을 분리했습니다. `src/O5Kit/Input`의 `UniverseLib` 파생 코드는 **LGPL-2.1-or-later**(파일 헤더 기준)라 LGPL-3.0-or-later인 EMUI에 포함할 수 있으므로 함께 컴파일합니다. IL2CPP 전용 코드는 `#if IL2CPP`로 제외됩니다.
- **EMUI가 다르게 가는 부분**: O5Kit은 minor마다 어셈블리 이름을 바꾸는 사이드바이사이드 방식이지만, EMUI는 중앙 런처를 위해 **단일 Host + major 단위 동결 ABI**를 씁니다(`RUNTIME_AND_COMPLIANCE.md` §4).
- **라이선스 조건**: O5Kit은 LGPL-3.0-or-later이며 저작권자는 modlist-org 기여자(커밋 기준 Kkitut 대부분, koren 1건: `Factory/O5FactorySliderInput.cs`, `Input/OS/Impl/MacOsApi.cs`)입니다.
  - **현재 결정**: EMUI 전체를 **LGPL-3.0-or-later**로 배포하고, O5Kit 원작자를 공동 개발자로 표기합니다. 같은 라이선스이므로 O5Kit 코드를 별도 허락 없이 기반으로 쓸 수 있으며, 파생 파일에는 O5Kit 저작권 표기를 유지합니다.
  - **MIT 전환(보류)**: 추후 MIT로 바꾸려면 기반 코드의 저작권자 전원(koren 기여 파일 포함)에게서 서면 재라이선스 허락을 받아야 합니다. 공동 개발자 표기만으로는 라이선스가 바뀌지 않습니다.

### 8.2 `EditorTabLib` — 생태계 설계 참고
- **참고만 하는 것**(코드 사용 없음, 라이선스 미표기): 공용 라이브러리 DLL을 `Mods/` 의존성으로 배포하는 방식, `Repository.json` 기반 자동 업데이트, 모드의 활성화/비활성화 시점에 맞춘 대칭적 등록·해제 API(`AddTab`/`DeleteTab` ↔ EMUI `RegisterWindow`/`UnregisterWindow`), 다국어 제목 사전 전달 방식.
- EMUI는 ADOFAI 에디터 UI를 패치하지 않으므로 EditorTabLib의 Harmony 패치·에디터 탭 구현은 참고 대상이 아닙니다.

