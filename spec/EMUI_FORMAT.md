# EMUI Format Specification (`.emui` & `.emuib`)

본 문서는 EMUI의 선언형 UI 원본 포맷 **`.emui`** (TOML 1.0 서브셋)와 컴파일된 초경량 바이너리 포맷 **`.emuib`** 의 공식 명세를 정의합니다.
참조 구현은 C# `EMUI.Format` **하나**이며, `EMUI.Build`·`EMUI.Generator`·`EMUI Studio`(`emui-cli` 사이드카)가 모두 이를 사용합니다. `spec/test-vectors/`의 골든 파일(입력 `.emui` → 기대 진단·`.emuib` 바이트)은 회귀 테스트에 사용합니다.

---

## 1. `.emui` 텍스트 포맷 문법

### 1.1 기본 규칙 (TOML 1.0 서브셋)
- `.emui`는 **유효한 TOML 1.0 문서**이며, 아래 서브셋만 허용합니다. 서브셋 밖 구문은 `EMUI000` 에러입니다.
- 인코딩: **UTF-8 (BOM 없음)**, 개행은 LF/CRLF 모두 허용. 주석: `#` 이후 줄 끝까지.
- 허용 구문:
  - 표준 테이블 헤더 `[section]`, `[category.identifier]`
  - 키/값 쌍 (bare key, `[i18n.<lang>]` 안에서만 dotted key 허용 — §4.2)
  - 문자열: 기본 문자열 `"..."` (이스케이프 `\"`, `\\`, `\n`, `\t`, `\uXXXX`)
  - 정수 / 실수: `42`, `-10`, `0.5`, `1.25`
  - 불리언: `true`, `false`
  - 배열 (단일 타입): `[12, 12, 12, 12]`, `["@a", "@b"]`
- 금지 구문 (`EMUI000`): 인라인 테이블 `{...}`, 테이블 배열 `[[...]]`, 날짜/시간, 여러 줄 문자열 `"""`, 리터럴 문자열 `'...'`, 같은 키·테이블의 중복 정의.
- **소스 순서 보존**: 파서는 테이블 헤더의 **파일 내 등장 순서**를 보존해야 합니다(일반 TOML 라이브러리처럼 키를 정렬하거나 `layout`/`widget`을 별도 맵으로 분리해 순서를 잃으면 안 됩니다). 형제 순서 규칙은 §2.5.
- 특수 접두사 문자열:
  - `@key` — 다국어(`i18n`) 문자열 참조 (§4.2)
  - `@color.token` — 시맨틱 테마 토큰 참조 (예: `@color.accent`, `@color.surface`, `@color.danger`)
  - `@@...` — `@`로 시작하는 **리터럴 문자열** (`"@@home"` → 화면에 `@home`)
- 식별자(`id`) 규칙: `[a-z][a-z0-9_]*` (소문자 snake_case). C# `Ids.*` 상수 이름은 PascalCase로 변환됩니다(`ARCHITECTURE.md` §4.1).
- **ID 네임스페이스**: `layout.<id>`와 `widget.<id>`는 **하나의 네임스페이스**를 공유합니다. 같은 ID가 두 섹션에 있으면 `EMUI005`. `root`, `template`은 예약어입니다.

---

## 2. 섹션 명세

### 2.1 `[meta]` (필수)
```toml
[meta]
format = 1                        # 포맷 버전 (현재 1)
id = "com.example.mod.settings"   # 전역 고유 UI 문서 ID
i18n_dir = "locales"              # (선택) 외부 번역 디렉터리
default_lang = "en"               # (선택) 기본 폴백 언어 (기본값 "en")
```

