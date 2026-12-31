'use strict';
// English stands in the page itself; the other languages of the program are here. No trackers, nothing from other servers.

const guides = { en: 'README.md', 'zh-CN': 'README.zh-CN.md', 'zh-TW': 'README.zh-TW.md', ja: 'README.ja.md', ko: 'README.ko.md' };
const moods = ['natural', 'cute', 'flirty', 'happy', 'angry', 'sad'];
const colours = { natural: 'mint', cute: 'pink', flirty: 'lilac', happy: 'yellow', angry: 'orange', sad: 'blue' };
const said = {
  en: ['Let’s go to the next world.', 'Next world, pleeease~ ♡', 'Next world… just you and me?~', 'Next world, let’s goooo!', 'Next world. Right NOW!', 'Can we just… go somewhere else…'],
  ja: ['次のワールドに行こう。', '次のワールド、いこ〜♡', '次は…ふたりで行かない？', '次のワールド、いっくよー！', '次行くぞ、今すぐ！', 'もう…別のところに行こ…'],
};
const words = {
  en: { you: 'Let’s go to the next world.', moods: ['As is', 'Cute', 'Flirty', 'Happy', 'Angry', 'Sad'] },
  'zh-CN': {
    you: '我们去下一个世界吧。', moods: ['原本语气', '可爱', '撩人', '开心', '生气', '沮丧'], moodlabel: '语气',
    page: '免费的 VRChat 语音翻译器', skip: '直接去下载', title: '说你的语言，\n大家都看得懂。', lead: '免费的 VRChat 语音翻译器。你一边说，译文一边出现在你头顶。',
    download: '下载 Windows 版', unofficial: '非官方作品，由爱好者制作，和 VRChat 官方没有关系。', needs: 'Windows 10 或 11。免费、开源，不用注册。', try: '换一种语气，看看译文怎么变。',
    h_others: '听懂身边每个人', p_others: '别人说的话变成你的语言，直接叠在游戏画面上。每个人一种颜色，能确定是谁在说话时会显示名字。要 Windows 10 2004 或更新的版本。', a_others: '叠在游戏上的字幕，带名字和译文',
    h_signs: '看懂眼前的字', p_signs: '牌子、菜单、海报，按一下快捷键就能看懂。', a_signs: '小猫把日语菜单牌翻译出来',
    a_comic: '四格漫画：两只猫语言不通，白猫以为对方在教它跳舞，打开翻译器才知道踩到了尾巴，最后成了朋友',
    a_game: '两只小猫和 Forge Warband 的冒险小队一起打铁，大家各说各的语言',
    h_start: '几分钟就能用上', steps: ['下载安装包，双击打开。', '点<b>下载语音模型</b>（240 MB 起，只要下一次）。也可以点<b>先不下载，进去看看</b>，打字翻译不用它。', '在大卡片上点<b>就用这个</b>，这就是免费的翻译。', '在 VRChat 里按 <b>R</b>，点 <b>Options → OSC → Enabled</b>。', '点<b>开始翻译</b>，说话吧！'],
    held: '浏览器不让下载？在 Edge 里点“保留”，再点“显示更多”“仍然保留”。', virus: '杀毒软件报警？文件没有签名，有时会这样。只从我们的 GitHub 页面下载，不要关掉杀毒软件，把警报的名字告诉我们。',
    warn: 'Windows 提示“已保护你的电脑”？点“更多信息”，再点“仍要运行”。程序还没有买数字签名。Windows 11 开着“智能应用控制”时没有这个选项，暂时装不了。', a_window: '程序的主窗口',
    h_safe: '你说的话会去哪里', safe: ['<b>声音不离开你的电脑</b>，在本机变成文字。', '<b>文字发给你选的翻译。</b>免费的那个由 B 站提供，B 站没有说会不会保存；用你电脑上的模型，就什么都不发。', '<b>翻译眼前的字</b>会把画面里认出来的字都发给它，可能包括头顶的名字和别人的聊天气泡。画面留在你的电脑上。', '<b>它不改动 VRChat</b>，用的是 VRChat 自己提供的 OSC 接口。', '<b>打开时会问 GitHub 有没有新版本</b>，不发送你的任何内容，可以关掉。', '<b>我们没有服务器</b>，也不收集任何东西。这个网页也不跟踪你。'],
    h_support: '支持我们', p_support: '翻译器是免费的，代码也公开。如果它帮你交到了朋友，点颗星、说句话，都是在帮它。', star: '在 GitHub 点颗星', report: '反馈问题', p_game: '我们还做了一个 VRChat 世界：Forge Warband 炉火战团（18+），可以和朋友一起玩的挂机 RPG。', game: '看看这个世界', group: '加入群组',
    f_guide: '说明', f_code: '源代码', f_credits: '致谢', f_licence: 'Apache 2.0 许可', f_notours: '由爱好者制作，和 VRChat Inc.、B 站以及这里提到的其他公司没有关系。',
  },
  'zh-TW': {
    you: '我們去下一個世界吧。', moods: ['原本語氣', '可愛', '撩人', '開心', '生氣', '沮喪'], moodlabel: '語氣',
    page: '免費的 VRChat 語音翻譯器', skip: '直接去下載', title: '說你的語言，\n大家都看得懂。', lead: '免費的 VRChat 語音翻譯器。你一邊說，譯文一邊出現在你頭頂。',
    download: '下載 Windows 版', unofficial: '非官方作品，由愛好者製作，和 VRChat 官方沒有關係。', needs: 'Windows 10 或 11。免費、開源，不用註冊。', try: '換一種語氣，看看譯文怎麼變。',
    h_others: '聽懂身邊每個人', p_others: '別人說的話變成你的語言，直接疊在遊戲畫面上。每個人一種顏色，能確定是誰在說話時會顯示名字。需要 Windows 10 2004 或更新的版本。', a_others: '疊在遊戲上的字幕，帶名字和譯文',
    h_signs: '看懂眼前的字', p_signs: '牌子、菜單、海報，按一下快速鍵就能看懂。', a_signs: '小貓把日文菜單牌翻譯出來',
    a_comic: '四格漫畫：兩隻貓語言不通，白貓以為對方在教牠跳舞，打開翻譯器才知道踩到了尾巴，最後成了朋友',
    a_game: '兩隻小貓和 Forge Warband 的冒險小隊一起打鐵，大家各說各的語言',
    h_start: '幾分鐘就能用上', steps: ['下載安裝檔，點兩下打開。', '點<b>下載語音模型</b>（240 MB 起，只需要下載一次）。也可以點<b>先不下載，進去看看</b>，打字翻譯不用它。', '在大卡片上點<b>就用這個</b>，這就是免費的翻譯。', '在 VRChat 裡按 <b>R</b>，點 <b>Options → OSC → Enabled</b>。', '點<b>開始翻譯</b>，說話吧！'],
    held: '瀏覽器不讓你下載？在 Edge 裡點「保留」，再點「顯示更多」、「仍要保留」。', virus: '防毒軟體跳出警告？檔案沒有簽章，有時會這樣。只從我們的 GitHub 頁面下載，不要關掉防毒軟體，把警告的名稱告訴我們。',
    warn: 'Windows 跳出「已保護您的電腦」？點「其他資訊」，再點「仍要執行」。程式還沒有買數位簽章。Windows 11 開著「智慧型應用程式控制」時不會有這個選項，暫時裝不了。', a_window: '程式的主視窗',
    h_safe: '你說的話會去哪裡', safe: ['<b>聲音不會離開你的電腦</b>，在本機變成文字。', '<b>文字傳給你選的翻譯。</b>免費的那個由 B 站提供，B 站沒有說會不會保存；用你電腦上的模型，就什麼都不傳。', '<b>翻譯眼前的字</b>會把畫面裡認出來的字都傳給它，可能包括頭頂的名字和別人的聊天氣泡。畫面留在你的電腦上。', '<b>它不會改動 VRChat</b>，用的是 VRChat 自己提供的 OSC 介面。', '<b>打開時會問 GitHub 有沒有新版本</b>，不傳送你的任何內容，可以關掉。', '<b>我們沒有伺服器</b>，也不收集任何東西。這個網頁也不追蹤你。'],
    h_support: '支持我們', p_support: '翻譯器是免費的，程式碼也公開。如果它幫你交到了朋友，點顆星、說句話，都是在幫它。', star: '在 GitHub 點顆星', report: '回報問題', p_game: '我們還做了一個 VRChat 世界：Forge Warband 炉火战团（18+），可以和朋友一起玩的掛機 RPG。', game: '看看這個世界', group: '加入群組',
    f_guide: '說明', f_code: '原始碼', f_credits: '致謝', f_licence: 'Apache 2.0 授權', f_notours: '由愛好者製作，和 VRChat Inc.、B 站以及這裡提到的其他公司沒有關係。',
  },
  ja: {
    you: '次のワールドに行こう。', moods: ['そのまま', 'かわいい', '色っぽい', '元気', '怒り', 'しょんぼり'], moodlabel: '口調',
    page: 'VRChat用の無料音声翻訳アプリ', skip: 'ダウンロードへ', title: '自分の言葉で話すだけ。\n相手の言葉で届く。', lead: 'VRChat用の無料音声翻訳アプリ。話しているそばから、訳文がアバターの頭の上に出ます。',
    download: 'Windows版をダウンロード', unofficial: '非公式のファンメイドアプリです。VRChat公式とは関係ありません。', needs: 'Windows 10 / 11。無料・オープンソース。アカウント登録はいりません。', try: '口調を変えると、言葉がどう変わるか見てみよう。',
    h_others: 'まわりの人の話もわかる', p_others: 'ほかの人の話を、自分の言葉でゲーム画面の上に表示。人ごとに色が変わり、誰が話しているかはっきりすると名前が出ます。Windows 10 バージョン2004以降が必要です。', a_others: 'ゲーム画面の上に、名前と訳文の字幕が出ている',
    h_signs: '看板も読める', p_signs: '看板、メニュー、ポスター。キーを押せば、目の前の文字が読めます。', a_signs: 'ねこが英語のカフェの看板を翻訳している',
    a_comic: '4コマ漫画：言葉が通じない2匹の猫。ダンスを教わっていると思ったら、翻訳をオンにすると「しっぽ踏んでる！」。最後は友だちに',
    a_game: '2匹の猫がForge Warbandの仲間と鍛冶場に。みんな自分の言葉で話しています',
    h_start: '数分で使えます', steps: ['セットアップファイルをダウンロードして開く。', '<b>音声モデルをダウンロード</b>を押す（240 MB以上、最初の1回だけ）。<b>今はダウンロードせずに見てみる</b>でもOK。文字入力の翻訳はモデルなしで使えます。', '大きなカードの<b>これを使う</b>を押す。これが無料の翻訳です。', 'VRChatで <b>R</b> キーを押し、<b>Options → OSC → Enabled</b> を選ぶ。', '<b>翻訳スタート</b>を押して、話してみよう！'],
    held: 'ブラウザーがダウンロードを止めたら、Edgeでは「保存」を押し、「詳細表示」、「保持する」の順に押してください。', virus: 'ウイルス対策ソフトが警告したら：ファイルに署名がないため、起こることがあります。ダウンロードは私たちのGitHubページからだけにして、対策ソフトはオフにせず、警告の名前を教えてください。',
    warn: '「Windows によって PC が保護されました」と出たら、「詳細情報」を押して「実行」を選んでください。有料のデジタル署名がまだないためです。Windows 11でスマート アプリ コントロールがオンだとこの選択肢が出ず、今のところインストールできません。', a_window: 'アプリのメイン画面',
    h_safe: '話した内容はどこへ行くの？', safe: ['<b>声はPCの外に出ません。</b>このPCの中で文字になります。', '<b>文字は、選んだ翻訳に送られます。</b>無料の翻訳はBilibiliのもので、保存されるかどうかは公表されていません。PC内のモデルなら、何も送られません。', '<b>「文字を翻訳」</b>では、画面で読み取った文字がすべて送られます。頭上の名前や、ほかの人のチャットが含まれることもあります。画像はPCの外に出ません。', '<b>VRChatには手を加えません。</b>VRChatが用意しているOSCという仕組みを使います。', '<b>新しいバージョンがないかGitHubに確認します。</b>あなたの情報は送りません。オフにもできます。', '<b>私たちのサーバーはなく</b>、情報も集めていません。このページも、あなたを追跡しません。'],
    h_support: '応援する', p_support: 'この翻訳アプリは無料で、コードも公開しています。友だちづくりの役に立ったら、スターやひとことが力になります。', star: 'GitHubでスターをつける', report: '問題を報告', p_game: 'VRChatのワールドも作っています：Forge Warband 炉火战团（18+）。友だちと遊べる放置系RPGです。', game: 'ワールドを見る', group: 'グループに入る',
    f_guide: '使い方', f_code: 'ソースコード', f_credits: 'クレジット', f_licence: 'Apache License 2.0', f_notours: 'ファンが作ったアプリです。VRChat Inc.、Bilibili、そのほかここに出てくる会社とは関係ありません。',
  },
  ko: {
    you: '다음 월드로 가자.', moods: ['그대로', '귀엽게', '플러팅', '신남', '화남', '시무룩'], moodlabel: '말투',
    page: 'VRChat용 무료 음성 번역기', skip: '다운로드로 가기', title: '내 언어로 말하면,\n상대의 언어로 보여요.', lead: 'VRChat용 무료 음성 번역기. 말하는 동안 번역이 아바타 머리 위에 떠요.',
    download: 'Windows용 다운로드', unofficial: '팬이 만든 비공식 프로그램이에요. VRChat과는 관계가 없어요.', needs: 'Windows 10 / 11. 무료 오픈소스. 계정이 필요 없어요.', try: '말투를 바꾸면 말이 어떻게 달라지는지 보세요.',
    h_others: '주변 사람들 말도 알아들어요', p_others: '다른 사람이 하는 말을 내 언어로 게임 화면 위에 보여 줘요. 사람마다 색이 다르고, 누가 말하는지 확실해지면 이름이 떠요. Windows 10 버전 2004 이상이 필요해요.', a_others: '게임 위에 이름과 번역이 자막으로 떠 있는 모습',
    h_signs: '간판도 읽어 줘요', p_signs: '간판, 메뉴, 포스터. 키 하나만 누르면 눈앞의 글자를 읽을 수 있어요.', a_signs: '고양이가 일본어 카페 간판을 번역하는 모습',
    a_comic: '네 컷 만화: 말이 안 통하는 고양이 두 마리. 춤을 가르쳐 주는 줄 알았는데, 번역기를 켜 보니 꼬리를 밟고 있었어요. 그리고 친구가 됐어요',
    a_game: '고양이 두 마리가 Forge Warband 모험가들과 대장간에서 함께해요. 모두 자기 언어로 말해요',
    h_start: '몇 분이면 준비 끝', steps: ['설치 파일을 다운로드해서 여세요.', '<b>음성 모델 다운로드</b>를 누르세요(240 MB 이상, 처음 한 번만). <b>나중에 받고 먼저 둘러보기</b>를 눌러도 돼요. 글자로 입력하는 번역은 모델 없이도 돼요.', '큰 카드의 <b>이걸로 할게요</b>를 누르세요. 이게 무료 번역이에요.', 'VRChat에서 <b>R</b> 키를 누르고 <b>Options → OSC → Enabled</b>를 선택하세요.', '<b>번역 시작</b>을 누르고 말해 보세요!'],
    held: '브라우저가 다운로드를 막나요? Edge에서는 "유지"를 누른 뒤 "더 보기", "그래도 계속"을 누르세요.', virus: '백신이 경고하나요? 파일에 서명이 없어서 그럴 수 있어요. 우리 GitHub 페이지에서만 받고, 백신은 끄지 말고, 경고 이름을 알려 주세요.',
    warn: '"Windows의 PC 보호" 창이 뜨면 "추가 정보"를 누른 뒤 "실행"을 누르세요. 아직 유료 디지털 서명이 없어서 그래요. Windows 11에서 스마트 앱 컨트롤이 켜져 있으면 이 선택지가 없어서 지금은 설치할 수 없어요.', a_window: '프로그램의 메인 창',
    h_safe: '내가 한 말은 어디로 가나요?', safe: ['<b>목소리는 PC 밖으로 나가지 않아요.</b> 내 PC에서 바로 글자로 바뀌어요.', '<b>글자는 내가 고른 번역으로 가요.</b> 무료 번역은 Bilibili가 제공하며, 보관하는지는 밝혀지지 않았어요. PC에 있는 모델을 쓰면 아무것도 보내지 않아요.', '<b>"글자 번역"</b>은 화면에서 읽은 글자를 모두 보내요. 머리 위 이름이나 다른 사람의 채팅이 들어갈 수도 있어요. 이미지는 내 PC에만 있어요.', '<b>VRChat을 바꾸지 않아요.</b> VRChat이 직접 제공하는 OSC를 써요.', '<b>새 버전이 있는지 GitHub에 물어봐요.</b> 내 정보는 보내지 않고, 끌 수도 있어요.', '<b>우리 서버는 없고</b>, 아무 정보도 모으지 않아요. 이 페이지도 방문자를 추적하지 않아요.'],
    h_support: '응원하기', p_support: '이 번역기는 무료이고 코드도 공개되어 있어요. 친구를 사귀는 데 도움이 됐다면 별 하나, 말 한마디가 큰 힘이 돼요.', star: 'GitHub에서 별 주기', report: '문제 알리기', p_game: 'VRChat 월드도 만들었어요: Forge Warband 炉火战团 (18+), 친구와 함께 즐기는 방치형 RPG예요.', game: '월드 보기', group: '그룹 가입하기',
    f_guide: '사용 방법', f_code: '소스 코드', f_credits: '크레딧', f_licence: 'Apache 2.0 라이선스', f_notours: '팬들이 만들었어요. VRChat Inc., Bilibili 등 여기에 나온 회사들과는 관계가 없어요.',
  },
};

