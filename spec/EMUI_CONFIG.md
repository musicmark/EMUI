# EMUI Configuration & Feature Gating Specification (`emui.conf`)

EMUI는 임베디드 UI 라이브러리 LVGL(`lv_conf.h`)의 철학을 따라 **모든 위젯과 서브시스템을 기본 비활성화(`false`)** 로 둡니다.
개발자는 `emui.conf`, csproj MSBuild 프로퍼티, 또는 `.emui` 자동 감지 기능을 조합해 필요한 기능과 최적화 옵션만 선택합니다.

---

## 0. 해석 파이프라인 (누가 무엇을 결정하는가)

Roslyn Source Generator는 소스를 **추가만** 할 수 있고 컴파일의 전처리 심볼(`#if`)을 바꿀 수 없습니다. 또한 C# 어셈블리 어트리뷰트는 파싱이 끝난 뒤에야 알 수 있으므로 `#if` 결정에 쓸 수 없습니다(순환). 따라서 EMUI는 피처 해석을 **MSBuild 단계**에서 끝냅니다.

1. **`EMUI.Build` MSBuild 태스크** (NuGet 패키지 `build/EMUI.targets`, `CoreCompile` 이전 실행)
   - `emui.conf` 파싱 → 프리셋 전개 → 개별 override → csproj 프로퍼티 적용 → `auto_detect_from_emui` 스캔을 순서대로 수행해 **최종 피처 집합**을 확정합니다.
   - `source-embedded` 모드에서만 결과를 `DefineConstants`에 `EMUI_USE_*` / `EMUI_OPT_*`로 추가합니다.
   - 확정 결과를 `obj/emui.resolved.json`으로 기록하고, 이 파일과 프로젝트의 `*.emui`를 `AdditionalFiles`로 등록합니다.
   - 태스크와 Generator는 같은 `EMUI.Format` 라이브러리를 사용하여 해석 결과가 항상 일치합니다.
2. **`EMUI.Generator`** (Roslyn Incremental Source Generator)
   - **게이팅을 결정하지 않습니다.** `emui.resolved.json`과 `*.emui`를 읽어 `Ids`·정적 바인딩·디스크립터를 생성하고, 피처 위반을 진단(`EMUI003` 등)만 합니다.

---

## 1. 설정 병합 우선순위 (낮음 → 높음)

각 항목은 **3-상태(미지정 / `true` / `false`)** 로 추적하며, 어느 계층이 값을 정했는지 함께 기록합니다.

1. **기본값**: 모든 `features.controls.*` 및 `features.systems.*` = 미지정(= 비활성)
2. **`[preset].use`**: 선택한 프리셋에 포함된 항목을 `true`로 일괄 지정
3. **`[features.*]` (in `emui.conf`)**: 개별 항목을 `true` 또는 `false`로 **명시 지정**
4. **csproj MSBuild 프로퍼티**: `<EmuiPreset>standard</EmuiPreset>`, `<EmuiFeatures>virtual_list;math_eval;-tween</EmuiFeatures>` (`-` 접두사 = 명시적 `false`). CI/구성별 덮어쓰기 용도
5. **`auto_detect_from_emui = true` (선택)**: 프로젝트 내 모든 `*.emui`에서 실제 사용된 위젯/시스템(`enable_if`, `@key`, `math_eval` 등)을 스캔하여 **아직 활성화되지 않은 항목만** `true`로 채웁니다. 3·4단계에서 **명시적 `false`** 로 지정된 항목은 바꾸지 않고 `EMUI003` 에러를 보고합니다.

`auto_detect_from_emui = false`이면 `.emui`에서 사용한 위젯/시스템이 최종 집합에서 비활성일 때 항상 `EMUI003` 에러입니다.

---

## 2. 빌드 모드 (`[emui].mode`)

| 모드 | 피처 집합의 의미 | 권장 용도 |
|---|---|---|
| `"hub-linked"` *(기본)* | **사용 선언(whitelist)**. 위젯/시스템 구현은 공유 `EMUI.Host`에 있으므로 모드 빌드에서 `#if` 게이팅은 일어나지 않습니다. Generator는 선언되지 않은 기능 사용을 `EMUI003`으로 차단하고, 선언 목록은 디스크립터로 Host에 전달되어 **해당 모듈을 처음 사용하는 모드가 등록될 때만 Host가 지연 활성화**합니다(메모리 절감). 모드 DLL에는 바인딩 코드·정수 ID·디스크립터만 들어갑니다. | 대부분의 ADOFAI 모드 (공유 리소스 + 최소 DLL 크기) |
| `"source-embedded"` | **컴파일 게이팅**. `EMUI.Source`에서 활성화된 `#if EMUI_USE_*` 코드만 선택 컴파일해 모드 DLL에 내장합니다. DLL 크기 절감은 이 모드에서만 발생합니다. Bridge/Host가 있으면 런처 바에 합류합니다. | 극한의 커스텀 빌드·독립 배포가 필요한 모드 |

---
## 3. 내장 프리셋 정의 (`[preset].use`)

