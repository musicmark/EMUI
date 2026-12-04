# Phase 3 결과 — 위젯·생태계 모듈, Bridge 1.1, 소스 내장형 모드

- **일시**: 2026-12-02
- **환경**: ADOFAI 3.4.0 (Unity 6000.3.25f1, Mono) · MelonLoader 0.7.3 · Overlayer 5.9.3 · UMMBridge 함께 설치
- **빌드/테스트**: `dotnet build EMUI.sln -c Release` 오류 0, `dotnet test` 135개 통과 (Format 60, Generator 20, Core 55)
- **버전**: Host 0.3.0, Bridge 계약 1.1

## 구현

| 영역 | 내용 |
|---|---|
| Bridge 1.1 (추가 전용) | `EmuiHotkeys` 중앙 단축키 테이블(`Register`/`Unregister`/`UnregisterAll`, `IsTextInputFocused`). 생성된 디스크립터는 빌드 시점 계약 버전을 고정 (`RequiredContract`). 공개 API 기준선 갱신 (추가만) |
| hotkey_manager | 충돌 감지(런처 단축키 포함, 표기 정규화), 설정 창에서 재지정·해제·기본값 복원 → `host.json`. 겹친 단축키는 실행하지 않고 ⚠ 표시 |
| 입력 차단 (Harmony) | EMUI 입력칸에 포커스가 있을 때만 게임·다른 모드의 키 입력을 막음: `UnityEngine.Input` 키 메서드, ADOFAI `RDInput`·`AsyncInput`, `anyKeyDown`을 쓰는 게임 메서드(호출만 교체). EMUI 자신은 `EmuiRawInput`(Unity 내부 호출)로 읽어 막히지 않음. 대상이 없으면 그 패치만 건너뜀 |
| auto_persist | `Persist = true` 슬롯을 등록 시 `UserData/EMUI/<ModId>/settings.json`에서 불러오고, 값 확정 0.5초 뒤 저장. 형식이 틀리거나 검증에 거부된 값은 건너뜀 |
| i18n | 언어 "자동"일 때 ADOFAI 언어(`RDString.language`, 읽기 전용)를 1초마다 확인해 따라감 (설정에서 끌 수 있음). 고정 언어가 우선 |
| math_eval | 숫자 `input_field`에서 `1+2*PI` 같은 수식 (O5Kit `Evaluator`) |
| card | `collapsible`(기본 false) / `default_open`(기본 true) |
| 테마 | 고대비(High-Contrast) 추가 |
| 창 관리 | 모두 최소화, `unmount_on_close = false`(닫아도 숨김 유지), 창 내용 잘라 내기, 런처를 닫으면 모든 창 숨김 → 다시 열면 같은 위치·앞뒤 순서로 복원, 휠은 커서 아래 맨 앞 창만 스크롤, 새 창은 현재 창에서 한 칸 비켜 열림, 런처 단축키 기본값 `Ctrl+G` (게임 단축키와 겹치지 않음) |
| 창별 중첩 Canvas | 창마다 정렬 재정의 Canvas + GraphicRaycaster, 앞뒤 순서에 맞춰 sortingOrder 관리 (맨 앞 32766, 팝업 레이어 32767). 툴팁·색 선택 팝업은 팝업 레이어 |
| source-embedded | `src/EMUI.Source`: O5Kit 사본(켠 위젯 파일만) + `.emui` 해석·창 구성(위젯 분기 `#if EMUI_USE_*`) + 런타임을 모드 전용 이름공간으로 모드 DLL에 컴파일. Host가 있으면 런처에 합류(Bridge를 실행 중 찾아 Reflection.Emit 어댑터로 등록), 없으면 단독 창(`Ctrl+Shift+M` 등). `bundled_fonts`(기본 false)로 번들 폰트 포함 여부 선택 |
| 게임 API 검사 | 테스트가 EMUI 런타임 DLL의 netstandard 참조(형식·멤버·매개변수 수)를 게임 `Managed/`의 실제 어셈블리와 대조 |
| 샘플 | `EMUI.Sample.Embedded`(minimal, 배포), `EMUI.Sample.EmbeddedFull`(크기 비교 전용), `EMUI.Sample.NeedsNewer`(계약 1.9 요구), SpeedMod에 단축키 |

## 수동 테스트에서 찾아 고친 문제
- 툴팁이 한 번도 뜨지 않았음: O5Kit 툴팁은 `Tooltip.Initialize`가 필요한데 Phase 2에서 빠져 있었음.
- `.emui`의 `color_picker`가 열자마자 오류 카드로 바뀜: O5Kit 필수 옵션 `CanvasRect`를 넘기지 않았음.
- 텍스트가 창 밖으로 튀어나옴, 런처를 닫아도 다른 창이 남음, 다시 열 때 앞뒤 순서가 바뀜, 겹친 뒤 창까지 스크롤됨, 새 창이 런처 위에 겹쳐 열림 → 위 "창 관리"대로 수정.
- 빌드 산출물(O5Kit 사본·아이콘 폰트)이 `obj`가 아니라 소스 폴더에 생성되던 문제 (`$(IntermediateOutputPath)`를 프로젝트 본문에서 읽음) → 타깃 안으로 이동.

