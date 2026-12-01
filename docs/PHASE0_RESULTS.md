# Phase 0 결과 — 워킹 스켈레톤

- **일시**: 2026-12-01
- **환경**: ADOFAI 3.4.0 (Steam `alpha` 브랜치, Unity 6000.3.25f1, Mono) · MelonLoader 0.7.3 · 함께 설치된 모드: Overlayer 5.9.3(O5Kit 1.0 사용), ADOFAI_Renderer, ADOFAI_yt_dlp, Quartz
- **빌드**: .NET SDK 9.0.101, `dotnet build EMUI.sln -c Release`

## 구성

| 산출물 | 배포 위치 | 내용 |
|---|---|---|
| `EMUI.Bridge.1.dll` | `UserLibs/` | 계약 1.0: `EmuiRegistry`(로드 순서 무관 등록), `EmuiModDescriptor`(`RequiredContract`), `IEmuiWindowProvider`, 최소 위젯 API(`Toggle`, `Button`) |
| `EMUI.Core.dll` | `UserLibs/` | `external/O5Kit`(a4b9f75, v1.1.0) 소스를 별도 어셈블리로 컴파일 |
| `EMUI.Host.dll` | `Mods/` | 단일 Host: 런처 창, 모드 창(열 때 생성·닫을 때 정리), 콜백 예외 격리, modded 로그, `--emui-perf` 성능 로그 |
| `EMUI.Sample.DummyA/B.dll` | `Mods/` | Bridge만 참조하는 더미 모드 2개 (B는 예외 격리 시험용 버튼 포함) |

## 결과

| 항목 | 결과 | 근거 |
|---|---|---|
| 단일 런처에 두 모드 등록 | 통과 | 로그: `Host 0.1.0 ready` → `Registered 'emui.sample.dummy_a'`, `'emui.sample.dummy_b'` |
| Overlayer(O5Kit 1.0)와 공존 | 통과 | 같은 프로세스에서 충돌·예외 없음. EMUI.Core는 별도 어셈블리라 `TickAll` 등 정적 상태를 공유하지 않음 |
| `Player.log` modded 표기 | 통과 | `[EMUI] This game is modded. EMUI Host 0.1.0 loaded.` |
| 런처 열기·모드 창 동작·드래그·닫기 | 통과 | 수동 테스트 (사용자 확인) |
| 예외 격리 (Dummy B "Throw") | 통과 | 수동 테스트 (사용자 확인) |
| 레벨 플레이 중 동작 | 설계 변경 | 처음에는 플레이 중 차단을 구현했으나 동작하지 않았고, **플레이 중에도 동작하는 것이 의도된 동작**으로 결정되어 차단 기능을 제거 |
| 게임 종료 시 정리 | 수정 후 통과 | 1차: 종료 중 `O5WindowManager.Dispose` NRE로 "Melon failed to deinitialize" → 정리 단계별 예외 격리로 수정. 2차(정상 종료): 오류 없이 종료, Unity가 먼저 파괴한 오브젝트 3건은 건너뜀 로그만 남음 |

## 성능 기준선 (`--emui-perf`, 10초 평균, 프레임당 EMUI `OnUpdate` 시간)

| 상태 | avgUpdateMs |
|---|---|
| 창 0개 (런처 닫힘), 메뉴 화면 | 0.0018 ~ 0.0021 |
| 창 3개 (런처 + Dummy A + Dummy B), `--emui-open-all` | 0.0012 (안정화 후), 0.0048 (창 연 직후 구간) |

- 첫 프레임은 폰트·셰이프 로드로 25~49 ms (1회성).
- 측정 인자: `--emui-perf`(10초 평균 로그), `--emui-open-all`(시작 5초 후 런처·모든 모드 창 자동 열기).
- **할당량**: Unity Mono에서 `GC.GetAllocatedBytesForCurrentThread()`는 첫 프레임에도 0을 반환해 측정에 쓸 수 없음 → Profiler 기반 측정으로 대체 (`RUNTIME_AND_COMPLIANCE.md` §3).

## 확인된 결정·변경 사항
- 런타임 프로젝트 타겟을 `netstandard2.1`로 확정 (게임 `Managed/`가 netstandard 2.1을 참조, 설치된 Overlayer·O5Kit 1.0도 동일).
- O5Kit 1.1은 C# `field` 키워드를 써서 .NET 9 SDK에서는 `LangVersion=preview`가 필요. 아이콘 폰트 생성기(원본 net10.0)는 `tools/IconFontGen`(.NET 9 래퍼)로 빌드.
- O5Kit의 UniverseLib 파생 입력 코드는 LGPL-2.1-or-later라 EMUI(LGPL-3.0-or-later)에 포함 가능 → 포함, `THIRD_PARTY_NOTICES.md` 기록.
- 런처·창은 레벨 플레이 중에도 동작 (게임플레이 보호 제거).

## 남은 일 (Phase 1 이후)
- 창 10개 기준선은 더미 모드가 2개뿐이라 미측정 → Phase 2에서 창 다중 생성 테스트 모드로 측정.
