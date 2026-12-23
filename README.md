# Shiny Drops Galore (ShinyDropsGalore) 1.0.1

When a large monster loses health, it drops many glowing drops at once. Pick one of three modes (by default, 10 times the normal limit on the first hit). No key to press.

## What it does

- When a large monster loses health (from anyone's attack), it drops many of its glowing drops at once.
- The drops are made with the game's own drop function, so what each drop gives is drawn as usual. Kinds that the rank or the place do not allow are not dropped.
- While 150 or more drops are on the ground, it waits for them to be picked up before it drops the rest. The number dropped does not go down.
- Small monsters are left alone.
- It runs only on game version 15.23 (build 421810) with the expected game code; otherwise it stays off and writes the reason to the SharpPluginLoader log.

## Requirements

- Monster Hunter: World: Iceborne (PC / Steam), game version 15.23 (build 421810).
- SharpPluginLoader 2.0.0 (https://github.com/Fexty12573/SharpPluginLoader) and the .NET 8 runtime. With another version of SharpPluginLoader some features may switch themselves off.

## Installation

1. Install SharpPluginLoader 2.0.0 first.
2. Extract the zip into the game folder (the folder that contains `MonsterHunterWorld.exe`), so that `nativePC\plugins\CSharp\ShinyDropsGalore\ShinyDropsGalore.dll` exists.
3. The config file `nativePC\plugins\CSharp\ShinyDropsGalore\ShinyDropsGalore.json` is created on the first start. Edit it while the game is closed.

## Usage

Install it and it works. No key is needed. To stop it, set `Enabled` to `false`.

- `F5` opens the settings menu: change the on/off switch and the mode (`Mode`, 1 to 3) during play. A new mode applies to monsters that have not lost health yet.

## Settings

| Setting | Default | Description |
|---|---|---|
| `Enabled` | `true` | `false` turns the mod off. |
| `Mode` | `1` | How the drops come, from 1 to 3 (other values are read as the nearest of them). `1`: on the first hit, 10 times the monster's normal limit. `2`: on every hit, drops again until the ground holds the normal limit; picking up never uses the limit up. `3`: on the first hit, 60 drops in all, shared like the normal limits. Each monster keeps the mode in effect when it first loses health. |
| `WriteLog` | `false` | Write the mod's own log file to `nativePC\plugins\CSharp\ShinyDropsGalore\logs\`. |

## Settings menu (F5)

- Press `F5` in the game to open the settings menu. It is built into this mod, so there is nothing else to download.
- The menu lists all SharpPluginLoader mods you have installed. Most mods by LoneWolfYamamoto can be switched on and off and set up there while you play.
- With several of these mods installed, there is still only one menu.
- The menu starts in English and can be switched to Japanese. The language also applies to the settings screens of the mods. Its key (`MenuKey`), its language and the values you change are kept in `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json`. Mods with a settings screen of their own keep their settings in their own json file.
- A value you changed in the menu is used again at the next start, even if you edit the mod's config file. To change it, use the menu again, or delete `ModMenuSettings.json` while the game is closed.

## Multiplayer

- It works in multiplayer the same way as in solo play. It gives you an advantage in gathering materials.

## Known issues

- Drops not dropped yet are not dropped after you leave the quest.

## Works well with

- **PickupAll** (picks up gathering points and items on the ground automatically): walk up to the pile of glowing drops and it picks it all up.
- **PouchResetKey** (one key puts the pouch back to what it held when you set out): with all three installed, materials that reach their carry limit go to the item box, so you can keep picking up. This also works in arena quests and in multiplayer.

## Uninstallation

Close the game and delete the folder `nativePC\plugins\CSharp\ShinyDropsGalore`. When you have removed all mods by LoneWolfYamamoto, you can delete the folder `ModMenuSettings` too.

## Disclaimer

- This is an unofficial mod. It is not affiliated with Capcom or Nexus Mods. Monster Hunter is a trademark of Capcom Co., Ltd.
- The mod reads and writes values in the game's memory while the game runs. Back up your save data and use it at your own risk.
- The software is provided "as is", without warranty of any kind (see `LICENSE`). The author is not responsible for any damage resulting from its use.

## Credits

- SharpPluginLoader by Fexty (MIT License): https://github.com/Fexty12573/SharpPluginLoader

## Building from source

1. Install the .NET 8 SDK.
2. Copy `SharpPluginLoader.Core.dll` from `<game>\nativePC\plugins\CSharp\Loader\` into a folder named `ref` next to `ShinyDropsGalore.csproj` (or pass the folder with `-p:SplRefDir=<folder>/`).
3. Run `dotnet build -c Release`. The plugin is written to `bin\Release\net8.0\ShinyDropsGalore.dll`.

## License

MIT License, Copyright (c) 2026 LoneWolfYamamoto. See `LICENSE` (`LICENSE.txt` in the zip).

Source: https://github.com/LoneWolfYamamoto/ShinyDropsGalore

## 日本語

**光る落とし物を一度に落とす**

大型モンスターの体力が減ると、光る落とし物を一度にたくさん落とします。落とし方は 3 つから選べます（初期値は、最初の一撃で上限の 10 倍）。

### 概要

- 大型モンスターの体力が減ったとき（だれの攻撃でも）、そのモンスターの光る落とし物をまとめて落とします。
- 落とすのはゲーム自身の落とし物の処理で、中身はふだんと同じ抽選です。ランクや場所で出ない種類は落としません。
- 地面の落とし物が 150 個以上のときは、拾われるのを待ってから続きを落とします。落とす数は減りません。
- 小型モンスターには何もしません。

### 使い方

導入するだけで動きます。キー操作は要りません。止めたいときは、設定の `Enabled` を `false` にします。

- `F5` の設定メニュー：ゲームの途中で、オン/オフと落とし方（`Mode`、1〜3）を変えられます。新しい落とし方は、まだ体力が減っていないモンスターから効きます。

### 主な設定

- `Mode`（初期値 `1`）：落とし方を 1〜3 で決めます。モンスターごとに、体力が初めて減ったときの値で決まります。
  - `1`：最初の一撃で、そのモンスターの上限の 10 倍を落とします。
  - `2`：攻撃が当たるたびに、地面の数が上限になるまで落とし直します。拾っても上限は減りません。
  - `3`：最初の一撃で、合わせて 60 個を落とします。

全設定は上の英語の Settings の表にあります。

### マルチプレイ

- マルチプレイでもソロと同じように動きます。素材集めで有利になります。

### 注意点

- クエストを出ると、まだ落としていない分は落としません。

### おすすめの組み合わせ

- PickupAll（採取ポイントや落とし物を自動で拾う MOD）：落ちた光る落とし物の山を、近づくだけでまとめて拾えます。
- PouchResetKey（キー 1 つでポーチを出発時の中身に戻す MOD）：PickupAll と 3 つ一緒に使うと、素材が所持数の上限になったときに素材をアイテムボックスへ送るので、そのまま拾い続けられます。闘技場のクエストとマルチプレイでも送ります。

### クレジット

- SharpPluginLoader（Fexty、MIT License）：https://github.com/Fexty12573/SharpPluginLoader

### 必要なもの

- Monster Hunter: World: Iceborne（PC / Steam）ver. 15.23（build 421810）
- SharpPluginLoader 2.0.0（https://github.com/Fexty12573/SharpPluginLoader）と .NET 8 ランタイム。ほかの版では一部の機能が止まることがあります。

### 導入

- SharpPluginLoader 2.0.0 を先に導入します。
- zip をゲームフォルダ（`MonsterHunterWorld.exe` のある場所）に展開し、`nativePC\plugins\CSharp\ShinyDropsGalore\ShinyDropsGalore.dll` の位置に置かれるようにします。
- 設定ファイル `nativePC\plugins\CSharp\ShinyDropsGalore\ShinyDropsGalore.json` は初回起動時に作られます。編集はゲームを閉じてから行ってください。

### 設定メニュー（F5）

- ゲーム中に `F5` を押すと、設定メニューが開きます。この MOD に入っているので、ほかに導入するものはありません。
- メニューには、導入している SharpPluginLoader の MOD がすべて並びます。LoneWolfYamamoto の MOD は、ほとんどがゲーム中にオン/オフと設定を変えられます。
- この作者の MOD を複数入れていても、メニューは 1 つだけです。
- 初めは英語で、画面の上で日本語に切り替えられます。各 MOD の設定画面も同じ言語になります。メニューのキー（`MenuKey`）、言語、変えた値は `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json` に残ります。自分の設定画面を持つ MOD の設定は、その MOD の json に残ります。
- メニューで変えた値は、MOD の設定ファイルを書き換えても、次の起動でまた使われます。変えるときはメニューで変え直すか、ゲームを閉じて `ModMenuSettings.json` を削除してください。

### 削除

- ゲームを閉じて `nativePC\plugins\CSharp\ShinyDropsGalore` フォルダを削除します。
- この作者の MOD をすべて削除したら、`ModMenuSettings` フォルダも削除できます。

### 注意

- 非公式の MOD です。Capcom および Nexus Mods とは関係ありません。Monster Hunter は株式会社カプコンの商標です。
- ゲームの実行中にメモリ上の値を読み書きします。セーブデータのバックアップを取り、自己責任でお使いください。
- 無保証です。使用によって生じた損害について、作者は責任を負いません。

### ライセンス

- MIT License（Copyright (c) 2026 LoneWolfYamamoto）。ソース：https://github.com/LoneWolfYamamoto/ShinyDropsGalore