### 2.2 `[window]` (필수)
```toml
[window]
title = "@title"                  # 창 제목 (문자열 또는 @i18n 키)
size = [520, 440]                 # 초기 [width, height]
min_size = [380, 300]             # (선택) 최소 크기
max_size = [1200, 900]            # (선택) 최대 크기
resizable = true                  # (선택) 크기 조절 가능 여부 (기본 false)
scroll = true                     # (선택) 본문 스크롤 뷰 자동 래핑 (기본 true)
padding = [12, 12, 12, 12]        # (선택) [left, top, right, bottom]
spacing = 8                       # (선택) 자식 요소 간격(px)
bg = "@color.window_bg"           # (선택) 시맨틱 테마 토큰
```

### 2.3 `[layout.<id>]` (컨테이너)
레이아웃 타입은 피처 플래그 없이 항상 포함됩니다.

| `type` | 주요 속성 | 설명 |
|---|---|---|
| `row` | `spacing`, `padding`, `align` (`"start"`/`"center"`/`"end"`/`"stretch"`), `expand` | 수평 배치 컨테이너 |
| `column` | `spacing`, `padding`, `align`, `expand` | 수직 배치 컨테이너 |
| `grid` | `columns`, `cell_size`, `spacing`, `padding` | 고정 열 그리드 |
| `scroll` | `spacing`, `padding`, `height` | 중첩 스크롤 영역 |

### 2.4 `[widget.<id>]` (위젯)
모든 위젯 공통 속성: `parent`, `type`, `order` (선택), `tooltip` (선택), `width` / `height` (선택), `enable_if` (선택), `visible_if` (선택), `color` / `bg` (시맨틱 토큰 `@color.*` 권장).

| `type` | `emui.conf` 플래그 | 바인딩 C# 타입 | 주요 속성 |
|---|---|---|---|
| `label` | `label` | `string` (선택) | `text`, `style` (`"h1"`/`"h2"`/`"body"`/`"caption"`), `align` |
| `button` | `button` | `[EmuiAction]` | `label`, `icon`, `accent` (`@color.*`) |
| `toggle` | `toggle` | `bool` | `label`, `default` |
| `slider` | `slider` | `float` / `double` / `int` | `label`, `min`, `max`, `step`, `default`, `format`, `scale` (`"linear"`/`"log"`), `math_eval` |
| `input_field` | `input_field` | `string` / 숫자형 | `label`, `placeholder`, `default`, `multiline`, `monospace`, `math_eval` |
| `dropdown` | `dropdown` | `int` / `Enum` / `string` | `label`, `options` (`string[]`), `default` (옵션 인덱스) |
| `multi_dropdown` | `multi_dropdown` | `[Flags] Enum` / `int` | `label`, `options` (최대 32개), `default` (비트마스크) |
| `segmented` | `segmented` | `int` / `Enum` | `label`, `options`, `default` (옵션 인덱스) |
| `color_picker` | `color_picker` | `UnityEngine.Color` / `uint` (RGBA) | `label`, `default` (`"#RRGGBBAA"`), `alpha` |
| `virtual_list` | `virtual_list` | `IEmuiListSource<T>` | `item_height`, `height`, `template` (셀 원형 레이아웃 ID) |
| `separator` | `separator` | (없음) | `thickness`, `color` |
| `card` | `card` | `bool` (선택, `toggleable`일 때) | `title`, `collapsible`, `default_open`, `toggleable`, `default` |

- `label`은 표시 텍스트를 `text`로, 다른 위젯은 자기 앞에 붙는 설명을 `label`로 씁니다.
- **바인딩 타입별 값 매핑**: `dropdown`/`segmented`의 `int`는 옵션 인덱스(0부터), `Enum`은 옵션 i ↔ i번째로 선언된 enum 멤버(개수가 다르면 `EMUI002`), `string`은 옵션의 원본 값(`@key`이면 `@`를 뗀 키)입니다. `color_picker`의 `UnityEngine.Color` 매핑은 Unity 의존 계층(`EMUI.Core`)에서만 생성되며, `EMUI.Format`은 RGBA `uint`로만 다룹니다.
- **`virtual_list` 템플릿**: `template`은 `parent = "template"`인 `[layout.<id>]`를 가리킵니다. 템플릿 레이아웃은 마운트되지 않고 셀 원형으로만 쓰입니다.

