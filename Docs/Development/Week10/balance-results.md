# 대표 경로와 비용 검증

실제 Map 씬의 시작 플레이어와 실제 사건 에셋, 런타임 규칙을 사용한 결정적 자동 시뮬레이션이다. 사람의 플레이 시간이나 사용성 평가로 해석하지 않는다. 원본 씬과 사용자 저장은 변경하지 않는다.

짧은 원정 경로는 A1 → B2 → C2 → D2 → E3 → F4다. E3는 기본 배치의 여우 사건이며 우회 선택으로 민첩을 얻는다.

| 시나리오 | 단계 | 칸 | 체력 전후 | 스탯 힘/민/지/운 | 전투 행동 수 |
| --- | --- | --- | --- | --- | --- |
| tutorial-basic | step1 | A1 | 80 → 80/100 | 5/5/6/5 | 0 |
| tutorial-basic | step2 | B2 | 80 → 80/100 | 5/5/7/5 | 0 |
| tutorial-basic | step3 | C2 | 80 → 78/100 | 6/5/7/5 | 2 |
| tutorial-basic | step4 | D2 | 78 → 78/100 | 6/6/7/5 | 0 |
| tutorial-basic | step5 | E3 | 78 → 78/100 | 6/7/7/5 | 0 |
| tutorial-basic | step6 | F4 | 78 → 78/100 | 6/7/7/5 | 0 |
| tutorial-after-failure | step1 | A1 | 80 → 80/100 | 5/5/5/5 | 0 |
| tutorial-after-failure | step2 | B2 | 80 → 80/100 | 5/5/6/5 | 0 |
| tutorial-after-failure | step3 | C2 | 80 → 78/100 | 6/5/6/5 | 2 |
| tutorial-after-failure | step4 | D2 | 78 → 78/100 | 6/6/6/5 | 0 |
| tutorial-after-failure | step5 | E3 | 78 → 78/100 | 6/7/6/5 | 0 |
| tutorial-after-failure | step6 | F4 | 78 → 84/100 | 6/7/6/5 | 0 |
| combat-attack-only | fresh-player | C2 | 80 → 62/100 | 6/5/5/5 | 4 |
| combat-skill-guard | fresh-player | C2 | 80 → 70/100 | 6/5/5/5 | 3 |
| combat-attack-only | fresh-player | G4 | 80 → 33/100 | 5/6/5/5 | 6 |
| combat-skill-guard | fresh-player | G4 | 80 → 66/100 | 5/6/5/5 | 3 |
| combat-attack-only | fresh-player | L8 | 80 → 0/100 | 5/5/5/5 | 6 |
| combat-skill-guard | fresh-player | L8 | 80 → 0/100 | 5/5/5/5 | 8 |
| prepared-three-enemy | combat | C2 | 80 → 78/100 | 6/5/7/5 | 2 |
| prepared-three-enemy | recovery | F4 | 78 → 84/100 | 6/5/7/5 | 0 |
| prepared-three-enemy | combat | G4 | 84 → 70/100 | 6/6/7/5 | 3 |
| prepared-three-enemy | recovery | I1 | 70 → 78/100 | 6/6/7/5 | 0 |
| prepared-three-enemy | combat | L8 | 78 → 44/110 | 6/6/8/5 | 5 |
| item-failure | weak-fire | L1 | 80 → 80/100 | 5/5/5/5 | 0 |
| item-failure | quantity-fixture | I1 | 80 → 80/100 | 5/5/5/5 | 0 |
| resin-recovery | basic | I1 | 80 → 88/100 | 5/5/5/5 | 0 |
| resin-recovery | special-fixture | I1 | 80 → 93/101 | 5/5/5/5 | 0 |
| reward-safety | flee | C2 | 80 → 64/100 | 5/5/5/5 | 0 |
| reward-safety | revisit | C2 | 54 → 54/100 | 6/5/5/5 | 0 |

공격만 하는 비교는 초기 스탯의 개별 전투를 측정한다. 준비된 3연전은 A1·B2에서 지능을 성장시킨 뒤 C2·G4·L8을 연속으로 검사하며, 늑대 뒤 F4 휴식·도적 뒤 일반 쉼터 회복을 사용한다. 전투 사이의 실제 이동 경로를 생략한 전투·회복 자원 압력 비교로, 여섯 칸 목표 경로의 인접 이동 검사는 별도로 수행한다.

부족 수량과 수지 2개 성공 반응은 각각 수지 1개·2개를 주입한 격리 시험이다. 시작 가방에 실제로 수지가 있었다고 기록하지 않는다. 약한 횃불은 실제 시작 가방에서 사용한다.

## 판정

- 통과: six-cell basic route reaches the goal with health and earned resources
- 통과: a failed experiment costs one item but does not block the six-cell route
- 통과: attack and skill/guard policies are measured against all three actual enemies
- 통과: prepared three-enemy challenge remains survivable with exploration growth and rest
- 통과: weak fire and quantity shortfall spend exactly one item and close the encounter
- 통과: two-unit successful reaction costs two and improves recovery over basic rest
- 통과: flee has no reward and resolved victories cannot be farmed

세부 선택, 수량, 실제 사건 이름은 인접 JSON·CSV에 보관한다. 결과가 모든 초기 스탯·행동 조합의 승리를 보장하지는 않는다. 후기 수호자에 준비 없이 공격만 하는 경우의 패배도 난도 비교로 기록한다.
