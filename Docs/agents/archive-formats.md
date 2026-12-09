# アーカイブ形式と多段圧縮

アーカイブ経路・TAR.Z・多段圧縮鎖を変更する前に読む。

## アーカイブ経路・TAR.Z

アーカイブ経路の変更は [Providers README](../../Src/DiffBeacon.Providers/README.md#managed-アーカイブサービスの検証契約) の失敗条件と検証契約を確認し、GUI・CLI・標準プロバイダーの呼び出し元を照合する。SharpCompress のライセンス同梱と、fixture の出典・ライセンス・SHA-256 の記録を維持する。固定fixtureの追加・変更は[Git属性の確認](../../Docs/DEVELOPMENT.md#固定fixtureのgit属性)に従い、近い属性による上書きとGit blobの原本SHAを実測する。TAR.Zは `tests/DiffBeacon.Providers.Tests` の `ArchiveRoundTripTests` などで固定原本の全entry・writer往復を確認し、[固定原本・再生成手順](../../tests/Fixtures/Archives/TarZ/README.md)に従う。

## 多段圧縮鎖

多段アーカイブの圧縮鎖は `ManagedArchive.Wrappers`・入力判定・GUI候補採用と共通読込みの呼び出し元を照合する。`tests/DiffBeacon.Providers.Tests` で固定SHA・全entry、共有予算、末尾破損・不正形式・取消を確認する。TARと短縮拡張子への多層圧縮は [TAR多層fixture](../../tests/Fixtures/Archives/TarWrappers/README.md) の正常・拒否・Source用ZIPを照合し、共有深度・復号量・作業量・後続破損・取消・入力／既存出力保持を維持する。単段TARの逐次読込みと既存wrapperを維持し、初回の任意password再試行は実アプリで目視確認する。内包entryの自動再帰・複合形式のwriter対応は未対応。[固定原本](../../tests/Fixtures/Archives/Wrappers/README.md)の近いGit属性を保ち、中間一時fileを作らない。
