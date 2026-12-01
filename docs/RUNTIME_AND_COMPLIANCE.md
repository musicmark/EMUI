# Runtime Invariants, Compatibility & Modding Compliance

본 문서는 EMUI가 **MelonLoader (Mono)** 환경에서 안정적으로 동작하기 위한 기술 불변식과, 원문을 확인해 작성한 **7th Beat Games 모딩 규정 검증 체크리스트**(§5), **라이선스 & 출처 관리**(§6)를 정리합니다.

---

## 1. 빌드 타겟 (Mono 단일)

| 구성 | TargetFramework | 참조 어셈블리 |
|---|---|---|
| `Debug` / `Release` | `netstandard2.1` (런타임 프로젝트) / `netstandard2.0` (Roslyn Generator·MSBuild 태스크) | 게임 `Managed/` 직접 참조 + `MelonLoader/net35/MelonLoader.dll` |

- **IL2CPP 제외 근거**: ADOFAI PC 빌드(Unity 6000.3)는 Mono(`MonoBleedingEdge`) 빌드로 `GameAssembly.dll`/`global-metadata.dat`가 없으며, MelonLoader 로그도 `Game Type: MonoBleedingEdge`를 보고합니다. 기존 ADOFAI 모드(예: Harmony Transpiler로 게임 IL을 직접 수정하는 모드)도 Mono 전제로 동작합니다. 또한 7BG 모딩 규정상 모딩은 PC 전용이므로 IL2CPP인 모바일 빌드도 대상이 아닙니다. 따라서 `net6.0`/Il2CppInterop 타겟과 관련 불변식은 범위에서 제외합니다.
- 모든 Unity/MelonLoader/게임 참조 어셈블리는 `<Private>false</Private>`로 설정하여 컴파일 전용으로만 참조하고 절대 재배포하지 않습니다.

---

## 2. Mono 안전 규칙

1. **Unity Mono 미지원 BCL API 금지**: netstandard 참조가 컴파일을 허용하더라도 실제 Unity Mono 런타임에 없는 확장 메서드(예: `System.Linq` 없이 `IReadOnlyList<T>.Contains`를 호출해 `MemoryExtensions.Contains` Span 오버로드로 바인딩되는 문제)는 런타임 `MissingMethodException`을 유발하므로 사용을 금지합니다.
2. **순수 .NET 계층 분리**: `EMUI.Format`, `EMUI.Generator`, 그리고 `EMUI.Core`의 스케줄러/풀링/프로필/Undo/수식 평가 로직은 `UnityEngine.UI`와 분리하여 Unity 플레이어 없이 `dotnet test`로 검증 가능하게 유지합니다.

---

## 3. Unity 6 Mono 런타임 주의사항

1. **참조 어셈블리 버전**
   - Unity 2021.2+ (ADOFAI의 Unity 6 포함) `Managed/` 폴더는 `netstandard 2.1`을 참조하므로 `netstandard2.0` 타겟에서 직접 참조하면 `CS1705`로 실패합니다. EMUI 런타임 프로젝트는 **`netstandard2.1`** 을 타겟으로 해 게임 `Managed/`를 그대로 참조합니다(설치된 Overlayer·O5Kit 1.0도 `netstandard2.1` 빌드). Unity 2021.2 미만 게임은 지원 대상이 아닙니다.
3. **측정 API 제한**
   - Unity Mono에서는 `GC.GetAllocatedBytesForCurrentThread()`가 항상 0을 반환합니다(Phase 0에서 확인). 할당량은 Unity Profiler 또는 `Profiler.GetMonoUsedSizeLong()` 추세로 측정합니다.
4. **종료 시 정리**
   - 게임 종료 중에는 Unity 오브젝트가 모드의 `OnDeinitializeMelon`보다 먼저 파괴될 수 있습니다(Phase 0에서 `O5Window.Dispose` NRE 확인). 정리 단계마다 예외를 격리합니다.
2. **Linear / Gamma 색공간 동등성**
   - `QualitySettings.activeColorSpace == ColorSpace.Linear` 환경에서도 Gamma와 동일한 UI 색상을 유지하기 위해, `Graphic.color`를 변조하지 않고 `Canvas.vertexColorAlwaysGammaSpace`(사용 가능한 경우) 및 `CanvasRenderer.SetColor` 계층에서 보정합니다. Gamma 환경에서는 보정을 건너뜁니다.

---

## 4. 다중 모드 공존 규칙 (단일 Host + 동결 ABI)

Mono는 **동일 단순 이름(`AssemblyName`)의 어셈블리를 프로세스당 1개만 로드**하며, 서명되지 않은 어셈블리는 버전도 구분하지 않습니다. 또한 단순 이름이 다른 두 어셈블리의 같은 이름 타입(예: `IEmuiHost`)은 서로 무관한 타입이므로, 버전별로 Host를 나누면 런처·루트 Canvas·단축키가 버전 수만큼 중복됩니다. EMUI는 이를 피하기 위해 **Host는 하나, 계약은 major 단위로 동결**합니다.