### 2.5 부모·형제 순서 규칙
- `parent`는 `"root"`, 다른 `layout.<id>`, 또는 컨테이너 위젯 `card`의 ID입니다(정의 순서는 무관). 그 밖의 위젯을 부모로 지정하거나, 없는 부모·트리 순환이 있으면 `EMUI005`.
- **형제 순서**: 같은 부모를 가진 노드는 `(order, 소스 위치)` 오름차순으로 배치합니다. `order`는 선택 정수이며 생략 시 `0`입니다. 따라서 `order`를 하나도 쓰지 않으면 **파일에 등장한 순서**(layout·widget 섹션을 가로질러)가 그대로 화면 순서가 됩니다.

---

## 3. 조건식 문법 (`enable_if` / `visible_if`)

`enable_if`와 `visible_if`는 다른 위젯의 `id` 값을 참조하는 정적 타입 검증 미니 표현식입니다.

- **연산자 우선순위 (높음 → 낮음)**:
  1. 괄호 `( ... )`
  2. 단항 부정 `!`
  3. 비교 `==`, `!=`, `<`, `<=`, `>`, `>=`
  4. 논리곱 `&&`
  5. 논리합 `||`
- `!`가 비교보다 강하게 결합하므로 `!a == b`는 `(!a) == b`입니다. 비교 결과를 부정하려면 `!(a == b)`처럼 괄호를 씁니다.
- **리터럴**: `true`, `false`, 숫자(`1`, `0.5`), 문자열(`"custom"`).
- **위젯별 식 값 타입**:

| 위젯 | 식에서의 타입 / 값 |
|---|---|
| `toggle` | `bool` |
| `card` (`toggleable = true`) | `bool` (활성 토글 상태) |
| `slider` | `number` (`int` 바인딩이면 정수) |
| `input_field` | `math_eval = true`이거나 `default`가 숫자면 `number`(숫자형), 아니면 `string`. 바인딩 C# 타입은 이 구분과 일치해야 함(`EMUI002`) |
| `dropdown`, `segmented` | `number` — 옵션 인덱스(0부터), 바인딩 C# 타입과 무관 |
| `multi_dropdown` | `number` — 비트마스크 (`==`/`!=`만 허용) |
| `label`, `button`, `separator`, `color_picker`, `virtual_list`, 레이아웃, 토글 불가 `card` | 참조 불가 (`EMUI004`) |

- **타입 규칙**: `number`끼리는 모든 비교 가능(정수는 실수로 승격). `string`과 `bool`은 `==`/`!=`만 가능. `!`, `&&`, `||`의 피연산자와 식 전체 결과는 `bool`이어야 하며, 단독 식별자는 `bool` 타입일 때만 허용(불리언 축약). 정수가 아닌 `number`에 `==`/`!=`를 쓰면 `EMUI018` 경고.
- **예시**:
  - `enable_if = "tgl_enabled"` (불리언 축약)
  - `enable_if = "tgl_enabled && sld_speed >= 1.0"`
  - `visible_if = "dd_mode == 2 || !tgl_enabled"`
- **빌드 타임 검증**: 존재하지 않는 ID, 참조 불가 위젯, 타입 오류, 자기 참조 및 순환 의존성(`A -> B -> A`)은 컴파일 에러(`EMUI004`)로 차단됩니다.

---

## 4. 시맨틱 테마 토큰 (`@color.*`) & 다국어 (`@key`)

### 4.1 표준 시맨틱 테마 토큰
하드코딩 hex 색상 대신 시맨틱 토큰을 사용하면 유저가 전역 테마(Dark / Light / High-Contrast / Custom)를 바꿀 때 모든 모드가 일관되게 전환됩니다. 표준 토큰 ID(`.emuib`에서 사용)는 아래 나열 순서대로 `0`부터 부여합니다.

