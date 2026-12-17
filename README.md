# 지도 제작자

지도에 길을 그리고 사건의 결과를 도장으로 남기는 Unity 탐험 RPG입니다. 15×10 지도에서 사건을 열고, 가방 아이템과 스탯을 활용해 선택하거나 턴제 전투를 진행합니다. 진행을 다시 열면 관측한 사건과 전투 상태가 복원됩니다.

## 다른 컴퓨터에서 열기

```sh
git clone --branch codex/final-handoff https://github.com/billra0423/MapGame.git
```

1. Unity Hub에서 **Unity 6000.3.14f1**을 설치합니다. Windows 실행 파일을 만들 때는 Windows Build Support 모듈도 설치합니다.
2. Hub의 **Add**에서 복제한 `MapGame` 폴더를 선택합니다. 첫 실행에서 패키지와 에셋을 가져옵니다.
3. `Assets/Scenes/Map.unity`를 열고 **Play**를 누릅니다. 실행 파일은 **File → Build Profiles → Windows → Build**에서 생성합니다.

## 발표와 시연

[최종 발표 PPTX](Docs/FinalPresentation/MapGame-Final-Presentation.pptx)는 실제 게임 화면, 편집 가능한 비교표, 발표자 노트가 있는 10장입니다.

1. **새 탐험**에서 A1~E1 중 한 칸에 시작합니다. 이웃 칸으로 이동해 사건을 해결하고 지도에 선과 도장을 남깁니다.
2. 첫 원정은 서로 다른 6칸의 사건을 해결하고 C2 늑대 제압과 F4 약초샘 조사를 마치면 완료됩니다. 검증 시연 경로 예시는 A1 → B2 → C2 → D2 → E3 → F4입니다.
3. C2에서 전투 도중 **진행 저장**한 뒤 다시 실행하면 턴과 체력 복원을 보여줄 수 있습니다. 그린 선은 **지도 저장**으로 기록합니다.

[전투 중 복원 캡처](Docs/Development/Week11/Player-e83dc568/02-restored-combat.png) · [첫 원정 완료 캡처](Docs/Development/Week11/Player-e83dc568/03-expedition-complete.png) · [아이템 직접 회복 캡처](Docs/Development/Week10/Recovery-da94a68c/08-combat-recovery.png)

## 개발 자료

| 자료 | 볼 수 있는 내용 |
| --- | --- |
| [RPG 구현 안내](Assets/TextRpg/README.md) · [사건과 아이템 목록](Assets/TextRpg/Examples/CONTENT.md) | 사건 데이터, 스탯 전투, 태그·레벨 판정, 회복과 저장 |
| [공책 사용과 저장](Assets/Notebook/README.md) | 페이지별 자동 저장과 지도 입력 처리 |
| [10주차 밸런스 검증](Docs/Development/Week10/balance-results.md) · [결과 CSV](Docs/Development/Week10/balance-results.csv) | 원정 경로, 선택과 실패, 전투와 회복 |
| [11주차 적응형 배치](Docs/Development/Week11/README.md) · [CPU 측정](Docs/Development/Week11/encounter-performance.txt) | 이득·긴장·위협·반복 평가, 관측 고정, Windows 이어하기 검증 |
| [14회차 그리기 비교](Docs/Development/Week14/README.md) · [기본 측정 CSV](Docs/Development/Week14/drawing-benchmark.csv) · [초대형 참고 CSV](Docs/Development/Week14/drawing-stress.csv) | 저장 용량, 30획 그리기, 저장·복원 시간 |
| [픽셀](Docs/Development/Week14/drawing-screenshots/pixel.png) · [벡터](Docs/Development/Week14/drawing-screenshots/vector.png) · [혼합](Docs/Development/Week14/drawing-screenshots/hybrid.png) | 3072×2048 지도에서 세 저장 방식으로 복원한 선 |

현재 게임 지도는 PNG로 저장합니다. 실험에서 세 방식의 복원 픽셀이 일치했습니다. 벡터는 파일이 가장 작고 픽셀은 복원이 가장 빨랐습니다. 고정된 배경 위에 수정 가능한 획을 유지해야 하는 경우에 혼합을 고려합니다. 초대형 12288×8192 값은 별도 부하 시험 기록입니다.

## 검사 실행

- **Tools → Text RPG → Encounter Scores and Performance**에서 후보 사건 설명, 점수 근거, 가중 추첨 시간과 메모리 할당량을 확인합니다.
- **Tools → Map Drawing → Run drawing mode benchmark**에서 소형·중형·대형을 다시 측정합니다. 에디터에서 환경에 따라 시간이 달라질 수 있습니다.
- **Tools → Text RPG → Run integration checks**에서 씬, 에셋, 저장과 이동을 확인합니다.
- .NET 9 SDK에서 독립 테스트를 실행할 수 있습니다.

```sh
dotnet run --project "Assets/TextRpg/Tests~/DomainChecks.csproj"
dotnet run --project "Assets/MapStamps/Tests~/StampChecks.csproj"
```

## 기존 플레이 기록 옮기기

Windows 기본 저장 폴더는 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\mapGame`입니다. 플레이하던 상태도 옮기려면 게임을 닫은 후 이 폴더의 `exploration-progress.json`, `map-stamps.json`, `player_map.png`, `notebook/`를 새 컴퓨터의 같은 게임 저장 폴더에 복사합니다. 파일이 이미 있으면 먼저 백업합니다.
