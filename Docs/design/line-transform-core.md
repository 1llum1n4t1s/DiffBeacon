# 一般行変換の置換リスト・literal・集計・文字列関数

`LineTransformPlan`は解析と各入力文書の作業行を分離し、共有予算で変換キーを生成する。`TextDiffer`は実際のpane maskを渡し、二者・三者の各pair、同期点、フォルダー内Textと4ペイン結果で同じ規則を使う。配列値は内部の不変オブジェクトで、確保前に共有work・累積slots予算へ課金し、定数配列は再利用する。原文とEOLを残し、変換で一致した差はignoredとして表示し、HTMLは`data-ignored`を付ける。編集・保存は変換キーを書き戻さない。以下の関数・literalはすべて共有work／生成予算・取消・原文保持を守り、Native全parser・typed値との同等性は主張しない。

置換リストのfile I/OはAppの`LineTransformListEnvironments`に注入する。相対pathは旧実装と同じprocess CWD基準で、環境変数展開後にリンク／reparseを拒否し、4 MiB上限を64 KiB readごとに検査する。復号は`TextDocument.FromSnapshot`のBOM・strict UTF-8・windows-1252 fallbackで、旧`OPT_CP_DETECT`・任意codepageは範囲外である。ASTで列挙できるliteral・連結・If／Chooseの候補と実際に読んだpathはpane終了まで出力保護へ含める。包装はv10 `lineTransformListAssets`（logical path→相対asset）で有限候補をsnapshot化し、実行時に計算する未列挙pathだけを拒否する。ロード済みmapにないpathへはfallbackしない。

`InRange`は下限を含み上限を含まず、`IsWithin`は両端を含む。三引数を先行評価してscalar／直下arrayへ適用し、整数同士はexact比較、文字列はUTF-8順／Poco ASCII foldで、型不一致はnoneとする。Optimizeへ定数評価を追加しない。

容量literal（B〜TB）、期間literal（22種のASCII unitを長いprefixから、容量の後に判定）、Version literal（v／V＋引用本文をASCII scanfの四部品で部分変換）は原典のdouble倍率・整数切捨て・単項負号の分離・MSVCのsigned変換を保つ。解析失敗の0と、64bit範囲外・overflowの拒否を区別し、原典UBの期待値を作らない。Version・Size・Durationのconstructor originによるIntLiteral専用foldの分岐を保ち、公開serialized観測と未実行の原典候補を実測に数えない。

行集計`Average`・`Sum`・`Maximum`・`Minimum`は変換の各ルールに独立した状態を置き、値と条件のAST参照ペアをcacheキーに、最初のlive providerの全行を条件→値の順に読む。成功した選択型の統計だけを公開し、ルール・ペイン・再実行へ共有しない。外側の失敗は未完成統計を公開せず、64bit範囲は確定時に検査する。

文字列`Replace`・`StrCount`・`StrFind`は比較キーだけを変換し、非重複一致・scalar／直下array・先行評価を固定原典に合わせる。`Replace`はPocoの`$0`展開とempty-matchの分岐を保ち、`@ci`は固定PCRE2のcaseless集合を使う。`StrFind`の位置はUTF-8 byte offsetで、patternは評価内で遅延生成する。確保量はKMP走査前に予約する。

`ToLower`／`ToUpper`／`NormalizeUnicode`の環境は比較optionsへ実行時注入し、保存しない。WindowsはユーザーロケールのLCMapStringExと`normaliz.dll!NormalizeString`、他OSは`TextInfo`と`string.Normalize`を使い、CoreはOS APIを参照しない。`NormalizeUnicode`はformを先に評価し、不正formはnone、省略時はNFC、失敗時は元の文字列を保つ。