- 배경/표면: `@color.window_bg`(0), `@color.topbar_bg`(1), `@color.surface`(2), `@color.surface_alt`(3), `@color.control_bg`(4), `@color.control_hover`(5)
- 텍스트: `@color.text`(6), `@color.text_muted`(7), `@color.text_disabled`(8)
- 강조/상태: `@color.accent`(9), `@color.accent_hover`(10), `@color.border`(11), `@color.success`(12), `@color.warning`(13), `@color.danger`(14)

### 4.2 다국어 섹션 (`[i18n.<lang>]`)
- `<lang>`은 소문자 **BCP 47 언어 태그**(`en`, `ko`, `ja`, `zh-cn`, `zh-tw` 등)입니다. 형식이 잘못되면 `EMUI017`.
- 섹션 안의 dotted key(`opt.enabled = "..."`)는 **점을 포함한 하나의 평면 키**(`"opt.enabled"`)로 취급합니다. 한 키가 다른 키의 접두사가 되면(`opt` 와 `opt.enabled` 동시 정의) TOML 상 성립하지 않으므로 `EMUI017`. `color.`로 시작하는 키는 테마 토큰과 겹치므로 금지(`EMUI017`).
- `[window]`, `[layout.*]`, `[widget.*]`의 **문자열 속성값**(배열 원소 포함)이 `@`로 시작하면: `@@`이면 리터럴, `@color.`이면 테마 토큰, 그 외에는 i18n 키 조회입니다. `[meta]`와 `[i18n.*]`의 값에는 적용하지 않습니다.
- 런타임에 현재 언어에 키가 없으면 `default_lang`으로 폴백하며, 그마저 없으면 키 원문(`@key`)을 표시합니다.

---

## 5. 호환성 린터 진단 코드 (`EMUI.Format` / `EMUI.Build` / `EMUI.Generator` / `EMUI Studio` 공용)

각 코드의 기본 심각도는 아래와 같으며, 사용자는 `.editorconfig`(`dotnet_diagnostic.EMUI010.severity = warning` 등)로 바꿀 수 있습니다.

