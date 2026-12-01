# 로그·이미지 생성기 초안

`DatasetHub.Simulator`는 Hub와 별도로 실행하는 콘솔 프로그램입니다. 실제 설비가 없는 상태에서 **실제 시간에 따른 로그 증가 → 이미지 생성 → Hub 증분 수집**을 시험합니다. Hub 엔진과 기존 설정은 수정하지 않습니다. 동일 저장소의 별도 프로젝트이며 새 GitHub 저장소는 필요하지 않습니다.

## 실행

Windows 시험용 ZIP에는 .NET 런타임이 포함된 `simulator/DatasetHub.Simulator.exe`가 있습니다. 압축을 푼 폴더에서 `Start-Simulator.bat`를 더블클릭하면 기본 설정으로 실행합니다. 소스에서는 VS2026으로 `DatasetHub.sln`을 빌드한 뒤 같은 배치파일을 실행합니다. 빌드 결과는 `run/Debug/Simulator/` 또는 `run/Release/Simulator/`입니다.

첫 확인은 PowerShell에서 다음처럼 실행하세요.

```powershell
.\Start-Simulator.bat --fast --cycles 2
```

빠른 모드는 제품당 약 6초, CSI 1장 + Side 1장을 생성합니다. 기본 모드는 제품당 약 90초, CSI 4장 + Side 8장, 10회입니다. 콘솔의 `Hub config:`에 시험용 Collector JSON 위치가 표시됩니다. 배치파일은 종료 후 창을 유지하기 위해 키 입력을 기다립니다.

별도 설정과 연속 실행:

```powershell
.\Start-Simulator.bat --config config\simulator.local.json --cycles 0
```

`config/simulator.example.json`을 `simulator.local.json`으로 복사해 편집하세요. `--cycles 0`은 Ctrl+C까지 계속 생성합니다. IDE 없이 SDK로 실행할 수도 있습니다.

```powershell
dotnet run --project src/DatasetHub.Simulator -c Release -- --fast --cycles 2
```

## 설정 항목

| 항목 | 기본값 | 의미 |
|---|---|---|
| outputRoot | ../runtime/simulator-source | 설정 파일 폴더를 기준으로 해석하는 생성 원본 루트 |
| productType | 10B224 | 제품 분류명 |
| cycleSeconds | 90 | 제품 공정 주기, 초 |
| timingJitter | 0.08 | 주기 편차 ±8%; 허용 0~0.5 |
| ngProbability | 0.1 | 제품별 모의 NG 확률; 0~1 |
| cycles | 10 | 설비당 제품 수; 0이면 연속 |
| seed | 224 | 주기 편차·온도·NG의 난수 시드 |
| csiImages / sideImages | 4 / 8 | 제품당 검사 유형별 장수; 각각 0~100, 합계 1 이상 |
| imageWidth / imageHeight | 640 / 360 | BMP 크기; 각각 64~2048 |
| maxWriteDelayMs | 200 | 로그 발생 후 실제 쓰기까지 임의 지연 상한 |
| machines | TRIM001 / CTRL / VISION | 설비별 machineId, controlPcId, inspectionPcId |

설비 목록은 여러 항목을 추가할 수 있으며 MachineId는 중복 불가, 제어/검사 PcId도 같은 설비에서 달라야 합니다. 초기 구성은 설비당 제어 PC 1개와 CSI/Side를 함께 생성하는 검사 PC 1개입니다. **물리 PC나 IP를 에뮬레이션하지 않으며**, 폴더로 논리 PC를 구분합니다. 실제 SMB 테스트는 생성 폴더를 공유한 후 Hub에 UNC 경로를 등록합니다.

`--fast`는 주기·이미지 수·최대 쓰기 지연을 덮어씁니다. 나머지는 JSON 설정을 따릅니다. 시드는 계획된 편차를 재현하며 실제 시각, 실행 ID, 디스크 처리 시간까지 같게 만드는 기능은 아닙니다.

## 출력 구조

```text
runtime/simulator-source/
  TRIM001/
    CTRL/Log/20261201/2026120114_TRIM001.log
    VISION/
      Log/20261201/2026120114_TRIM001.log
      Image/20261201/
        CSI/10B224/<시각>_CSI_<LOT>_<ProductID>_01.bmp
        Side/10B224/<시각>_Side_<LOT>_<ProductID>_01.bmp
  _validation/<실행ID>/
    collector.json
    settings.json
    events.jsonl
    manifest.json
```

로그는 같은 시간 파일에 이어 쓰고, 날짜/시간 경계를 지나면 새 파일을 만듭니다. 파일명 시각은 밀리초를 포함합니다. LOT와 ProductID에는 실행 식별자가 포함되어 재시작해도 기존 이미지 이름과 겹치지 않습니다. 제어 PC에는 Image 폴더를 생성하지 않습니다.

공정 순서는 제품 투입 → 예열 시작/종료 → CSI 촬영 → 트리밍 완료 → Side 촬영 → 검사 판정 → 배출입니다. 각 단계까지 실제로 기다린 후 현재 시각을 기록합니다. 디스크가 느리면 실제 공정 시간도 길어질 수 있으며 미래 시각의 로그를 미리 채우지 않습니다. 제품 투입부터 배출까지의 간격에 편차를 주고 예열 온도와 NG도 변화시킵니다. NG면 각 검사 유형의 첫 이미지에 붉은 모의 결함을 표시합니다.

