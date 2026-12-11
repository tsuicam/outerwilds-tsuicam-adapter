# outerwilds-tsuicam-adapter

Outer Wilds（NomaiVR）を tsuicam のカメラに対応させる OWML の mod です。カメラを 1 台足して 1920x1080 で描き、Spout2 で送ります。

## ビルド

.NET SDK と [tsuicam-adapter-kit](https://github.com/tsuicam/tsuicam-adapter-kit) が必要です。`kit/` にサブモジュールとして入っているので、取得には `git clone --recursive` を使ってください。`TsuicamKit.dll` は含まれないので、`kit/README.md` の手順でビルドして、`kit/bin/TsuicamKit.dll` に置きます。

```
dotnet build -c Release
```

できた `TsuicamOuterWilds.dll`、`TsuicamKit.dll`、`manifest.json`、`default-config.json` を、OWML の `Mods` の中に作ったフォルダーへ入れます。

受信ポート（初期値 39570）は、ゲームの mod の設定画面の `port` で変えられます。ゲームを起動し直すと反映されます。

## ライセンス

MIT（`LICENSE`）