## 인게임 검증 (자동, `--emui-open-all --emui-phase3-test --emui-perf`, `--emui-embedded-test`)

| 항목 | 결과 |
|---|---|
| 입력 차단 | 패치 29개 설치, 강제 차단 2초 동안 게임 입력 호출 약 2.3만~3.1만 건 차단, 해제 후 0건 |
| 단축키 충돌 | 같은 조합 등록 시 양쪽 ⚠, 하나 해제 시 해소 |
| auto_persist | 값 저장 → 다음 실행에서 `restored 3 saved values` |
| 모두 최소화 / 런처 닫기 | 보이는 창 12 → 0 → 12, 위치·앞뒤 순서 유지, 숨김 중 틱 생략 |
| 중첩 Canvas | 겹친 지점 클릭이 맨 앞 창으로, 순서를 바꾼 뒤에도 맞음. 휠은 맨 앞 창만 |
| 계약 1.0/1.1 공존 | Bridge 1.0으로 빌드한 DummyA가 1.1 Host에서 그대로 등록·열림. 1.9 요구 모드는 "EMUI 업데이트 필요" |
| hub-linked + source-embedded 공존 | 같은 런처에 SpeedMod(hub-linked)와 Embedded Sample이 함께 등록·열림 (창 12개) |
| source-embedded 단독 | EMUI(Host·Bridge·Core)를 모두 뺀 상태에서 `mode=standalone`, 창 구성 성공 (GameObject 24개). 다른 모드의 형식 스캔 경고 없음 |
| 유휴 성능 | 창 12개 0.0078~0.0081 ms/프레임 (Phase 2: 0.0046, 목표 0.1 미만) |

## 완료 기준 대비

| 기준 | 상태 |
|---|---|
| ~~Source-Embedded Minimal DLL ≤ Full의 50%~~ | **기준 폐지 (2026-12-05)**, 측정값만 기록: 처음 Minimal 376 KB / Full 454 KB = 83%. 이월 작업 후 Minimal **278 KB** (트윈 엔진 제외 + `.emuib`로 해석기 제외) / Full 436 KB = **64%**. 아래 "이월 항목 완료" 참고 |
| Hub-Linked: 미선언 모듈 미활성화 + 메모리 차이 | **충족**: 등록 로그에서 모드가 선언한 모듈만 활성 목록에 추가됨을 확인. 메모리 차이: SpeedMod만(활성 모듈 15개) vs SpeedMod + Showcase(`rich`, 22개), 시작 15초 뒤 GC 후 관리 힙 3회씩 측정 → 109.4~111.7 MB vs 108.6~109.2 MB로 **차이가 실행 간 편차(약 2 MB) 안**. Host가 위젯 코드를 이미 모두 포함하므로 활성화는 목록 관리일 뿐이라 예상과 같음 |
| Hub-Linked와 Source-Embedded가 한 런처에 공존 | 충족 |
| Bridge minor 1.0/1.1 공존 + 높은 요구 버전 표시 | 충족 |

## 미완료·제약
- `EMUI.Controls` / `EMUI.Systems`를 별도 어셈블리로 나누지 않았습니다. 위젯은 O5Kit(EMUI.Core), 시스템은 Host(`Systems/`, `Logic/`)에 있습니다.
- UMM 창이 열려 있으면 UMMBridge의 전체 화면 차단막(sortingOrder 32767)이 EMUI 창보다 먼저 클릭을 받습니다 (Phase 2와 같음, UMM 창을 닫으면 해소).
- 입력 차단 패치는 `Input.anyKeyDown`(Unity 내부 호출)을 직접 막지 못해, 이를 쓰는 게임 메서드 4곳만 호출을 바꿉니다. 게임 업데이트로 다른 곳이 생기면 그 입력은 막히지 않습니다.
- `.emuib`는 원문 `.emui`와 크기가 비슷합니다 (±3%). 이득은 해석기 제거와 로드 단계 생략입니다.
- `virtual_list` 셀 안의 값 변경은 `undo_redo` 기록 대상이 아닙니다 (항목 원본이 `Changed`로 알림).
- NuGet 패키지는 로컬 피드로만 검증했습니다 (nuget.org 게시 안 함).

---

## 이월 항목 완료 (2026-12-05)

- **빌드/테스트**: 오류 0, `dotnet test` 170개 통과 (Format 76, Generator 20, Core 74). Bridge 공개 API 기준선 갱신 (추가만: `IEmuiListItem`, `IEmuiBinaryWindow`, `Minor = 2`)
- **버전**: Host 0.4.0, Bridge 계약 1.2

