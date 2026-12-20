<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg"><img src="docs/logo.svg" alt="Haetae Package Manager" width="560"></picture></p>

# Haetae 패키지 매니저

**한국어** | [日本語](README.ja.md)

VRChat 프로젝트의 VPM 패키지를 설치하고 업데이트하는 Windows 앱입니다. VCC와 같은 저장소와 프로젝트를 쓰지만, 패키지를 프로젝트에 넣기 전에 [Project Haetae](https://github.com/Project-Haetae/core)의 검사기로 먼저 검사합니다.

> **실험 기능입니다.** 중요한 프로젝트는 백업한 뒤 사용하는 것을 권장합니다. VRChat 또는 Unity와 관계없는 비공식 도구입니다.

## 하는 일
- 프로젝트마다 설치된 패키지를 보여 주고, 설치·업데이트·삭제·버전 변경을 합니다. 의존성은 VCC와 같은 방식으로 맞추어 함께 설치합니다.
- 받은 패키지(zip)는 **디스크에 쓰지 않고 메모리에서 검사**합니다. 위험 표시가 있으면 근거를 보여 주고, 확인한 뒤에만 설치합니다.
- 같은 패키지를 여러 저장소가 제공하면 어느 저장소에서 받을지 고를 수 있습니다. 이전에 받은 저장소가 바뀌면 설치 전에 알려 줍니다.
- 같은 버전인데 이전에 받은 파일과 다르면 위험으로 표시합니다.
- 업데이트할 때는 프로젝트에 설치된 버전도 같은 방식으로 검사해서, 이번 업데이트에서 새로 생긴 기능(예: 인터넷 통신, 가져오자마자 실행)을 따로 알려 줍니다.
- 이 앱의 새 버전은 하루에 한 번 GitHub에서 버전 번호만 확인해 왼쪽 아래에 알려 줍니다. 앱이 직접 받거나 설치하지는 않으며, 설정에서 끌 수 있습니다.
- 패키지가 삭제 대상으로 지정한 이전 파일(`legacyFolders`/`legacyFiles`)은 사용자가 고른 것만, 프로젝트 안의 안전한 위치에서만 정리합니다.
- 변경 전의 파일은 백업으로 남고, 마지막 작업은 '되돌리기'로 되돌릴 수 있습니다. 작업이 실패하면 처음 상태로 복원합니다.
- Unity에서 프로젝트를 열어 둔 상태에서도 변경할 수 있습니다. Unity가 사용 중인 파일이 있으면 아무것도 변경하지 않습니다.
- Unity가 없어도 패키지를 받아 검사할 수 있습니다.
- 한국어와 일본어를 지원합니다.

## 지키는 것
- 패키지의 코드는 실행하지 않습니다. 검사는 파일과 코드를 읽어서 확인하는 정적 검사입니다.
- VCC의 설정과 저장소 파일은 읽기만 합니다. 이 앱에서 추가한 저장소는 이 앱에만 추가됩니다.
- zip은 자체 읽기 도구로 풀고, 프로젝트 밖을 가리키는 경로나 링크는 사용하지 않습니다.
- VRChat 공식 패키지 이름은 VRChat 저장소에서만 받습니다.

위험 표시가 곧 악성이라는 뜻은 아니며, 표시가 없다고 해서 안전이 보장되지도 않습니다.

## 빌드
.NET 9 SDK가 필요합니다. 검사기(Haetae Core)는 서브모듈 `external/haetae`에서 가져옵니다.

```powershell
git clone --recursive https://github.com/Project-Haetae/package-manager.git
dotnet build src/App -c Release -o out/app
```
이미 clone한 경우에는 `git submodule update --init`을 먼저 실행합니다.

## 테스트
```powershell
dotnet build tests/PmTests -o out/tests
./out/tests/PmTests.exe
```
테스트는 인터넷에 접속하지 않고, 가짜 저장소와 임시 프로젝트만 사용합니다.

번역은 `loc/ja.tsv`(한국어 원문 ⇥ 일본어)에 있습니다. 고친 뒤 `loc/gen.ps1`을 실행하면 `src/Pm/L.Ja.cs`가 다시 만들어집니다.

## 라이선스
[MIT](LICENSE)

이 앱은 패키지를 지키려고 만든 도구라서, 이름을 흉내 낸 가짜가 나오면 위험합니다. 이 저장소가 아닌 곳에서 받은 것은 사용하지 않는 것을 권장합니다.
