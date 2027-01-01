<h1 align="center"><img src="docs/img/banner.zh-TW.webp" alt="Linkage VRC Translator: 說你的語言，大家都看得懂。"></h1>

<div align="center">

[English](README.md) | [简体中文](README.zh-CN.md) | **繁體中文** | [日本語](README.ja.md) | [한국어](README.ko.md)

<a href="https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe"><img src="docs/img/download.zh-TW.webp" alt="下載 Windows 版" width="340"></a>

免費、開源，Windows 10 或 11，不用註冊。
[官網](https://vestastudio-dev.github.io/Linkage-VRC-Translator/?lang=zh-TW)

**非官方作品，由愛好者製作，和 VRChat 官方沒有關係。**

</div>

## 你說話，對方看得懂

對著麥克風說，譯文就出現在你頭頂，用的是 VRChat 內建的聊天框。朋友什麼都不用裝。

![主視窗：氣泡裡是你的譯文，下面有六種語氣，右邊是帶名字的別人說的話](docs/img/window.zh-TW.webp)

## 帶著語氣說

可愛、撩人、開心、生氣、沮喪，選一個，譯文的用詞會跟著變。

![同一句話的六種語氣](docs/img/moods.zh-TW.webp)

## 聽懂身邊每個人

打開**聽別人說話**，別人說的話就變成你的語言，每個人一種顏色。能確定是誰在說話時會顯示名字；不能確定時，點一下編號自己選。再打開**懸浮字幕**，直接疊在 VRChat 畫面上。

![疊在遊戲上的字幕：兩位玩家，帶名字或編號，還有譯文](docs/img/overlay.zh-TW.webp)

## 看懂眼前的字

牌子、菜單、海報，點**翻譯眼前的字**，或者按一下快速鍵，就能看懂。

![小貓把日文菜單牌翻譯出來](docs/img/signs.zh-TW.webp)

**還有：** 把譯文唸出來、SteamVR 頭顯裡的字幕、直播字幕、在聊天框顯示心率或正在聽的歌，說話時歌名也留著。不想翻譯？選**只出字幕**，說什麼就顯示什麼。用 Quest、PICO 一體機玩也能用，但只翻譯你自己的話：在電腦旁邊說，或者打字。

<p align="center"><img src="docs/img/comic.zh-TW.webp" alt="四格漫畫：兩隻貓語言不通，白貓以為對方在教牠跳舞，打開翻譯器才知道踩到了尾巴，最後成了朋友" width="540"></p>

## 開始使用

1. [下載安裝檔](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe)，點兩下打開，幾秒就裝好，不需要系統管理員權限。（不想安裝的話，下載[壓縮檔](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-win-x64.zip)。）
2. 點**下載語音模型**（240 MB 起，只需要下載一次）。也可以點**先不下載，進去看看**，打字翻譯不用它。
3. 在大卡片上點**就用這個**。好了，這就是免費的線上翻譯。
4. 在 VRChat 裡按 **R**，點 **Options → OSC → Enabled**。
5. 點**開始翻譯**，說話吧！

> **瀏覽器不讓你下載？** 在 Edge 裡點**保留**，再點**顯示更多**、**仍要保留**。
>
> **Windows 跳出「已保護您的電腦」？** 點**其他資訊**，再點**仍要執行**：程式還沒有買數位簽章。Windows 11 開著「智慧型應用程式控制」時不會有這個選項，暫時裝不了。
>
> **防毒軟體跳出警告？** 檔案沒有簽章，有時會這樣。只從我們的 GitHub 頁面下載，不要關掉防毒軟體，把警告的名稱[告訴我們](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。

想看細節：程式附的[使用說明.txt](packaging/使用說明.txt)。想讓 AI 幫你設定，把[這個檔案](packaging/给%20AI%20看的说明%20%28for%20AI%20agents%29.md)給它。

## 選哪種翻譯？

選**免費線上**就好，以後隨時能換。

|  | 花多少錢 | 要下載 | 翻得怎麼樣 |
| --- | --- | --- | --- |
| **免費線上**（推薦） | 不花錢，不用 key，不用帳號 | 不用 | 不錯，一句大約 1.3 秒 |
| **最好的** | 用自己的 key，儲值幾美元能用很久 | 不用 | 最好，語氣完整 |
| **免費 key** | 不花錢，要註冊帳號 | 不用 | 比本機好，每天有一定次數 |
| **標準** | 不花錢，在你電腦上跑 | 1.3 GB | 日常聊天夠用 |
| **輕量** | 不花錢，在你電腦上跑 | 485 MB | 能懂大意，大約三句錯一句 |
| **超輕量** | 不花錢，在你電腦上跑 | 120–260 MB | 將近一半會翻錯 |

語氣用自己的 key 時效果完整，免費線上只有一點，三種本機翻譯沒有。支援 OpenRouter、DeepSeek、OpenAI、Claude、Gemini、Groq、豆包、智譜、通義千問、SiliconFlow 等的 key。

## 我說的話會去哪裡？

- **聲音不會離開你的電腦**，在本機變成文字。
- **文字傳給你選的翻譯服務。** 免費線上會傳到 B 站的伺服器，B 站沒有說會不會保存；標準、輕量、超輕量什麼都不傳。
- **打開「聽別人說話」時，別人說的話也一樣**。從 VRChat 紀錄檔裡讀到的名字從不傳出去。
- **翻譯眼前的字時，畫面裡認出來的字都會傳給它**，可能包括頭頂的名字和別人的聊天氣泡。畫面留在你的電腦上。
- **什麼都不保存**，除非你打開聊天紀錄，那也只存在你的電腦上。
- **API key 由 Windows 加密**，只傳給你選的服務。
- **打開時會問 GitHub 有沒有新版本。** 不傳送你的任何內容，可以在設定裡關掉。
- **我們沒有伺服器**，也不收集任何東西。

## 先知道一下

- 從不用顯示卡，顯示卡都留給遊戲。
- 好幾個人同時說話時，可能會分不清。
- 它不會改動 VRChat，用的是 VRChat 自己提供的 OSC 介面。
- **顯示已連線，頭頂卻沒有字？** 在 VRChat 的聊天框設定裡打開 **Show Own Chatbox**；想看到你的字的朋友，要把 **Local Chatbox Visibility** 設成 **Everyone**。MagicChatbox 這類聊天框程式先關掉。
- 「聽別人說話」需要 Windows 10 2004 或更新的版本。最好戴耳機，不然麥克風也會收到別人的聲音。
- **更新：** 首頁提示有新版本時，點**更新**就行。它會自己下載、裝好、再打開，設定和模型都會保留。用壓縮檔的，或者還在用 0.1.3 之前的版本，要在這裡下載新的。
- 這些還沒有實測過：頭顯裡的字幕、用真的手錶顯示心率、讓真的角色跟著動，還有 OpenAI、Claude 和豆包的真實 key。用過的話，告訴我們怎麼樣！

<a name="support"></a>

## 支持我們

翻譯器是免費的，程式碼也公開。如果它幫你交到了朋友，你也可以幫幫它：

- ⭐ 在[這個頁面](https://github.com/VestaStudio-dev/Linkage-VRC-Translator)最上面點一顆星。
- 告訴你的朋友。
- [回報問題，或者說說你的想法](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。
- 把某句譯文改得更自然，或者寫程式：看 [CONTRIBUTING.md](CONTRIBUTING.md)。

我們還做了一個 VRChat 世界：[Forge Warband 炉火战团](https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info)（18+），可以和朋友一起玩的掛機 RPG。[遊戲群組在這裡](https://vrchat.com/home/group/grp_7860fb15-c424-4f4a-8560-2123065fe96d)。

<p align="center"><a href="https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info"><img src="docs/img/game.zh-TW.webp" alt="兩隻小貓和 Forge Warband 的冒險小隊一起打鐵，大家各說各的語言" width="720"></a></p>

## 致謝

這個程式站在很多人的成果上：sherpa-onnx、SenseVoice、Qwen3-ASR、3D-Speaker、Supertonic、llama.cpp、B 站 Index、LMT、Mozilla 和 Bergamot、PaddleOCR、NAudio 等等。每一位都寫在 [CREDITS.md](CREDITS.md) 裡。最初的靈感來自 [Kikitan Translator](https://github.com/YusufOzmen01/kikitan-translator)。

## 授權

[Apache License 2.0](LICENSE)：可以使用、修改、轉發，也可以商用。請保留授權條款和 [NOTICE](NOTICE)，並註明改了什麼。授權不包括 Linkage 這個名字，自己改的版本請另外取名。別人做的部分遵循[它們自己的授權](packaging/第三方许可.txt)。

由愛好者製作，和 VRChat Inc.、B 站以及這裡提到的其他公司沒有關係。
