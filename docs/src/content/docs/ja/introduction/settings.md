---
title: 設定
description: セッションに保存される設定ウィンドウの項目
---

メインウィンドウの「設定」ボタンから開きます。リモート接続中も同様のウィンドウで接続先のセッション設定を編集できます。

## 表示

画面表示や基本解像度、フレームレートを設定します。

<img src="/images/ja/introduction/settings/setting_ui.jpg" alt="設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

- **色設定**: Preview色、Program色、非アクティブ色の枠線やボタン表示色を設定します（既定: 緑、赤、グレー）。
- **マスターフレームレート**: セッション共通の基本フレームレートです（既定: 59.94p）。変更後はセッションを保存して再起動するか、セッションを再度開いてください。各Mixing Unitで個別に上書きも可能です。
- **Mixing Unitの既定サイズ**: 新規作成するMixing Unitの解像度です（既定: 1920x1080）。
- **フレームバッファ**: 映像処理の遅延を吸収し、出力を安定させるためのバッファ枚数です（既定: 3フレーム）。音声も同一フレーム数分だけ遅延同期されます。
- **内部カラーフォーマット**: 内部処理のピクセルフォーマットです（既定: UYVY 4:2:2）。実際に合成されるフレームのみRGB変換を行うことで負荷を削減しています。

## パフォーマンス

ハードウェアアクセラレーションに関する設定です。

<img src="/images/ja/introduction/settings/performance.jpg" alt="パフォーマンス設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

- **グラフィックスアダプター**: 使用中のGPU名を表示します。
- **Resizable BAR / Unified Memory**: 
  - Windows: ReBAR最適化を有効にすると、CPUからVRAMへの直接転送を行います。画面のちらつきが発生する場合は無効にしてください。
  - macOS: Apple SiliconのUnified Memory最適化を使用し、共有テクスチャ領域経由で効率的に転送します。
- **NDIを取り込みスレッドでアップロード**: オン（既定）の場合、NDI受信スレッドからGPUへ直接アップロードし、描画スレッドの負荷を軽減します。

## 出力

ネットワーク（OMT/NDI）への映像・音声送出を設定します。

<img src="/images/ja/introduction/settings/outputs.jpg" alt="出力設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

- **映像ソース**: Input、Scene、MU PRV、MU PGM、Multiviewから選択できます。
- **音声ソース**: Mixing UnitのMU Bus、またはNone（音声なし）から選択します（Multiview選択時は音声なし固定）。
- **解像度・フレームレート**: 出力ごとに個別に指定するか、「セッション設定を使用」を選択します。
- **エンコード方式（OMT）**:
  - **CPU（推奨）**: 高品質な標準エンコーダー。本線配信やプログラム出力に使用します。
  - **GPU**: GPU負荷を活用する補助エンコーダー。Multiviewなどの監視用途に適しています。
  - ※NDIは常にCPUでエンコードされます。

### 配信 (RTMP) の診断

配信が始まらず、ログに `stream destination id=…: stream encoder is not running (…)` と出る場合は、まず同じ名前のストリームエンコーダがセッションに定義され、URLの接続先とシークレットが設定済みかを確認します。括弧内は直近のエンコーダ追加の結果です（例: `the last add failed: ...`）。エンコーダの追加自体が失敗しているときは、その直前に `stream encoder id=…` のエラー行が出力され、解像度・フレームレート・プラン上限・Proモジュールの有無など理由が書かれています。エンコーダーの選択肢は、WindowsではOpenH264とMedia Foundation（OS側のエンコーダー。ドライバーが対応していればNVIDIA/AMD/Intelのハードウェアを使用）、macOSではOpenH264とVideoToolboxが表示されます。WindowsでMedia Foundationを選ぶと**エンコーダーデバイス**の選択欄が現れ、このマシンで利用できるMedia FoundationのH.264エンコーダー（GPUベンダーのハードウェアやOSのソフトウェアエンコーダー）を名前で明示的に選べます。「自動」はミキサーの既定順（NVIDIA→AMD→Intel→その他→ソフトウェア）に従います。選択したデバイスが使えない場合はそのまま配信開始がエラーになり、別のデバイスへ黙って切り替わることはありません。macOSのVideoToolboxはハードウェアエンコーダーを要求し、この解像度でハードウェアエンコーダーが無い場合は開始時にエラーになります（ソフトウェアエンコーダーは診断用の`EIVIZ_VT_ALLOW_SOFTWARE`を設定したときだけ使います）。参照フレーム数は1固定で、複雑度は速度と画質のトレードオフにマップされます。

## Multiview

マルチビュー機能の動作を設定します。詳細は[Multiviews](/ja/concepts/multiviews/)を参照してください。

<img src="/images/ja/introduction/settings/multiview.jpg" alt="Multiview設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

