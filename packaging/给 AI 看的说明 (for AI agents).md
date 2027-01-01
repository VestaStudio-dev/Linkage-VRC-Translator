这份说明是给帮你配电脑的 AI（如 Claude Code、Codex、Antigravity、Cursor）看的，你不用自己读。
把它发给 AI，或者告诉它这份文件的位置，它就能帮你把翻译器配好并检查能不能用。

# Linkage VRC Translator — Setup Guide for AI Agents

## What this program is

Linkage VRC Translator (`VrcTranslator.exe`) is a free, open-source Windows voice translator for VRChat. It captures the player's microphone, recognizes speech locally on this PC (voice recordings never leave the PC), translates the text, and sends the translation to VRChat's OSC chatbox above the player's head (in clean mode by default: only the translation is shown, omitting what the player said in their own language). It can also listen to other players on this PC, show click-through subtitles over the desktop VRChat window (in Windowed or Borderless Fullscreen mode) or in SteamVR, read translations aloud, and translate signs on screen.

After downloading the speech model (240 MB for `zh`/`yue`/`en`/`ja`/`ko`, or ~990 MB for the other spoken languages), the next page shows a big recommended card for **Free online (`免费在线`)** — pressing **就用这个** (**Use this**) finishes setup with one click. Below the card, **比较所有方式** (**Compare all ways**) opens the full table of **six ways to translate** (players can also switch any time via **设置 → 翻译 → 换一种翻译方式** / **Settings → Translate → Pick another way**):

1. **Free online (`免费在线`, service `"B 站 Index"` / `"Bilibili Index"`, setup block `"bilibili"`, model `"Index-Translate-35B-A3B"`)** — **first and recommended choice**. Bilibili's free public translation API (`https://index-translate.bilibili.com/v1`, official pages `https://index-translate.bilibili.com/` and `https://github.com/bilibili/Index-Translate`, opened to the public on 2026-10-04). Free, no key, no account, no extra download, no proxy needed (we tried it only from outside mainland China). Good quality — clearly better than the small models on the PC and a little below the best paid ones; understands slang from the built-in list, tones work only a little, and an answer takes ~1.3 s. Honest limits: what is said goes as text to Bilibili's server (voice recordings never leave the PC); Bilibili does not say whether it keeps the texts, how many requests/day are allowed, or how long it stays free. When it cannot be used, the program says so and offers a **换一种翻译方式** (**Translate another way**) button.
2. **Best (`最好的`)** — an own paid API key with a few yuan or dollars of credit (DeepSeek, Doubao, OpenAI, Claude, OpenRouter, BytePlus, etc.); best quality, no daily limit, tones work. First-page default: **DeepSeek** in mainland China; **OpenRouter** elsewhere (recommended there: $5 of credit unlocks a cheap DeepSeek model and lasts for more than 100,000 sentences).
3. **Free key (`免费 key`)** — register on a service's site and paste a free API key; better translations than local models, tones work, daily free allowance. First-page default: **Zhipu (`智谱`)** in mainland China; **Groq** elsewhere (about 100 sentences/day free, at most 10 a minute, 18+; **Gemini** and others work too).
4. **Standard (`标准`, setup block `"local"`, model `"index-translate-2b"`)** — `Index-Translate-2B` on this PC via bundled `llama.cpp` in `engine\`. 1.3 GB download, ~1.4 GB memory. Best of the three local ones; most everyday chat comes out right (~1 s/sentence on one test PC; slower PCs take longer), weaker than cloud services at slang.
5. **Light (`轻量`, setup block `"local-light"`, model `"lmt-60-0.6b"`)** — `LMT-60-0.6B` on this PC via bundled `llama.cpp` in `engine\`. 485 MB download, ~1.2 GB memory. Smaller download, knows all supported languages, faster, gets the gist, about one sentence in three is wrong.
6. **Ultra light (`超轻量`, setup block `"local-tiny"`, model `"firefox-translations"`)** — Firefox's own translation models running in-process on this PC via Bergamot. ~120–260 MB download depending on the languages (Chinese↔English 123 MB, English↔Japanese 120 MB, English↔Korean 138 MB, Chinese↔Japanese 242 MB, Japanese↔Korean 258 MB, Chinese↔Korean 260 MB), ~0.6 GB memory (more when several languages are in use, up to 4 direction models cached). Only Chinese (Simplified, Traditional, and Cantonese), English, Japanese, and Korean; the fastest, but nearly half of the sentences come out wrong — only for getting the gist on weak PCs.

Suggest **Free online (`免费在线`)** first for players who just want to start right away. Whoever does not want to send texts to anybody picks one of the three local tiers on this PC (**Standard**, **Light**, **Ultra light**): all three are free, need no account or key, work offline after downloading, use only the processor and never the graphics card, and have no tones (`可爱`, `撩人`…). For Standard and Light, `engine\llama-server.exe` runs without a window, listens only on `127.0.0.1` with a password that changes at every start, and ends with the program; Ultra light runs directly inside `VrcTranslator.exe`, so what is said never leaves the PC. Whoever wants the best quality and full tones uses a key of their own (**Best** or **Free key**).

Ollama is no longer needed for anything; players who already use it can still pick `"本机（Ollama）"` in Settings.

## Where settings and files are kept

Players usually install with `Linkage-VRC-Translator-Setup.exe` (double-click → `"安装"`, no administrator rights, installs per-user into `%LOCALAPPDATA%\Programs\Linkage VRC Translator`, or stays in `%LOCALAPPDATA%\Programs\VrcTranslator` when that exists from an earlier version, with a Start menu entry and optional desktop icon; running a new one updates while keeping settings, keys and models. From 0.1.3 on, a card on the main page tells about a new version, and **更新** (**Update**) there downloads the setup from the GitHub release, checks its SHA-256, closes the program, installs and opens it again; while a session is running it waits for **重启更新** (**Restart now**). It asks GitHub 8 seconds after the start and every 12 hours, and sends nothing about the player; `interface.lookForUpdates` or the switch under Settings → **常用** → **更新** turns that off. An unpacked zip folder is never replaced, there the button opens the releases page. In mainland China GitHub may be slow or blocked: **改用浏览器下载** opens the releases page; uninstalling in Windows' `"已安装的应用"` / `"Installed apps"` asks whether settings, keys, and models go too). `Linkage-VRC-Translator-win-x64.zip` stays for those who prefer not to install anything. Because the executable is unsigned, Windows shows `"已保护你的电脑"` (`"Windows protected your PC"` → More info → Run anyway), and Windows 11 with Smart App Control (`智能应用控制`) enabled blocks it. A browser may hold the download back (Edge: **Keep**, **Show more**, **Keep anyway**), and an antivirus program may complain: download only from the GitHub releases page, never switch the scanner off, and have the player report what the alarm is called.

Where the program reads `config.json` and stores models depends on how it is run (`AppFolder.cs`):

- **Packaged player build** (`%LOCALAPPDATA%\Programs\Linkage VRC Translator\VrcTranslator.exe` from the setup file, or `VrcTranslator.exe` unzipped by a player): `%LOCALAPPDATA%\VrcTranslator\config.json` (default models folder: `%LOCALAPPDATA%\VrcTranslator\models`).
- **Source checkout** (any parent folder of the current working directory or `VrcTranslator.exe` contains `config.example.json` and the folder `src/Linkage`): `config.json` and `models\` in that project folder, shared with `Linkage.Cli` when started in the project folder.

`config.json` is UTF-8 JSON (comments `//` and trailing commas are allowed; property names are camelCase and case-insensitive on load). Any omitted field keeps its default.

