# アーカイブの読込み・TAR・TAR.Z・GUI採用

アーカイブGUI・CLI・標準`archive`プロバイダーは共通の`ManagedArchive`を呼ぶ。SharpCompressを静的参照し、旧7z DLL・COM・submoduleは使わない。比較は名前・型・実測サイズ・SHA-256で行い、空ディレクトリも対象にする。圧縮方式・更新日時・暗号化状態は差分にせず、異なる格納形式でも内容を比較できる。GUIは先頭4096バイトのプレビューでも全内容を検証し、エントリ保存は別の上限付き経路を使う。パスワードはGUIセッションまたはCLIのリダイレクトされたUTF-8標準入力だけで受け取り、プロジェクト・引数・ログには保存しない。標準`archive`プロバイダーの要求契約にはパスワードを含めず、暗号化入力は専用GUIまたはアーカイブCLIで扱う。

TARの読書きは `System.Formats.Tar`、ZIP出力は `System.IO.Compression` を使う。TAR入力には独自の検証ストリームを挟み、ヘッダー・補助メタデータ・終端を検証し、圧縮ラッパーのメタデータを含む復号量も制限する。gzipはBCLの読込みだけではフッター欠損を検出できないため、メンバーごとのCRC・サイズ・境界を明示検証する。

TAR.Zの圧縮層はProvidersの`ZReadStream`・`ZWriteStream`が担当する。読込みは9～16bitのblock／nonblock、幅の変更とCLEARの8code境界を検査し、内側を同じTAR検証・共有上限へ渡す。`ManagedArchive`はリンクや特殊entryを拒否し、標準`tar`・`tar-metadata`プロバイダーはリンクを追わず名前とメタデータを比較する。出力は16bit block形式で、TAR終端を完成させてからZの残codeを明示完了し、一時出力を公開する。`Flush`はZ列を終端化しない。Z自体にはCRC・宣言長・明示EOFがなく、検証できる破損の範囲は[Providersの契約](../../Src/DiffBeacon.Providers/README.md#managed-アーカイブサービスの検証契約)に従う。通常アプリは外部codecを探さない。

アーカイブGUIは読込み候補を完全検証した後、取消と世代を確認して採用する。再比較・previewの失敗や古い完了では確定一覧・選択・preview・表示元を保持する。panelの寿命は作成時の比較tokenから独立させ、初回読込みと各操作だけを連結し、tab-close時に所有する操作を取消・解放する。初回の非取消失敗は、破損を認証必須と断定しない再試行ダイアログで扱う。左右の任意passwordはmasked欄から候補にだけ渡し、設定・プロジェクト・ログへ保存しない。初回取消とダイアログの取消では候補を採用しない。
