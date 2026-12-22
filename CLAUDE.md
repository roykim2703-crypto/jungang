# 프로젝트 작업 안내

이 저장소는 Unity 6000.6.0f1로 만든 19×19 증강 육목 게임이다. 사용자와 한국어로 소통한다.

## Unity 연결

Claude Code에 프로젝트 전용 `unity` MCP 서버가 등록되어 있다. Unity Hub에서 이 프로젝트를 열고 MCP의 상태 확인 도구로 연결을 확인한 뒤 작업한다.

터미널에서 직접 확인할 때는 다음 PowerShell 명령을 사용한다.

```powershell
& 'C:\Program Files\Unity Hub\resources\unity.exe' command editor_status --project-path 'C:\Users\royki\douge game\jungang' --format json
```

실행 중인 Unity Editor가 연결되어 있으면 씬, 프리팹, 에셋은 Editor 도구를 통해 수정하고 저장한다. `.unity`, `.prefab`, `.asset` YAML을 직접 수정하지 않는다. 스크립트를 바꾸면 컴파일과 콘솔 오류를 확인한다.

## 카드 데이터와 규칙

- 카드 데이터 원본은 `Assets/Scenes/Game.unity`의 `CardManager > Card List`다. Inspector에서 편집한 값을 실행 시 JSON으로 덮어쓰지 않는다.
- `Assets/Resources/AugmentCatalog.json`은 기존 참고 데이터다. 이 파일만 수정해도 게임에 적용된다고 판단하지 않는다.
- 카드 ID는 저장과 네트워크 동기화에 쓰이므로 임의로 변경하지 않는다.
- 카드 관리 코드는 `Assets/김민균/Script/Card/`, 게임 규칙은 `Assets/문지후/scripts/Rules/AugmentBoard.cs`와 `AugmentBoard.Expansion.cs`에 있다.
- 카드 정리는 `Docs/AddedCardsByGrade.md`와 `Docs/AugmentExpansion.md`를 참고한다.

## 작업 원칙

- 사용자가 이후 배포를 요청하기 전에는 배포하지 않는다.
- 기존 미커밋 변경 사항을 보존한다. 작업과 관계없는 씬, 폰트, 프로젝트 설정을 덮어쓰지 않는다.
- 테스트는 변경한 기능에 필요한 범위만 수행한다.
- 모바일 가로 화면, 터치 착수 확인, PC 플레이, 방장·참가자의 비공개 증강 처리를 함께 고려한다.
