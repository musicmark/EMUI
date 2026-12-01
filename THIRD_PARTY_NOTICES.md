# Third-Party Notices

EMUI 릴리스 패키지에 포함되거나 EMUI 소스가 기반으로 삼은 제3자 저작물 목록입니다. 릴리스 시 이 파일과 각 라이선스 원문을 함께 배포합니다.

> 상태 표기: **확정** = 사용·고지 방식 결정됨 / **조건부** = 허락·결정 대기

## O5Kit — 확정
- 출처: https://github.com/modlist-org/O5Kit
- 저작권: Copyright (C) 2026 modlist-org contributors (주 기여자: Kkitut; 기여자: koren)
- 라이선스: LGPL-3.0-or-later — EMUI도 같은 라이선스로 배포
- 사용 범위: `external/O5Kit` 서브모듈(커밋 `a4b9f75`, v1.1.0) 소스를 `EMUI.Core.dll`로 컴파일. 원본 파일과 저작권 표기를 수정 없이 사용.
- 크레딧: O5Kit 원작자를 EMUI 공동 개발자로 표기.
- MIT 재라이선스 허락 기록: _(보류 — 전환 시에만 필요)_

## O5Kit 번들 아트워크 (도형·아이콘) — 확정
- 출처: `O5Kit/src/O5Kit/Asset/Image`, `O5Kit/src/O5Kit/Asset/Icons` (Overlayer 팀 제작)
- 조건: 제한 없는 사용·수정·재배포 허용 (`O5Kit/src/O5Kit/Asset/NOTICE.md`). 귀속 표기는 의무가 아니지만 Overlayer 팀을 크레딧에 표기합니다.

## SUIT 폰트 — 확정 (사용 시)
- 라이선스: SIL Open Font License 1.1, Reserved Font Name "SUIT"
- 조건: OFL 원문을 폰트와 함께 배포. 서브셋·수정 시 "SUIT" 이름을 사용하지 않음.

## JetBrains Mono 폰트 — 확정 (사용 시)
- 라이선스: SIL Open Font License 1.1
- 조건: OFL 원문을 폰트와 함께 배포.

## UniverseLib 파생 입력 코드 — 확정
- 출처: https://github.com/sinai-dev/UniverseLib (O5Kit `src/O5Kit/Input`을 통해 포함)
- 라이선스: LGPL-2.1-or-later (파일 헤더 기준) — LGPL-3.0-or-later로 결합 배포
- 조건: 원래 저작권·라이선스 헤더 유지

## GTweens — 확정
- 출처: https://github.com/Guillemsc/GTweens (커밋 `95debdd`, O5Kit `src/O5Kit/ThirdParty/GTweens` 패치 스냅샷을 통해 포함)
- 라이선스: MIT — 원 저작권 고지와 MIT 원문을 함께 배포

## 사용하지 않는 항목 (기록용)
- **EditorTabLib** (tjwogud, 라이선스 미표기): 생태계 설계(배포·업데이트·등록 API)만 참고하며 코드는 사용하지 않습니다.
- **LitMotion** (MIT): O5Kit에서도 기본 비활성(`LITMOTION` 미정의)이라 EMUI에 포함되지 않습니다.