- **어셈블리 식별자는 파일명이 아니라 `<AssemblyName>`**입니다. 파일명과 단순 이름을 항상 일치시킵니다.
- **`EMUI.Bridge.{major}` (`UserLibs/EMUI.Bridge.{major}.dll`)**
  - 같은 major 안의 minor/patch 업데이트는 **추가 전용**입니다: 공개 타입·멤버의 삭제, 시그니처 변경, 의미 변경을 금지하고, 새 기능은 새 인터페이스/새 멤버로만 추가합니다.
  - 따라서 같은 major에서는 **가장 높은 버전 하나만 설치**하면 모든 모드가 동작합니다. 배포 패키지는 기존 파일보다 버전이 낮으면 덮어쓰지 않습니다.
  - 호환되지 않는 변경은 major를 올리고 네임스페이스도 분리합니다(`EMUI.V2.*`). 서로 다른 major의 Bridge는 파일·네임스페이스가 달라 함께 로드될 수 있습니다.
- **`EMUI.Host` (`Mods/EMUI.Host.dll`, 단일 MelonMod)**
  - 파일명에 버전을 넣지 않으며 프로세스당 1개만 존재합니다. 최신 Host가 현재 major 계약을 구현하고, 직전 major는 어댑터로 수용하여 **런처 바·루트 Canvas·`InputRouter`는 항상 하나**로 유지됩니다.
  - 모드는 Host를 동봉하지 않고, 공식 배포 채널의 Host를 의존성으로 안내합니다.
- **버전 협상**
  - 모드는 등록 시 `EmuiModDescriptor.RequiredContract`(major.minor)를 전달합니다.
  - Host/Bridge가 요구 버전보다 낮으면 등록을 거부하지 않고, 해당 모드의 런처 항목에 "EMUI 업데이트 필요"와 요구 버전을 표시하며 MelonLoader 로그에 경고를 남깁니다. 타입 로드 실패로 모드가 죽지 않도록, 새 minor에서 추가된 멤버는 버전 확인 후에만 호출합니다.
- **소스 내장형(LVGL 모드) 격리**: `EMUI.Source`를 직접 컴파일하는 모드는 내부 네임스페이스를 모드 전용으로 격리하고, 공용 `EMUI.Bridge` ABI만 통해 런처 바에 등록합니다. Bridge/Host가 없으면 단독 창으로 폴백합니다(격리 프로브 패턴은 `ARCHITECTURE.md` §2.2).

---

## 5. 7th Beat Games 모딩 규정 검증 체크리스트