const at = id => document.getElementById(id), all = (what, act) => document.querySelectorAll(what).forEach(act);

// What stands in the page is the English version.
all('[data-t]', e => words.en[e.dataset.t] = e.textContent);
all('[data-alt]', e => words.en[e.dataset.alt] = e.alt);
words.en.moodlabel = 'Mood';
words.en.page = 'free voice translator for VRChat';
for (const list of ['steps', 'safe']) words.en[list] = [...at(list).children].map(e => e.innerHTML);

let language = 'en', mood = 'cute';

function choose(code) {
  if (words[code]) return code;
  const [first, ...rest] = String(code).toLowerCase().split('-');
  if (first === 'zh') return rest.some(part => ['tw', 'hk', 'mo', 'hant'].includes(part)) ? 'zh-TW' : 'zh-CN';
  return words[first] ? first : null;
}

function speak() {
  // Somebody who speaks English sees Japanese, everybody else sees English.
  const to = language === 'en' ? 'ja' : 'en';
  at('theirs').lang = to;
  at('theirs').textContent = said[to][moods.indexOf(mood)];
  at('yours').textContent = words[language].you;
}

function feel(next, hop) {
  mood = next;
  document.body.dataset.mood = mood;
  document.querySelector('meta[name=theme-color]').content = getComputedStyle(document.documentElement).getPropertyValue('--' + colours[mood]).trim();
  all('#moods button', b => b.setAttribute('aria-pressed', b.dataset.mood === mood));
  const cat = at('cat');
  cat.src = `img/cat/${mood}-talk.webp`;
  if (hop) { cat.classList.remove('hop'); void cat.offsetWidth; cat.classList.add('hop'); }
  speak();
}