| 코드 | 기본 심각도 | 조건 |
|---|---|---|
| `EMUI000` | Error | TOML 문법 오류 또는 서브셋 밖 구문(인라인 테이블, 테이블 배열, 날짜, 여러 줄/리터럴 문자열, 중복 정의) |
| `EMUI001` | Error | C# `[EmuiBind]`/`[EmuiAction]`/`[EmuiValidate]`/`[EmuiOnChanged]`가 `.emui`에 존재하지 않는 ID를 참조함 |
| `EMUI002` | Error | 바인딩된 C# 프로퍼티/메서드 시그니처가 위젯 타입·허용 시그니처와 호환되지 않음 (Enum 멤버 수와 옵션 수 불일치 포함) |
| `EMUI003` | Error | `.emui`에서 사용한 위젯/시스템이 최종 피처 집합에서 비활성임 — `auto_detect_from_emui = false`이면 항상, `true`이면 해당 항목이 명시적 `false`로 지정된 경우 (`EMUI_CONFIG.md` §1) |
| `EMUI004` | Error | 조건식 오류: 존재하지 않는/참조 불가 ID, 문법·타입 오류, 순환 의존성, 스택 깊이 16 초과, `.emuib` 컴파일 시 조건식 섹션 64 KB 초과 |
| `EMUI005` | Error | 중복 ID(layout·widget 공용), 예약어 ID, 존재하지 않거나 컨테이너가 아닌 `parent`, 트리 순환 |
| `EMUI006` | Error | 지원되지 않는 `[meta].format` 버전 |
| `EMUI007` | Warning | 참조된 `@i18n` 키가 `default_lang` 테이블에 누락됨 |
| `EMUI008` | Warning | 정의된 일부 언어(`[i18n.<lang>]`)에 번역 키가 누락됨 |
| `EMUI009` | Warning | 알 수 없는 시맨틱 테마 토큰 `@color.*` 참조 |
| `EMUI010` | Info | `color`/`bg`/`accent`에 하드코딩 hex 색상 사용 — 시맨틱 테마 토큰 권장 (`color_picker`의 `default`는 대상 아님) |
| `EMUI011` | Warning | `slider`의 `min >= max` 또는 `default`가 `[min, max]` 범위 밖 |
| `EMUI012` | Info | `.emui`에 정의되었으나 C#에서 바인딩되지 않은 대화형 위젯 ID 알림 |
| `EMUI013` | Info | `hub-linked` 모드에서 Host 전역 최적화 옵션(`event_driven_tick`, `shared_resources`)을 지정함 — 무시됨 (`EMUI_CONFIG.md` §5) |
| `EMUI014` | Error | 알 수 없는 위젯/레이아웃 `type` |
| `EMUI015` | Warning | 해당 타입에 없는 속성 (무시됨) |
| `EMUI016` | Error | 필수 섹션·속성 누락(`[window]`, `[meta] id`, 노드의 `type`·`parent`), 속성값 타입 불일치, `dropdown`/`segmented` `default`가 옵션 범위 밖, `int` 바인딩 `slider`의 비정수 `min`/`max`/`step`/`default`, `multi_dropdown` 옵션 32개 초과, `template`이 없는 레이아웃을 가리킴 |
| `EMUI017` | Error | 잘못된 언어 태그, i18n 키 접두사 충돌, `color.`로 시작하는 i18n 키 |
| `EMUI018` | Warning | 조건식에서 정수가 아닌 숫자에 `==`/`!=` 사용 |
| `EMUI019` | Error | `Persist = true` 바인딩이 있으나 `auto_persist` 피처가 비활성 |
| `EMUI020` | Warning | C# 프로퍼티 초기화식이 `.emui`의 `default`와 다름 (`.emui`가 기준) |
| `EMUI021` | Error | `Ids` PascalCase 변환 후 이름 충돌 |

---

## 6. `.emuib` 초경량 바이너리 포맷 명세 (`binary_layout = true`)

엔디언: **Little-Endian**. 모든 오프셋은 파일 시작 기준 바이트 오프셋이며, 섹션은 4바이트 정렬합니다. 로더는 단일 선형 패스로 헤더·테이블을 검증하며 **로드 시 파싱용 할당이 없습니다**. 문자열은 처음 표시될 때 UTF-8에서 1회 디코드해 캐시합니다.

### 6.1 Header (48 Bytes)
| 오프셋 | 크기 | 필드 | 설명 |
|---|---|---|---|
| `0x00` | 4B | `Magic` | `0x45 0x4D 0x55 0x49` (`"EMUI"`) |
| `0x04` | 2B | `FormatVersion` | `uint16` (`1`) |
| `0x06` | 2B | `Flags` | `uint16` (Bit0: HasI18n, Bit1: HasExprBytecode, Bit2: HasColorSection) |
| `0x08` | 2B | `NodeCount` | `uint16` 전체 레이아웃+위젯 노드 수 (템플릿 포함) |
| `0x0A` | 2B | `LangCount` | `uint16` 내장 언어 수 |
| `0x0C` | 4B | `FileSize` | `uint32` 전체 파일 크기 (경계 검사용) |
| `0x10` | 4B | `DocRecordOffset` | `uint32` 문서 레코드 오프셋 (§6.3) |
| `0x14` | 4B | `NodeTableOffset` | `uint32` 노드 테이블 오프셋 (§6.4) |
| `0x18` | 4B | `PropTableOffset` | `uint32` 속성 테이블 시작 오프셋 (§6.5) |
| `0x1C` | 4B | `StringTableOffset` | `uint32` 문자열 테이블 오프셋 (§6.6) |
| `0x20` | 4B | `I18nOffset` | `uint32` i18n 섹션 오프셋 (`0` = 없음) |
| `0x24` | 4B | `ColorOffset` | `uint32` 색상 섹션 오프셋 (`0` = 없음) |
| `0x28` | 4B | `ExprOffset` | `uint32` 조건식 바이트코드 섹션 오프셋 (`0` = 없음) |
| `0x2C` | 4B | `ExprSize` | `uint32` 조건식 섹션 크기 (≤ 65535) |

