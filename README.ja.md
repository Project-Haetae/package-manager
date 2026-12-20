<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg"><img src="docs/logo.svg" alt="Haetae Package Manager" width="560"></picture></p>

# Haetae パッケージマネージャー

[한국어](README.md) | **日本語**

VRChat プロジェクトの VPM パッケージをインストール・更新する Windows アプリです。VCC と同じリポジトリとプロジェクトを使いますが、パッケージをプロジェクトに入れる前に [Project Haetae](https://github.com/Project-Haetae/core) の検査機能で先に検査します。

> **試験的な機能です。** 大切なプロジェクトはバックアップしてから使用することを推奨します。VRChat および Unity とは関係のない非公式ツールです。

## できること
- プロジェクトごとにインストール済みのパッケージを表示し、インストール・更新・削除・バージョン変更を行います。依存関係は VCC と同じようにそろえて一緒にインストールします。
- 取得したパッケージ（zip）は **ディスクに書き込まずメモリ上で検査** します。危険の表示があれば根拠を示し、確認した後にのみインストールします。
- 同じパッケージを複数のリポジトリが提供している場合、どのリポジトリから取得するか選べます。以前取得したリポジトリが変わるときは、インストール前に知らせます。
- 同じバージョンなのに以前取得したファイルと違う場合は危険として表示します。
- パッケージがインストール時に削除するよう指定した古いファイル（`legacyFolders`/`legacyFiles`）は、選んだもののうち、プロジェクト内の安全な場所にあるものだけを整理します。
- 変更前のファイルはバックアップに残り、最後の操作は「元に戻す」で戻せます。操作が失敗した場合は最初の状態に復元します。
- Unity でプロジェクトを開いたままでも変更できます。Unity が使用中のファイルがある場合は何も変更しません。
- Unity がなくても、パッケージを取得して検査できます。
- 韓国語と日本語に対応しています。

## 守っていること
- パッケージのコードは実行しません。検査はファイルとコードを読む静的検査です。
- VCC の設定とリポジトリのファイルは読むだけです。このアプリで追加したリポジトリは、このアプリにだけ追加されます。
- zip は独自の読み取り処理で展開し、プロジェクトの外を指すパスやリンクは使用しません。
- VRChat 公式のパッケージ名は VRChat のリポジトリからのみ取得します。

危険の表示が悪意を意味するわけではなく、表示がないことが安全を保証するわけでもありません。

## ビルド
.NET 9 SDK が必要です。検査機能（Haetae Core）はサブモジュール `external/haetae` から読み込みます。

```powershell
git clone --recursive https://github.com/Project-Haetae/package-manager.git
dotnet build src/App -c Release -o out/app
```
すでに clone している場合は、先に `git submodule update --init` を実行します。

## テスト
```powershell
dotnet build tests/PmTests -o out/tests
./out/tests/PmTests.exe
```
テストはインターネットに接続せず、偽のリポジトリと一時的なプロジェクトだけを使います。

翻訳は `loc/ja.tsv`（韓国語の原文 ⇥ 日本語）にあります。編集後に `loc/gen.ps1` を実行すると `src/Pm/L.Ja.cs` が作り直されます。

## ライセンス
[MIT](LICENSE)

このアプリはパッケージから身を守るためのツールなので、名前をまねた偽物が出回ると危険です。このリポジトリ以外から入手したものは使用しないことを推奨します。
