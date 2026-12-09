# 内包アーカイブ入力と作業保存・包装

明示した内包入力の `ArchiveSource` は物理root・container entry鎖・任意root SHAを区別する。`ResolveManifest`／`ResolveEntry`／`ResolveEntryPreview` は全外側containerを検証してから選択bufferの所有権を次段へ移し、最終containerの全entry検証とroot SHA再照合の後に結果を返す（previewは既定4096bytesだけ保持し、後方の検査を省略しない）。深度・件数・名前・復号・作業量の予算は全段で共有し、raw TARの復号量は一度だけ計上する。descriptorはrootだけを相対解決し、仮想entry名をOS pathへ渡さず、passwordを含めない。

workspaceのtyped入力 `ArchiveProjectInput` は物理 `RootPath`、`EntryChain`、leaf名またはnullの `LeafEntry`、確定 `RootSha256` を持つ。原本containerと内包Archiveは固定読取り専用で、内包Text／Binaryの編集可否は最初に開いた側の `InheritedReadOnly`（省略はreadonly）で判定し多段childへ複製する。通常Saveはウィンドウ所有の `ArchiveWorkingStore` にメモリ上の保存点を確定し、元archiveへ書き戻さない（永続化はworkspace保存のasset公開が担う）。識別は正規化root・root SHA・container鎖／leafとrevisionで、兄弟タブの競合を拒否する。各Text64 MiB／Binary16 MiB、合計128 MiB／256文書を上限とし、親の一覧・preview・子へ保存版を反映する。

wrapperは内包入力でv2、不在入力でv3、Text作業版でv4、Binary作業版でv5とし、未知・重複field、不正格納名、SHAとreadonly指定の不整合を拒否する。保存本文は `<JSON名>.assets/` 配下の `<SHA>.text`／`<SHA>.bin` へ先に公開してJSONを最後に置換し、同一assetは全byte照合で再利用する。復元はproject外参照とlinkを拒否し、読込み合計128 MiBを先に検査し、GUIは明示の「比較」を待つ。`ArchiveWindowLifetime` は公開・読込み済みassetをwindowCloseまで出力から保護する。passwordは完全container鎖ごとの非永続cacheで、別枝へ流用しない。子比較は親panel・token・世代・タブ所属の一致を確認してから追加し、古い子は解放する。原本への書戻し禁止は解除できない。

外部SaveAsは `ComparisonPane.SaveTextCoreAsync` の共通経路で本文を固定し、`TextDocument.SaveCopyAsync` で原子的に公開する。公開直前に全タブの入力・root・filter・workspace・readonly・linkを再検査し、元rootはpaneの寿命中保護する。再読込みが固定本文と一致した後だけ通常文書へ切り替え、保存中の新しい編集はdirtyのまま残す。

不在側は親rootとcontainer鎖に加えて `MissingEntryChain` を持ち、親の全entry検証後も最初の格納名が無いことを確認して空入力／空一覧として扱う。破損・SHA不一致・password失敗は不在へ変換しない。不在と0byte fileは保存・caption・patchで区別する。HTML・包装・patchとの接続は [プロバイダー・プロジェクト・包装・レポート](projects-and-reports.md) に置く。
