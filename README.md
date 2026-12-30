# Linkage VRC Translator

[中文说明](README.zh-CN.md)

A voice translator for VRChat: talk into your microphone, and the translation shows up in the chatbox above your avatar. Free and open source. Your voice never leaves your PC.

![The main window: your translation, six moods, and what others say with their names](docs/window-en.png)

- **Fast.** It translates while you are still talking. With the free online service a sentence takes about 1.3 seconds.
- **Has moods.** As is, cute, flirty, happy, angry or sad. The wording and the emoticons change with it (fully with your own key, a little with the free service, not with the models on your PC).
- **Listens to others.** Translates what others say in VRChat, one colour per person. A name appears once it is clear who is speaking; otherwise click the number and choose. You can put it over the game as subtitles.
- **Reads signs.** Press a hotkey to translate the signs, menus and posters in front of you.
- **Stays out of the way of your game.** The program and the models on your PC never use the graphics card.
- **Speaks your language.** The window is in English, 简体中文, 繁體中文, 日本語 or 한국어, following Windows.

## Get started

You need Windows 10 or 11 (64-bit).

1. Download `Linkage-VRC-Translator-Setup.exe` from [Releases](../../releases/latest) and open it. It installs for your Windows account only and needs no administrator rights.
   If Windows says "Windows protected your PC", click **More info**, then **Run anyway**: the file is not digitally signed yet. With Smart App Control turned on, Windows 11 does not offer this.
2. Click **Download model** (240 MB or more, only once).
3. Press **Use this** on the big card. That is the free online service. **Compare all ways** shows the other five.
4. In VRChat, open the Action Menu (R on the keyboard) and choose **Options → OSC → Enabled**.
5. Click **Start translating** and talk.

The full guide is in [How to use.txt](packaging/How%20to%20use.txt). If you want an AI to set it up for you, give it [this guide](packaging/给%20AI%20看的说明%20(for%20AI%20agents).md).

## Ways to translate

| Way | Costs | Download | Quality |
| --- | --- | --- | --- |
| **Free online** (recommended) | nothing, no key, no account | none | good |
| **Best** | a few dollars for a very long time, with your own API key | none | best, full moods, no daily limit |
| **Free key** | nothing, needs an account | none | better than on your PC, some sentences a day |
| **Standard** | nothing, on your PC | 1.3 GB | most everyday chat comes out right |
| **Light** | nothing, on your PC | 485 MB | gets the gist, about one sentence in three is wrong |
| **Ultra light** | nothing, on your PC | 120–260 MB | nearly half of the sentences come out wrong |

Your own key can be from OpenRouter, DeepSeek, OpenAI, Claude, Gemini, Groq, Doubao, Zhipu, Qwen, SiliconFlow or any service that speaks the OpenAI format.

## Privacy

- Recordings never leave your PC. Speech recognition runs on it.
- With **Free online**, what you say goes **as text** to Bilibili's server (`https://index-translate.bilibili.com/v1`). Bilibili does not say whether it keeps the texts. With another online service, the text goes to that service. The same is true for what others say while "Listen to others" is on.
- With **Standard**, **Light** and **Ultra light**, nothing you say leaves your PC.
- Names of players are read from the log that VRChat keeps on your PC. They are not sent to the translation service, but they do appear in the stream subtitles and in the chat history if you turn those on. What makes a voice recognisable is forgotten when you close the program.
- Nothing of what is said is saved, unless you turn on the chat history. Then it is one text file a day on your PC.
- API keys are stored only on your PC, locked to your Windows account with Windows' own encryption (DPAPI), and sent only to the service you chose. Malware on your PC, or somebody using your Windows account, could still read them.

## Known limits

- When several people talk at once, it may mix them up or not understand them.
- Not tried for real yet: the subtitles inside a headset, a heart rate from a real watch, and making a real avatar move along.
- OpenAI, Claude and both kinds of Doubao were built from their documentation and have not been tried with a real key.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Linkage
```

```powershell
dotnet test tests/Linkage.Tests
```

This makes the setup file and the zip file in `dist` (it also needs the .NET Framework 4.7.1 Developer Pack):

```powershell
dotnet publish src/Linkage -p:PublishProfile=Player
```

| Folder | What is in it |
| --- | --- |
| `src/Linkage.Core` | recording, speech recognition, translation, chatbox |
| `src/Linkage` | the window |
| `src/Linkage.Cli` | a command line version for comparing results |
| `src/Linkage.Setup` | the setup and uninstall program |

The program file is still called `VrcTranslator.exe`, so that updates replace earlier versions.

## License

[MIT](LICENSE). The components and models of others keep their own licenses: see [第三方许可.txt](packaging/第三方许可.txt) and [the list with links](README.zh-CN.md#第三方组件). The cat was drawn with an OpenAI image model.
