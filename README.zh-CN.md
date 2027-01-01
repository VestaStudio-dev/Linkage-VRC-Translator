<h1 align="center"><img src="docs/img/banner.zh-CN.webp" alt="Linkage VRC Translator: 说你的语言，大家都看得懂。"></h1>

<div align="center">

[English](README.md) | **简体中文** | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md) | [한국어](README.ko.md)

<a href="https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe"><img src="docs/img/download.zh-CN.webp" alt="下载 Windows 版" width="340"></a>

免费、开源，Windows 10 或 11，不用注册。
[官网](https://vestastudio-dev.github.io/Linkage-VRC-Translator/?lang=zh-CN)

**非官方作品，由爱好者制作，和 VRChat 官方没有关系。**

</div>

## 你说话，对方看得懂

对着麦克风说，译文就出现在你头顶，用的是 VRChat 自带的聊天框。朋友什么都不用装。

![主窗口：气泡里是你的译文，下面有六种语气，右边是带名字的别人说的话](docs/img/window.zh-CN.webp)

## 带着语气说

可爱、撩人、开心、生气、沮丧，选一个，译文的用词会跟着变。

![同一句话的六种语气](docs/img/moods.zh-CN.webp)

## 听懂身边每个人

打开**听别人说话**，别人说的话就变成你的语言，每个人一种颜色。能确定是谁在说话时会显示名字；不能确定时，点一下编号自己选。再打开**浮窗字幕**，直接叠在 VRChat 画面上。

![叠在游戏上的字幕：两位玩家，带名字或编号，还有译文](docs/img/overlay.zh-CN.webp)

## 看懂眼前的字

牌子、菜单、海报，点**翻译眼前的字**，或者按一下快捷键，就能看懂。

![小猫把日语菜单牌翻译出来](docs/img/signs.zh-CN.webp)

**还有：** 把译文念出来、SteamVR 头显里的字幕、直播字幕、在聊天框显示心率或正在听的歌，说话时歌名也留着。不想翻译？选**只出字幕**，说什么就显示什么。用 Quest、PICO 一体机玩也能用，但只翻译你自己的话：在电脑旁边说，或者打字。

<p align="center"><img src="docs/img/comic.zh-CN.webp" alt="四格漫画：两只猫语言不通，白猫以为对方在教它跳舞，打开翻译器才知道踩到了尾巴，最后成了朋友" width="540"></p>

## 开始使用

1. [下载安装包](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe)，双击打开，几秒就装好，不用管理员权限。（不想安装的话，下载[压缩包](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-win-x64.zip)。）
2. 点**下载语音模型**（240 MB 起，只要下一次）。也可以点**先不下载，进去看看**，打字翻译不用它。
3. 在大卡片上点**就用这个**。好了，这就是免费的在线翻译。
4. 在 VRChat 里按 **R**，点 **Options → OSC → Enabled**。
5. 点**开始翻译**，说话吧！

> **浏览器不让下载？** 在 Edge 里点**保留**，再点**显示更多**、**仍然保留**。
>
> **Windows 提示“已保护你的电脑”？** 点**更多信息**，再点**仍要运行**：程序还没有买数字签名。Windows 11 开着“智能应用控制”时没有这个选项，暂时装不了。
>
> **杀毒软件报警？** 文件没有签名，有时会这样。只从我们的 GitHub 页面下载，不要关掉杀毒软件，把警报的名字[告诉我们](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。

想看细节：[详细说明](docs/guide.zh-CN.md)，或者程序自带的[使用说明.txt](packaging/使用说明.txt)。想让 AI 帮你配，把[这个文件](packaging/给%20AI%20看的说明%20%28for%20AI%20agents%29.md)给它。

## 选哪种翻译？

选**免费在线**就好，以后随时能换。

|  | 花多少钱 | 要下载 | 翻得怎么样 |
| --- | --- | --- | --- |
| **免费在线**（推荐） | 不花钱，不用 key，不用账号 | 不用 | 不错，一句大约 1.3 秒 |
| **最好的** | 用自己的 key，充几块钱能用很久 | 不用 | 最好，语气完整 |
| **免费 key** | 不花钱，要注册账号 | 不用 | 比本机好，每天有一定次数 |
| **标准** | 不花钱，在你电脑上跑 | 1.3 GB | 日常聊天够用 |
| **轻量** | 不花钱，在你电脑上跑 | 485 MB | 能懂大意，大约三句错一句 |
| **超轻量** | 不花钱，在你电脑上跑 | 120–260 MB | 将近一半会翻错 |

语气用自己的 key 时效果完整，免费在线只有一点，三种本机翻译没有。支持 DeepSeek、豆包、智谱、通义千问、硅基流动、OpenRouter、OpenAI、Claude、Gemini、Groq 等的 key。

## 我说的话会去哪里？

- **声音不离开你的电脑**，在本机变成文字。
- **文字发给你选的翻译服务。** 免费在线会发到 B 站的服务器，B 站没有说会不会保存；标准、轻量、超轻量什么都不发。
- **打开“听别人说话”时，别人说的话也一样**。从 VRChat 日志里读到的名字从不发出去。
- **翻译眼前的字时，画面里认出来的字都会发给它**，可能包括头顶的名字和别人的聊天气泡。画面留在你的电脑上。
- **什么都不保存**，除非你打开聊天记录，那也只存在你的电脑上。
- **API key 由 Windows 加密**，只发给你选的服务。
- **打开时会问 GitHub 有没有新版本。** 不发送你的任何内容，可以在设置里关掉。
- **我们没有服务器**，也不收集任何东西。

## 先知道一下

- 从不用显卡，显卡都留给游戏。
- 好几个人同时说话时，可能会分不清。
- 它不改动 VRChat，用的是 VRChat 自己提供的 OSC 接口。
- **显示已连接，头顶却没有字？** 在 VRChat 的聊天框设置里打开 **Show Own Chatbox**；想看到你的字的朋友，要把 **Local Chatbox Visibility** 设成 **Everyone**。MagicChatbox 这类聊天框程序先关掉。
- “听别人说话”要 Windows 10 2004 或更新的版本。最好戴耳机，不然麦克风也会收到别人的声音。
- **更新：** 首页提示有新版本时，点**更新**就行。它会自己下载、装好、再打开，设置和模型都会留着。用压缩包的，或者还在用 0.1.3 之前的版本，要在这里下载新的。
- 这些还没有实测过：头显里的字幕、用真的手表显示心率、让真的角色跟着动，还有 OpenAI、Claude 和豆包的真实 key。用过的话，告诉我们怎么样！

<a name="support"></a>

## 支持我们

翻译器是免费的，代码也公开。如果它帮你交到了朋友，你也可以帮帮它：

- ⭐ 在[这个页面](https://github.com/VestaStudio-dev/Linkage-VRC-Translator)最上面点一颗星。
- 告诉你的朋友。
- [反馈问题，或者说说你的想法](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose)。
- 把某句译文改得更自然，或者写代码：看 [CONTRIBUTING.md](CONTRIBUTING.md)。

我们还做了一个 VRChat 世界：[Forge Warband 炉火战团](https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info)（18+），可以和朋友一起玩的挂机 RPG。[游戏群组在这里](https://vrchat.com/home/group/grp_7860fb15-c424-4f4a-8560-2123065fe96d)。

<p align="center"><a href="https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info"><img src="docs/img/game.zh-CN.webp" alt="两只小猫和 Forge Warband 的冒险小队一起打铁，大家各说各的语言" width="720"></a></p>

## 致谢

这个程序站在很多人的成果上：sherpa-onnx、SenseVoice、Qwen3-ASR、3D-Speaker、Supertonic、llama.cpp、B 站 Index、LMT、Mozilla 和 Bergamot、PaddleOCR、NAudio 等等。每一位都写在 [CREDITS.md](CREDITS.md) 里。最初的灵感来自 [Kikitan Translator](https://github.com/YusufOzmen01/kikitan-translator)。

## 许可

[Apache License 2.0](LICENSE)：可以用、改、转发，也可以商用。请保留许可和 [NOTICE](NOTICE)，并注明改了什么。许可不包括 Linkage 这个名字，自己改的版本请另外起名。别人做的部分遵循[它们自己的许可](packaging/第三方许可.txt)。

由爱好者制作，和 VRChat Inc.、B 站以及这里提到的其他公司没有关系。