로그 예시(필드는 `|` 구분):

```text
DATASETHUB_SIMULATOR_LOG=1
2026-12-01 14:00:00.123 +09:00|TRIM001|CTRL|10B224|LOT_실행ID|P_실행ID_000001|ProductLoaded|SIMULATED
2026-12-01 14:01:13.500 +09:00|TRIM001|VISION|10B224|LOT_실행ID|P_실행ID_000001|InspectionResult|NG;defect=synthetic-scratch
```

이 형식은 생성기 전용 초안이며 실제 설비 로그 표준이나 파싱 계약이 아닙니다. Hub는 기존 정책대로 내용을 파싱하지 않고 원본을 수집합니다. 이미지도 인공 막대·눈금·컬러 패턴이며 학습용 실물 데이터가 아닙니다. 현재 초안은 BMP만 생성하며 외부 샘플 복사나 PNG/TIFF 생성은 후속 확장 범위입니다.

## Hub에 연결

1. 생성기를 실행하면 표시되는 `_validation/<실행ID>/collector.json`을 Hub의 **설비 관리**에서 선택하고 적용합니다. 시험 환경에서만 사용하세요. 기존 운영 설정을 덮어쓰지 않습니다.
2. 이 JSON에는 제어 PC Log와 검사 PC Log/Image의 절대 경로가 들어 있습니다. 복사본은 원본 루트의 형제 폴더 `simulator-source-collected/Data/<MachineId>/<PcId>/Log|Image/`에 저장됩니다. DB도 형제 경로에 별도로 생성됩니다.
3. 수집을 시작하고, 이미지가 안정화 대기라면 1초 이상 지난 후 다음 수집을 실행합니다. 기존 Collector의 두 번 관찰 정책을 유지합니다. 생성기를 연속 실행하고 Hub 자동 반복을 켜면 시간에 따른 증분 복사를 확인할 수 있습니다.
4. `manifest.json`에는 이번 실행에서 쓴 파일의 경로·최종 크기·SHA-256이 있습니다. `destinationRelativePath`를 수집본 `Data`에 붙여 같은 해시인지 비교할 수 있습니다. 같은 시간 로그에 이전 실행 내용이 있으면 최종 전체 로그의 해시입니다. 생성기가 다시 같은 로그를 수정하면 이전 실행 manifest의 해시는 더 이상 현재 원본 해시가 아닙니다.
5. `events.jsonl`에는 발생 시각과 쓰기 시각, LOT/ProductID, 이미지 위치가 기록됩니다. 검증 자료는 원본 Log/Image 밖에 있으므로 Hub 수집 대상이 아닙니다.

다른 PC에서 수집할 때 생성 PC의 해당 폴더를 읽기 공유하고 JSON의 sourceRoot/imageSourceRoot를 Hub PC에서 접근 가능한 UNC로 바꾸세요. 생성 JSON의 로컬 절대 경로는 다른 PC에 그대로 적용할 수 없습니다. Web의 Mock 조회가 자동으로 이 데이터로 바뀌지는 않습니다.

## 안전성과 초안의 범위

- 생성 전용 새 폴더만 사용합니다. 비어 있지 않고 생성기 소유 표시가 없는 폴더는 거부합니다. 동일 출력 폴더의 동시 실행을 잠금으로 막습니다. 기존 원본/수집본을 삭제하지 않습니다.
- 이미지 바이트는 `.partial`에 쓴 후 최종 BMP로 이동합니다. 정상 취소 시 진행 중 임시 파일을 정리하고 완료된 파일을 유지합니다. 강제 종료 시 남은 `.partial`은 Collector가 지원 이미지로 보지 않습니다. 다음 실행도 기존 파일을 삭제하지 않습니다.
- Ctrl+C 시 이미 생성된 데이터와 `Cancelled` manifest를 남깁니다. 강제 종료·전원 차단에서는 종료 manifest 작성을 보장하지 않습니다. `events.jsonl`의 완료 이벤트와 실제 파일로 확인하세요.
- 생성 경로 내부에 임의로 심볼릭 링크나 junction을 만들지 마세요. 루트 경로의 링크는 거부하지만 생성기 실행 중 외부 변경을 격리하는 샌드박스는 아닙니다.
- 설정은 실행 시작 시 읽습니다. 변경하려면 중지 후 재실행합니다.
- 출력량 제한이나 자동 삭제는 없습니다. 0=연속 실행 시 디스크 용량을 확인하세요. 실제 망 단절/누락 파일/설비 정지 주입, PC 시계 오차, 임의 PC 역할 구성, UI 제어는 아직 구현하지 않았습니다.

## 자동 검증

```powershell
dotnet run --project tests/DatasetHub.SimulatorTests -c Release
```

여러 설비의 실시간 생성, BMP 구조, 공정/NG 기록, 실제 시각 범위, Collector 설정 호환, 두 번 관찰, SHA-256 수집 무결성, 중복 방지, 재시작, 취소, 출력 잠금 및 기존 폴더 보호를 검증합니다. 기존 Desktop/Collector 회귀 테스트와 Windows ZIP 생성은 GitHub Actions에서 함께 실행합니다.
