# Phase 1 결과 — 포맷 & 컴파일러 기반

- **일시**: 2026-12-01
- **빌드/테스트**: .NET SDK 9.0.101, `dotnet build EMUI.sln -c Release`, `dotnet test EMUI.sln -c Release`
- **결과**: 테스트 80개 전부 통과 (`EMUI.Format.Tests` 60, `EMUI.Generator.Tests` 20)

## 산출물

| 프로젝트 | 대상 | 내용 |
|---|---|---|
| `src/EMUI.Format` | netstandard2.0 | TOML 1.0 서브셋 파서(소스 순서 보존), `.emui` 모델·트리(형제 순서 `(order, 소스 위치)`), 조건식 파서·타입 검사기, 린터(EMUI000·004~011·014~018), `emui.conf` 해석기(3-상태 병합, 프리셋, csproj 덮어쓰기, 자동 감지, EMUI003·013), `emui.resolved.json` |
| `src/EMUI.Build` | netstandard2.0 MSBuild 태스크 | `ResolveEmuiFeatures` + `build/EMUI.Build.targets`: `CoreCompile` 전 피처 확정, source-embedded만 `DefineConstants`, `*.emui`·resolved JSON을 `AdditionalFiles`로 등록. `TaskHostFactory`로 DLL 잠금 방지 |
| `src/EMUI.Generator` | netstandard2.0 Roslyn 증분 생성기 | `[EmuiWindow]` → `Ids`, `IEmuiGeneratedWindow` 구현(슬롯별 Get/Set, 검증 롤백, 변경 알림, Invoke, IsEnabled/IsVisible), `.emui` 기준 `ResetAllToDefaults()`, `OnDynamicBind`, 디스크립터(피처 선언 + 창별 최적화 힌트). 진단 EMUI001·002·012·019·020·021 |
| `src/EMUI.Bridge` (추가) | | `EMUI.Attributes.*` 어트리뷰트, `IEmuiGeneratedWindow`, `EmuiBindContext`, `IEmuiListSource<T>`, `EmuiModDescriptor.Features`/`Hints` (계약 1.0에 추가만 함) |
| `samples/EMUI.Sample.Settings` | | `spec/examples`의 `settings.emui` + `emui.conf` + ARCHITECTURE §4 예시 클래스를 실제 MSBuild 태스크·생성기로 빌드 (게임 불필요) |
| `spec/test-vectors/` | | `format/*.emui` 27개(첫 줄 `# expect:`), `generator/speedmod.g.cs` 스냅샷 |

`EMUI.Format` 소스는 `EMUI.Build`와 `EMUI.Generator`에 그대로 링크되어, 분석기/태스크가 별도 의존 DLL 없이 로드됩니다. 두 계층이 항상 같은 해석 결과를 냅니다.

## 완료 기준 확인

| 기준 | 결과 | 근거 |
|---|---|---|
| EMUI000~021 각각 발생·미발생 테스트 | 통과 | 포맷 코드: 테스트 벡터(+ 전 코드 커버리지 검사 테스트), 설정 코드(003·013): `ConfigTests`, 바인딩 코드(001·002·012·019·020·021): `BindingDiagnosticTests`. 미발생: `valid_*` 벡터·예제·`Clean_binding_has_no_diagnostics` |
| 예제가 진단 0건(Info 제외) + 형제 순서 = 파일 순서 | 통과 | `ExampleTests` |
| 생성 코드 스냅샷 | 통과 | `Generated_code_matches_snapshot` (`EMUI_UPDATE_SNAPSHOTS=1`로 갱신) |
| *(추가)* 생성 코드 실제 동작 | 통과 | 생성 어셈블리를 메모리에 로드해 검증 롤백, 변경 알림, enum/flags/string 옵션 매핑, 조건식, 초기화, 범위 밖 거부 확인 |
| *(확장)* `.emuib` 라운드트립 | 통과 (Phase 3에서 구현) | `EmuibTests`: 오류 없는 모든 샘플·예제·테스트 벡터를 인코드→디코드해 트리·속성·조건식·i18n이 같고, 다시 쓰면 같은 바이트 |

## 구현 중 확정한 세부 사항
- `input_field`는 `math_eval = true`이거나 `default`가 숫자면 숫자형으로 판정합니다 (바인딩 타입과 불일치 시 EMUI002).
- 바인딩되지 않은 값 위젯은 생성된 private 필드에 `.emui` default로 보관되어, 조건식이 C# 바인딩 여부와 관계없이 동작합니다.
- EMUI016은 필수 섹션·속성 누락(`[window]`, `[meta] id`, `type`, `parent`)도 포함합니다.
- `.emui` 문법·린트 진단은 `EMUI.Build`가, C# 바인딩 진단은 `EMUI.Generator`가 보고해 중복되지 않습니다. 생성기는 `.emui`에 오류가 있으면 코드를 만들지 않습니다.
- `Microsoft.Build.Utilities.Core`는 알려진 취약점이 없는 17.11.48을 컴파일 전용으로 참조합니다.

## 다음 (Phase 2)
- Host가 `IEmuiGeneratedWindow` + `.emui` 원문으로 창을 구성하는 런타임 빌더 (현재 Host는 Phase 0 최소 위젯 API만 사용).
- 디스크립터의 `Features`로 Host 모듈 지연 활성화, `Hints`로 창별 최적화 적용.
