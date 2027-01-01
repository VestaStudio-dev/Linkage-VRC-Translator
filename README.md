<h1 align="center"><img src="docs/img/banner.en.webp" alt="Linkage VRC Translator: Talk in your language. They read it in theirs."></h1>

<div align="center">

**English** | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md) | [한국어](README.ko.md)

<a href="https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe"><img src="docs/img/download.en.webp" alt="Download for Windows" width="340"></a>

Free and open source. Windows 10 or 11. No account needed.
[Website](https://vestastudio-dev.github.io/Linkage-VRC-Translator/)

**Unofficial: made by fans, not connected with VRChat.**

</div>

## Talk, and they can read it

Speak into your microphone. The translation pops up above your avatar, in the normal VRChat chatbox. Your friends do not need to install anything.

![The window: your translation in a speech bubble, six moods, and what others say with their names](docs/img/window.en.webp)

## Say it with feeling

Cute, flirty, happy, angry or sad: pick a mood, and the words change with it.

![The same sentence in six moods](docs/img/moods.en.webp)

## Understand everyone around you

Turn on **Listen to others**, and you read what they say in your language. Everyone gets a colour of their own. A name shows up once it is clear who is talking; if it is not, click the number and choose. With **Game overlay** it appears right on top of VRChat.

![Subtitles over the game: two players, each with a name or number and the translation](docs/img/overlay.en.webp)

## Read the signs

Menus, posters, signs: click **Translate signs** or press a hotkey, and you can read what is in front of you.

![A Japanese café sign, read by the cat and translated](docs/img/signs.en.webp)

**There is more:** the translation read aloud, subtitles inside a SteamVR headset, subtitles for your stream, and your heart rate or the song you are playing in the chatbox, even while you talk. No translation needed? **Subtitles only** shows your words just as you said them. With VRChat on a Quest or PICO it works too, but only for your own words: talk near the PC, or type.

<p align="center"><img src="docs/img/comic.en.webp" alt="Comic: two cats without a common language. The white cat thinks it is a dance lesson, the translator says “You’re on my tail!”, and they become friends." width="540"></p>

## Get started

1. [Download the setup file](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-Setup.exe) and open it. It takes a few seconds and needs no administrator rights. (Rather not install anything? Take the [zip file](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/releases/latest/download/Linkage-VRC-Translator-win-x64.zip).)
2. Click **Download model** (240 MB or more, only once). Or click **Not now, look around first**: typing works without it.
3. Press **Use this** on the big card. Done: that is the free online translation.
4. In VRChat, press **R** and choose **Options → OSC → Enabled**.
5. Click **Start translating** and talk!

> **The browser holds the file back?** In Edge, choose **Keep**, then **Show more** and **Keep anyway**.
>
> **Windows says "Windows protected your PC"?** Click **More info**, then **Run anyway**. The file has no paid digital signature yet. With Smart App Control turned on, Windows 11 does not offer this choice, and the program cannot be installed.
>
> **Your antivirus program complains?** That can happen because the file is not signed. Download it only from our GitHub page, leave the scanner on, and [tell us](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose) what the alarm is called.

Everything in detail: [How to use.txt](packaging/How%20to%20use.txt). Want an AI to set it up for you? Give it [this file](packaging/给%20AI%20看的说明%20%28for%20AI%20agents%29.md).

## Which translation should I take?

Take **Free online**. You can change your mind at any time.

|  | What it costs | Download | How good it is |
| --- | --- | --- | --- |
| **Free online** (recommended) | nothing, no key, no account | none | good, about 1.3 seconds |
| **Best** | a few dollars last very long, with your own key | none | the best, with every mood |
| **Free key** | nothing, but you need an account | none | better than on your PC, some sentences a day |
| **Standard** | nothing, runs on your PC | 1.3 GB | fine for everyday chat |
| **Light** | nothing, runs on your PC | 485 MB | you get the gist, about 1 sentence in 3 is wrong |
| **Ultra light** | nothing, runs on your PC | 120–260 MB | nearly half of it is wrong |

Moods work fully with your own key, a little with Free online, and not with the three that run on your PC. Keys from OpenRouter, DeepSeek, OpenAI, Claude, Gemini, Groq, Doubao, Zhipu, Qwen, SiliconFlow and others work.

## What happens to what I say?

- **Your voice stays on your PC.** It is turned into text right there.
- **The text goes to the translation you chose.** Free online sends it to a server of Bilibili, which does not say whether it keeps it. Standard, Light and Ultra light send nothing at all.
- **The same goes for what others say** while Listen to others is on. Names that the program reads from VRChat's log are never sent.
- **Translate signs sends all the text in view** to that translation. This can include names above heads and other people's chat bubbles. The picture stays on your PC.
- **Nothing is saved** unless you turn on the chat history. It then stays on your PC.
- **Your API key is encrypted by Windows** and goes only to the service you chose.
- **It asks GitHub for a new version** while it is open. This sends nothing about you, and you can turn it off in the settings.
- **We have no server** and collect nothing.

## Code signing policy

We are setting up free code signing. Until then, our files are not signed.

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **Committers and reviewers:** [VestaStudio-dev](https://github.com/VestaStudio-dev), the owner of this project. Changes by anyone else go in only after the owner has read and accepted them.
- **Approvers:** [VestaStudio-dev](https://github.com/VestaStudio-dev). Each release is approved by hand.
- **Where the files come from:** since 0.1.4, GitHub [builds them](.github/workflows/release.yml) from the public source, and the tests have to pass first.
- **Privacy policy:** [What happens to what I say?](#what-happens-to-what-i-say) says what the program sends, to whom, and how to turn it off.
- **To remove the program,** use **Settings → Apps** in Windows. It asks whether your settings and models go too.

## Good to know

- It never uses your graphics card, so your game keeps it to itself.
- When several people talk at once, it can mix them up.
- It does not change VRChat. It uses OSC, an interface that VRChat itself offers.
- **Connected, but nothing shows up?** In VRChat's chatbox settings, turn on **Show Own Chatbox**. Friends who want to read you need **Local Chatbox Visibility** on **Everyone**. Close other chatbox programs such as MagicChatbox.
- Listen to others needs Windows 10 version 2004 or later. Wear headphones, or your microphone picks up their voices too.
- **To update,** click **Update** when the main page tells you about a new version. It downloads, installs and opens again by itself, and your settings and models stay. With the zip file, or before 0.1.3, download the new version here.
- Not tried for real yet: subtitles inside a headset, a heart rate from a real watch, moving a real avatar along, and real keys of OpenAI, Claude and Doubao. Tell us how it goes!

<a name="support"></a>

## Support us

The translator is free, and its code is open. If it helped you make a friend, here is how you can help back:

- ⭐ Give it a star at the top of [this page](https://github.com/VestaStudio-dev/Linkage-VRC-Translator).
- Tell your friends about it.
- [Report a problem or send an idea](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose).
- Make a translation sound more natural, or write code: see [CONTRIBUTING.md](CONTRIBUTING.md).

We also made a VRChat world: [Forge Warband 炉火战团](https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info) (18+), an idle RPG to play with friends. Its [group is here](https://vrchat.com/home/group/grp_7860fb15-c424-4f4a-8560-2123065fe96d).

<p align="center"><a href="https://vrchat.com/home/world/wrld_bb2a835c-980c-4ed5-808f-2c0c4bc571a6/info"><img src="docs/img/game.en.webp" alt="The two cats at the forge with the heroes of Forge Warband, everyone talking in their own language" width="720"></a></p>

## Thanks

This program stands on the work of many others: sherpa-onnx, SenseVoice, Qwen3-ASR, 3D-Speaker, Supertonic, llama.cpp, Bilibili Index, LMT, Mozilla and Bergamot, PaddleOCR, NAudio and more. [CREDITS.md](CREDITS.md) names everyone. The idea came from [Kikitan Translator](https://github.com/YusufOzmen01/kikitan-translator).

## License

[Apache License 2.0](LICENSE): use it, change it, share it, also for money. Keep the license and the [NOTICE](NOTICE), and say what you changed. The license does not cover the name Linkage, so please give your own version its own name. The parts made by others keep [their own licenses](packaging/第三方许可.txt).

Made by fans. Not connected with VRChat Inc., Bilibili or any other company named here.
