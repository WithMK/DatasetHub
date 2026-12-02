# 표준로그·이미지 생성기 / DatasetHub.Simulator

## 목적과 PC 구성

- **테스트 PC**: `DatasetHub.Simulator.exe` 실행 → 표준 제어로그와 CSI/Side 테스트 BMP 생성 → 생성 폴더를 Windows SMB로 읽기 공유.
- **Hub PC**: 기존 DatasetHub 실행 → 설비 관리에서 테스트 PC의 UNC 원본 경로 등록 → 주기적으로 수집.

같은 저장소·솔루션에 있는 것은 소스 관리와 빌드를 위한 구성입니다. 테스트 PC에는 Hub 프로그램, SQLite, 소스, Visual Studio가 필요하지 않습니다. 생성기가 Hub와 직접 통신하거나 전송하지 않으며 Hub가 공유폴더를 읽는 기존 Pull 방식을 유지합니다.

## 생성기만 빌드하고 다른 PC로 옮기기

개발 PC에 .NET 10 SDK가 설치된 상태에서 저장소 루트의 **`Build-Simulator.bat`를 더블클릭**합니다. 생성기 프로젝트만 Release로 게시합니다.

결과 폴더: **`artifacts/DatasetHub-Simulator-Windows-x64/`**

```text
DatasetHub-Simulator-Windows-x64/
  DatasetHub.Simulator.exe
  Start-Simulator.bat
  SIMULATOR.md
  config/simulator.example.json
```

이 **폴더 전체**를 USB나 네트워크로 테스트 PC의 `D:\DatasetHubSimulator` 등에 복사하세요. Windows 10/11 x64용이며 .NET 런타임을 포함한 단일 EXE 게시입니다. 테스트 PC에는 .NET 설치가 필요하지 않습니다. EXE 외에 설정 파일도 필요하므로 폴더 단위로 옮기는 것을 권장합니다. GitHub Actions의 `DatasetHub-Simulator-Windows-x64` ZIP도 같은 생성기 전용 배포본입니다.

VS2026에서는 Simulator 프로젝트 우클릭 → 게시 → 기존 `Portable-win-x64` 프로필로 게시할 수도 있습니다. 일반적인 **솔루션 빌드**의 `run/Debug/Simulator` 또는 `run/Release/Simulator` 출력은 개발용이며 .NET 10 런타임이 필요합니다. 다른 PC로 보낼 때는 위의 **게시 결과**를 사용하세요. 솔루션 파일 자체는 이번 작업에서 변경하지 않습니다.

PowerShell로 빌드하려면:

```powershell
.\scripts\Build-SimulatorBundle.ps1
```

게시 스크립트는 기존 출력 폴더를 삭제하지 않습니다. 재게시 시 EXE와 예제 설정은 갱신되므로 사용자 설정은 `simulator.local.json`에 보관하세요.

## 테스트 PC에서 실행

복사한 폴더에서 `config/simulator.example.json`을 `config/simulator.local.json`으로 복사해 편집합니다. `Start-Simulator.bat`는 이 로컬 설정이 있으면 우선 사용합니다. EXE를 직접 실행할 때는 `--config`를 지정하세요.

첫 시험(PowerShell):

```powershell
.\Start-Simulator.bat --fast --cycles 2
```

약 6초 주기 × 2제품, 제품당 CSI/Side 각각 1장입니다. 연속 시험:

```powershell
.\Start-Simulator.bat --cycles 0
```

또는 EXE 직접 실행:

```powershell
.\DatasetHub.Simulator.exe --config config\simulator.local.json --cycles 0
```

Ctrl+C로 정상 종료합니다. 배치파일은 종료 후 창을 유지하기 위해 키 입력을 기다립니다. 기본값은 제품당 약 90초, ±8% 편차, 총 10제품입니다. 주기적 수집 확인에는 `--cycles 0`을 사용하세요. 설정은 시작 시 한 번 읽으며 변경 후 재실행해야 합니다.

## 표준로그 형식

```text
<outputRoot>/TRIM001/CTRL/Log/20261202/2026120210_Trimming.log
<outputRoot>/TRIM001/VISION/Log/20261202/2026120210_Trimming.log
<outputRoot>/TRIM001/VISION/Image/20261202/CSI/10B224/<시각>_CSI_<LOT>_<ProductID>_01.bmp
<outputRoot>/TRIM001/VISION/Image/20261202/Side/10B224/<시각>_Side_<LOT>_<ProductID>_01.bmp
```

