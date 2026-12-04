# DatasetHub

설비 PC의 표준 `.log`와 검사 이미지를 중앙 PC로 가져와 복사 이력을 SQLite에 기록하는 Windows 시험용 프로그램입니다. 현재는 **파일 수집 단계**이며 이미지 내용 분석과 Dataset 생성은 아직 구현 전입니다. 이미지와 같은 이름의 JSON 메타데이터는 함께 수집합니다. 개발 내용은 [PR #3](https://github.com/WithMK/DatasetHub/pull/3)의 `feat/studio-status-api` 브랜치에 있습니다. `main` 브랜치에는 아직 이 실행 프로그램이 없습니다.

## EXE를 바로 실행하기

Windows x64에서 [Studio 연동 브랜치의 Windows 빌드](https://github.com/WithMK/DatasetHub/actions/workflows/collector.yml?query=branch%3Afeat%2Fstudio-status-api)에서 통과한 실행의 `DatasetHub-Windows-x64`를 사용하거나, 아래의 Visual Studio 빌드 방법을 사용합니다. CI 아티팩트는 보관 기한이 있으므로 링크가 만료되면 [PR의 최신 통과한 Actions 실행](https://github.com/WithMK/DatasetHub/actions)에서 `DatasetHub-Windows-x64`를 받으세요. 다운로드한 ZIP 안의 `DatasetHub-Windows-x64.zip`을 **한 번 더 압축 해제**한 뒤 `DatasetHub.Desktop.exe`를 실행합니다. 이 ZIP은 .NET 런타임을 포함하므로 VS와 SDK 설치가 필요하지 않습니다.

Visual Studio 2026으로 빌드할 경우:

1. `feat/studio-status-api` 브랜치를 내려받아 저장소 루트의 **`DatasetHub.sln`**을 엽니다. VS의 `.NET 데스크톱 개발` 워크로드와 .NET 10 SDK가 필요합니다.
2. **빌드 → 솔루션 빌드**를 누릅니다. NuGet 복원에 실패하면 패키지 접근 설정을 확인합니다.
3. 탐색기에서 **`run\Debug\DatasetHub.Desktop.exe`**를 실행합니다. Release로 빌드했다면 `run\Release\DatasetHub.Desktop.exe`입니다. 설정은 솔루션 루트의 **`config\`**에서 읽습니다. 솔루션 폴더 이름이 `DataCollect`라면 `DataCollect\config\`입니다.

실행 파일 창 제목은 `DatasetHub`이며 왼쪽 메뉴에서 각 모듈을 엽니다. 오래된 EXE의 `찾아보기` 종료 문제가 남아 있다면 브랜치를 업데이트하고 솔루션을 **정리 → 다시 빌드**하세요. VS를 사용한 실행 안내는 [docs/visual-studio.md](docs/visual-studio.md)에 있습니다.

## 실시간 로그·이미지 생성기 (초안)

별도 프로그램 `DatasetHub.Simulator`로 실제 시간에 맞춰 SEM_LOG 2.0 표준로그(TAB 11컬럼, 날짜 폴더/시간별 `_Trimming.log`)와 짧은 이름의 CSI/Side BMP·이미지별 JSON 메타데이터를 생성합니다. ProductID·ImageID로 표준로그와 연결할 수 있습니다. 파일명에 촬영시각·면·포인트·OK/NG를 표시하고 Side는 각 면의 1/5 검사 후 NG이면 2/3/4를 모두 촬영합니다(제품당 8~20장, 빠른 모드도 동일). **다른 테스트 PC로 옮길 때는 `Build-Simulator.bat`를 실행하고 `artifacts/DatasetHub-Simulator-Windows-x64` 폴더 전체를 복사하세요. .NET 설치 없이 실행하는 독립 배포본입니다.** `Start-Simulator.bat --fast --cycles 2`로 약 12초 시험을 시작하세요. 기본 설정은 `config/simulator.example.json`이며 출력 폴더는 `runtime/simulator-source`입니다. 같은 PC에서는 생성된 `collector.json`을 사용할 수 있고, **다른 PC의 Hub에서는 생성 폴더를 공유한 UNC 경로**를 설비 관리에 등록해 수집합니다. 자세한 설정·경로·검증 방법은 [생성기 설명서](docs/SIMULATOR.md)를 참고하세요.

## 모의 로그로 첫 수집 확인

VS 빌드본은 **솔루션 루트(`DataCollect`)**의 PowerShell에서 아래처럼 실행합니다. ZIP 실행본은 압축을 해제한 프로그램 폴더에서 같은 명령을 사용합니다.

```powershell
.\scripts\New-MockLogs.ps1
.\run\Debug\DatasetHub.Desktop.exe
```

ZIP 실행본에서는 두 번째 명령을 `.\DatasetHub.Desktop.exe`로 바꾸세요. 스크립트는 첫 회에만 실행합니다. 동일한 `2026102610_DEMO001.log`가 있으면 덮어쓰지 않고 종료합니다. UI에는 솔루션 루트의 `config\collector.local-example.json`이 자동 표시됩니다. ZIP 실행본은 압축 해제 폴더의 `config\`를 사용합니다.

1. **기간 직접 지정**을 끈 상태에서 **수집 시작**을 누릅니다. 첫 실행은 원본 경로의 모든 `yyyyMMdd` 폴더를 확인합니다.
2. 첫 실행에서 `새 복사본 1`, `발견한 .log 1개`을 확인합니다.
3. 다시 수집하면 `기존 확인 1`로 표시됩니다.
4. 복사본은 설정 폴더의 상위 폴더에 있는 `runtime\archive\Data`, 이력 DB는 `runtime\history.db`에 저장됩니다. `config/collector.local-example.json`의 경로는 **그 설정 파일이 있는 폴더 기준**으로 해석됩니다.

`찾아보기`는 앱 내부의 JSON 파일 선택 창입니다. 취소하면 기존 설정 경로를 유지합니다. 자동 반복을 켜면 **1·5·10·30·60분** 중 선택한 간격으로 오늘과 이전 2일을 다시 검사합니다. 기본 주기는 5분이고, 앱을 닫으면 반복이 멈춥니다. 주기 시간은 직전 검사 **종료 후 대기 시간**입니다. 특정 과거 날짜를 확인하려면 자동 반복을 끄고 기간을 선택하세요.

화면의 **원본 경로별 수집 현황**에는 경로마다 날짜 폴더·발견한 로그·갱신·변경 없음·실패 수와 가장 최근 파일 수정 시각을 표시합니다. 기본 수동 실행은 날짜 지정 없이 전체 폴더를 검사합니다. 자동 반복은 첫 회 전체 확인 후 오늘과 이전 2일만 주기적으로 확인합니다. 과거 범위를 다시 수집하려면 **기간 직접 지정**을 켜세요.

PC별 복사본 저장 구조와 기존 데이터 처리 안내는 [수집 저장 구조](docs/COLLECTION-STORAGE.md)를 참고하세요.

## 다른 설비 PC의 로그 경로 등록

예제 설정을 `config\collector.local.json`으로 복사하고 PC별 `sourceRoot`를 서버에서 접근할 수 있는 SMB 공유 경로로 바꿉니다. 예를 들어 설비 PC의 `D:\Log`를 `Log`로 공유했다면 JSON에는 다음처럼 입력합니다. UI에서 이 새 설정 파일을 선택하세요.

```json
{
  "destinationRoot": "E:\\DatasetHub\\Raw",
  "databasePath": "C:\\DatasetHub\\Db\\history.db",
  "completionSuffix": "",
  "equipments": [
    {
      "machineId": "TRIM001",
      "enabled": true,
      "pcs": [
        { "pcId": "CTRL", "sourceRoot": "\\\\192.168.10.101\\Log" },
        { "pcId": "SIDE", "imageSourceRoot": "\\\\192.168.10.102\\Log\\Image" },
        { "pcId": "CSI", "imageSourceRoot": "\\\\192.168.10.103\\Log\\Image" }
      ]
    }
  ]
}
```

`destinationRoot`는 복사본을 보관할 서버 PC의 기본 폴더입니다. 그 아래 `Data\MachineId\PcId\Log`와 `Data\MachineId\PcId\Image`로 분리합니다. 기본 폴더 이름이 이미 Data이면 그 폴더를 그대로 사용합니다. 이전 설정의 `archiveRoot`도 지원합니다. 두 항목을 함께 쓰면 같은 경로여야 합니다. 실행하면 화면의 메시지에 적용된 저장 경로가 표시됩니다.

복사본은 원본과 같은 날짜 폴더·파일명으로 저장됩니다. 예를 들어 `sourceRoot\20261026\2026102610_TRIM001.log`는 `destinationRoot\Data\TRIM001\CTRL\Log\20261026\2026102610_TRIM001.log`가 됩니다. 원본이 갱신되면 같은 경로의 파일을 교체하며 이전 내용은 보존하지 않습니다. 버전 보관 코드는 마련되어 있지만 현재는 꺼져 있고 추후 옵션으로 제공할 예정입니다. PC별 폴더가 분리되므로 같은 설비의 여러 PC에서 날짜·파일명이 같아도 충돌하지 않습니다. 설정 파일을 선택하면 machineId 중복 여부를 즉시 검사하고, 중복이면 수집 시작을 막습니다. 이전 구조의 복사본은 이동·삭제하지 않습니다. 새 경로에 파일이 없으면 기존 이력이 있어도 원본에서 다시 수집하며 이미지 안정화 확인도 유지합니다.

`sourceRoot`는 로그 기본 폴더입니다. 설비 PC에서는 `D:\Log`를 지정하고, 중앙 서버에서는 이를 공유한 경로(예: `\\192.168.10.101\Log`)를 지정합니다. 그 아래 `yyyyMMdd\*.log`를 찾습니다. 예: `D:\Log\20261026\2026102610_TRIM001.log`. 설비 대수는 설정 목록으로 늘릴 수 있습니다. 서버 PC 탐색기에서 공유 경로를 먼저 열어 읽기 권한을 확인하세요. `설비 관리` 메뉴에서 설비 및 PC 목록을 편집·저장할 수 있습니다.

수집기를 로그가 있는 PC에서 직접 실행한다면 같은 항목을 `"sourceRoot": "D:\\Log"`로 설정하세요. 기본 예제 설정은 모의 검증용 경로를 사용하므로 실제 로그를 가져올 때에는 이 값을 반드시 변경해야 합니다.

이미지는 검사 PC별 `imageSourceRoot`를 지정합니다. 이 경로 바로 아래 `yyyyMMdd` 날짜 폴더 중 선택한 기간의 폴더만 열고, 그 아래 Thermal·Side 등 모든 하위 폴더를 재귀 탐색합니다. 파일 수정일로 날짜 폴더를 고르지 않습니다. `.png`, `.tif`, `.tiff`, `.jpg`, `.jpeg`, `.bmp`를 지원하며 파일명은 해석하지 않습니다. 원본의 하위 경로와 파일명 그대로 `destinationRoot\Data\machineId\pcId\Image\yyyyMMdd\...`에 저장합니다. 새 이미지나 변경된 이미지는 크기·수정 시각이 두 번의 탐색에서 같고 첫 관측 후 기본 30초(`imageStableSeconds`)가 지나야 복사합니다. `.partial` 임시 파일과 SHA-256으로 복사본을 검증하며, 오류나 원본 변경 시 다음 주기에 재시도합니다.

현재 수집 단계에서는 `.log`의 내부 인코딩·필드·내용을 검사하거나 파싱하지 않습니다. 전체 복사에서는 크기·수정 시각·SHA-256을 확인하며, 이어 쓰기에서는 기존 끝부분과 복사 전후 원본 크기·수정 시각을 확인합니다.

주기 확인에서 크기와 수정 시각이 그대로면 건너뛰고, 커진 파일은 기존 저장본의 끝부분을 확인한 뒤 **추가된 바이트만 복사**합니다. 파일이 줄거나 기존 부분이 바뀌면 전체 파일을 다시 복사합니다. 화면의 `추가분`은 해당 회차에 이어 붙인 바이트 수입니다.

기본 `completionSuffix`는 빈 문자열이며 `.done` 파일이 없어도 현재 보이는 로그를 복사합니다. 같은 경로의 로그가 나중에 바뀌면 이전 복사본을 새 내용으로 교체합니다. 복사본은 **그 시점의 관측 결과**이며 최종 완료를 뜻하지 않습니다. 1분 주기는 로그 전체를 자주 읽으므로 실제 설비 부하를 측정해야 합니다. Windows 서비스 실행, 실제 설비 SMB/로그 인코딩 검증은 아직 완료되지 않았습니다. 자세한 동작은 [갱신 로그 수집 규칙](docs/rolling-log.md)에 있습니다.

## 개발 문서

- [시스템 전체 설계](docs/system-design.md)
- [표준 로그 입력 계약](docs/standard-log-input.md)
- [수집기 구현 및 검증 범위](docs/collector-prototype.md)
- [기본 파서 범위](docs/parser-prototype.md)
- [Windows ZIP 사용법](docs/windows-bundle.md)
- [솔루션의 Git 수정 표시 처리](docs/solution-git-status.md)

실제 생산 로그·이미지·운영 DB·접속 자격증명은 이 공개 Git 저장소에 올리지 않습니다.

## 범용 Desktop Framework

기존 EXE에서 왼쪽 메뉴로 데이터 수집과 모듈 예제를 전환합니다. [아키텍처 및 새 모듈 추가 방법](docs/UI-FRAMEWORK.md)을 참고하세요.

## 설비 관리

`설비 관리` 메뉴에서 기존 JSON을 불러와 설비·PC·로그/이미지 경로를 수정하고 저장할 수 있습니다. 앱 시작 시 적용된 메모리 설정을 자동 표시하고 전체 PC 연결 확인을 실행하며, 이후 2분마다 확인합니다. 수집 모니터링과 Studio API는 같은 최신 연결 결과를 사용하고 마지막 수집 결과와 구분합니다. [사용법과 수집 중 적용 정책](docs/EQUIPMENT-MANAGEMENT.md)을 참고하세요.

## Studio에서 수집 상태 조회

Desktop 실행 중 `127.0.0.1:5180/api/hub/status`에 읽기 전용 상태 API를 제공합니다. 활성 Collector 설정 파일의 설비/PC 목록과 기존 SQLite 수집 이력·공유 경로 접근 결과를 사용합니다. API는 서버 PC 안에서만 접속할 수 있으며, Studio의 `Start-Studio-Connected.bat`가 같은 서버에서 이를 프록시합니다. 웹 새로고침은 SMB 폴더를 재탐색하지 않습니다. 연결 확인 시각과 수집 시각은 별도로 확인하세요. 연결 상태는 시작 직후/2분 주기 확인 결과이며 수집 성공을 의미하지 않습니다. 자세한 사용법은 [Studio 연동](docs/STUDIO-HUB-STATUS.md)을 참고하세요.

## 수집 모니터링

`수집 모니터링`에서 PC별 마지막 실행·정상 완료 시각, 로그/이미지 실적, 실행·오류 이력을 조회하고 선택 설비/PC를 기간 지정 재수집할 수 있습니다. [상태 판정 및 사용법](docs/COLLECTION-MONITORING.md)을 참고하세요.

## 수집 안정성 및 자동 복구

실패 회차는 제한된 Backoff 재시도로 재확인하고, 자동 전체 모드에서는 장애 후 과거 날짜도 대조합니다. 무진행 Timeout은 취소를 요청하되 기존 작업 종료 전 중복 실행하지 않습니다. [설정·장애 복구·Heartbeat/Watchdog 운영 안내](docs/COLLECTION-RELIABILITY.md)를 참고하세요.