| 프리셋 | 자동 활성화되는 위젯 (`controls`) | 자동 활성화되는 시스템 (`systems`) |
|---|---|---|
| `none` | 없음 | 없음 |
| `minimal` | `label`, `button`, `toggle` | `fault_isolation` |
| `standard` | `minimal` + `slider`, `input_field`, `dropdown`, `separator` | `fault_isolation`, `tooltip`, `conditional_ui`, `auto_persist`, `hotkey_manager` |
| `rich` | `standard` + `multi_dropdown`, `segmented`, `color_picker`, `card`, `virtual_list` | `standard` + `i18n`, `profiles`, `undo_redo`, `math_eval`, `tween` |
| `full` | 전체 위젯 | 전체 시스템 |

---

## 4. 피처 플래그 전체 목록 및 `#define` 매핑

> 전처리 심볼(`EMUI_USE_*`)은 `source-embedded` 모드에서만 정의됩니다. `hub-linked` 모드에서는 같은 키가 사용 선언으로만 쓰입니다.

### 4.1 `[features.controls]`
| `emui.conf` 키 | C# 전처리 심볼 | 설명 |
|---|---|---|
| `label` | `EMUI_USE_LABEL` | 텍스트/헤더 라벨 |
| `button` | `EMUI_USE_BUTTON` | 클릭 버튼 |
| `toggle` | `EMUI_USE_TOGGLE` | 체크박스/스위치 토글 |
| `slider` | `EMUI_USE_SLIDER` | 수치 슬라이더 + 인라인 입력 |
| `input_field` | `EMUI_USE_INPUT_FIELD` | 단행/다행 텍스트 입력 |
| `dropdown` | `EMUI_USE_DROPDOWN` | 단일 선택 드롭다운 |
| `multi_dropdown` | `EMUI_USE_MULTI_DROPDOWN` | 다중 플래그 선택 드롭다운 |
| `segmented` | `EMUI_USE_SEGMENTED` | 세그먼트 탭 버튼 |
| `color_picker` | `EMUI_USE_COLOR_PICKER` | HSV/RGB/Hex 컬러 피커 |
| `virtual_list` | `EMUI_USE_VIRTUAL_LIST` | 셀 풀링 기반 가상 스크롤 리스트 |
| `separator` | `EMUI_USE_SEPARATOR` | 구분선 |
| `card` | `EMUI_USE_CARD` | 접이식/토글형 그룹 카드 |

### 4.2 `[features.systems]`
| `emui.conf` 키 | C# 전처리 심볼 | 설명 |
|---|---|---|
| `tween` | `EMUI_USE_TWEEN` | UI 전환/호버 애니메이션 (OFF 시 즉시 적용). `source-embedded`에서 끄면 트윈 엔진 연결(LitMotion·DOTween·PrimeTween·GTweens)을 DLL에서 뺌. `hub-linked`는 Host 공용이라 EMUI 설정의 "애니메이션"으로 전역 on/off |
| `tooltip` | `EMUI_USE_TOOLTIP` | 호버 툴팁 |
| `i18n` | `EMUI_USE_I18N` | `@key` 다국어 + ADOFAI 언어 자동 동기화 |
| `conditional_ui` | `EMUI_USE_CONDITIONAL_UI` | `enable_if` / `visible_if` & 유효성 롤백 |
| `math_eval` | `EMUI_USE_MATH_EVAL` | 숫자 입력칸 사칙연산 수식 계산 (`1+2*PI`) |
| `auto_persist` | `EMUI_USE_AUTO_PERSIST` | `Persist = true` 바인딩 자동 저장/로드 |
| `profiles` | `EMUI_USE_PROFILES` | 창 위쪽 프로필 바: 선택·새로·저장·삭제·내보내기/가져오기(클립보드 JSON). 파일 `UserData/EMUI/<ModId>/profiles/<이름>.json` (auto_persist와 같은 형식, 템플릿 셀 제외 모든 값). 불러오기는 한 번의 undo 묶음 |
| `undo_redo` | `EMUI_USE_UNDO_REDO` | 사용자가 확정한 값 변경을 창별 100단계까지 기록. `Ctrl+Z` 되돌리기, `Ctrl+Y`·`Ctrl+Shift+Z` 다시 실행. 대상은 커서 아래 창(없으면 포커스 창). 커서가 그 창 위에 있는 동안 Ctrl 조합은 게임(레벨 에디터 등)에 전달하지 않음 |
| `hotkey_manager` | `EMUI_USE_HOTKEY_MANAGER` | 중앙 단축키 충돌 감지 & 입력 포커스 차단 |
| `fault_isolation` | `EMUI_USE_FAULT_ISOLATION` | 창별 예외 격리 샌드박스 |

---

## 5. 최적화 옵션 (`[optimize]`)

최적화 옵션은 **적용 위치**에 따라 세 종류로 나뉩니다. 공유 Host가 소유한 동작은 모드별 컴파일 심볼로 바꿀 수 없기 때문입니다.