파일 접미사는 **MachineId와 무관하게 `_Trimming.log` 고정**입니다. 날짜별 `yyyyMMdd` 폴더와 시간별 `yyyyMMddHH_Trimming.log` 파일을 사용하며, 같은 시간에는 이어 씁니다. 날짜/시간 경계는 이벤트 발생 시각을 기준으로 판단합니다. 해당 시간에 이벤트가 발생했을 때 파일을 만들며 이벤트 없는 시간의 빈 파일을 미리 만들지는 않습니다. 제어 PC에는 Image 폴더가 없습니다.

각 파일 첫 줄은 `SEM_LOG_Version=2.0`, 두 번째 줄은 아래 컬럼입니다. **실제 TAB 구분 11필드**, UTF-8(BOM 없음), Windows CRLF 줄바꿈으로 저장합니다. `Datatime`은 요청한 표기 그대로 유지합니다.

```text
Datatime	MachineID	LogType	LotID	Recipe	ProductID	Status	Scope	OperationName	OperationStatus	Data
```

발생 시각은 `yyyy-MM-dd HH:mm:ss.fff`이며 시간대 접미사를 붙이지 않습니다. MachineID는 JSON의 machineId, LogType 기본값은 `A`, Recipe는 별도 recipe 설정, Status는 `Run`입니다. 상세 데이터는 `Key=Value;Key=Value` 형식이고 빈 Data는 `-`로 채웁니다.

공정 예시: 제품 투입 → 예열 → CSI 촬영 → 트리밍 → Side 촬영 → 판정 → 매거진 배출. Start/End를 같은 ExecId로 연결하고 DurationMs는 실제 발생 시각 차이로 계산합니다. 제어로그에도 검사 판정 수신을 기록합니다. 디스크가 느리면 주기가 늘어날 수 있으며 미래 시각의 로그를 미리 채우지 않습니다. LOT/ProductID에는 설비·실행 식별자를 넣어 반복 실행과 설비 간 충돌을 피합니다.

**이벤트 이름과 공정 시나리오는 시험용이며 실제 제어 SW 이벤트 계약 전체를 구현한 것은 아닙니다.** 이 단계는 파일 형식 및 타 PC 수집 시험이 목적입니다. 통바→4분할 추적·재검사 전체 시나리오 확장은 후속 범위입니다. 이미지는 인공 BMP 패턴이며 학습용 실물 데이터가 아닙니다. NG인 경우 각 검사 유형 첫 이미지에 모의 결함을 표시하며 로그에 `FinalJudge=NG`를 기록합니다. 이미지 파일명 최종 규약을 확정하는 작업은 아닙니다.

이전 초안의 `DATASETHUB_SIMULATOR_LOG=1` / `|` 형식과 혼합하지 않습니다. 같은 이름의 기존 로그 헤더가 다르면 덮어쓰지 않고 중단합니다. 이전 시험 데이터가 있는 경우 새 outputRoot를 지정하세요. 기존 데이터는 자동 삭제하지 않습니다.

## 주요 설정

| 항목 | 기본값 | 의미 |
|---|---|---|
| outputRoot | ../runtime/simulator-source | **설정 파일 위치 기준** 생성 전용 루트 |
| productType | 10B224 | 이미지 경로의 제품 분류 |
| recipe / logType | 10B224_R01 / A | 표준로그 Recipe / LogType |
| cycleSeconds / timingJitter | 90 / 0.08 | 주기(초) 및 ±8% 편차 |
| cycles | 10 | 설비당 제품 수, 0=연속 |
| ngProbability / seed | 0.1 / 224 | NG 확률 및 계획 편차의 난수 시드 |
| csiImages / sideImages | 4 / 8 | 제품당 검사 유형별 장수 |
| imageWidth / imageHeight | 640 / 360 | BMP 크기, 각각 64~2048 |
| maxWriteDelayMs | 200 | 이벤트 발생 후 로그 쓰기 지연 상한 |
| machines | TRIM001 / CTRL / VISION | 설비와 논리 제어/검사 PC 식별자 |

ID·Recipe·LogType은 ASCII 영문·숫자·`_`·`-`를 사용합니다. `--fast`는 주기를 6초, CSI/Side 각 1장, 최대 쓰기 지연을 20ms로 바꿉니다. 시드는 계획 편차를 재현하며 실제 시각이나 실행 ID까지 같아지지는 않습니다. 초기 구성은 설비당 논리 제어 PC 1개, 검사 PC 1개이며 여러 설비를 추가할 수 있습니다.

