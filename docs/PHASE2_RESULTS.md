# Phase 2 결과 — 코어 런타임 & 중앙 허브

- **일시**: 2026-12-01
- **환경**: ADOFAI 3.4.0 (Unity 6000.3.25f1, Mono) · MelonLoader 0.7.3 · Overlayer 5.9.3 함께 설치
- **빌드/테스트**: `dotnet build EMUI.sln -c Release` 오류 0, `dotnet test` 106개 통과 (Format 60, Generator 20, Core 26)
- **패키지**: `tools/pack.ps1` → `artifacts/EMUI-0.2.0.zip` (`Mods/EMUI.Host.dll`, `UserLibs/EMUI.Bridge.1.dll`, `UserLibs/EMUI.Core.dll`, `licenses/`, `README.txt`)

## 구현

| 영역 | 내용 |
|---|---|
| `.emui` 런타임 창 구성 | `GeneratedWindowProvider` / `RegisterWindow()`로 등록된 `[EmuiWindow]` 창을 Host가 `IEmuiGeneratedWindow.Source`(+ `EMUI.Format` 링크)로 해석해 O5Kit 컨트롤로 구성. 레이아웃 row/column/grid/scroll, 위젯 label/button/toggle/slider/input_field/dropdown/segmented/multi_dropdown/color_picker/separator/card. 값 확정 시 `Set*` → 거부되면 롤백 표시 → 모든 값·`enable_if`/`visible_if` 재적용. i18n 텍스트(언어 설정, default_lang 폴백), 정적·동적 툴팁(`EmuiBindContext`), `@color.*` 토큰 → O5Theme 색 |
| 창 관리 | 스마트 캐스케이드 배치·경계 클램핑(`Logic/WindowPlacement`), 마우스를 누른 위치의 맨 위 EMUI 창을 앞으로 가져오고 포커스 지정(제목줄·컨트롤 클릭 포함), `ESC`로 포커스된 EMUI 창만 닫기, 런처의 모두 닫기·계단식·바둑판·위치 초기화 |
| 예외 격리 | 모드 예외(Build·콜백·조건 평가·툴팁)는 해당 창만 에러 카드(다시 시도·오류 복사)로 전환. 창별 중첩 `Canvas`(`Hints.SubCanvasPerWindow`)는 클릭 판정 순서 문제로 꺼 두고 Phase 3로 이월 (아래 참고) |
| 지연 마운트 | 창을 열 때 생성, 닫을 때 파괴 + `OnClosed` |
| 지연 모듈 활성화 | 디스크립터 `Features`를 처음 선언한 모드가 등록될 때 활성 목록에 추가 (로그·프로파일러에 표시) |
| 이벤트 기반 틱 | 열린 EMUI 창이 없으면 컨트롤 틱(`TickAll`·셰이프·툴팁)을 건너뜀 (전역 설정 `event_driven_tick`) |
| 런처 | 검색, ★ 고정(설정에 저장), 열림 ●·오류 ⚠·업데이트 필요 표시 |
| 전역 설정 창 | UI 배율, 테마(다크/라이트/Overlayer, 바꾸면 열린 창을 같은 위치·크기·순서로 재구성), 언어, 런처 단축키(`Ctrl+Shift+F10` 형식), 유휴 틱 생략, 개발자 모드 → `UserData/EMUI/host.json` |
| 개발자 모드 | 프로파일러 창(열린 창 수, 프레임당 EMUI 시간, 틱 생략 비율, 활성 모듈, 창별 GameObject·컨트롤 수), 핫리로드(`UserData/EMUI/HotReload/<ModId>.emui` 감시, 0.3초 디바운스, 호환 검사) |
| Bridge | `GeneratedWindowProvider`, `RegisterWindow()` 확장 메서드 추가. 공개 API 기준선 `api/EMUI.Bridge.1.txt` + 삭제·변경 차단 테스트 |
| 샘플 | `EMUI.Sample.SpeedMod`(실제 `.emui` 생성 창), `EMUI.Sample.Stress`(창 7개) |

## 인게임 검증 (자동 실행, `--emui-perf --emui-open-all`)

