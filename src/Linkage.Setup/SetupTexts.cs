using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VrcTranslator.Setup;

/// <summary>
/// Localized texts for the setup window and messages in 简体中文, 繁體中文, English, 日本語 and 한국어.
/// Self-contained so the setup file needs no external JSON library or packages on .NET Framework 4.7.1.
/// </summary>
public static class SetupTexts
{
    public const string Chinese = "zh", Traditional = "zh-tw", English = "en", Japanese = "ja", Korean = "ko";

    public static readonly string[] Languages = [Chinese, Traditional, English, Japanese, Korean];

    private static volatile string _language = Closest(CultureInfo.CurrentUICulture.Name);

    public static string Language => _language;

    public static void Use(string language) =>
        _language = Languages.Contains(language) ? language : Closest(CultureInfo.CurrentUICulture.Name);

    public static void UseWindowsLanguage() => _language = Closest(CultureInfo.CurrentUICulture.Name);

    /// <param name="culture">Windows display language name, such as "zh-Hant-TW".</param>
    public static string Closest(string culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return English;
        var parts = culture.Split('-');
        switch (parts[0].ToLowerInvariant())
        {
            case "zh":
                return parts.Any(part =>
                    part.Equals("Hant", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("TW", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("HK", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("MO", StringComparison.OrdinalIgnoreCase))
                    ? Traditional : Chinese;
            case "ja": return Japanese;
            case "ko": return Korean;
            default: return English;
        }
    }

    public static string T(string chinese) => Lookup(chinese, _language);

    public static string T(string chinese, params object[] values)
    {
        var pattern = Lookup(chinese, _language);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, pattern, values);
        }
        catch (FormatException)
        {
            return string.Format(CultureInfo.CurrentCulture, chinese, values);
        }
    }

    /// <summary>Human-readable size in MB or GB for space messages and the uninstall option.</summary>
    public static string FormatSize(long bytes)
    {
        if (bytes < 1024L * 1024L) return T("小于 1 MB");
        var megabytes = bytes / (1024.0 * 1024.0);
        if (megabytes >= 1024.0) return $"{megabytes / 1024.0:0.0} GB";
        return $"{Math.Ceiling(megabytes):0} MB";
    }

    public static string Lookup(string chinese, string language)
    {
        if (language == Chinese) return chinese;
        if (!Table.TryGetValue(chinese, out var translations)) return chinese;
        return translations.TryGetValue(language, out var text) ? text
            : translations.TryGetValue(English, out var fallback) ? fallback
            : chinese;
    }

    /// <summary>Exposed for tests that check completeness and placeholders across all five languages.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> AllEntries => Table;

    private static IReadOnlyDictionary<string, string> Entry(string zhTw, string en, string ja, string ko) =>
        new Dictionary<string, string>
        {
            [Traditional] = zhTw,
            [English] = en,
            [Japanese] = ja,
            [Korean] = ko,
        };

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Table = new()
    {
        ["安装 Linkage VRC Translator"] = Entry(
            "安裝 Linkage VRC Translator",
            "Install Linkage VRC Translator",
            "Linkage VRC Translatorの\nインストール",
            "Linkage VRC Translator 설치"),
        ["更新 Linkage VRC Translator"] = Entry(
            "更新 Linkage VRC Translator",
            "Update Linkage VRC Translator",
            "Linkage VRC Translatorの\n更新",
            "Linkage VRC Translator 업데이트"),
        ["卸载 Linkage VRC Translator"] = Entry(
            "解除安裝 Linkage VRC Translator",
            "Uninstall Linkage VRC Translator",
            "Linkage VRC Translatorの\nアンインストール",
            "Linkage VRC Translator 제거"),
        ["装在你的账户里，不用管理员权限。"] = Entry(
            "裝在你的帳戶裡，不用管理員權限。",
            "Installs for your account only, no admin rights needed.",
            "あなたのアカウント専用で入ります。管理者権限はいりません。",
            "내 계정에만 설치돼요. 관리자 권한은 필요 없어요."),
        ["你的声音留在电脑里。变成的文字只发给你选的翻译；打开时还会问 GitHub 有没有新版本，在设置里能关掉。"] = Entry(
            "你的聲音留在電腦裡。變成的文字只傳給你選的翻譯；打開時還會問 GitHub 有沒有新版本，在設定裡能關掉。",
            "Your voice stays on your PC. The text goes only to the translation you choose. While open, it also asks GitHub for new versions; you can turn that off in the settings.",
            "声はPCの外に出ません。文字になったものだけが、選んだ翻訳に送られます。起動中は新しいバージョンがないかGitHubに確認します（設定でオフにできます）。",
            "목소리는 PC 밖으로 나가지 않아요. 글자로 바뀐 내용만 내가 고른 번역으로 보내요. 켜져 있는 동안 GitHub에 새 버전이 있는지 물어보는데, 설정에서 끌 수 있어요."),
        ["在桌面放一个图标"] = Entry(
            "在桌面放一個圖示",
            "Put a shortcut on the desktop",
            "デスクトップにアイコンを作る",
            "바탕 화면에 바로 가기 만들기"),
        ["开始安装"] = Entry(
            "開始安裝",
            "Install",
            "インストール",
            "설치 시작"),
        ["开始更新"] = Entry(
            "開始更新",
            "Update",
            "更新する",
            "업데이트"),
        ["正在安装…"] = Entry(
            "正在安裝…",
            "Installing…",
            "インストール中…",
            "설치하는 중…"),
        ["正在更新…"] = Entry(
            "正在更新…",
            "Updating…",
            "更新中…",
            "업데이트하는 중…"),
        ["正在卸载…"] = Entry(
            "正在解除安裝…",
            "Uninstalling…",
            "アンインストール中…",
            "제거하는 중…"),
        ["正在核对安装包…"] = Entry(
            "正在核對安裝包…",
            "Checking the setup file…",
            "ファイルを確認しています…",
            "설치 파일을 확인하는 중…"),
        ["正在解压文件…"] = Entry(
            "正在解壓縮檔案…",
            "Unpacking files…",
            "ファイルを取り出しています…",
            "파일을 푸는 중…"),
        ["正在收尾…"] = Entry(
            "正在收尾…",
            "Finishing up…",
            "仕上げています…",
            "마무리하는 중…"),
        ["正在关闭翻译器…"] = Entry(
            "正在關閉翻譯器…",
            "Closing the translator…",
            "翻訳アプリを閉じています…",
            "번역기를 닫는 중…"),
        ["装好了"] = Entry(
            "裝好了",
            "All set!",
            "インストールできました",
            "설치 끝!"),
        ["更新好了"] = Entry(
            "更新好了",
            "Updated!",
            "更新できました",
            "업데이트 끝!"),
        ["在开始菜单里也能找到它。"] = Entry(
            "在開始選單裡也能找到它。",
            "You can also find it in the Start menu.",
            "スタートメニューからも開けます。",
            "시작 메뉴에서도 찾을 수 있어요."),
        ["你的设置和 API key 都原样留着。"] = Entry(
            "你的設定和 API key 都原樣留著。",
            "Your settings and API keys are right where you left them.",
            "設定やAPI keyはそのまま残っています。",
            "설정과 API key는 그대로 남아 있어요."),
        ["打开"] = Entry(
            "開啟",
            "Open",
            "開く",
            "열기"),
        ["关闭"] = Entry(
            "關閉",
            "Close",
            "閉じる",
            "닫기"),
        ["取消"] = Entry(
            "取消",
            "Cancel",
            "キャンセル",
            "취소"),
        ["重试"] = Entry(
            "重試",
            "Try again",
            "もう一度試す",
            "다시 시도"),
        ["翻译器正在运行"] = Entry(
            "翻譯器正在執行",
            "The translator is running",
            "翻訳アプリが起動中です",
            "번역기가 실행 중이에요"),
        ["要先关掉它才能继续。现在帮你关掉吗？"] = Entry(
            "要先關掉它才能繼續。現在幫你關掉嗎？",
            "It needs to close before we go on. Close it now?",
            "続ける前に一度閉じる必要があります。今閉じてもいいですか？",
            "계속하려면 먼저 닫아야 해요. 지금 닫을까요?"),
        ["关掉并继续"] = Entry(
            "關掉並繼續",
            "Close and continue",
            "閉じて続ける",
            "닫고 계속"),
        ["翻译器还没关掉，请先手动关掉它，再试一次。"] = Entry(
            "翻譯器還沒關掉，請先手動關掉它，再試一次。",
            "The translator didn't close in time. Please close it yourself and try again.",
            "翻訳アプリを閉じられませんでした。手動で閉じてから、もう一度試してください。",
            "번역기가 닫히지 않았어요. 직접 닫은 뒤 다시 시도해 주세요."),
        ["只会删掉当初装进去的文件，你自己放的文件会留着。"] = Entry(
            "只會刪掉當初裝進去的檔案，你自己放的檔案會留著。",
            "Only the files from this setup are removed. Anything else stays.",
            "このインストーラーで入れたファイルだけを消します。ほかのファイルはそのまま残ります。",
            "이 설치로 들어간 파일만 지워져요. 직접 넣어 둔 파일은 그대로 남아요."),
        ["同时删掉设置、API key、聊天记录和已下载的模型（{0}）"] = Entry(
            "同時刪掉設定、API key、聊天記錄和已下載的模型（{0}）",
            "Also delete settings, API keys, history and downloaded models ({0})",
            "設定・API key・履歴・ダウンロード済みのモデルも消す（{0}）",
            "설정, API key, 대화 기록, 내려받은 모델도 함께 지우기 ({0})"),
        ["正在计算大小…"] = Entry(
            "正在計算大小…",
            "checking size…",
            "サイズを計算中…",
            "크기 계산 중…"),
        ["不勾选就会留着，以后重装还能接着用。"] = Entry(
            "不勾選就會留著，以後重裝還能接著用。",
            "Leave this off to keep them for next time.",
            "オフのままなら残るので、入れ直したときにそのまま使えます。",
            "끄면 그대로 남아서 다시 설치해도 이어서 쓸 수 있어요."),
        ["开始卸载"] = Entry(
            "開始解除安裝",
            "Uninstall",
            "アンインストール",
            "제거 시작"),
        ["已经卸载了"] = Entry(
            "已經解除安裝了",
            "Uninstalled",
            "アンインストールしました",
            "제거했어요"),
        ["设置和模型也一起删掉了。"] = Entry(
            "設定和模型也一起刪掉了。",
            "Settings and models were deleted too.",
            "設定やモデルもいっしょに消しました。",
            "설정과 모델도 함께 지웠어요."),
        ["设置和模型还留在 %LOCALAPPDATA%\\VrcTranslator。"] = Entry(
            "設定和模型還留在 %LOCALAPPDATA%\\VrcTranslator。",
            "Your settings and models are still in %LOCALAPPDATA%\\VrcTranslator.",
            "設定とモデルは %LOCALAPPDATA%\\VrcTranslator に残っています。",
            "설정과 모델은 %LOCALAPPDATA%\\VrcTranslator에 그대로 남아 있어요."),
        ["随时欢迎回来玩。"] = Entry(
            "隨時歡迎回來玩。",
            "You're always welcome back.",
            "またいつでも遊びにきてね。",
            "언제든 다시 놀러 오세요."),
        ["安装进度"] = Entry(
            "安裝進度",
            "Setup progress",
            "進行状況",
            "진행률"),
        ["安装包好像损坏了，请重新下载一份。"] = Entry(
            "安裝包好像損壞了，請重新下載一份。",
            "This setup file looks damaged. Please download it again.",
            "セットアップファイルが壊れているようです。もう一度ダウンロードしてください。",
            "설치 파일이 손상된 것 같아요. 다시 내려받아 주세요."),
        ["磁盘空间不够，一共需要大约 {0}。腾出一点空间再试一次。"] = Entry(
            "磁碟空間不夠，一共需要大約 {0}。清出一點空間再試一次。",
            "Not enough disk space — needs about {0}. Free up a little room and try again.",
            "空き容量が足りません（全部で {0} ほど必要です）。少し空けてからもう一度試してください。",
            "디스크 공간이 부족해요. 모두 약 {0} 정도 필요해요. 공간을 조금 비운 뒤 다시 시도해 주세요."),
        ["安装位置无效，请换一个文件夹。"] = Entry(
            "安裝位置無效，請換一個資料夾。",
            "That folder can't be used for installing. Please pick another one.",
            "このフォルダにはインストールできません。別の場所を選んでください。",
            "이 폴더에는 설치할 수 없어요. 다른 폴더를 선택해 주세요."),
        ["文件夹里还有东西正在被占用，旧版本没有动。关掉相关程序后再试一次。"] = Entry(
            "資料夾裡還有東西正在被佔用，舊版本沒有動。關掉相關程式後再試一次。",
            "Something in the folder is still in use, so your old version was left untouched. Close it and try again.",
            "フォルダ内のファイルが使用中のため、前のバージョンはそのままにしてあります。使っているアプリを閉じてからもう一度試してください。",
            "폴더 안의 파일이 사용 중이라 이전 버전은 건드리지 않았어요. 사용 중인 프로그램을 닫고 다시 시도해 주세요."),
        ["安装没有完成：{0}"] = Entry(
            "安裝沒有完成：{0}",
            "Setup didn't finish: {0}",
            "インストールを完了できませんでした：{0}",
            "설치를 끝내지 못했어요: {0}"),
        ["卸载没有完成：{0}"] = Entry(
            "解除安裝沒有完成：{0}",
            "Uninstall didn't finish: {0}",
            "アンインストールを完了できませんでした：{0}",
            "제거를 끝내지 못했어요: {0}"),
        ["这个文件夹里找不到安装记录，没法自动卸载。"] = Entry(
            "這個資料夾裡找不到安裝記錄，沒法自動解除安裝。",
            "No install record was found in this folder, so nothing was deleted.",
            "このフォルダにインストール記録が見つからないため、何も消さずに終わりました。",
            "이 폴더에 설치 기록이 없어서 자동으로 제거할 수 없어요."),
        ["安装已经取消，原来的版本没有动。"] = Entry(
            "安裝已經取消，原來的版本沒有動。",
            "Setup was cancelled. Nothing was changed.",
            "インストールを中止しました。元のバージョンはそのままです。",
            "설치를 취소했어요. 원래 버전은 그대로예요."),
        ["卸载已经取消，程序还在。"] = Entry(
            "解除安裝已經取消，程式還在。",
            "Uninstalling was cancelled. The program is still there.",
            "アンインストールを中止しました。プログラムはそのままです。",
            "제거를 취소했어요. 프로그램은 그대로 있어요."),
        ["没法打开翻译器：{0}"] = Entry(
            "沒法開啟翻譯器：{0}",
            "Couldn't open the translator: {0}",
            "翻訳アプリを開けませんでした：{0}",
            "번역기를 열지 못했어요: {0}"),
        ["小于 1 MB"] = Entry(
            "小於 1 MB",
            "under 1 MB",
            "1 MB 未満",
            "1 MB 미만"),
    };
}
