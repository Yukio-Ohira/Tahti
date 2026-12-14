# AGENTS.md

このファイルは、Tahti（タフティ）のリポジトリで作業するAIエージェントと開発者向けの指示である。

## プロジェクトの概要

Tahtiは、個人のタスクを管理するWindows 11向けのデスクトップアプリ。付箋アプリに書いていたタスクを、忘れずに対処することが目的である。入力の手間が少ないこと、常に手軽に確認できること、人に画面を見せられることを重視する。

## 現在の状態

初版の実装を終え、実際に使いながら不満点を修正する段階に入った（2026-12-15）。Windows 11（x64）用の.NET 10同梱ZIPを、`win-x64` 発行プロファイルで作成する。版は `Directory.Build.props` の `Version` で管理する。手順は [README.md](README.md) を参照する。

要件は決まり、タスクの状態の遷移、優先順の並び順、SQLiteへの保存の規則を実装した。画面は、一覧、入力、行の詳細（保留・再開・中止・案件・期限）、ドラッグと「上へ」「下へ」による並び替え、タスクトレイへの常駐、×ボタンで隠す動作、位置と大きさの保存、履歴（完了・中止の一覧、検索、絞り込み、一覧へ戻す）、秘密のメモ（本文・下書きの保存、確定・破棄、フォーカスを失ったときの非表示）、小窓を呼び出すショートカットキー（既定は Ctrl+Alt+T）とトレイから開く設定画面まで実装した。実行基盤は、C#（.NET 10 LTS）のWPFに決定している（[docs/requirements.md](docs/requirements.md) の9章）。

開発に使うSDKは、SDK 11である。SDK 10は入れない。プロジェクトのTargetFrameworkには `net10.0-windows` を明示する（SDK 11のWPFテンプレートの既定は `net11.0-windows` なので、そのままにしない）。`dotnet new` で作ったプロジェクトは、必ずTargetFrameworkを書き換える。

## プロジェクトの構成

| フォルダー | 内容 |
| --- | --- |
| `src/Tahti.Core` | 画面に依存しないロジック（状態、遷移、並び順、案件ごとの表示の規則、履歴の表示の規則、小窓の位置と大きさの規則、呼び出しキーの規則）。WPFを参照しない |
| `src/Tahti.Storage` | タスクのSQLiteへの保存と読み込み。保存の規則（整合性の確認）は `Tahti.Core` に置き、ここは書き込みと読み込みを行う。画面の操作の窓口（`ListSession`。操作を一覧の複製に行い、保存に成功したときだけ採用する）と、小窓の位置と大きさの保存（`WindowPlacementStore`。`window.json`）、呼び出しキーの設定の保存と切り替え（`ShortcutSettingsStore` と `ShortcutSettingsSession`。`settings.json`）も置く。画面なしでテストするため。WPFを参照しない |
| `src/Tahti.App` | WPFの本体。起動と画面だけを持ち、業務の規則は `Tahti.Core` に置く。`Shell/` に、タスクトレイ、同時起動の防止、小窓の位置の復元と保存、ディスプレイの作業領域の取得、呼び出しキーのWindowsへの登録を置く |
| `tests/Tahti.Core.Tests` | `Tahti.Core` のテスト（xUnit）。規則を足すときは、テストも一緒に足す |
| `tests/Tahti.Storage.Tests` | `Tahti.Storage` のテスト（xUnit）。実際のSQLiteのファイルを一時フォルダーに作って確かめる |

- 状態の遷移や並び順の更新のような、要件の規則は、`Tahti.Core` に書き、画面なしでテストする。画面に規則を書かない。
- 画面からの更新は `ListSession` の `Async` メソッドで行う。更新を呼び出し順に直列化し、SQLiteの保存だけを作業スレッドへ移し、成功後に呼び出し元で一覧を採用する。同期メソッドでUIスレッドを待たせない。非同期の更新が残っている間に同期メソッドを呼ぶと、止まり得る（完了が呼び出し元のスレッドへ戻るため）ので、待たずに `InvalidOperationException` で拒否する。
- ドラッグの画面処理は `Tahti.App/MainWindow.DragDrop.cs`、挿入位置の線は `RowDropAdorner` に置く。画面は座標を前後に変換し、移動の可否は `ListSession.CanMoveRelative`、確定は `MoveRelativeAsync` を使う。案件内の制限と移動の規則は `TaskBoard` と `PriorityOrder` が持つ。更新の順番待ちの間に状態や案件が変わるため、保存する操作の中で最新の一覧から再判定する。
- メモの未保存入力と保存・確定・破棄の順序は `Tahti.Storage/MemoEditSession` が管理する。画面は文字が変わるたびに入力をメモリに保持し、画面を離れるときは本文を先に隠す。保存中の新しい入力を、古い保存完了で消さない。
- 呼び出しキーの規則は `Tahti.Core/Settings`、保存と登録の切り替えは `ShortcutSettingsSession`、Windows への登録は `Shell/ShortcutRegistrar` が持つ。変更候補を先に登録し、`settings.json` の保存成功後に有効化して旧登録を解除する。登録・有効化・解除は UI スレッドで行い、ファイル保存だけを作業スレッドへ移す。終了時は設定の保存完了も待つ。
- 設定は、ルートの `Directory.Build.props`（共通のビルド設定）、`Directory.Packages.props`（パッケージの版の一括管理）、`.editorconfig`、`global.json`（SDKの固定）にある。パッケージの版は、csprojに書かず、`Directory.Packages.props` にだけ書く。
- 警告はエラーとして扱う。警告を `NoWarn` で隠さず、原因を直す。