## Close the program before editing `config.json`

While `VrcTranslator.exe` is open, closing its settings page or closing its window writes its in-memory settings back to `config.json`, overwriting edits you made on disk.

- **Always ask the player to close the translator window before editing `config.json`** — for example: *"Please close Linkage VRC Translator for a moment so I can update its settings, and let me know when it's closed."*
- Do not kill or force-close the player's programs without asking.
- Running `VrcTranslator.exe --check <file.json>` **is** safe while the window is open: it is read-only and never modifies `config.json` or moves keys.
- If you instead give the player a chat-AI setup block (`"vrc-translator": 1`) to paste via **粘贴 AI 的回答** (**Paste AI's reply**) in the window, **Free online** is `"service": "bilibili"` (**Bilibili Index** / `B 站 Index`, `Index-Translate-35B-A3B`), and the three built-in local tiers are `"service": "local"` (**Standard** / `标准`, `index-translate-2b`), `"service": "local-light"` (**Light** / `轻量`, `lmt-60-0.6b`), and `"service": "local-tiny"` (**Ultra light** / `超轻量`, `firefox-translations`).

## Settings reference (`config.json`)

Every field below matches `AppConfig.cs`. Do not invent field names.

### Languages, tone and microphone

| Field | Type | Default | Allowed values / notes |
| --- | --- | --- | --- |
| `from` | string | by Windows | Spoken language. A new player starts with the display language of Windows (`"yue"` for Hong Kong and Macau, `"en"` if no speech model knows it), and with `to` = `"en"`, or `"ja"` for English speakers. Small fast model (240 MB): `"zh"`, `"yue"`, `"en"`, `"ja"`, `"ko"`. Larger model (990 MB): `"es"`, `"fr"`, `"de"`, `"pt"`, `"ru"`, `"it"`, `"hi"`, `"ar"`, `"id"`, `"vi"`, `"th"`, `"tr"`, `"pl"`, `"nl"`, `"fa"`, `"fil"`, `"ms"`, `"sv"`. |
| `to` | string | `"en"` | Target language (must differ from `from`, unless `onlySubtitles` is on): `"zh"`, `"en"`, `"ja"`, `"ko"`, `"yue"`, `"zh-tw"`, `"es"`, `"fr"`, `"de"`, `"pt"`, `"ru"`, `"it"`, `"hi"`, `"ar"`, `"bn"`, `"ur"`, `"id"`, `"vi"`, `"th"`, `"tr"`, `"pl"`, `"nl"`, `"fa"`, `"fil"`, `"ms"`, `"mr"`, `"te"`, `"ta"`, `"sw"`, `"uk"`, `"sv"`. |
| `onlySubtitles` | bool | `false` | Shows everything in the language it was said in and translates nothing, neither the player's own words nor those of others. Needs no translation service, model or key, and nothing is sent to one. `to` is kept but not used and may equal `from`; `alsoTo` and `tone` have no effect. In the window: **只出字幕** ("Subtitles only"), first in the list of target languages. |
| `alsoTo` | string[] | `[]` | Extra target language codes to translate into simultaneously (from the `to` list, up to 2 shown in Settings). |
| `listenToOthers` | bool | `false` | Also translate other players' VRChat audio (PC VRChat only, Windows 10 version 2004 or later). |
| `showNames` | bool | `true` | With `listenToOthers`: show the name of who is speaking instead of a number (`显示名字`, also a switch on the main page). Needs the speaker separation model. VRChat's log only tells who is in the room, so a name appears by itself only when nobody else fits; otherwise the player clicks the number of a line and picks the name. |
| `tone` | string | `"natural"` | `"natural"`, `"cute"`, `"flirty"`, `"happy"`, `"angry"`, `"sad"`. Key-based cloud services adapt wording and emoji; on **Free online** (`B 站 Index`) tones add emoji and change wording only a little; with the built-in local models, tones are hidden and have no effect (the saved choice comes back when switching to an online service). |
| `microphone` | string | `""` | `""` picks a microphone automatically (avoiding virtual cables/mixers and following VRChat), `"windows"` uses the Windows default, anything else matches part of the microphone's name (case-insensitive). |
| `pauseWhenMuted` | bool | `true` | Pause recognition while muted in PC VRChat. Set `false` if the player stays muted and talks via chatbox. Needs OSC to be on in VRChat. When VRChat is closed, listening stops by itself and goes on when the game is back. |
| `memes` | bool | `true` | Understand common internet slang and memes by meaning instead of translating them literally. |
| `glossary` | object | `{}` | Map of VRChat term or name to meaning (`{"模型": "avatar"}`). `config.example.json` includes default Chinese VRChat terms. |
| `blockedWords` | string[] | `[]` | Translations containing any of these words are not sent to VRChat. |

### Interface (`interface`)

| Field | Type | Default | Allowed values / notes |
| --- | --- | --- | --- |
| `interface.language` | string | `""` | `""` (follow Windows), `"zh"`, `"zh-tw"`, `"en"`, `"ja"`, `"ko"`. |
| `interface.lookForUpdates` | bool | `true` | Ask GitHub whether there is a newer version and show a card on the main page. Nothing is downloaded before the player clicks. |
| `interface.skippedVersion` | string | `""` | The version whose card the player has closed; written by the program. |

### Speech recognition (`speech`)

| Field | Type | Default | Notes |
| --- | --- | --- | --- |
| `speech.modelDir` | string | `"models"` | Folder for downloaded speech, built-in translation, and natural voice models (relative to the app folder or absolute). |
| `speech.minSilence` | number | `0.45` | Pause in seconds that ends a sentence. |
| `speech.maxSpeech` | number | `12` | Seconds before cutting a long utterance at the next dip. |
| `speech.vadThreshold` | number | `0.5` | Voice activity detection threshold (`0`–`1`). |
| `speech.threads` | integer | `4` | CPU threads for speech recognition. |
| `speech.partialIntervalMs` | integer | `500` | Live preview refresh interval in ms (`0` disables). |
| `speech.prepareEarly` | bool | `true` | Start translating on a short pause before `minSilence`. |

### Translation service (`translation`)

| Field | Type | Default | Notes |
| --- | --- | --- | --- |
| `translation.baseUrl` | string | `"http://127.0.0.1/built-in"` | `"https://index-translate.bilibili.com/v1"` for **Free online** (`B 站 Index` / **Bilibili Index**, no key needed); `"http://127.0.0.1/built-in"` selects built-in local translation on this PC (nothing listens at `/built-in`; for `index-translate-2b` and `lmt-60-0.6b` the app starts `engine\llama-server.exe` on a random free `127.0.0.1` port with a per-run password, while `firefox-translations` runs in-process via Bergamot). Otherwise an OpenAI-compatible API base URL up to `/v1` (or `/v4` for Zhipu), without `/chat/completions`. Use `127.0.0.1` instead of `localhost` on Windows to avoid ~2 s IPv6 delay. |
| `translation.model` | string | `"index-translate-2b"` | Model ID on the chosen service (for `https://index-translate.bilibili.com/v1`: `"Index-Translate-35B-A3B"`; for `http://127.0.0.1/built-in`: `"index-translate-2b"` for Standard, `"lmt-60-0.6b"` for Light, or `"firefox-translations"` for Ultra light; starts empty on first player launch until a choice is made). |
| `translation.apiKeyEnv` | string | `""` | Name of an environment variable that already holds the API key; empty for Bilibili Index and local translation. Do not create one for this: every program can read it, while a key entered in the window is encrypted. |
| `translation.apiKey` | string | `""` | Plaintext API key. **Do not write keys here**; see API keys below. If one is found here, `VrcTranslator.exe` encrypts it at the next start and empties this field. |
| `translation.reasoningEffort` | string or null | `null` | Sent as `reasoning_effort` when set. Keep `null` for the built-in local models and all cloud APIs (built-in cloud services automatically disable thinking where needed); use `"none"` only for Ollama. |
| `translation.temperature` | number | `0.3` | Sampling temperature. |
| `translation.usage` | string | `"Normal"` | How much a key-based online service is used for each sentence: `"Save"` (1 earlier turn, no translating ahead of time), `"Normal"` (3 turns), `"Best"` (all of `contextTurns`, whole glossary, about twice the price). No effect on Bilibili Index or local translation. |
| `translation.dailyLimit` | number | `0.3` | Most that paid online translating may cost a day, in US dollars, estimated from list prices (0.15, 0.3, 0.75, 1.5, 3; `0` = no limit; ask the player before raising or removing it). Services with prices in yuan use ¥1, 2, 5, 10, 20. No effect on free models/Bilibili Index or local translation; unknown services have no known price, so no limit works there. |
| `translation.contextTurns` | integer | `6` | Previous turns sent for context, at most (fewer online unless `usage` is `"Best"`). |
| `translation.contextMinutes` | number | `5` | Context expiry in minutes. |
| `translation.timeoutSeconds` | integer | `10` | Per-request timeout in seconds. |

Built-in services recognized by the app (`Services.cs`):

| Service | `baseUrl` | Suggested `model` | Mainland China | Cost / notes |
| --- | --- | --- | --- | --- |
| Bilibili Index (`B 站 Index`, tier `免费在线` / `Free online`, setup block `bilibili`) | `https://index-translate.bilibili.com/v1` | `Index-Translate-35B-A3B` | Direct | **Free online (recommended first choice)**, opened by Bilibili on 2026-10-04 (`https://index-translate.bilibili.com/`, `https://github.com/bilibili/Index-Translate`). Free, no key, no account, no download; good quality (~1.3 s/sentence), understands slang from the list, tones work only a little. Sends text to Bilibili's server; Bilibili does not state text retention, daily request limits, or how long it stays free. |
| This PC (`这台电脑`, setup block `local` / `local-light` / `local-tiny`) | `http://127.0.0.1/built-in` | `index-translate-2b` (`local`), `lmt-60-0.6b` (`local-light`), `firefox-translations` (`local-tiny`) | Direct (offline) | Three local tiers — free, no account, no key, CPU only (0 VRAM), no tones: **Standard** (`local`, `index-translate-2b`, 1.3 GB download, ~1.4 GB RAM, best of the three, mostly right for everyday sentences); **Light** (`local-light`, `lmt-60-0.6b`, 485 MB, ~1.2 GB RAM, all languages, ~1 in 3 wrong); **Ultra light** (`local-tiny`, `firefox-translations`, 120–260 MB by language pair, ~0.6 GB+ RAM, only zh/yue/zh-tw/en/ja/ko, fastest, almost half wrong, gist only). |
| Zhipu (`智谱`) | `https://open.bigmodel.cn/api/paas/v4` | `glm-4-flash-250414` | Direct | **Free key** in mainland China. Under 18 needs a parent's consent. |
| DeepSeek | `https://api.deepseek.com/v1` | `deepseek-flash` | Direct | **Best** (paid, prepaid; half price outside Beijing working hours). Ask player first. Under 18 needs a parent's consent. |
| OpenRouter | `https://openrouter.ai/api/v1` | `google/gemma-4-26b-a4b-it:free` | Needs proxy | 18+ only. ~50 sentences/day free (50 requests/day limit). **Best** outside mainland China when topped up with a few dollars (e.g. $5 under Credits) for a cheap DeepSeek model. |
| SiliconFlow (`硅基流动`) | `https://api.siliconflow.cn/v1` | `Qwen/Qwen3.5-4B` | Direct | Has free models; 18+ only, real-name verification with a face scan in Alipay. Keys made before 2026-12-09 20:00 (Beijing time) stop working on 2027-01-01. |
| Qwen (`通义千问`) | `https://dashscope.aliyuncs.com/compatible-mode/v1` | `qwen3.8-flash` | Direct | 90-day free allowance with real-name verification; charges afterwards unless `"用完即停"` is enabled. Ask player first. |
| Groq | `https://api.groq.com/openai/v1` | `openai/gpt-oss-20b` | Needs proxy | 18+ only. **Free key** outside mainland China (~100 requests/day, at most 10 a minute, about one per sentence). |
| Gemini | `https://generativelanguage.googleapis.com/v1beta/openai` | `gemini-3.5-flash-lite` | **Not offered** (nor in Hong Kong) | 18+ only; free tier uses inputs to improve Google products. |
| Doubao (`豆包`, setup block `doubao`) | `https://ark.cn-beijing.volces.com/api/v3` | `doubao-seed-2-1-lite-260915` | Direct | ByteDance's Volcano Ark (`火山方舟`). 500,000 free tokens per model, real-name verification required. Each model has to be activated once at `https://ark.volcengine.com/region:cn-beijing/openManagement`; have the player turn on `"安心体验模式"` there **before** activating the first model (it cannot be turned on afterwards), so that the service pauses instead of charging. Other models: `doubao-seed-2-0-mini-260428` (cheapest, ~1/3 of the price), `doubao-seed-2-2-turbo-261215` (~4×), `doubao-seed-2-1-pro-260915` (~8×). An endpoint ID (`ep-…`) works as well. |
| Doubao abroad (`豆包海外版`, setup block `byteplus`) | `https://ark.ap-southeast.bytepluses.com/api/v3` | `seed-2-0-lite-260428` | Not offered | BytePlus ModelArk, paid by use, cheap. Many countries including Japan, South Korea and Taiwan, **not** the United States. Models are activated at `https://ai.byteplus.com/ark/region:ap-southeast-1/openManagement`. Others: `seed-2-0-mini-260428`, `dola-seed-2-1-turbo-260628`, `seed-2-0-pro-260328`. Keys of the two Doubao sites are not interchangeable. |
| OpenAI (setup block `openai`) | `https://api.openai.com/v1` | `gpt-6-luna` | **Not offered** (nor in Hong Kong) | Prepaid, $5 minimum; a ChatGPT subscription does not count. Under 18 needs a parent's consent. Others: `gpt-6.1-terra` (~10×), `gpt-6.2-sol` (~20×, thinks first and is slower). |
| Claude (setup block `claude`) | `https://api.anthropic.com/v1` | `claude-haiku-5-5` | **Not offered** (nor in Hong Kong) | Prepaid. API keys only, no sign-in with a Claude plan. The program uses Anthropic's own Messages API here. Others: `claude-sonnet-5-6` (~20×), `claude-opus-5-6` (~40×); both think first and are slower. |
| Local (`本机（Ollama）`, setup block `ollama`) | `http://127.0.0.1:11434/v1` | `qwen3.5:4b` | Direct (offline) | Only for players who already use Ollama (`reasoningEffort`: `"none"`). |

### VRChat chatbox (`chatbox`)

| Field | Type | Default | Notes |
| --- | --- | --- | --- |
| `chatbox.enabled` | bool | `true` | Send translations to VRChat via OSC. |
| `chatbox.host` | string | `"127.0.0.1"` | `"127.0.0.1"` for PC VRChat, or a standalone headset's IPv4 address (Quest, PICO). The PC's microphone still hears the player, never the one in the headset. |
| `chatbox.lastHeadset` | string | `""` | Remembered headset IP while playing on PC. |
| `chatbox.port` | integer | `9000` | VRChat OSC input port. |
| `chatbox.clean` | bool | `true` | Show only the translation and omit `{原文}` / `{original}` from the chatbox even when present in `chatbox.frame`. Set `false` to also show what the player said in their own language; in the window this is the switch `原文也显示` / `My words too` at the top left of the speech bubble on the main page. |
| `chatbox.frame` | string | `"{译文} {表情}\n{原文}"` | Template. Placeholders: `{译文}` / `{translation}`, `{原文}` / `{original}`, `{表情}` / `{emoji}`, `{歌名}` / `{song}`, `{时间}` / `{time}`, `{心率}` / `{heartrate}`. `{原文}` / `{original}` is hidden while `chatbox.clean` is `true`. |
| `chatbox.idle` | string | `""` | Idle text when nobody is talking; supports `{歌名}` / `{song}` (Windows media controls plus NetEase Cloud Music, QQ Music, KuGou, KuWo, foobar2000, AIMP; also has a Music switch on the Chatbox settings page), `{时间}` / `{time}`, `{心率}` / `{heartrate}`. |
| `chatbox.songWhileTalking` | bool | `true` | While the player talks, keeps the line with `{歌名}` / `{song}` from `chatbox.idle` above the translation. Does nothing when `chatbox.idle` has no song, or when `chatbox.frame` has a place for it already. The box holds 144 characters in 9 lines: the song takes one line at most and makes room first, then the original. |
| `chatbox.minIntervalMs` | integer | `1500` | Minimum milliseconds between chatbox messages. |
| `chatbox.pageHoldMs` | integer | `3500` | Milliseconds to hold each page of a long message. |

### Optional features (`voice`, `extras`, `avatar`, `heartRate`, `signs`, `overlay`)

| Field | Type | Default | Allowed values / notes |
| --- | --- | --- | --- |
| `voice.enabled` | bool | `false` | Read translations aloud (PC VRChat only). |
| `voice.device` | string | `""` | `""` picks a virtual cable automatically (such as VB-CABLE) or falls back to Windows default, `"windows"` uses Windows default, anything else is the exact output device name. |
| `voice.name` | string | `""` | Natural voice ID (`"supertonic-3:F1"`–`"F5"`, `"supertonic-3:M1"`–`"M5"`) or Windows voice name; `""` picks first matching voice. |
| `voice.speed` | integer | `1` | `-10` (slow) to `10` (fast). |
| `voice.volume` | integer | `100` | `0` to `100`. |
| `extras.vrSubtitles` | string | `"Off"` | SteamVR overlay position: `"Off"`, `"Eyes"`, or `"Wrist"` (PC VRChat only). |
| `extras.onTop` | bool | `false` | Keep translator window on top. |
| `extras.hotkey` | string | `""` | Global start/stop shortcut (e.g. `"Ctrl+Alt+T"`); `""` for none. |
| `extras.keepHistory` | bool | `false` | Save daily chat history text files in `history\`. |
| `extras.streamPage` | bool | `false` | Serve OBS browser-source subtitles on `http://localhost:8791`. |
| `avatar.enabled` | bool | `false` | Send `Translator_On`, `Translator_Busy`, `Translator_Tone` OSC avatar parameters. |
| `heartRate.enabled` | bool | `false` | Pulsoid heart rate (requires paid Pulsoid BRO plan; ask player before enabling). |
| `heartRate.address` | string | `""` | Leave `""` for Pulsoid itself. |
| `signs.hotkey` | string | `""` | Global shortcut for translating in-game signs (e.g. `"Ctrl+Alt+R"`). With an online service, all the text in view is sent to it, which can include names above heads and other people's chat bubbles; never the picture. |
| `overlay.enabled` | bool | `true` | Show click-through desktop subtitles over VRChat's window (PC VRChat in Windowed or Borderless Fullscreen only — exclusive fullscreen hides it; hides itself when another window is in front or while the SteamVR overlay is connected; players switch it on with **浮窗字幕** / **Game overlay** on the main page, which also turns on `listenToOthers`, and press **摆位置** / **Move** next to it to drag and resize it with mouse or keys). |
| `overlay.style` | string | `"Bubble"` | Subtitle look: `"Bubble"`, `"Comic"`, `"Subtitle"`, `"Bar"`, or `"Candy"`. |
| `overlay.size` | number | `1.0` | Letter size multiplier from `0.6` to `2.0` (`"small"` = `0.8`, `"medium"` = `1.0`, `"large"` = `1.25`). |
| `overlay.left` | number | `0.2` | Left edge of the subtitle box as a fraction (`0`–`1`) of VRChat's width. |
| `overlay.top` | number | `1.0` | Vertical placement from `0` (top) to `1` (bottom) inside VRChat's window. |
| `overlay.width` | number | `0.6` | Width of the subtitle box as a fraction (`0.15`–`0.96`) of VRChat's width. |
| `overlay.original` | bool | `false` | Also show the original text smaller underneath each translation. |
| `overlay.own` | bool | `false` | Also show the player's own translated sentences on the overlay. |

## Minimal examples

### Free online (Bilibili Index, recommended, no key needed)

```json
{
  "from": "zh",
  "to": "en",
  "translation": {
    "baseUrl": "https://index-translate.bilibili.com/v1",
    "model": "Index-Translate-35B-A3B",
    "reasoningEffort": null
  }
}
```

### Cloud service with a key (e.g. Zhipu free model using an environment variable)

```json
{
  "from": "zh",
  "to": "en",
  "translation": {
    "baseUrl": "https://open.bigmodel.cn/api/paas/v4",
    "model": "glm-4-flash-250414",
    "apiKeyEnv": "ZHIPU_API_KEY",
    "reasoningEffort": null
  }
}
```

### Built-in local model on this PC (Standard, no key needed)

```json
{
  "from": "zh",
  "to": "en",
  "translation": {
    "baseUrl": "http://127.0.0.1/built-in",
    "model": "index-translate-2b",
    "reasoningEffort": null
  }
}
```

## API keys (keep them out of chat)

- **Free online (`B 站 Index`) and built-in local models need no API key.** Only set up a key when the player wants a key-based cloud service (for best quality, full tones, or as a fallback).
- **Never ask the player to paste an API key into the chat.**
- Ask the player to open the translator, choose the service (or open **设置 → 翻译 → 服务、key 和模型** / **Settings → Translate → Service, key and model** and click **去官网领 API key** / **Get an API key**). The built-in guide opens the official website, recognises the copied key automatically when they return to the window, tries a sentence, encrypts the key with Windows DPAPI (`translation.saved`), and clears it from the clipboard.
  - **Outside mainland China (OpenRouter, 18+)**: sign in with email or Google, press **Create**, copy the key, and switch back to the translator; optionally add $5 under **Credits** (after getting explicit player consent for paid credit) to unlock a cheap DeepSeek model lasting more than 100,000 sentences.
  - **In mainland China**: **Zhipu (`智谱`)** for a free key, or **DeepSeek** with a few yuan of credit (after explicit player consent; both require a parent's consent under 18).
- If the player already has the key stored in a Windows environment variable, set `translation.apiKeyEnv` to that variable's name instead. Never print or log the key value.
- A key is sent over https. Plain `http` is accepted only for this PC and private addresses of the home network; for any other `http` address the program refuses to send the key.
- To remove a key: **设置 → 翻译 → 服务、key 和模型 → 删掉这个 key** (**Delete this key**), and remind the player to delete it on the website of the service too.

## Models and download sizes (ask the player first)

Always tell the player the download size and get their agreement before any model download.

- **Download reachability**: when Windows timezone is China Standard Time, models hosted on ModelScope (`SenseVoice`, `Index-Translate-2B`, `Supertonic 3`) try ModelScope first, other Hugging Face models (`LMT-60-0.6B`, `Qwen3-ASR`, `3D-Speaker`) try `hf-mirror.com` first before Hugging Face, and Firefox translation models try `hf-mirror.com` first in mainland China and Mozilla's server (`firefox-settings-attachments.cdn.mozilla.net`) first elsewhere (with Hugging Face and `hf-mirror.com` as fallbacks); interrupted downloads resume with SHA-256 verification. IPv4 and IPv6 are tried side by side, and a system proxy that does not answer is bypassed for downloads. If the speech model still cannot be downloaded, the first page offers **改用浏览器下载** / **Use my browser instead**: it opens the file in the browser and picks it up from the Downloads folder by itself; the player can also drag `model.int8.onnx` (239,233,841 bytes) into the window. Checked on 2026-12-30 from home networks: in 14 of 14 cities and networks of mainland China the first source (ModelScope) answered without a proxy, and in 25 of 25 other countries and regions its first source there (Hugging Face) did (only reachability was checked, not download speed; in another check that day the speech model answered in 12 of 12 home networks of mainland China on both ModelScope and `hf-mirror.com`, and in none on Hugging Face; Mozilla's server was not tested from there).
- **Speech recognition models** (CPU only, no VRAM needed):
  - **Fast model (`SenseVoice`) — ~240 MB**: required when `from` is `zh`, `yue`, `en`, `ja`, or `ko`.
  - **Multilingual model (`Qwen3-ASR`) — ~990 MB**: required when `from` is any other supported spoken language.
  - Optional extras: speaker separation (`3D-Speaker`, **~28 MB**, for `listenToOthers`) natural voice TTS (`Supertonic 3`, **~145 MB**, for `voice.enabled`), and sign reading (`PP-OCRv6` / `PP-OCRv5` Korean, **45 MB**, for `翻译眼前的字` / `Translate signs`; the window asks the first time and downloads nothing before the player agrees).
  - How to get the speech model: let the player open `VrcTranslator.exe` and click **"下载语音模型" ("Download model")** (**先不下载，进去看看** / **Not now, look around first** puts it off; typing works without it), or — only in a source checkout, with the player's agreement — run `dotnet run --project src/Linkage.Cli -- --setup` in the project folder.
- **Built-in local translation models** (CPU only, never the graphics card; downloaded inside the translator window, not by hand — do not fetch or place model files manually):
  - **Standard (`标准`, `index-translate-2b`) — 1.3 GB**: `Index-Translate-2B.Q4_K_M.gguf` (Apache-2.0, by bilibili's Index team), ~1.4 GB RAM, run by `engine\llama-server.exe`.
  - **Light (`轻量`, `lmt-60-0.6b`) — 485 MB**: `LMT-60-0.6B.Q4_K_M.gguf` (Apache-2.0, by NiuTrans, GGUF by mradermacher), ~1.2 GB RAM, run by `engine\llama-server.exe`.
  - **Ultra light (`超轻量`, `firefox-translations`) — 120–260 MB per language pair**: Mozilla's Firefox translation models (MPL-2.0; zh↔en 123 MB, en↔ja 120 MB, en↔ko 138 MB, zh↔ja 242 MB, ja↔ko 258 MB, zh↔ko 260 MB), ~0.6 GB RAM (more with several languages), run in-process via Bergamot; Chinese (Simplified, Traditional, Cantonese), English, Japanese, and Korean only.
  - After getting the player's agreement for the download size, have them pick **标准** (**Standard**), **轻量** (**Light**), or **超轻量** (**Ultra light**) in the six-tier table (via **比较所有方式** / **Compare all ways** or **设置 → 翻译 → 换一种翻译方式** / **Settings → Translate → Pick another way**), or choose **这台电脑** (**This PC**) under **设置 → 翻译 → 服务、key 和模型** (**Settings → Translate → Service, key and model**), select the model, and click **下载“…”模型** (**Get the “…” model**).

## Running the self-check

After setup, verify everything without opening a window:

```powershell
.\VrcTranslator.exe --check check-report.json | Out-String
```

(Because `VrcTranslator.exe` is a Windows GUI executable, piping or redirecting stdout — or using `Start-Process -Wait -PassThru` — makes PowerShell wait for it to finish and expose `$LASTEXITCODE`.)

It finishes within 60 seconds, writes UTF-8 JSON (`ready` boolean and `checks` array of `{id, state, message, fix}`) to `check-report.json` (and also to stdout when redirected), never modifies settings or keys, and never includes keys, IP addresses, the names of players or of the Windows account, or microphone audio. It does contain the name of the microphone.

Exit codes:
- `0`: ready to use (no check is `"missing"`; `"warning"` and `"skipped"` are fine).
- `1`: at least one check is `"missing"`.
- `2`: the check itself failed (bad arguments, file write error, unexpected error, or 60-second timeout).

What to do for each check `id`:
- `settings`: If `"missing"`, ask the player to close the app, fix invalid JSON in `config.json`, or set valid, different `from` and `to` codes.
- `speechModel`: If `"missing"`, ask the player's permission for the download size (~240 MB or ~990 MB), then have them click **"下载语音模型" ("Download model")** in the app.
- `microphone`: If `"missing"`, ask the player to plug in or enable a microphone in Windows sound settings, or set `microphone` to `""` (automatic), `"windows"` (Windows default), or a part of the name that Windows shows for it.
- `service`: If `"missing"`, fix `translation.baseUrl` / `translation.model`. For `http://127.0.0.1/built-in`, have the player download the chosen local translation model in the window, or switch tier/language if `firefox-translations` does not support `from` → `to` (or reinstall with `Linkage-VRC-Translator-Setup.exe` / extract all zip files if `engine\` is missing). For cloud services, check network/proxy (overseas services require a proxy in mainland China). If the player uses Ollama, check that Ollama is running.
- `key`: `"skipped"` for `https://index-translate.bilibili.com/v1` (`B 站 Index`), `http://127.0.0.1/built-in`, and local addresses. If `"missing"` for a key-based cloud service, do **not** ask for the key in chat — ask the player to enter it in the translator window (**设置 → 翻译 → 服务、key 和模型** / **Settings → Translate → Service, key and model**), or point `translation.apiKeyEnv` to an existing non-empty environment variable.
- `translation`: Performs one real translation of a sample sentence and reports latency (for local models, loads the model on a first warm-up sentence and times the second). If `"missing"`, check the error (Bilibili's free API currently unavailable, missing local model, 404 model name, 402 balance, 429 rate limit/quota, or timeout). If `"warning"` (slow), suggest a fast cloud model or a smaller local tier.
- `vrchat`: `"warning"` if VRChat is closed or OSC is off — this still exits `0`. Remind the player to open VRChat and enable **Action Menu (R on the keyboard, joystick click in a headset) → Options → OSC → Enabled** (**圆盘菜单 → Options → OSC → Enabled**). `"skipped"` when using a standalone headset or when `chatbox.enabled` is `false`.
  If it is connected but nothing shows above the head: in VRChat's Chatbox settings, **Show Own Chatbox** must be on, and whoever wants to read it needs **Local Chatbox Visibility** set to **Everyone**; close other chatbox programs such as MagicChatbox.
- `headset`: `"skipped"` for PC VRChat. For standalone headsets (`chatbox.host` set to the headset's IPv4), `"missing"` means the IP format is missing/invalid; `"warning"` means the headset did not answer or VRChat OSC on the headset is off.

## What an agent must NOT do

- **Do not suggest OpenAI, Claude, Gemini or BytePlus to players in mainland China**, and do not help anybody get around their regional limits. The account may be blocked. Suggest `B 站 Index` (free, no key), `豆包`, Zhipu or DeepSeek (with consent for paid credit) there.
- **Do not enable paid cloud services** (such as DeepSeek, OpenAI, Claude, paid OpenRouter/Doubao/Qwen credit, or Pulsoid BRO) without clearly explaining the cost and getting the player's explicit agreement first.
- **Do not change `translation.baseUrl` (or `heartRate.address`) to an unknown or untrusted service.** Everything the player says is sent to the translation endpoint as text.
- **Do not promise that nobody can be banned.** The program does not change VRChat and uses OSC, an interface that VRChat itself offers; more is not known.
- **Do not read the player's chat history folder** (`history\` inside the app folder). It contains the player's private conversations.
- **Do not ask the player to paste API keys or tokens into chat**, and never log or echo keys in clear text.
- **Do not download large models or install software** without telling the player the size and getting their agreement first, and let the translator window handle its own model downloads.