- **新規Multiviewの既定Mixing Unit**: マルチビュー作成時にPreview/Programとして割り当てる既定のユニットを指定します。
- **プレビュー更新間隔**: タイルの更新頻度を設定します（既定: 3フレームごと、約20 fps）。スペックが不足する場合は間隔を広げることで描画負荷を軽減できます。

## ヘッドホン

<img src="/images/ja/introduction/settings/audio-aux.jpg" alt="ヘッドホン設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

内部ミックスは48 kHzステレオです。本項目ではヘッドホン出力に使用するデバイスを設定します。モニター対象は各メーターのヘッドホンアイコンで切り替えます。なお、各Mixing Unitのマスター出力デバイスは各Mixing Unitの設定ダイアログで指定します。詳細は[MU Bus](/ja/concepts/audio-auxs/)と[音声、ASIOなど](/ja/features/outputs/audio/)を参照してください。

- **None**: 内部ミックスのまま保持されます。デバイスへ出力する際はWASAPI共有またはASIOを使用します。

## Web API

外部制御用のAPIサーバーを設定します。設定の詳細は[eiviz API](/ja/developers/api/)および[互換API](/ja/developers/compatibility/)を参照してください。

- **HTTP**: vMix互換HTTPサーバー（既定ポート: 8088）。Basic認証に対応。ポート競合時は警告を表示し、次のポート（+1）での起動を試行します。
- **TCP**: vMix互換TCPサーバー（既定ポート: 8099）。認証には対応していません。
- **WebSocket**: eivizネイティブのProtobuf制御API（既定ポート: 9400）。ループバック（127.0.0.1）以外へバインドする場合は認証トークンが必須です。
- **ブラウザのOrigin制限**: WebブラウザからWebSocketに接続する場合は、環境変数`EIVIZ_API_ALLOWED_ORIGINS`に対象のOriginまたは`*`を指定する必要があります。

## 詳細設定

- **映像出力先ウィンドウの上限**: Preview、Program、Multiviewをリアルタイム表示するウィンドウ数の上限です（既定: 6）。設定欄の下部に現在の使用数が表示されます。この上限はDirectX 12環境でのみ適用されます。不要なウィンドウを閉じるとスロットが解放されます。

## 環境設定（Preferences）

PC全体で共有されるグローバル設定です。

<img src="/images/ja/introduction/settings/preferences.jpg" alt="環境設定ウィンドウのスクリーンショット" style="max-width: 100%; height: auto;" />

- **言語**: 日本語/英語の切り替え
- **テーマ**: ダーク、ライト、OS連動
- **API待ち受け**: ホスト側のbindアドレス、認証token、メディア保存ディレクトリの設定
- **ヘルプ**: 公式ドキュメントの表示

## リプレイ

Professional以上で、かつプロジェクトにリプレイ入力がある間だけ使えます。録画の設定はこの画面ではなく専用のリプレイ設定ウィンドウにあります。全体像は[インスタントリプレイ](/ja/features/replay/)を参照してください。

- **保存先**: 有効時は1つ以上のドライブを指定できます。アングルは別のドライブに割り当てない限り1つ目のドライブに記録します。残り時間は、空き容量から予約容量を引いた値をドライブ全体で合計して計算します。
- **画質**: HQ/SQ/LQ。自動で画質を落とすことはありません。
- **エンコードキュー**: アングルあたりの未エンコードフレーム上限です（既定: 6、範囲: 2〜60）。
- **書き込みバッファ**: 区画ファイルへ書く前のメモリ上限です（既定: 512MiB、範囲: 64〜8192）。
- **あふれたとき**: フレームを捨てるか、録画を止めるかを選びます。
- **ディスクが一杯になったとき**: 停止して通知する／古い区画から上書きする／使用中のクリップと保護イベント以外を上書きする、から選びます。
- 録画中はアングル構成を変更できません。先に録画を停止してください。

残り時間の警告しきい値（警告/注意/危険、秒）はこのウィンドウではなくセッションの設定に属します。既定は600/300/60秒で、メインウィンドウのリプレイ状態行の色はこの値が決める重大度に従います。

## OpenH264（macOS）

macOSの配信はVideoToolboxが既定ですが、動画やカメラの入力がVideoToolboxを掴んでいると配信が0fpsになることがあります。その場合はエンコード設定のエンコーダーを**OpenH264**にしてください。配信モジュールは`libopenh264`を配信開始時に読み込むため、ホストが初回にCiscoの配布元（`ciscobinary.openh264.org`）からmacOS(Apple Silicon)版を取得し、`~/Library/Application Support/eiviz/openh264/libopenh264.dylib`に保存します。取得状況は設定の「配信」ページに表示され、手動で再取得もできます。`OPENH264_PATH`が設定されている場合はそちらが優先されます。ライセンスは[Ciscoのバイナリライセンス](http://www.openh264.org/BINARY_LICENSE.txt)に従います。
