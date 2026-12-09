# アーカイブの圧縮鎖・gzip／BZip2／Zの本文形式と出力

明示的なZIP派生・7z・RAR・TARの名前に続く`.gz`・`.bz2`・`.Z`の圧縮鎖は、`ManagedArchive.Wrappers`で外から順に検証する。`SupportsInput`を出力対応と分け、GZip FNAMEや内包entryから次の形式や物理パスを選ばない。全member・EOF・検証可能なfooterを確認してから次段へ進み、終端の実形式と明示拡張子を照合する。中間物は一時ファイルや中間`ToArray`を作らずseek可能なメモリに置き、次段完成後に親bufferを解放する。最大8段・中間各256 MiB・復号出力合計1 GiB・処理合計8 GiBに制限し、wrapper・member・entry・パス文字にも共通予算を使う（codec内部のCPU命令数やworkspaceの厳密な制限ではない）。TARの短縮拡張子（tgz/tbz/tbz2/taz）も外層があれば圧縮層を深度へ含め、復号済みTARは同じ検証へ渡して復号量を二重計上しない。標準tar系プロバイダーもこの鎖を使い、既存単段TARは専用の逐次読込みを維持する。

裸入力の本文形式は、gzipが`ManagedArchiveReadOptions.GZipPayloadKind`、BZip2／Zが`CompressionPayloadKind`のAuto／File／Tarで、両者を分離し非Autoの併用・圧縮形式の不一致を拒否する。Autoは明示拡張子の鎖を優先し、それ以外は復号済み先頭のTARヘッダーで判定する。Fileは全memberの本文を単一entryにし（TAR風・空本文も）、FNAMEや拡張子から内側形式を選ばない。Tarは完全検証し、失敗時にFileへ退避しない。gzipの単一entry名は最初のmemberから、BZip2／Zは入力basenameの最後の拡張子を除いて決め（拡張子なしは`noname`）、全memberのCRC・footer・EOFと共有予算を確認してから公開する。GUIの明示inner Openだけはmagicから拡張子のない入力を許し、内包entryを暗黙再帰しない。

`ArchiveSource.ContainerGZipPayloadKinds`／`ContainerCompressionPayloadKinds`はroot＋`EntryChain`の各containerに一つの選択を持ち、外側から暗黙継承しない。CLIは`--gzip-payload-kind auto|file|tar`と比較の`--right-gzip-payload-kind`で、右省略時だけ左を継承する。正規化した全段の選択を比較・保存版・兄弟同期のidentityと保存版prefixへ含める。保存はBZip2／Zに非Autoがあればv9、gzipだけ非Autoならv8、全Autoは省略へ正規化し、明示v8／v9はproject-copy／包装でも保持する。旧versionへの新field混入はnullでも拒否し、省略はAutoとする。作業保存版は原本へ書戻さず、包装snapshotは原本basenameを保持する。

裸gzip出力は`ManagedArchiveWriteOptions`の格納名文字コード（既定Latin-1／28591）を使い、出力entryはファイル1件に限る（空ファイル可、0件・複数件・ディレクトリは拒否）。basenameだけをFNAMEへ書き、ASCII互換符号化・NUL・roundtripを検査し、CRC／ISIZEは実byteから計算する（空DEFLATEは`03 00`、MTIMEはUTC秒で飽和）。repackは全検証後だけatomic公開し、TAR形式判定を裸`.gz`より優先する。CLIの`--output-gzip-name-code-page`はcreate／repackだけが受ける。多層・裸BZip2／Z writerと内側の再梱包は行わない。
