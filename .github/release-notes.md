**한국어** · [日本語](#日本語)

> **실험 기능입니다.** 중요한 프로젝트는 백업한 뒤에 쓰세요. VRChat 또는 Unity와 관계없는 비공식 도구입니다.

### 설치
1. `{ZIP}`을 받아 원하는 폴더에 풉니다.
2. `HaetaePm.exe`를 실행합니다. 설치 과정은 없고, .NET도 따로 필요 없습니다 (Windows 10 이상, x64).

아직 코드 서명이 없어서 처음 실행할 때 Windows SmartScreen 경고가 나올 수 있습니다. **추가 정보 → 실행**을 누르면 됩니다.

### 받은 파일 확인하기
이 파일은 GitHub Actions가 이 저장소의 공개된 소스로 빌드했습니다. 받은 파일이 그대로인지 확인할 수 있습니다.
```powershell
gh attestation verify {ZIP} -R Project-Haetae/package-manager
(Get-FileHash {ZIP}).Hash   # {SHA256}
```
이 페이지가 아닌 곳에서 받은 파일은 쓰지 마세요.

---

### 日本語

> **試験的な機能です。** 大切なプロジェクトはバックアップしてから使ってください。VRChat および Unity とは関係のない非公式ツールです。

#### インストール
1. `{ZIP}` をダウンロードし、好きなフォルダーに展開します。
2. `HaetaePm.exe` を実行します。インストール作業はなく、.NET も別途必要ありません（Windows 10 以降、x64）。

まだコード署名がないため、初回起動時に Windows SmartScreen の警告が出ることがあります。**詳細情報 → 実行** を押してください。

#### ダウンロードしたファイルの確認
このファイルは GitHub Actions がこのリポジトリの公開ソースからビルドしたものです。ダウンロードしたファイルが改変されていないか確認できます。
```powershell
gh attestation verify {ZIP} -R Project-Haetae/package-manager
(Get-FileHash {ZIP}).Hash   # {SHA256}
```
このページ以外から入手したファイルは使わないでください。
