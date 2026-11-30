# 개발 PC Studio 연결 확인 (시험용)

## 역할

서버 PC의 DatasetHub Desktop이 등록된 개발 PC IPv4 주소로 HTTP 요청을 보냅니다. 개발 PC에서 `Start-Studio-LAN.bat`를 실행하면 Studio 테스트 웹 서버가 TCP 5173에서 `/__studio/health`에 JSON 응답을 반환합니다. 서버만 연결 성공/실패를 표시합니다. 개발 PC 브라우저는 서버의 상태를 표시하거나 등록하지 않습니다.

```
서버 PC / DatasetHub Desktop → http://개발PC_IP:5173/__studio/health → 개발 PC / Studio 시험 서버
```

## 사용

1. 개발 PC에서 [EquipmentAIStudio PR #7](https://github.com/WithMK/EquipmentAIStudio/pull/7)의 변경을 받고 `Start-Studio-LAN.bat`를 실행합니다. 콘솔에 표시된 실제 IPv4를 확인합니다.
2. 개발 PC의 Windows 방화벽에서 현재 시험용 네트워크의 인바운드 TCP 5173을 허용합니다. 운영망 전체에 일괄 개방하지 마세요.
3. 서버 PC에서 DatasetHub Desktop을 실행하고 `개발 PC 연결` 메뉴로 이동합니다. 표시 이름과 개발 PC IPv4를 입력하고 `PC 등록`을 누릅니다. 목록은 `config/development-pcs.json`에 저장됩니다.
4. `전체 연결 확인`을 누르거나 화면을 열어 둔 채 30초 갱신 결과를 확인합니다. 시간 제한은 PC당 4초입니다. 실패해도 다른 PC 확인은 계속합니다.
5. 실패 시 서버 PC PowerShell에서 `Test-NetConnection 개발PC_IP -Port 5173`을 실행합니다. IP, 두 PC의 망/VLAN, Studio 실행 창, 개발 PC 방화벽을 점검합니다. `localhost`는 서버 자신이라 등록할 수 없습니다.

연결 성공은 IP·포트 연결에 더해 응답 JSON의 `service=EquipmentAIStudio preview`, `status=ok`를 확인한 결과입니다. Ping 응답이나 웹페이지가 열렸다는 사실만으로 성공 처리하지 않습니다. Studio 프로세스가 종료되면 다음 갱신에서 실패로 바뀝니다. 해당 화면을 떠나면 주기 조회는 중단됩니다.

이것은 **Studio 개발용 웹 서버의 도달 여부**만 확인합니다. DatasetHub 수집, SMB 공유, 검사 데이터 API, 개발 PC의 실제 사용자 접속 여부를 판단하지 않습니다. 상용 운영 시 별도 인증과 서비스 배포 방식이 필요합니다.
