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

약 6초 주기 × 2제품입니다. 기본 설정에서는 제품당 CSI 4장, Side 8~20장을 생성하며 빠른 모드도 촬영 규칙과 장수를 유지합니다. 연속 시험:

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
<outputRoot>/TRIM001/VISION/Image/20261202/CSI/10B224/20261202100034200_P000001_CSI_P01_OK.bmp
<outputRoot>/TRIM001/VISION/Image/20261202/CSI/10B224/20261202100034200_P000001_CSI_P01_OK.json
<outputRoot>/TRIM001/VISION/Image/20261202/Side/10B224/20261202100104800_P000001_Side_S1_P1_OK.bmp
<outputRoot>/TRIM001/VISION/Image/20261202/Side/10B224/20261202100104800_P000001_Side_S1_P1_OK.json
```

파일 접미사는 **MachineId와 무관하게 `_Trimming.log` 고정**입니다. 날짜별 `yyyyMMdd` 폴더와 시간별 `yyyyMMddHH_Trimming.log` 파일을 사용하며, 같은 시간에는 이어 씁니다. 날짜/시간 경계는 이벤트 발생 시각을 기준으로 판단합니다. 해당 시간에 이벤트가 발생했을 때 파일을 만들며 이벤트 없는 시간의 빈 파일을 미리 만들지는 않습니다. 제어 PC에는 Image 폴더가 없습니다.

각 파일 첫 줄은 `SEM_LOG_Version=2.0`, 두 번째 줄은 아래 컬럼입니다. **실제 TAB 구분 11필드**, UTF-8(BOM 없음), Windows CRLF 줄바꿈으로 저장합니다. `Datatime`은 요청한 표기 그대로 유지합니다.

```text
Datatime	MachineID	LogType	LotID	Recipe	ProductID	Status	Scope	OperationName	OperationStatus	Data
```

발생 시각은 `yyyy-MM-dd HH:mm:ss.fff`이며 시간대 접미사를 붙이지 않습니다. MachineID는 JSON의 machineId, LogType 기본값은 `A`, Recipe는 별도 recipe 설정, Status는 `Run`입니다. 상세 데이터는 `Key=Value;Key=Value` 형식이고 빈 Data는 `-`로 채웁니다.

공정 예시: 제품 투입 → 예열 → CSI 촬영 → 트리밍 → Side 촬영 → 판정 → 매거진 배출. Start/End는 같은 MachineID·LotID·ProductID·OperationName으로 연결하고 DurationMs는 실제 발생 시각 차이로 계산합니다. Data에는 긴 ExecId나 반복 식별자를 넣지 않고 `-`, `Result=OK`, `DurationMs=1800`, `FinalJudge=NG` 등만 기록합니다. 제어로그에는 이미지별 ImageId/Result 참조와 제품 최종 판정을 남깁니다. 검사 PC 로그는 Image_Result 및 Inspection_Judge 이벤트만 기록하며 동작 Start/End를 반복하지 않습니다. 디스크가 느리면 주기가 늘어날 수 있으며 미래 시각의 로그를 미리 채우지 않습니다. LotID는 `L20261202`처럼 날짜로 표시하고 ProductID는 `P000001`처럼 짧게 표시합니다. outputRoot의 `.product-sequence`를 원자적으로 갱신하여 같은 루트의 설비들과 재시작 사이에 번호를 이어 갑니다. 번호가 중간에 건너뛰어도 정상이며 이 파일을 삭제하거나 과거 값으로 되돌리지 마세요. 다른 생성 루트에서는 같은 번호가 나올 수 있으므로 MachineID·LotID·ProductID로 조인합니다.

**이벤트 이름과 공정 시나리오는 시험용이며 실제 제어 SW 이벤트 계약 전체를 구현한 것은 아닙니다.** 이 단계는 파일 형식 및 타 PC 수집 시험이 목적입니다. 통바→4분할 추적 확장은 후속 범위입니다. Side 추가 촬영 규칙은 아래와 같이 구현합니다. 이미지는 인공 BMP 패턴이며 학습용 실물 데이터가 아닙니다. CSI는 불량 제품의 첫 이미지, Side는 NG로 계획된 포인트에 모의 결함을 표시합니다. 하나 이상의 이미지가 NG이면 로그에 `FinalJudge=NG`를 기록합니다. 이미지 파일명 최종 규약을 확정하는 작업은 아닙니다.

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
| csiImages / sideImages | 4 / 8 | CSI 장수 / Side 활성화(0=비활성, 양수=4면 규칙에 따라 8~20장 자동 생성) |
| imageWidth / imageHeight | 640 / 360 | BMP 크기, 각각 64~2048 |
| maxWriteDelayMs | 200 | 이벤트 발생 후 로그 쓰기 지연 상한 |
| machines | TRIM001 / CTRL / VISION | 설비와 논리 제어/검사 PC 식별자 |

ID·Recipe·LogType은 ASCII 영문·숫자·`_`·`-`를 사용합니다. `--fast`는 주기 6초와 최대 쓰기 지연 20ms만 적용합니다. CSI 장수와 Side의 4면·8~20장 규칙은 유지합니다. 시드는 계획 편차를 재현하며 실제 시각이나 제품 번호까지 같아지지는 않습니다. 초기 구성은 설비당 논리 제어 PC 1개, 검사 PC 1개이며 여러 설비를 추가할 수 있습니다.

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

## 이미지·메타데이터·표준로그 매칭

이미지 하나에 **같은 기본 이름의 JSON 하나**를 생성합니다. 파일명은 촬영시각(yyyyMMddHHmmssfff), ProductID, 검사 종류·면·포인트, 마지막 OK/NG를 포함합니다. 예시는 `20261202100034200_P000001_CSI_P01_OK.bmp` / `20261202100034200_P000001_CSI_P01_OK.json`, `20261202100104800_P000001_Side_S1_P1_OK.bmp` / `20261202100104800_P000001_Side_S1_P1_OK.json` 형태입니다. 제품명·LOT·PC·실행 GUID를 반복하지 않습니다. imageId에는 시각/판정을 넣지 않고 JSON의 imageFileName으로 실제 파일명을 참조합니다.

JSON 스키마 v2에는 schemaVersion, simulated, machineId, pcId, controlPcId, lotId, recipe, productType, productId, imageId, inspectionType, sideNo, pointNo, inspectionPass, capturedAt, result, defectType, imageFileName, width, height, bytes, sha256이 들어갑니다. capturedAt은 시간대를 포함한 ISO 시각입니다. JSON은 이미지와 같은 폴더에 있으며 imageFileName은 그 폴더를 기준으로 한 파일명입니다. 원본 PC 절대 경로를 저장하지 않아 Hub로 복사한 뒤에도 같은 방식으로 참조할 수 있습니다.

```json
{
  "schemaVersion": 2,
  "simulated": true,
  "machineId": "TRIM001",
  "pcId": "VISION",
  "controlPcId": "CTRL",
  "lotId": "L20261202",
  "recipe": "10B224_R01",
  "productType": "10B224",
  "productId": "P000001",
  "imageId": "P000001_CSI_P01",
  "inspectionType": "CSI",
  "sideNo": null,
  "pointNo": 1,
  "inspectionPass": 1,
  "capturedAt": "2026-12-02T10:00:34.200+09:00",
  "result": "NG",
  "defectType": "synthetic-scratch",
  "imageFileName": "20261202100034200_P000001_CSI_P01_NG.bmp",
  "width": 640,
  "height": 360,
  "bytes": 691254,
  "sha256": "<이미지 바이트의 SHA-256>"
}
```

위는 필드 설명용 예시이며 실제 생성 JSON에는 실제 이미지의 해시가 들어갑니다. 제어 표준로그의 ProductID 컬럼은 `P000001`, Image_ResultReceived 행의 Data는 `ImageId=P000001_CSI_P01;Result=NG`로 연결됩니다. JSON의 result는 이미지별 판정이고 표준로그의 FinalJudge는 제품 전체 판정입니다. 하나 이상의 이미지가 NG면 제품 판정도 NG입니다.

매칭 순서:

1. 표준로그에서 MachineID·LotID·ProductID로 제품 공정 이력을 묶습니다.
2. 같은 제품 키의 JSON들을 찾아 ImageID로 표준로그의 이미지 수신 이벤트를 연결합니다. 검사 PC가 여러 대면 pcId·inspectionType·pointNo도 함께 사용합니다.
3. JSON과 같은 폴더의 imageFileName을 열고 bytes/sha256을 검사합니다. 파일명이나 파일 수정 시각만으로 제품을 추정하지 않습니다.

현재 변경은 **생성과 수집, 매칭 가능한 계약 및 자동 검증**입니다. DB 제품 매칭 엔진이나 Web 화면의 실제 데이터 전환까지 구현하는 작업은 아닙니다.

### Hub JSON 수집 범위

Hub는 ImageSourceRoot 아래 날짜 폴더에서 **지원 이미지와 같은 기본 이름의 `.json`**을 이미지와 나란히 수집합니다. 임의의 설정 JSON이나 이미지가 없는 JSON은 수집하지 않습니다. JSON 내용을 파싱하거나 필드를 바꾸지 않으며, 기존 이미지와 같은 크기/수정일 안정화·두 번 관찰·SHA-256·`.partial`·완료 이력 정책을 재사용합니다. JSON 통계는 CollectionResult의 MetadataFound/Copied/Skipped/Deferred/Failed/TransferredBytes로 이미지 통계와 구분합니다. 기존 모니터링 화면에 별도 메타데이터 통계 카드 추가는 이번 범위가 아닙니다. 복사 완료/오류는 기존 진행 로그 및 파일 이력에 남깁니다.

생성기는 이미지와 JSON 각각 임시 파일에 기록한 후 최종 이름으로 이동하고, 둘이 완성된 뒤에 표준로그 이미지 이벤트를 남깁니다. 원본·수집본의 세 파일이 동시에 나타난다고 보장하지는 않습니다. 수집 도중 또는 강제 종료 시 한쪽만 존재할 수 있으므로 **이미지+JSON+참조 이벤트가 갖춰진 뒤** 매칭을 완료하고, 누락된 쌍은 다음 수집 후 재확인해야 합니다. 정상 Ctrl+C도 시점에 따라 완료되지 않은 제품을 남길 수 있습니다. 기존 시험 파일을 지우지 않으므로 새 규칙만 확인하려면 새 outputRoot로 시험하세요.

## Side 촬영 규칙과 면·포인트

- **4면 각각** 최초 `1 → 5`를 촬영합니다. 둘 다 OK면 해당 면은 통과하며 2·3·4를 촬영하지 않습니다.
- **1 또는 5 중 하나라도 NG**이면 해당 면에서 `2 → 3 → 4`를 **전부** 추가 촬영합니다. 추가 촬영 중 NG가 나와도 남은 포인트를 생략하지 않습니다. 다른 정상 면에 추가 촬영을 전파하지 않습니다.
- 기본 4면 × 2장 = **8장**, 네 면 모두 추가 촬영하면 4면 × 5장 = **20장**입니다. `sideImages`의 기존 양수 값은 호환을 위해 허용하지만 고정 장수를 의미하지 않습니다. `sideImages: 1`도 1장이 아니라 이 규칙을 활성화합니다. 0이면 Side 자체를 끕니다.
- JSON `sideNo`: 1~4, `pointNo`: 실제 포인트 1~5, `inspectionPass`: 최초 1·5는 1, 추가 2·3·4는 2입니다. CSI는 sideNo=null, pointNo=1~csiImages, inspectionPass=1입니다. 스키마 v1의 Side pointNo는 단순 순번이었으므로 새 의미를 구분하기 위해 **schemaVersion=2**로 올렸습니다. Hub는 JSON 원본을 그대로 복사합니다.
- `ngProbability`는 기존대로 제품 불량 시나리오 확률입니다. 불량 제품은 임의의 한 면 이상에서 1/5 중 하나 이상을 NG로 만들고, 추가 2·3·4의 개별 판정도 모의 생성합니다. 정상 제품은 모든 포인트가 OK입니다. 추가 촬영으로 최초 NG를 뒤집는 최종 판정 기준은 아직 정의하지 않았으므로 이번 단계에서는 최초 NG를 유지합니다.

예시(2면의 5번에서 NG):

```text
20261202143025123_P000001_Side_S2_P1_OK.bmp
20261202143025740_P000001_Side_S2_P5_NG.bmp
20261202143026350_P000001_Side_S2_P2_OK.bmp
20261202143026980_P000001_Side_S2_P3_NG.bmp
20261202143027610_P000001_Side_S2_P4_OK.bmp
```

각 BMP와 같은 기본 이름의 `.json`을 함께 생성합니다. filename의 `S2`·`P5`·`NG`와 JSON의 sideNo=2·pointNo=5·result=NG가 일치합니다. 파일명 앞 17자리와 capturedAt도 같은 촬영 시각입니다. 정렬·제품 연결은 계속 JSON의 식별자를 기준으로 하며 PC 시계 차이만으로 매칭하지 않습니다.
