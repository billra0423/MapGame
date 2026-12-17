# 예제 사건과 숨겨진 아이템 반응

이 문서는 개발용 콘텐츠 목록입니다. 아래 태그·레벨·필요 수량은 플레이 화면에 표시하지 않습니다. 플레이어는 보유한 아이템을 먼저 시도한 뒤 상황 반응으로 결과를 확인합니다.

현재 사건은 일반 사건 23개와 전투 사건 3개를 합쳐 26개입니다. 기본 풀은 Quiet Clearing과 일반 사건 16개를 합친 17종이며, 기존 6개 좌표 예외는 유지합니다. A1은 첫 기본 사건이며 다른 칸의 기본 배치는 좌표에서 결정되어 재방문할 때 바뀌지 않습니다.

## 아이템의 개발용 태그

| 에셋 | 이름 | 숨겨진 태그와 레벨 |
| --- | --- | --- |
| Bandage | 붕대 | Medicine 1, Bind 1 |
| Healing Herb | 치유 약초 | Medicine 2, Aroma 1 |
| Old Key | 낡은 열쇠 | Unlock 1, Metal 1 |
| Torch | 횃불 | Fire 1, Light 1 |
| Rope | 튼튼한 밧줄 | Bind 2, Pull 1 |
| Waterskin | 물주머니 | Water 1, Cool 1 |
| Knife | 작은 칼 | Cut 2, Pry 1, Metal 1 |
| Raw Meat | 날고기 | Food 1, Bait 1 |
| Cooked Meat | 구운 고기 | Food 2, Bait 1 |
| Resin | 끈끈한 수지 | Adhesive 1, Fuel 2 |
| Flint | 부싯돌 | Spark 1, Strike 1 |
| Blazing Oil | 타오르는 기름병 | Fire 3, Fuel 3, Light 3 |
| Iron Crowbar | 쇠지렛대 | Force 3, Pry 3, Metal 2 |
| Honey Jar | 벌꿀병 | Food 2, Medicine 1 |

## 기본 사건 풀

| 에셋 | 상황 | 아이템 반응의 개발용 조건 |
| --- | --- | --- |
| Quiet Clearing | 빈터의 풀과 흔적 조사 | Aroma 1 |
| Hunter Supper | 사냥꾼의 저녁 | Fire 1 · 도구 유지 |
| Echo Cave | 메아리 동굴 | Light 1 · 도구 유지 |
| Fallen Tree | 길을 막은 쓰러진 나무 | Cut 2 · 도구 유지 / Force 3 · 도구 유지 |
| River Snare | 물 위의 작은 주머니 | Bind 2 · 도구 유지 |
| Thorned Gate | 가시에 덮인 문 | Cut 2 · 도구 유지 |
| Stalled Cart | 진창에 빠진 수레 | Force 2 · 도구 유지 / Bind 2 · 도구 유지 |
| Rain Shelter | 빗물이 새는 쉼터 | Adhesive 1 · 2개 소모 |
| Mossy Well | 이끼 낀 우물 | Bind 2 · 도구 유지 |
| Fox at Crossing | 갈림길의 여우 | Food 1 · 1개 소모 |
| Sunken Shrine | 물이 찬 작은 사당 | Light 2 · 1개 소모 |
| Worn Milestone | 글씨가 지워진 이정표 | Water 1 · 1개 소모 |
| Wind Chime Camp | 바람 종이 달린 야영터 | Metal 1 · 도구 유지 |
| Broken Waterwheel | 멈춘 물레방아 | Force 2 · 도구 유지 |
| Insect Swarm | 길목의 벌 떼 | Aroma 1 · 1개 소모 / Fire 1 · 도구 유지 |
| Shivering Wanderer | 추위에 떠는 길손 | Fire 1 · 도구 유지 |
| Damp Thicket | 빽빽한 젖은 덤불 | Fire 3 · 1개 소모 |

## 좌표별 사건

| 좌표 | 사건 | 조건 |
| --- | --- | --- |
| B2 | Injured Traveler | Medicine 1 또는 2 중 충족하는 높은 단계 |
| C3 | Sealed Cache | Unlock 1 |
| D2 | Broken Bridge | Bind 2 |
| F4 | Herbal Spring | Medicine 2 |
| J6 | Abandoned Camp | Unlock 1 |
| O10 | Survey Lookout | Medicine 2 |

## 시도와 결과

전투 고정 배치는 C2 `Forest Wolf`(체력 42·공격 9·방어 2·민첩 3), G4 `Roadside Bandit`(60·12·4·5), L8 `Stone Guardian`(90·16·8·2)입니다. 기본 집중은 모두 3입니다. 늑대는 힘 1·날고기 2·체력 6 회복, 도적은 민첩 1·밧줄 1·체력 8 회복, 수호자는 지능 1·최대 체력 10·낡은 열쇠 1·체력 15 회복을 승리 결과로 적용합니다.

전투의 공격·방어·기술·도주는 별도 턴 규칙을 사용합니다. 아래의 숨겨진 아이템 실험 규칙은 일반 사건에 적용하며 전투 중에는 사용할 수 없습니다. 도주하면 완료한 칸에 추가하지 않고 다시 들어와 싸울 수 있습니다.

- 횃불의 Fire 1은 Hunter Supper의 고기를 익히기에 충분합니다.
- 같은 횃불을 Damp Thicket에서 사용하면 작은 불꽃이 젖은 가지에서 사라졌다는 문장으로 실패를 확인합니다. 선택한 횃불 1개를 소모하고 해당 칸의 사건은 즉시 종료합니다. 개발용 진전 조건은 Fire 3입니다.
- Rain Shelter의 틈을 메우는 성공 반응은 Adhesive 1을 가진 아이템 2개를 소모합니다. 하나뿐이어도 시도할 수 있지만 틈 전체를 마무리하지 못했다는 문장으로 실패하며 선택 아이템 1개를 소모하고 사건이 종료됩니다.
- 태그가 맞지 않거나 레벨·수량이 부족한 실패 시도는 선택한 아이템 1개를 소모하고 즉시 사건을 끝냅니다. 사전에 정답 여부로 사용 버튼을 막거나 다른 방법을 다시 시도하라고 안내하지 않습니다.
- 성공 시에는 각 반응의 consume과 amount 설정을 적용합니다. 성공한 특수 분기에서 같은 반응을 다시 적용하는 처리와 중복 비용 방지는 런타임 규칙을 따릅니다.
- 사건 본문은 장소와 관찰한 상태를 설명합니다. 정답 아이템 이름·숨겨진 태그·요구 레벨을 미리 안내하지 않습니다.
- 기본 선택지는 아이템 없이도 사건을 끝낼 수 있게 유지합니다. 성공한 특수 반응의 선택 결과는 별도의 체력·스탯·보상을 적용할 수 있습니다.

## 확장 방법

아이템의 tags에 성질과 레벨을 추가하고 사건의 itemInteractions에 requiredTag와 minimumLevel을 지정합니다. 서로 다른 아이템이 같은 성질과 충분한 레벨을 가졌다면 같은 반응을 만들 수 있습니다. 실패 문구는 부족한 성질의 이름이나 숫자를 설명하지 말고 그 장소에서 실제로 보이는 변화를 쓰세요.
