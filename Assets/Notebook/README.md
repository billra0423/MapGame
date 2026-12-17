# 자유 필기 도감 · 빈 공책

Map 씬 오른쪽 아래의 **도감 / 공책** 버튼으로 엽니다. 게임 화면에 포커스가 있으면 **N**으로 열고 닫을 수 있고, **Esc**로도 닫습니다.

빈 종이 위에서 마우스 왼쪽 버튼이나 터치로 자유롭게 글씨와 그림을 남깁니다. 펜·지우개·실행 취소, 네 가지 색상과 굵기 조절을 제공합니다. **Ctrl+Z**는 펼친 페이지의 필기를 실행 취소합니다. 페이지를 넘기면 해당 페이지의 실행 취소 이력은 새로 시작합니다.

**이전 / 다음**으로 페이지를 넘깁니다. 마지막 장에서 다음을 누르면 빈 페이지가 한 장 생깁니다. 페이지별 그림과 마지막으로 펼친 위치는 자동 저장되며 게임을 다시 실행해도 복원됩니다. 공책이 열려 있는 동안에는 지도 입력과 지도의 Ctrl+Z를 막습니다.

## 저장

저장 위치는 `Application.persistentDataPath/notebook`입니다.

- `notebook-state.txt`: 페이지 수와 마지막 페이지 위치
- `page-0001.png`, `page-0002.png`, …: 각 페이지의 필기

페이지를 넘기거나 닫기 전, 필기 후 잠시 멈췄을 때, 포커스 해제·일시정지·비활성화 시 저장합니다. 저장에 실패하면 공책을 열린 채 유지하며 재시도합니다. PNG와 페이지 정보는 임시 파일을 완성한 뒤 교체합니다. 손상된 파일은 덮어쓰지 않으며, 저장 실패 뒤 스크립트가 재로드되어도 살아 있는 텍스처에서 미저장 필기를 복구합니다. 지도 그림 파일과 별도로 저장합니다.

## 씬 구성

- `Map UI / Notebook Controller`: `NotebookController`와 씬 UI 참조
- `Map UI / Notebook Modal`: 배경 입력을 막는 공책 창
- `Notebook Page`: `RawImage`와 `NotebookPageInput` 필기 표면
- `NotebookDocument`: 페이지 순서와 파일 경로 관리
- `MapDrawingCanvas`: 지도와 공책이 공유하는 픽셀·브러시·PNG 처리

UI는 Map 씬에 저장되어 있습니다. 다시 구성할 때는 편집 모드에서 **Tools → Notebook → Install scene UI**를 실행합니다. 이 도구는 기존 공책 UI를 교체하고 Map 씬을 저장합니다. 플레이어가 작성한 공책 파일은 유지합니다.

## 검증

**Tools → Notebook → Run integration checks**에서 세로 캔버스, 페이지 정보, 씬 버튼 연결, 포인터 필기·페이지 분리·재열기, 저장 실패 후 미저장 필기 복구의 5개 묶음을 검사합니다. 결과는 `Logs/notebook-integration-result.txt`입니다.

**Tools → Text RPG → Run Play mode checks**는 실제 게임 초기화와 씬 버튼을 통해 지도·RPG·공책의 동작을 검사한 후 편집 모드로 돌아옵니다. 결과는 `Logs/text-rpg-playmode-result.txt`입니다. 모든 자동 검사 데이터는 `Temp` 안에 저장합니다.

배치 진입점은 `MapGame.Notebook.Editor.NotebookChecks.RunBatch`, `MapGame.TextRpg.Editor.RpgPlayModeChecks.RunBatch`이며 Unity를 별도로 실행할 때 사용합니다. 열린 편집기에서는 위 메뉴를 사용합니다.