### 6.2 공용 참조 타입
- **`StrRef` (`uint16`)**: 문자열 테이블 인덱스. `0xFFFF` = 없음.
- **`TextRef` (`uint16`)**: `0xFFFF` = 없음. Bit15 = 0 → 리터럴 문자열 인덱스(0~32766), Bit15 = 1 → i18n 키 인덱스(하위 15비트).
- **`ColorRef` (`uint16`)**: `0xFFFF` = 없음. Bit15 = 0 → 테마 토큰 ID(0~14 표준, 256 이상 사용자 정의 토큰), Bit15 = 1 → 색상 리터럴 인덱스(하위 15비트).

### 6.3 문서 레코드 (32 Bytes) — `[meta]` + `[window]`
`DocIdRef`(StrRef) · `DefaultLang`(uint16, 언어 인덱스) · `TitleRef`(TextRef) · `Width` · `Height` · `MinWidth` · `MinHeight` · `MaxWidth` · `MaxHeight` (각 uint16, `0` = 미지정) · `PadLeft` · `PadTop` · `PadRight` · `PadBottom` · `Spacing` (각 uint16) · `BgRef`(ColorRef) · `WindowFlags`(uint8: Bit0 resizable, Bit1 scroll) · `Reserved`(uint8).

### 6.4 노드 테이블 (`NodeCount × 12B`)
노드는 **전위(pre-order) 순서**로 저장하며, 같은 부모의 형제는 §2.5 순서를 따릅니다. 따라서 런타임은 정렬 없이 순서대로 생성합니다.
- `ushort ParentIndex` (`0xFFFF` = root, `0xFFFE` = template)
- `byte NodeKind` (0 = Layout, 1 = Widget)
- `byte SubType` (`LayoutType` 또는 `WidgetType` enum, §2.3/§2.4 표 순서대로 0부터)
- `ushort IdSlot` (컴파일 타임 생성 정수 ID 슬롯)
- `ushort EnableExprOffset` (`ExprOffset` 기준 상대 오프셋, `0xFFFF` = 없음)
- `ushort VisibleExprOffset` (동일)
- `ushort PropOffset` (`PropTableOffset` 기준, **4바이트 단위**)

### 6.5 속성 테이블
모든 레코드는 **공통 헤더 12B** 뒤에 타입별 필드가 붙고 4바이트로 패딩됩니다.
- 공통 헤더: `TooltipRef`(TextRef) · `Width`(uint16, `0` = auto) · `Height`(uint16) · `ColorRef` · `BgRef` · `Reserved`(uint16)