| 항목 | 결과 | 근거 (MelonLoader 로그) |
|---|---|---|
| 로드·등록 | 통과 | Host 0.2.0 ready, 등록 10건 (`.emui` 창 1 + Phase 0 방식 9), SpeedMod 등록 시 모듈 11개 지연 활성화 |
| 다중 창 동시 열기 | 통과 | `opened launcher + 10 mod windows`, 오류 없음 |
| 창 12개(런처·프로파일러 포함) 유휴 성능 | **0.0046 ms/프레임** (목표 0.1 ms 미만 충족) | 창을 연 직후 10초 평균 0.040 ms → 0.010 → 0.0046 |
| 열린 창 0개 유휴 | 컨트롤 틱 0회 | `skippedTicks=2817/2817`, `2204/2204`, 0.002~0.003 ms/프레임 |
| 핫리로드 (호환 변경: 제목) | 통과 | `Hot reloaded 'com.example.speedmod'` (열린 창을 같은 위치에 재구성) |
| 핫리로드 (비호환: 위젯 추가) | 거부 | `Hot reload 거부: 추가: tgl_new → 리빌드 필요` |
| 테마 전환 (`--emui-theme-test`, 창 12개) | 통과 | 라이트·Overlayer·다크 각각 `windows=12 panelMatches=12`, 포커스 유지 |
| 정상 종료 | 통과 | "Melon failed to deinitialize" 없음, 이미 파괴된 오브젝트 정리만 건너뜀 |

## 완료 기준 대비

| 기준 | 상태 |
|---|---|
| Release 빌드 + ADOFAI 로드 | 충족 |
| 더미 모드 3개 동시 열기 + 드래그/포커스/닫기/예외 격리 | 충족 (열기는 자동, 드래그·클릭 시 앞으로·ESC·설정 창·테마 전환은 수동 확인) |
| 창 3개 60초 유휴 시 EMUI 틱 0회 | **부분 충족**: 창이 하나도 없으면 0회. 창이 열려 있으면 O5Kit 컨트롤이 매 프레임 `Tick()`을 돌며(애니메이션·호버 처리), 비용은 창 12개에서 0.005 ms/프레임. 열린 창의 틱까지 0으로 만들려면 O5Kit 틱 구조 변경이 필요해 Phase 3로 넘김 |
| EMUI 어셈블리 GC 할당 0 B | **미측정**: Unity Mono에서 할당 API가 0만 반환. Unity Profiler 연결 측정 필요 |
| 창 10개 유휴 0.1 ms 미만 | 충족 (0.0046 ms) |

## 수동 테스트에서 찾아 고친 문제
- **클릭해도 창이 앞으로 오지 않고 ESC 대상이 바뀌지 않음**: 창별 중첩 `Canvas` + `GraphicRaycaster`가 창 간 클릭 판정 순서를 깨뜨렸고, O5Kit의 `Focused` 이벤트는 창 빈 배경을 눌렀을 때만 발생. 중첩 Canvas를 끄고, 마우스를 누를 때 Host가 직접 맨 위 창을 찾아 앞으로 가져오도록 수정.
- **설정 창의 테마 선택이 정사각형으로 찌그러짐**: O5Kit `Segmented`·`ColorPicker`는 부모 레이아웃 그룹에 크기를 맡기는데 `Row` 안에 넣었음. 레이아웃 그룹에 직접 생성하도록 수정 (`.emui`의 `segmented`·`color_picker` 포함).
- **테마를 바꿔도 일부만 바뀜**: O5Kit `SetTheme`은 컨트롤만 다시 칠하고 창 배경·제목줄·텍스트·카드는 그대로. 테마 변경 시 열린 창을 다시 만들도록 수정 (모드의 `OnClosed`는 부르지 않음).
- 참고: 같은 환경에서 보인 Overlayer 오류(`Method not found: ... O5KitAdapters.get_Ctx()`)는 EMUI를 빼도 재현되어 EMUI와 무관. Overlayer 5.9.3 본체와 예전 `Overlayer.Module.*` DLL의 버전 불일치로 보임. EMUI.Core의 `EMUI.O5Kit.*` 네임스페이스 분리는 예방 조치로 유지.

## 미완료·제약 (Phase 3로 이월)
- 창별 중첩 `Canvas` 격리 (정렬 순서 직접 관리 방식으로 재도입).
- 게임 `Managed/`에 실제 존재하는 BCL API만 쓰는지 자동 검증 (현재는 인게임 로드·실행으로만 확인).
- `card`의 `collapsible`/`default_open` (O5Kit 카드에 접기 없음), `input_field`의 `math_eval`, `virtual_list`, High-Contrast 테마, ADOFAI 언어 자동 동기화.
- `Hints.UnmountOnClose = false`(닫을 때 숨김 유지)와 `ObjectPool` 힌트는 아직 무시하고 항상 파괴합니다.
- "모두 최소화"는 미구현.
- MelonLoader에는 `Repository.json` 같은 자동 업데이트가 없어, 배포는 `tools/pack.ps1` zip으로 대신합니다.
