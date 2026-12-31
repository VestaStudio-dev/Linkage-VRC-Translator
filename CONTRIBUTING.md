# Taking part

Thank you for helping! You do not have to write code, and you can write in any language you like.
用中文写也可以。 ・ 用中文寫也可以。 ・ 日本語でどうぞ。 ・ 한국어로 써도 돼요.

## Without code

- **Something does not work?** [Report it](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose). Say what you did, what happened, and which version you have (at the bottom of **Settings → Basics**).
- **A word in the window sounds odd?** All texts are in [texts.json](src/Linkage.Core/Assets/texts.json): the Chinese text, and below it the other languages. You can edit the file right on GitHub.
- **You tried something we could not?** Subtitles inside a headset, a heart rate from a real watch or a real avatar moving along: tell us how it went.

Never put an API key into a report or a picture.

## With code

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Linkage
```

```powershell
dotnet test tests/Linkage.Tests
```

| Folder | What is in it |
| --- | --- |
| `src/Linkage.Core` | recording, speech recognition, translation, chatbox |
| `src/Linkage` | the window |
| `src/Linkage.Cli` | a command line version for comparing results |
| `src/Linkage.Setup` | the setup and uninstall program |
| `packaging` | guides and licenses that come with the program |
| `docs` | the website |

The window and the command line version share `config.json` and `models` in the project folder. Players have theirs in `%LOCALAPPDATA%\VrcTranslator`. The program file is still called `VrcTranslator.exe`, so that updates replace earlier versions.

This makes the setup file, the zip file and `latest.json` in `dist`. All three belong to every release: installed copies read `latest.json` to find out about it. It also needs the .NET Framework 4.7.1 Developer Pack:

```powershell
dotnet publish src/Linkage -p:PublishProfile=Player
```

Releases are made on GitHub: see [RELEASING.md](.github/RELEASING.md). To try the setup without touching your own installation, run it with `/S /NOSHORTCUTS /NOREGISTRY /D=<folder>`.

### What we care about

- **Light.** It must not slow down the game. Nothing uses the graphics card, and nothing optional is downloaded without asking.
- **Easy.** A player should understand it without a guide, and never need a command.
- **Everyone's language.** Every text in the window exists in Chinese, English, Traditional Chinese, Japanese and Korean. A test tells you if one is missing.
- **Honest.** Say what leaves the PC, what costs money and what does not work well.
- **Credited.** Whatever you add from others goes into [CREDITS.md](CREDITS.md) and, with its license text, into `packaging/第三方许可.txt`. A test checks this too.

### Sending a change

1. Fork the project and make a branch.
2. Make one change at a time, with a test if it changes what the program does.
3. Open a pull request. The tests run by themselves, and the owner of the project looks at every change before it goes in.

What you send in is shared under the [Apache License 2.0](LICENSE), like the rest. For a big idea, please open an issue first, so that you do not work for nothing.