> **기준 문서** (2026-12-01 원문 확인):
> - [Modding Rules & Guidelines](https://7thbeat.notion.site/Modding-Rules-Guidelines-892aca420b56481db71f681463c3cc9c)
> - [User-Generated Content Rules](https://7thbeat.notion.site/ugc-rules) (모딩 규정 1번이 준수를 요구)
> - [IP Usage Policy](https://7thbeat.notion.site/ip-policy) — "Making External Tools for the Game" 항목
>
> 이전에 인용하던 `57853a82…` 링크는 내용이 없는 페이지라 위 링크로 교체했습니다.
>
> **표기**: `[설계]` = 설계로 충족(구현 후 검증 필요) / `[구현]` = 구현해야 충족 / `[배포]` = 릴리스 절차에서 확인. 체크박스는 **실제 빌드·릴리스로 확인한 뒤에만** 체크합니다.

| # | 규정 (요지) | EMUI 대응 | 구분 | 확인 |
|---|---|---|---|---|
| 1 | UGC 규정·IP 정책을 위반하는 모드 금지 | 아래 6~8번 항목으로 세분 검증 | — | [ ] |
| 2 | 게임을 어떤 형태로든(전체·일부, 실행 파일·코드·채팅·방송) 재배포 금지 | Unity/ADOFAI/MelonLoader 어셈블리는 `<Private>false</Private>` 컴파일 전용 참조. 저장소·패키지에 게임 바이너리·에셋·디컴파일 코드 미포함. EMUI 에셋은 O5Kit 자체 도형·OFL 폰트만 사용 | [설계]+[배포] | [ ] |
| 3 | 부당한 이점(fair play 훼손) 제공 금지 | 설정 UI 전용. 판정·입력 자동화·입력 주입 기능 없음. 런처·창은 플레이 중에도 열리지만 게임 판정에 개입하지 않음(ARCHITECTURE §5.1) | [설계] | [ ] |
| 4 | 계정 권리(제품·DLC 소유) 우회 금지 / DLC 에셋 사용 시 같은 DLC로 잠금 | 정품·DLC 검사 우회 없음. DLC 에셋을 사용하지 않음(사용 시 동일 DLC 잠금 필요) | [설계] | [ ] |
| 5 | 미공개 콘텐츠(곡·레벨·메커니즘·텍스트 등) 노출 금지 | 게임 데이터 추출·표시 기능 없음. 언어 동기화는 현재 언어 설정값만 조회 | [설계] | [ ] |
| 6 | 모딩은 PC 전용 (모바일 모딩 금지) | PC(Windows) Mono 단일 타겟. 모바일·IL2CPP 빌드 없음 | [설계] | [ ] |
| 7 | 로그 파일(`Player.log` 등)에 "This game is modded" 등으로 modded 표기 | **Host가 초기화 시 1회** `UnityEngine.Debug.Log("[EMUI] This game is modded. EMUI Host {version} loaded.")`를 출력. Host 없이 단독 실행되는 Source-Embedded 모드도 같은 문구를 1회 출력(프로세스당 중복 방지 플래그) | [구현] | [ ] |
| 8 | 모드·로더가 크래시·안정성 문제를 일으킬 수 있음을 안내하고, 게임 업데이트 후 로더 삭제를 권고 | `README.md` "모딩 안정성 안내"에 명시. 릴리스 노트·배포 페이지에도 같은 문구 포함 | [배포] | [ ] |
| 9 | (UGC) 저작권 침해·무단 재업로드·잘못된 크레딧 금지 | O5Kit 기반 코드는 저작권자 허락 또는 LGPL 조건으로만 사용하고 원작자 크레딧 표기(§6). EditorTabLib 코드는 사용하지 않음 | [설계]+[배포] | [ ] |
| 10 | (UGC) AI 생성물은 명확히 고지하고 충분히 검토 | `README.md`에 AI 도구 사용 고지. AI가 작성한 코드·문서는 공개 전 사람이 검토 | [배포] | [ ] |
| 11 | (IP 정책) 게임 메커니즘을 대체·복제하는 도구(오토플레이·게임플레이 복제) 배포 금지, 부가 기능(add-on)은 허용 | 모드 설정 UI 라이브러리로 부가 기능에 해당. 게임플레이 기능 없음 | [설계] | [ ] |
| 12 | 7BG는 재량으로 모드를 내릴 수 있음 / 7BG와 무관·무보증 | `README.md`에 7BG와 무관하며 책임지지 않는다는 문구 포함 | [배포] | [ ] |

**변경 이력**: 기존 체크리스트는 원문을 확인하지 않은 채 6개 항목을 미리 체크해 두었고, 규정 7번(로그 modded 표기)·6번(PC 전용)·UGC의 AI 고지·크레딧 항목이 빠져 있었습니다. 로그 표기는 런타임 동작이므로 "규정 관련 런타임 기능을 넣지 않는다"던 이전 원칙을 "강제 UI 배너만 넣지 않는다"로 고쳤습니다.

---

## 6. 라이선스 & 출처 관리

1. **O5Kit (LGPL-3.0-or-later) 기반 코드**
   - 저작권자: modlist-org 기여자. 커밋 기준 Kkitut(대부분), koren(1건: `Factory/O5FactorySliderInput.cs`, `Input/OS/Impl/MacOsApi.cs`).
   - **현재 결정**: EMUI 전체를 **LGPL-3.0-or-later**로 배포합니다. O5Kit과 같은 라이선스이므로 기반 코드 사용에 별도 허락이 필요 없고, 원작자를 공동 개발자로 크레딧에 표기합니다. O5Kit에서 파생한 파일은 원래 저작권 표기(`Copyright (C) 2026 modlist-org contributors`)를 유지하고 EMUI 저작권 줄을 덧붙입니다.
   - **배포 의무**: EMUI DLL과 함께 `LICENSE`(LGPL-3.0), `COPYING`(GPL-3.0), EMUI 소스 링크를 제공합니다. EMUI를 수정해 배포하면 수정한 소스도 공개해야 합니다. EMUI를 참조만 하는 모드는 자체 라이선스를 쓸 수 있으나, 사용자가 EMUI DLL을 교체할 수 있어야 합니다(별도 DLL로 배포하면 충족).
   - **MIT 전환(보류)**: 추후 MIT로 바꾸려면 기반 코드 저작권자 **전원**의 서면 허락(범위·날짜)을 받아 `THIRD_PARTY_NOTICES.md`에 기록해야 합니다.
2. **제3자 코드**: O5Kit 안의 `UniverseLib` 파생 입력 코드(`Input/O5Input.cs` 등)는 파일 헤더가 **LGPL-2.1-or-later**이므로 LGPL-3.0-or-later로 결합해 배포할 수 있습니다. 원래 헤더를 유지하고 `THIRD_PARTY_NOTICES.md`에 기록합니다. LitMotion/GTweens(MIT)를 쓰게 되면 MIT 고지를 추가합니다.
3. **EditorTabLib**: 라이선스가 표기되지 않아 모든 권리가 유보된 상태로 간주합니다. 설계 아이디어(배포·업데이트·등록 API)만 참고하고 코드·리소스는 사용하지 않습니다.
4. **에셋**: O5Kit 도형·아이콘은 제한 없는 사용이 허용됨(Overlayer 팀 크레딧 표기). SUIT·JetBrains Mono 폰트는 OFL-1.1 원문을 함께 배포하고, 서브셋·수정 시 예약 이름 "SUIT"를 쓰지 않습니다.
5. **참고 저장소 격리**: `repo/`는 `.gitignore`로 EMUI 저장소·릴리스에서 제외합니다.
6. **고지 파일**: 모든 제3자 고지는 루트 `THIRD_PARTY_NOTICES.md`에 모으고 릴리스 패키지에 포함합니다.
