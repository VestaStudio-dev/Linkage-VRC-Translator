# Credits

Linkage VRC Translator is built on the work below. Thank you to everyone who made it!
谢谢下面每一位作者！ ・ 謝謝下面每一位作者！ ・ 作ってくれたみなさん、ありがとう！ ・ 만들어 주신 모든 분께 감사드려요!

The program's own code is under the [Apache License 2.0](LICENSE). Everything here keeps its own license. The full texts, and the smaller parts these projects contain in turn, are in [第三方许可.txt](packaging/第三方许可.txt), which also comes with the program.

## The idea

- [Kikitan Translator](https://github.com/YusufOzmen01/kikitan-translator) by YusufOzmen01 showed how nice it is to be understood in VRChat. No code of it is used here.

## In the program

| Project | By | What it does here | License |
| --- | --- | --- | --- |
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) | the k2-fsa project | runs speech recognition, voices and the telling apart of voices | Apache-2.0 |
| [ONNX Runtime](https://github.com/microsoft/onnxruntime) | Microsoft | runs the models | MIT |
| [Silero VAD](https://github.com/snakers4/silero-vad) | Silero Team | notices when somebody starts and stops talking | MIT |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) | the ggml authors | runs "Standard" and "Light" | MIT |
| [bergamot-translator](https://github.com/browsermt/bergamot-translator) | the Bergamot project, Mozilla | runs "Ultra light" | MPL-2.0 |
| [BergamotTranslatorSharp](https://github.com/Freeesia/BergamotTranslatorSharp) | Freeesia | connects it to C# | MPL-2.0 |
| [Marian](https://github.com/browsermt/marian-dev) | Marcin Junczys-Dowmunt and others | inside bergamot-translator | MIT |
| [oneMKL](https://www.intel.com/content/www/us/en/developer/tools/oneapi/onemkl.html) | Intel | inside bergamot-translator | Intel Simplified Software License |
| [NAudio](https://github.com/naudio/NAudio) | Mark Heath and contributors | microphone and sound | MIT |
| [.NET](https://github.com/dotnet/runtime) and [WPF](https://github.com/dotnet/wpf) | .NET Foundation and contributors | the program and its window | MIT |
| [LLVM OpenMP](https://llvm.org) | the LLVM project | used by llama.cpp | Apache-2.0 with LLVM exceptions |
| Visual C++ Runtime | Microsoft | used by llama.cpp | Microsoft's redistributable terms |

The source code of the two MPL-2.0 projects, exactly as used: [BergamotTranslatorSharp 0.7.0](https://github.com/Freeesia/BergamotTranslatorSharp/tree/v0.7.0) and [bergamot-translator 9271618](https://github.com/browsermt/bergamot-translator/tree/9271618ebbdc5d21ac4dc4df9e72beb7ce644774).

## Models, downloaded only when a player wants them

| Model | By | What it does here | License |
| --- | --- | --- | --- |
| [SenseVoiceSmall](https://www.modelscope.cn/models/iic/SenseVoiceSmall) | FunASR, Alibaba Group | understands Chinese, Cantonese, English, Japanese and Korean | [FunASR Model License](https://github.com/modelscope/FunASR/blob/main/MODEL_LICENSE) |
| [Qwen3-ASR-0.6B](https://huggingface.co/Qwen/Qwen3-ASR-0.6B) | Qwen team, Alibaba Cloud | understands the other languages | Apache-2.0 |
| [3D-Speaker](https://github.com/modelscope/3D-Speaker) | 3D-Speaker team, Alibaba Group | tells voices apart | Apache-2.0 |
| [Supertonic 3](https://huggingface.co/Supertone/supertonic-3) | Supertone Inc. | natural voices | [OpenRAIL](https://huggingface.co/Supertone/supertonic-3/blob/main/LICENSE), with rules on use |
| [Index-Translate-2B](https://huggingface.co/IndexTeam/Index-Translate-2B-GGUF) | Bilibili Index team | "Standard" | Apache-2.0 |
| [LMT-60-0.6B](https://huggingface.co/NiuTrans/LMT-60-0.6B), [as GGUF](https://huggingface.co/mradermacher/LMT-60-0.6B-GGUF) | NiuTrans, mradermacher | "Light" | Apache-2.0 |
| [Firefox translation models](https://github.com/mozilla/firefox-translations-models), [copy](https://huggingface.co/seungduk/bergamot-translation-models) | Mozilla, Seungduk Kim | "Ultra light" | MPL-2.0 |
| [PP-OCRv6 and PP-OCRv5](https://github.com/PaddlePaddle/PaddleOCR) | PaddlePaddle | reads signs | Apache-2.0 |

**Supertonic's voices come with rules.** Do not use them to pretend to be somebody else, to harass people or to spread false information, and tell whoever hears them that it is a computer voice. The whole list is Attachment A of [its license](https://huggingface.co/Supertone/supertonic-3/blob/main/LICENSE).

## Services

- **Free online** is [Bilibili Index](https://index-translate.bilibili.com/), which the Bilibili Index team offers to everyone. Please do not flood it.
- The other online services are used with a player's own key and under the terms of each service.

## Pictures

The cat was drawn with an image model of OpenAI. The comic and the picture with our game were made with AI too.

## Names

VRChat, Bilibili, Windows, SteamVR and all other names belong to their owners. This program is made by fans and is not connected with any of them.

Is somebody missing, or is something wrong? Please [tell us](https://github.com/VestaStudio-dev/Linkage-VRC-Translator/issues/new/choose).