| 타입 | 공통 헤더 뒤 필드 | 크기 |
|---|---|---|
| `row` / `column` | `Spacing` u16 · `Align` u8 · `Expand` u8 · `Pad` u16×4 | 24B |
| `grid` | `Columns` u16 · `CellW` u16 · `CellH` u16 · `Spacing` u16 · `Pad` u16×4 | 28B |
| `scroll` | `Spacing` u16 · `Height` u16 · `Pad` u16×4 | 24B |
| `label` | `TextRef` · `Style` u8 · `Align` u8 | 16B |
| `button` | `LabelRef`(TextRef) · `IconRef`(StrRef) · `AccentRef`(ColorRef) · pad u16 | 20B |
| `toggle` | `LabelRef` · `Default` u8 · pad u8 | 16B |
| `slider` | `LabelRef` · `FormatRef`(StrRef) · `Flags` u8 (Bit0 log, Bit1 math_eval, Bit2 int) · pad u8×3 · `Min` f64 · `Max` f64 · `Step` f64 · `Default` f64 | 52B |
| `input_field` | `LabelRef` · `PlaceholderRef`(TextRef) · `DefaultRef`(TextRef) · `Flags` u8 (Bit0 multiline, Bit1 monospace, Bit2 math_eval, Bit3 numeric) · pad u8 | 20B |
| `dropdown` / `segmented` | `LabelRef` · `OptionCount` u16 · `Default` u16 · pad u16 · `OptionRef`(TextRef)×N | 20B + 2N (패딩) |
| `multi_dropdown` | `LabelRef` · `OptionCount` u16 · `Default` u32 · `OptionRef`×N | 20B + 2N (패딩) |
| `color_picker` | `LabelRef` · `Flags` u8 (Bit0 alpha) · pad u8 · `Default` u32 (RGBA) | 20B |
| `virtual_list` | `ItemHeight` u16 · `Height` u16 · `TemplateNode` u16 (노드 인덱스) · pad u16 | 20B |
| `separator` | `Thickness` u16 · pad u16 | 16B |
| `card` | `TitleRef` · `Flags` u8 (Bit0 collapsible, Bit1 default_open, Bit2 toggleable) · `Default` u8 | 16B |

### 6.6 문자열 테이블 & 풀
- `uint32 StringCount`, `uint32 Offset[StringCount]` (풀 시작 기준), 이어서 풀.
- 풀 항목: LEB128 `varint` 바이트 길이 + UTF-8 바이트. 동일 문자열은 중복 제거합니다.

### 6.7 i18n 섹션
- `uint16 KeyCount`, `uint16 Reserved`, `StrRef KeyName[KeyCount]` (키 원문, 폴백 표시용, 4바이트 패딩)
- 이어서 언어마다: `StrRef LangTag`, `uint16 Reserved`, `StrRef Value[KeyCount]` (`0xFFFF` = 누락, 4바이트 패딩). 조회는 `(언어 인덱스, 키 인덱스)`로 O(1)입니다.

### 6.8 색상 섹션
- `uint16 LiteralCount`, `uint16 CustomTokenCount`, `uint32 Rgba[LiteralCount]`, `StrRef CustomTokenName[CustomTokenCount]` (토큰 ID = 256 + i).

### 6.9 조건식 바이트코드
식마다 명령어가 이어지고 `OP_RET`로 끝납니다. 노드의 `EnableExprOffset`/`VisibleExprOffset`이 식의 시작을 가리킵니다. 스택은 컴파일러가 타입을 보장하며 최대 깊이는 16입니다.

| 바이트 | 명령어 | 피연산자 | 동작 |
|---|---|---|---|
| `0x01` | `OP_LOAD_BOOL` | `uint16 IdSlot` | 위젯의 `bool` 값을 push |
| `0x02` | `OP_LOAD_NUM` | `uint16 IdSlot` | 위젯의 `number` 값(f64)을 push |
| `0x03` | `OP_LOAD_STR` | `uint16 IdSlot` | 위젯의 `string` 값을 push |
| `0x04` | `OP_PUSH_TRUE` | — | `true` push |
| `0x05` | `OP_PUSH_FALSE` | — | `false` push |
| `0x06` | `OP_PUSH_NUM` | `f64` | 숫자 상수 push |
| `0x07` | `OP_PUSH_STR` | `StrRef` | 문자열 상수 push |
| `0x10`–`0x15` | `OP_EQ`, `OP_NEQ`, `OP_LT`, `OP_LTE`, `OP_GT`, `OP_GTE` | — | 두 값 pop → `bool` push |
| `0x18` | `OP_NOT` | — | `bool` pop → 부정 push |
| `0x19` | `OP_AND` | — | 두 `bool` pop → 논리곱 push |
| `0x1A` | `OP_OR` | — | 두 `bool` pop → 논리합 push |
| `0x1F` | `OP_RET` | — | 스택 최상단 `bool`을 결과로 반환 |