| 항목 | 내용 |
|---|---|
| 열린 창 틱 0회 | 입력(커서 이동·버튼·휠·키·입력칸 포커스·화면 크기·창 순서 변경)이 있은 뒤 0.5초 동안만 `O5Object.TickAll`. O5Kit 컨트롤 틱은 모두 입력 처리용(드롭다운 키, 슬라이더 휠, 입력칸, 색 선택 팝업 위치)이라 입력이 없을 때 건너뛰어도 동작이 같음. 툴팁·도형은 매 프레임. 게임 창에 포커스가 없을 때 커서가 지나가는 것은 입력이 아님 |
| 할당 | 매 프레임 LINQ·박싱 제거 (열린 창 수 세기 반복문, 게임 언어 enum을 `DynamicMethod` int 읽기로 박싱 없이 확인) |
| `tween` 옵션 | Host: EMUI 설정 "애니메이션" → `AnimationSpeed` 1/0. source-embedded에서 `tween`이 꺼져 있으면 VendorO5Kit `--no-tween`으로 트윈 엔진 연결을 빼고 즉시 적용 |
| `virtual_list` | 셀 풀링: 콘텐츠 높이 = 항목 수 × 항목 높이, 보이는 셀만 만들어 위치를 옮겨 재사용. 원본 `Changed` 또는 스크롤 때만 다시 맞춤. Bridge 1.2 `IEmuiListItem`으로 셀 값 바인딩. Host에 합류한 source-embedded 모드의 사본 형식도 이름으로 찾아 지원 |
| `undo_redo` | 창별 100단계, 확정된 변경만 기록, 묶음 단위. `Ctrl+Z` / `Ctrl+Y`·`Ctrl+Shift+Z`. 커서 아래 undo 창 위에서 Ctrl을 누르는 동안 게임 입력 차단 (레벨 에디터 Ctrl+Z와 겹치지 않게) |
| `profiles` | 창 위쪽 프로필 바 (선택·새로·저장·삭제·내보내기/가져오기 = 클립보드 JSON), `UserData/EMUI/<ModId>/profiles/<이름>.json`. 불러오기는 undo 한 묶음 |
| `.emuib` (`binary_layout`) | FORMAT §6 v1 인코더(Generator가 빌드 때 실행)·디코더. Host와 source-embedded 런타임이 해석·검증 없이 읽고, BridgeJoin 어댑터도 `IEmuiBinaryWindow`를 넘김. source-embedded면 `EmuiLoader`·`TomlParser`·`EmuiConfig`를 DLL에서 뺌 |
| NuGet | `packaging/EMUI` → `EMUI.<버전>.nupkg` (1.1 MB). 저장소 밖 임시 프로젝트 2개(hub-linked + `.emuib`, source-embedded + `.emuib`)를 로컬 피드로 빌드: 오류·경고 0, embedded 출력은 Bridge 미참조·TOML 파서 없음, hub 출력은 Bridge 참조·`IEmuiBinaryWindow` 구현 |
| 샘플 | `EMUI.Sample.Showcase` (hub-linked, `rich`, `binary_layout`): 항목 1000개 `virtual_list`, 프로필, undo |

### 크기 (source-embedded, 번들 폰트 제외)

| 단계 | Minimal (`EMUI.Sample.Embedded`) |
|---|---|
| Phase 3 측정 | 380,416 B |
| + `tween` 꺼짐 시 트윈 엔진 제외 | 305,152 B |
| + `binary_layout` (해석기 제외) | **284,672 B** |

Full(`EmbeddedFull`, 모든 위젯·시스템): 446,464 B → Minimal은 Full의 64%.

### 인게임 검증 (자동, `--emui-open-all --emui-perf --emui-ext-test`)

| 항목 | 결과 |
|---|---|
| `virtual_list` | 항목 1000개에 셀 6개 풀, 창 전체 GameObject 183개. 500번째로 스크롤하면 "항목 501..506" 표시 |
| `undo_redo` | 60 → 70 → 80, 되돌리기 70 → 60, 다시 실행 70 |
| `profiles` | 저장 → 값을 77로 바꾼 뒤 불러오기 → 60, 불러오기 되돌리기 → 77 |
| 유휴 (창 4개 열림, 60초 입력 없음) | 컨트롤 틱 **0회** / 8,992프레임, EMUI 힙 증가 20 KB (약 2.3 B/프레임, GC 없는 프레임 기준) |
| 애니메이션 끔 | 1초 트윈이 7 ms(다음 프레임)에 완료 |
| `.emuib` | Showcase(hub-linked)·Embedded Sample(source-embedded, Host 합류)이 `.emuib`로 등록·열림 (`Source`가 빈 문자열이라 원문 경로로는 열 수 없음) |

### 수동 테스트에서 찾아 고친 문제
- 런처 모드 줄의 "열기" 버튼 폭이 이름 길이에 따라 달라지고 줄끼리 겹침 → 이름이 남는 폭을 쓰고 버튼은 고정 폭, 줄 높이는 테마 컨트롤 높이.
- 프로필 바 버튼 글자가 줄바꿈됨 → 두 줄(선택 / 동작 버튼 같은 폭)로 나누고 창 언어에 맞춰 한국어·영어 표시.
- `virtual_list` 셀이 컨트롤보다 낮아 겹침 → `item_height` 최솟값 = 컨트롤 높이 + 4px.