function translate(next) {
  language = next;
  const t = words[language];
  document.documentElement.lang = language;
  at('language').value = language;
  all('[data-t]', e => e.textContent = t[e.dataset.t]);
  all('[data-alt]', e => e.alt = t[e.dataset.alt]);
  all('[data-label]', e => e.setAttribute('aria-label', t[e.dataset.label]));
  all('[data-picture]', e => e.src = `img/${e.dataset.picture}.${language}.webp`);
  for (const list of ['steps', 'safe']) at(list).innerHTML = t[list].map(line => `<li>${line}</li>`).join('');
  all('#moods button', (b, i) => b.textContent = t.moods[i]);
  at('guide').href = 'https://github.com/VestaStudio-dev/Linkage-VRC-Translator/blob/main/' + guides[language];
  document.title = 'Linkage VRC Translator: ' + t.page;
  document.querySelector('meta[name=description]').content = t.lead;
  speak();
}

for (const name of moods) {
  const button = document.createElement('button');
  button.type = 'button';
  button.dataset.mood = name;
  button.style.background = `var(--${colours[name]})`;
  button.addEventListener('click', () => feel(name, true));
  at('moods').append(button);
}
at('language').addEventListener('change', e => {
  translate(e.target.value);
  history.replaceState(null, '', '?lang=' + language + location.hash);
});

const asked = new URLSearchParams(location.search).get('lang');
const wished = [asked, ...(navigator.languages || [navigator.language])];
translate(wished.map(code => code && choose(code)).find(Boolean) || 'en');
feel('cute', false);
// Search engines then list this language by itself.
if (words[asked]) document.querySelector('link[rel=canonical]').href += '?lang=' + asked;
