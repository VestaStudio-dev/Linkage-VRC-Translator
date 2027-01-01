<h1 align="center"><img src="docs/img/banner.ja.webp" alt="Linkage VRC Translator: 自分の言葉で話すだけ。相手の言葉で届く。"></h1>

<div align="center">

[English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | **日本語** | [한국어](README.ko.md)

<a href="https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe"><img src="docs/img/download.ja.webp" alt="Windows版をダウンロード" width="340"></a>

無料・オープンソース。Windows 10 / 11対応。アカウント登録はいりません。
[ウェブサイト](https://vestastudio-dev.github.io/Linkage-VRC-Translator/?lang=ja)

**非公式のファンメイドアプリです。VRChat公式とは関係ありません。**

</div>

## 話すだけで、相手が読める

マイクに向かって話すと、訳文がアバターの頭の上に出ます。VRChatのふつうのチャットボックスを使うので、相手は何も入れなくて大丈夫。

![メイン画面：吹き出しに訳文、その下に6つの口調、右側に名前つきでほかの人の発言](docs/img/window.ja.webp)

## 気持ちも一緒に

かわいい、色っぽい、元気、怒り、しょんぼり。口調を選ぶと、言葉づかいも変わります。

![同じセリフを6つの口調で](docs/img/moods.ja.webp)

## まわりの人の話もわかる

**ほかの人の話も表示**をオンにすると、みんなの話を自分の言葉で読めます。人ごとに色が変わり、誰が話しているかはっきりすると名前が出ます。はっきりしないときは、番号を押して選べます。**ゲーム画面に字幕**なら、VRChatの画面にそのまま重なります。

![ゲーム画面の字幕：2人の発言が、名前か番号と訳文で表示されている](docs/img/overlay.ja.webp)

## 看板も読める

看板、メニュー、ポスター。**文字を翻訳**を押すかショートカットキーを押せば、目の前の文字が読めます。

![ねこが英語のカフェの看板を読んで翻訳している](docs/img/signs.ja.webp)

**ほかにも：** 訳文の読み上げ、SteamVRヘッドセット内の字幕、配信用の字幕、心拍数や再生中の曲をチャットボックスに表示（曲名は話しているときもそのまま）。翻訳がいらないときは**字幕だけ**を選ぶと、話した言葉がそのまま出ます。QuestやPICO単体のVRChatでも使えますが、翻訳できるのは自分の言葉だけです（PCの近くで話すか、文字で入力）。

<p align="center"><img src="docs/img/comic.ja.webp" alt="4コマ漫画：言葉が通じない2匹の猫。ダンスを教わっていると思ったら、翻訳をオンにすると「しっぽ踏んでる！」。最後は友だちに" width="540"></p>

## はじめかた

1. [セットアップファイルをダウンロード](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe)して開きます。数秒で終わり、管理者権限はいりません。（インストールしたくない場合は[zipファイル](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-win-x64.zip)をどうぞ。）
2. **音声モデルをダウンロード**を押します（240 MB以上、最初の1回だけ）。**今はダウンロードせずに見てみる**を押してもOK。文字入力の翻訳はモデルなしで使えます。
3. 大きなカードの**これを使う**を押します。これで無料のオンライン翻訳が使えます。
4. VRChatで **R** キーを押し、**Options → OSC → Enabled** を選びます。
5. **翻訳スタート**を押して、話してみよう！

> **ブラウザーがダウンロードを止めたら：** Edgeでは**保存**を押し、**詳細表示**、**保持する**の順に押してください。
>
> **「Windows によって PC が保護されました」と出たら：** **詳細情報**を押して、**実行**を選んでください。有料のデジタル署名がまだないためです。Windows 11でスマート アプリ コントロールがオンだとこの選択肢が出ず、今のところインストールできません。
>
> **ウイルス対策ソフトが警告したら：** ファイルに署名がないため、起こることがあります。ダウンロードは私たちのGitHubページからだけにして、対策ソフトはオフにせず、警告の名前を[教えてください](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。

くわしい説明は[使い方.txt](packaging/使い方.txt)へ。AIに設定をまかせたいときは、[このファイル](packaging/给%20AI%20看的说明%20%28for%20AI%20agents%29.md)を渡してください。

## どの翻訳を選べばいい？

**無料オンライン**でOK。あとからいつでも変えられます。

|  | 料金 | ダウンロード | 翻訳の質 |
| --- | --- | --- | --- |
| **無料オンライン**（おすすめ） | 無料。keyもアカウントも不要 | なし | 良い。1文 約1.3秒 |
| **最高品質** | 自分のkeyを使用。数ドルでかなり長く使える | なし | いちばん良い。口調もすべて使える |
| **無料 key** | 無料。アカウント登録が必要 | なし | PC内の翻訳より良い。1日の回数に上限あり |
| **標準** | 無料。このPCで動く | 1.3 GB | ふだんの会話には十分 |
| **軽量** | 無料。このPCで動く | 485 MB | だいたい通じる。3文に1文くらい間違える |
| **超軽量** | 無料。このPCで動く | 120–260 MB | 半分近く間違える |

口調は自分のkeyならしっかり、無料オンラインでは少しだけ効き、PC内の3つでは使えません。OpenRouter、DeepSeek、OpenAI、Claude、Gemini、Groq、Doubao、Zhipu、Qwen、SiliconFlowなどのkeyに対応しています。

## 話した内容はどこへ行くの？

- **声はPCの外に出ません。** このPCの中で文字になります。
- **文字は、選んだ翻訳サービスに送られます。** 無料オンラインではBilibiliのサーバーに送られ、保存されるかどうかは公表されていません。標準・軽量・超軽量では何も送られません。
- **「ほかの人の話も表示」がオンのときは、ほかの人の発言も同じです。** VRChatのログから読み取った名前が送られることはありません。
- **「文字を翻訳」では、画面で読み取った文字がすべて送られます。** 頭上の名前や、ほかの人のチャットが含まれることもあります。画像はPCの外に出ません。
- **何も保存しません。** チャット履歴をオンにしたときだけ、このPCに保存します。
- **API keyはWindowsが暗号化し**、選んだサービスにだけ送ります。
- **起動中に、新しいバージョンがないかGitHubに確認します。** あなたの情報は送りません。設定でオフにできます。
- **私たちのサーバーはなく**、情報も集めていません。

## 知っておいてほしいこと

- グラフィックボードは使いません。ゲームのために空けておきます。
- 何人も同時に話すと、聞き分けられないことがあります。
- VRChatには手を加えません。VRChatが用意しているOSCという仕組みを使います。
- **接続済みなのに、何も出ないときは：** VRChatのチャットボックス設定で **Show Own Chatbox** をオンに。読みたい友だちの側では **Local Chatbox Visibility** を **Everyone** にします。MagicChatboxなど、ほかのチャットボックス用アプリは閉じてください。
- 「ほかの人の話も表示」には、Windows 10 バージョン2004以降が必要です。ヘッドホンを使わないと、ほかの人の声がマイクにも入ってしまいます。
- **アップデート：** メイン画面に新しいバージョンのお知らせが出たら、**更新**を押すだけ。ダウンロードとインストールのあと、自動で開き直します。設定とモデルは残ります。zip版と0.1.3より前のバージョンでは、ここから新しいものをダウンロードしてください。
- まだ実際に試せていないもの：ヘッドセット内の字幕、本物の時計での心拍数、本物のアバターとの連動、OpenAI・Claude・Doubaoの本物のkey。使ってみたら、ぜひ教えてください！

<a name="support"></a>

## 応援する

この翻訳アプリは無料で、コードも公開しています。友だちづくりの役に立ったら、こんな形で応援できます：

- ⭐ [このページ](https://github.com/VestaStudio-dev/Linkage-VRC-Translator)の上のほうでスターをつける。
- 友だちに教える。
- [問題やアイデアを送る](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。
- 訳をもっと自然にする、コードを書く：[CONTRIBUTING.md](CONTRIBUTING.md) へ。

VRChatのワールドも作っています：[Forge Warband 炉火战团](https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info)（18+）。友だちと遊べる放置系RPGです。[グループはこちら](https://vrchat.com/home/group/grp_7860fb15-c424-4f4a-8560-2123065fe96d)。

<p align="center"><a href="https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info"><img src="docs/img/game.ja.webp" alt="2匹の猫がForge Warbandの仲間と鍛冶場に。みんな自分の言葉で話しています" width="720"></a></p>

## ありがとう

このアプリは、たくさんの人の成果の上に立っています：sherpa-onnx、SenseVoice、Qwen3-ASR、3D-Speaker、Supertonic、llama.cpp、Bilibili Index、LMT、MozillaとBergamot、PaddleOCR、NAudioなど。全員の名前は [CREDITS.md](CREDITS.md) にあります。きっかけをくれたのは [Kikitan Translator](https://github.com/YusufOzmen01/kikitan-translator) です。

## ライセンス

[Apache License 2.0](LICENSE)：使うのも、変えるのも、配るのも自由で、商用利用もできます。ライセンスと [NOTICE](NOTICE) を残し、変えたところを書いてください。Linkageという名前はライセンスに含まれないので、自分で変えた版には別の名前をつけてください。ほかの人が作った部分は[それぞれのライセンス](packaging/第三方许可.txt)に従います。

ファンが作ったアプリです。VRChat Inc.、Bilibili、そのほかここに出てくる会社とは関係ありません。