| `emui.conf` 키 | 종류 | 기본값 | 효과 |
|---|---|---|---|
| `static_codegen` | 빌드 타임 (모드 DLL) | `true` | 리플렉션·딕셔너리 조회 제거, 컴파일 타임 정적 바인딩 생성 |
| `binary_layout` | 빌드 타임 (모드 DLL) | `false` | `.emui` 원문 대신 컴파일된 `.emuib`(FORMAT §6)를 넣음. 런타임은 해석·검증 없이 읽고, `source-embedded`면 `.emui` 해석기(TOML 파서·검증기·`emui.conf` 해석기)를 모드 DLL에서 뺌 (샘플 Minimal: 약 20 KB 감소). Host 핫 리로드는 그대로 `.emui` 원문을 씀 |
| `lazy_mount` | 창별 런타임 힌트 | `true` | 창을 처음 열기 전까지 Unity `GameObject`/TMP 미생성 |
| `unmount_on_close` | 창별 런타임 힌트 | `true` | 창이 닫히면 UI 트리 Destroy 또는 풀 반환 |
| `object_pool` | 창별 런타임 힌트 | `true` | 드롭다운 항목 및 `virtual_list` 셀 오브젝트 풀링 |
| `sub_canvas_per_window` | 창별 런타임 힌트 | `true` | 해당 모드 창에 중첩 Canvas를 두어 타 창 리빌드 전파 차단 |
| `bundled_fonts` | source-embedded 전용 | `false` | O5Kit 번들 폰트(SUIT·JetBrains Mono, 약 1.1 MB)를 모드 DLL에 넣음. `false`면 OS 글꼴(맑은 고딕 등) 사용. hub-linked에서는 무시(`EMUI013`) |
| `event_driven_tick` | Host 전역 | `true` | 입력(커서 이동·버튼·휠·키·입력칸 포커스·화면 크기 변경·창 순서 변경)이 있은 뒤 0.5초 동안만 컨트롤 틱. 창이 열려 있어도 입력이 없으면 틱 0회. 게임 창에 포커스가 없을 때 커서가 지나가는 것은 입력으로 보지 않음. 툴팁·도형 갱신은 매 프레임 |
| `shared_resources` | Host 전역 | `true` | 폰트·9-slice 셰이프·아이콘 아틀라스를 허브에서 1벌만 공유 |

- **빌드 타임**: 모드 빌드 결과물만 바꿉니다. 두 모드 모두 적용됩니다.
- **창별 런타임 힌트**: 디스크립터에 담겨 Host로 전달되며 **그 모드의 창에만** 적용됩니다. 모드끼리 값이 달라도 충돌하지 않습니다.
- **Host 전역**: 하나의 Host가 모든 창에 대해 소유하는 동작입니다. `hub-linked` 모드에서는 무시되며(지정 시 `EMUI013` 정보 진단), 전역 EMUI 설정 창에서만 바꿀 수 있습니다. `source-embedded` 모드가 단독 폴백으로 실행될 때만 `EMUI_OPT_EVENT_DRIVEN_TICK` / `EMUI_OPT_SHARED_RESOURCES` 심볼로 내장 런타임에 적용됩니다.
- `source-embedded` 모드에서는 모든 키가 `EMUI_OPT_*` 심볼로도 정의됩니다(`EMUI_OPT_LAZY_MOUNT`, `EMUI_OPT_UNMOUNT_ON_CLOSE`, `EMUI_OPT_STATIC_CODEGEN`, `EMUI_OPT_BINARY_LAYOUT`, `EMUI_OPT_SHARED_RESOURCES`, `EMUI_OPT_OBJECT_POOL`, `EMUI_OPT_EVENT_DRIVEN_TICK`, `EMUI_OPT_SUB_CANVAS`, `EMUI_OPT_BUNDLED_FONTS`).
- `source-embedded` 빌드에는 `EMUI_EMBEDDED`도 정의됩니다. O5Kit 파일은 위젯 묶음 단위로 선택됩니다: 슬라이더·입력칸·색 선택(서로 참조), 세그먼트, 색 선택, 카드. 드롭다운 묶음과 버튼·토글은 공용 코드가 참조하므로 항상 포함되며, 꺼진 위젯의 창 구성 분기는 `#if EMUI_USE_*`로 빠집니다.

---

## 6. csproj 측 제어 (MSBuild 프로퍼티)

`emui.conf` 대신 또는 보완 용도로 csproj 프로퍼티를 사용할 수 있습니다. C# 어셈블리 어트리뷰트(`[assembly: EmuiFeature]` 등)는 `#if` 결정 시점보다 늦게 알려지므로 **게이팅 입력으로 지원하지 않습니다.**

```xml
<PropertyGroup>
  <EmuiConfigFile>emui.conf</EmuiConfigFile>          <!-- 기본값: 프로젝트 루트의 emui.conf -->
  <EmuiPreset>standard</EmuiPreset>
  <EmuiFeatures>virtual_list;math_eval;-tween</EmuiFeatures>
  <EmuiOptimize>lazy_mount;unmount_on_close;static_codegen;object_pool;sub_canvas_per_window</EmuiOptimize>
</PropertyGroup>
```