## ビルド・テスト・実行

```powershell
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
dotnet run --project src/Tahti.App/Tahti.App.csproj
```

コードを変更したら、ビルドとテストを通してから、作業を終える。

## ドキュメント

| ファイル | 内容 |
| --- | --- |
| [Concept.md](Concept.md) | アプリの目的と、重要な点（最初の構想） |
| [docs/requirements.md](docs/requirements.md) | 合意した要件、設計方針、技術選定、採用しなかった案、実装時に決める事項 |

仕様の判断に迷ったら、まず `docs/requirements.md` を読む。

## 仕様を守るための注意

次の点は、ユーザーの意図に直結するため、実装で崩さない。

- 秘密のメモと下書きは、一覧、履歴の検索、AIへ渡す情報、画面に見せる内容に含めない。秘密のメモや下書きの有無を示す印も出さない。
- 通知（リマインド）は作らない。期限は任意入力で、期限切れを色で目立たせない。
- 小窓は常に最前面にしない。×ボタンは隠すだけにし、終了はタスクトレイから行う。
- AI連携は初版に含めない。将来追加するときは、AIへ渡す情報を、通常のタスク項目から明示的に選んだものだけにする。「渡さないものを除く」方式にしない。
- 時系列の状態変更履歴は、初版では保存しない。復帰先は各タスクの現在のデータとして保存する。完了日時と中止日時は、現在の状態に対する値で、一覧へ戻すと消える（時系列の履歴ではない）。

## 変更の進め方

- 仕様を変えるときは、先にユーザーへ確認し、合意してから `docs/requirements.md` を更新する。合意のない仕様を、実装で先行させない。
- `docs/requirements.md` の「実装時に決める事項」は、決めた内容をその文書に反映する。

## コードを書くときの方針

- 日本語で応答する。コードのコメントも、特に指定がなければ日本語で書く。プログラム中級者が理解できる水準にする。
- GitHubで公開する可能性があるため、コードはシンプルに保ち、コメントを充実させる。過度にトリッキーな実装は避ける。
- 使用言語の一般的な慣習に従う。
- 将来の拡張を考え、必要十分なモジュール分割とディレクトリ構成にする。
- Gitにコミットするときは、内容を簡潔に説明する日本語のコミットメッセージを付ける。

## code-review-graph（任意のローカル補助ツール）

- グラフと索引は `.code-review-graph/` に保存する。フォルダー全体を `.gitignore` で除外しており、Gitに追加しない。
- 初回はリポジトリのルートで `code-review-graph build`、変更後やブランチの切り替え後は `code-review-graph update` を実行する。自動更新のフックがない環境では手動で更新する。導入手順は [README.md](README.md) を参照する。
- MCPの呼び出しでは `repo_root` に作業中のリポジトリのルートを指定する。最初に `get_minimal_context_tool` で状態を確認する。
- 呼び出し関係・依存・テストの対応は `query_graph_tool`、変更の影響範囲は `get_impact_radius_tool`、差分のレビューは `detect_changes_tool` を入口にして、読む範囲を絞る。
- グラフの出力だけを根拠にコードを変更せず、実際のソースとテストを読む。矛盾する場合はソースを正とする。検索結果が空でも、未インデックスの可能性がある。
- グラフが未作成・空・古い場合はその旨を伝える。作成・更新の依頼がなければ、通常のファイル検索で調査を続ける。
- Embeddingの作成は任意である。構造の調査のために、外部サービスへの送信やEmbeddingの作成を自動で行わない。

## 議論ボード

`.discussions/` に、設計の議論の記録がある。Git管理の対象外（`.git/info/exclude` で除外）で、コミットしない。議論の結論は `docs/requirements.md` に反映済みなので、通常の作業では読まなくてよい。
