# DatasetHub

트리밍 설비의 이미지·로그·검사 Metadata를 수집하고 제품별로 연결하여 AI 학습·분석용 Dataset을 구성하는 프로젝트입니다.

## 현재 상태

**[표준 로그 자동 수집기](docs/sem-collector.md)** 를 제공합니다. PC별 마감 자료를 읽고 SQLite에 이력을 기록한 뒤 EquipmentAIPlatform 분석용 스냅샷을 게시합니다. 실제 현장 마감 규격과 SMB 부하 검증은 남아 있습니다.

입력 텍스트 로그는 SEM_LOG 2.0 표준 11필드의 탭 구분 .log를 따릅니다. 검사 JSON 양식은 미정입니다. 1차 개발은 파일 수집·SQLite 이력·재시도·중단 복구와 표준 로그 기본 파싱을 포함합니다.

## 기본 원칙

- 설비 동작 영향 최소화와 누락 복구를 실시간성보다 우선합니다.
- 설비의 C(OS·프로그램)와 D(데이터)는 서로 다른 물리 저장장치입니다.
- 서버가 D의 공유폴더에서 저장 완료 자료를 PULL합니다.
- 날짜·시간별 폴더를 대조하며 원본과 수집 이력을 보존합니다.
- 설비 수는 설정 목록으로 관리합니다. 초기 9대/27PC는 예시이며 고정 상한이 아닙니다.
- 이미지는 파일로 저장하고 SQLite에는 이력·경로·제품 관계·측정값을 기록합니다.
- 생산 PC 원본 삭제는 초기 구현 범위에서 제외합니다.

## 구성

| 경로 | 내용 |
|---|---|
| [docs/system-design.md](docs/system-design.md) | 전체 설계 v0.3 |
| [docs/phase1-scope.md](docs/phase1-scope.md) | 1차 구현 범위·검수 기준 |
| [docs/standard-log-input.md](docs/standard-log-input.md) | 입력 표준 로그 계약·파서 범위 |
| [docs/decisions.md](docs/decisions.md) | 확정 사항·미정 항목 |
| [config/collector.example.json](config/collector.example.json) | 비밀정보 없는 제안 설정 |
| src/ | 표준 로그 수집기 |
| tests/ | 합성 로그 기반 통합 시험 |
| scripts/ | 빌드·설치·검증 스크립트 추가 예정 |

## 시작 방법

[실행 설정](config/sem.example.json)과 [마감 계약 및 사용법](docs/sem-collector.md)을 확인합니다. 전체 제품용 collector.example.json은 설계 초안입니다.

실제 원본 이미지·생산 로그·운영 DB·접속 자격증명은 Git에 넣지 않습니다.