## Hub PC에서 공유폴더로 수집하기

예를 들어 테스트 PC의 배포 경로가 `D:\DatasetHubSimulator`, 기본 설정을 사용하면 생성 루트는 `D:\DatasetHubSimulator\runtime\simulator-source`입니다.

1. 테스트 PC에서 생성기를 실행합니다.
2. 위 **simulator-source 폴더**를 Windows에서 `SimulatorData`라는 이름으로 읽기 공유합니다. 공유 권한과 파일 시스템 읽기 권한을 Hub 실행 계정에 부여합니다. Windows 파일 공유 방화벽 정책도 허용되어 있어야 합니다. 암호를 생성기 JSON에 넣지 않습니다.
3. Hub PC 탐색기에서 `\\192.168.0.101\SimulatorData`에 실제 접근되는지 확인합니다. IP는 테스트 PC의 실제 IP로 바꿉니다.
4. Hub의 **설비 관리**에서 아래 원본 경로를 등록·저장·적용합니다. GUI에서 입력할 때는 UNC의 백슬래시를 그대로 입력합니다.

| 설비 | PC | 로그 원본 SourceRoot | 이미지 원본 ImageSourceRoot |
|---|---|---|---|
| TRIM001 | CTRL | `\\192.168.0.101\SimulatorData\TRIM001\CTRL\Log` | 비워 둠 |
| TRIM001 | VISION | `\\192.168.0.101\SimulatorData\TRIM001\VISION\Log` | `\\192.168.0.101\SimulatorData\TRIM001\VISION\Image` |

5. 연결 확인 후 수집을 시작합니다. 시험 시 Hub 반복 주기를 1분으로 설정할 수 있습니다. 이미지는 안정화 때문에 두 번 관찰 후 복사될 수 있습니다. 신규 파일과 시간별 로그 증가가 계속 수집되는지 확인합니다.
6. 수집본은 **Hub PC에서 설정한** 목적지의 `Data/TRIM001/CTRL/Log` 및 `Data/TRIM001/VISION/Log|Image` 아래에 저장됩니다. 생성기 PC에 Hub 복사본이 저장되는 구성이 아닙니다.

생성기의 `_validation/<실행ID>/collector.json`은 **같은 PC에서만 바로 쓰는 로컬 시험용**입니다. 다른 PC의 Hub에 그대로 적용하면 로컬 드라이브 경로를 잘못 참조하므로 위 UNC 경로를 등록하세요. 참고용 JSON은 저장소 `config/collector.remote-simulator-example.json`에 있습니다. 기존 운영 설정 전체를 예제 JSON으로 교체하지 말고 설비 관리에서 시험 설비를 추가하는 방식도 가능합니다.

## 검증과 제한 사항

`_validation/<실행ID>/settings.json`, `events.jsonl`, `manifest.json`에 실행 설정·발생/기록 시각·파일 경로·최종 SHA-256을 기록합니다. manifest의 destinationRelativePath를 Hub의 Data 루트에 붙여 복사본 해시를 비교할 수 있습니다. 같은 시간 로그는 이후 실행으로 바뀔 수 있으므로 해시 비교는 생성기를 정상 중지한 후 최신 manifest로 합니다. 감사 파일은 원본 Log/Image 밖에 있어 수집 대상이 아닙니다.

생성 전용 새 폴더 또는 기존 생성기 소유 폴더만 사용합니다. 동일 outputRoot의 중복 실행을 잠그며 원본을 삭제하지 않습니다. 완성된 BMP만 최종 확장자로 노출하고 취소 시 진행 중 `.partial`을 정리합니다. 강제 종료는 완료 manifest를 보장하지 않습니다. 출력량 제한이나 자동 삭제는 없어 연속 실행 시 여유 공간을 확인해야 합니다. 생성 경로 내부에 임의 junction/심볼릭 링크를 만들지 마세요.

자동 검증:

```powershell
dotnet run --project tests/DatasetHub.SimulatorTests -c Release
```

실제 시간 기반 생성, 정확한 헤더와 11필드, 시간/날짜 경계, 기존 헤더 보호, 취소/중복 실행 방지, 기존 Collector의 수집·안정화·해시 일치·중복 방지를 검증합니다. Windows CI는 실제 SMB 공유폴더 읽기와 독립 배포 폴더를 다른 위치로 복사한 뒤 EXE 실행까지 검증합니다. 실제 두 물리 PC의 계정·방화벽 설정은 현장 환경에서 위 절차로 확인해야 합니다.
