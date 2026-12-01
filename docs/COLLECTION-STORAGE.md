# PC별 수집 저장 구조

설정 JSON의 `destinationRoot`(기존 `archiveRoot` 별칭 지원) 아래 Data 폴더를 사용합니다. 저장 기본 경로가 이미 Data로 끝나면 해당 폴더가 Data 루트입니다. 설정 스키마와 원본 sourceRoot/imageSourceRoot는 변경하지 않습니다.

예: `destinationRoot = E:/DatasetHub`

```text
E:/DatasetHub/Data/
  TRIM001/
    CTRL/
      Log/
        20261201/
          2026120110_TRIM001.log
    VISION/
      Log/
        20261201/
          2026120110_TRIM001.log
      Image/
        20261201/
          CSI/
            sample.tif
          Side/
            sample.png
```

- MachineId는 설비 식별자, PcId는 해당 설비 내 PC 식별자입니다.
- sourceRoot 아래의 기존 날짜 폴더·로그 파일명은 PC의 Log 아래에 유지합니다.
- imageSourceRoot 아래의 날짜/하위 폴더/이미지 파일명은 PC의 Image 아래에 유지합니다.
- 로그만 설정한 제어 PC에는 Image 폴더를 만들지 않습니다. 이미지만 설정한 PC에는 Log 폴더를 만들지 않습니다.
- 동일 설비에서 여러 PC가 같은 상대 경로와 파일명을 사용해도 저장 위치가 분리됩니다.
- 로그 증분/교체, 이미지 안정화/SHA-256/.partial 처리와 SQLite 파일 식별 키는 유지합니다. DB 경로는 databasePath를 그대로 사용합니다.

## 기존 복사본

이전 `archive/MachineId/yyyyMMdd/...` 또는 `archive/MachineId/Image/PcId/...`는 자동 이동/삭제하지 않습니다. 새 경로에 복사본이 없으면 기존 Collected 이력이 있어도 원본에서 다시 수집합니다. 이미지는 기존 정책대로 안정화 확인 후 새 경로에 복사합니다. 따라서 전환 첫 수집에는 재전송량이 발생할 수 있습니다. 원본에서 이미 삭제한 과거 파일은 자동 재수집할 수 없으며 이전 복사본에 남아 있습니다.

기간을 지정하지 않은 전체 수집으로 원본에 남은 과거 날짜까지 확인할 수 있습니다. 새 구조 확인 후 이전 복사본 정리는 운영자가 별도로 판단합니다. 기존 아카이브/DB 실행 잠금과 DB 경로를 유지하며, 실제 Data 루트에도 실행 잠금을 걸어 상위 경로와 Data 경로를 각각 지정한 설정 사이의 중복 쓰기도 차단합니다.

기본 예제는 `destinationRoot=../runtime/archive`이므로 JSON이 config에 있으면 `runtime/archive/Data/MachineId/PcId/...`에 저장합니다. 화면의 설정 확인 메시지에는 해석된 Data 루트를 표시합니다. 설비 관리/모니터링의 폴더 열기 버튼은 원본을 가리키며 복사본 경로와 구분합니다.
