using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.Mono;
using UnityEngine;

namespace LOMChat;

[BepInPlugin("lom.chat", "LOMChat", PluginVersion)]
public sealed class ChatPlugin : BaseUnityPlugin, LOMExtract.IExtractHost
{
	private sealed class Preset
	{
		internal string Name;

		internal string Url;

		internal string Model;

		internal string Note;

		internal Preset(string n, string u, string m, string note)
		{
			Name = n;
			Url = u;
			Model = m;
			Note = note;
		}
	}

	internal const string PluginGuid = "lom.chat";

	internal const string PluginName = "LOMChat";

	internal const string PluginVersion = "0.60.128";
#if RELEASE
	internal const bool IsRelease = true; // 배포판 — 개발 전용 UI(로그·프롬프트 보기·감사판·디버그 덤프)만 숨긴다.
#else
	internal const bool IsRelease = false;
#endif

	// 자료 추출 내장(0.53.6) — LOMExtract 플러그인 없이 자체 추출한다. 팩이 없으면 자동으로, 또는 [자료 추출] 버튼으로
	// config\LOMChat\pack에 만든다. 커피모드는 물론 어떤 외부 모드의 경로·파일에도 의존하지 않는 것이 기본 원칙.
	private ConfigEntry<bool> _autoExtract;

	private ConfigEntry<bool> _extractAllLangs;

	private bool _extractBusy;

	private bool _packMissing;

	private bool _extractAutoTried;

	private float _extractNextCheck = 2f;

	private ConfigEntry<string> _baseUrl;

	private ConfigEntry<string> _apiKey;

	// 제공업체별 API 키 저장소(정규화 URL<TAB>키 줄 단위) — 한 키가 모든 AI에 넘어가던 문제 분리.
	private ConfigEntry<string> _apiKeys;

	// 키를 불러온 마지막 정규화 URL(주소 칸 포커스 해제 시 키 전환 판정용).
	private string _baseUrlKeyLoaded = string.Empty;

	private ConfigEntry<string> _model;

	private ConfigEntry<float> _temperature;

	private ConfigEntry<int> _maxTokens;

	private ConfigEntry<int> _timeout;

	private ConfigEntry<string> _extraJson;

	private ConfigEntry<string> _hotkey;

	private ConfigEntry<float> _fontScale;

	private ConfigEntry<string> _packDir;

	private ConfigEntry<int> _historyLines;

	private ConfigEntry<int> _introParas;

	private ConfigEntry<int> _introChars;

	private ConfigEntry<int> _worldRows;

	private ConfigEntry<bool> _thinkingOff;

	private ConfigEntry<int> _quality;

	private ConfigEntry<string> _playerName;

	private ConfigEntry<bool> _secretary;

	private ConfigEntry<bool> _internalSearch;

	private ConfigEntry<bool> _tools;

	private ConfigEntry<bool> _webSearch;
	private ConfigEntry<bool> _autoWeb;

	private List<string[]> _lastLines;

	private List<string[]> _lastWorld;

	private PromptOptions _lastOpt;

	private ConfigEntry<bool> _stageDirections;

	private ConfigEntry<int> _paragraphs;

	private ConfigEntry<string> _userName;

	private ConfigEntry<bool> _useWorld;

	private ConfigEntry<int> _dataScope;

	private ConfigEntry<int> _explain;

	private ConfigEntry<bool> _spoiler;

	private ConfigEntry<int> _spoilerMode;

	private ConfigEntry<int> _answerMode;

	private ConfigEntry<bool> _hints;

	private ConfigEntry<int> _experienceItems;

	// 장기 기억(0.59.0) — «독립모드의 기억력». MemoryStore(로컬 폴더) + «초반 세팅» 화면 상태.
	private ConfigEntry<bool> _memoryEnabled;
	private ConfigEntry<bool> _memoryWiki;
	private ConfigEntry<int> _memoryChars;
	private bool _showMemory;
	private bool _memConfirm;

	private bool _memForgetConfirm;
	private volatile bool _memRunning;
	private volatile bool _memCancel;
	private int _memStep;
	private int _memItem;
	private int _memTotal;
	private string _memStatus = string.Empty;
	private bool _memFirstAsk;

	// 0.59.1 — 자동 진행·서브에이전트 단체·소설 형식·배경 설명.
	private ConfigEntry<string> _autoRunHotkey;
	private ConfigEntry<int> _autoRunDelay;
	private ConfigEntry<int> _autoRunMax;
	private ConfigEntry<bool> _subAgents;
	private ConfigEntry<bool> _novelFormat;
	private ConfigEntry<string> _storyBg;
	private bool _autoRun;
	private double _autoNextAt;
	private int _autoRounds;
	private bool _subNotice;

	private ConfigEntry<int> _heardItems;

	private ConfigEntry<bool> _moodTags;

	private ConfigEntry<bool> _muteGameInput;

	private ConfigEntry<bool> _recallHistory;

	private ConfigEntry<bool> _moodFirst;

	// 언어 전환(0.53.0 — 맨 윗줄 버튼): 0=한국어 1=중국 간체 2=대만 정체 3=일본어 모드(JPMOD).
	private ConfigEntry<int> _language;

	private PackLoader _pack;

	private StoryLog _storyLog;

	// 「누가·어떤 스크립트의·표정 매핑」 캐시(인물 집합 키 → { 대사 키 : 표정 코드 }). 팩 다시 읽기 때 비운다.
	private readonly Dictionary<string, Dictionary<string, string>> _moodMapCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

	private SessionStore _sessions;

	private PersonaCard _current;

	private List<ChatMsg> _history = new List<ChatMsg>();

	private string _systemPrompt = string.Empty;

	private int _promptTokens;

	private string _input = string.Empty;

	private string _filter = string.Empty;

	private string _status = string.Empty;

	private bool _busy;

	private bool _showPrompt;

	private bool _showLog;

	// [가이드라인] 패널 — 공식 2차 창작 가이드라인·감사 결론(Guidelines.cs)을 설정 탭 안에서 열람하게 한다.
	private bool _showGuidelines;

	// 0=공개판(배포물용 안내문) 1=개발 감사판(후속 개발자용 대조 기록).
	private int _guidelineView;

	private Vector2 _guidelinesScroll;

	// AI 설정 탭 왼쪽 열(제공업체 버튼 + 안내 설명) 전체 스크롤 — 3배 확대에서 설명이 창 밖으로 잘리던 문제.
	private Vector2 _providerGuideScroll;

	// AI 설정 탭 오른쪽 열 전체 스크롤 — 버튼·필드가 창 아래로 잘리던 문제.
	private Vector2 _settingsScroll;

	private bool _showNotes;

	// [지난 대화] 목록 패널 — 모든 지난 대화 파일(최신순)을 캐시했다가 그릴 때 쓴다(그릴 때마다 파일 훑지 않게).
	private bool _showPast;

	private List<SessionStore.ConversationInfo> _pastList;

	private Vector2 _pastScroll;

	private string _pastFor = string.Empty;

	private string _notePersona = string.Empty;

	private string _noteStory = string.Empty;

	private string _noteFor = string.Empty;

	private Vector2 _noteScroll;

	private bool _showWindow = false; // 시작 시 꺼져 있게 — F8을 눌러야 열린다(켜진 채 시작하면 F8이 닫는 것으로 보인다).

	private ConfigEntry<bool> _installed;

	private int _installStep; // 0=팩 추출 · 1=팩 로드 · 2=기억 설정 · 3=AI API · 4=완료

	private float _installStart;

	private bool _installTimed;

	private bool _installLogged;

	private float _installStepAt;

	private Vector2 _installScroll;

	private int _tab;

	private Vector2 _peopleScroll;

	private Vector2 _chatScroll;

	private int _aiInputId;

	private int _groupFilter;

	private List<Group> _groups = new List<Group>();

	private readonly Portraits _portraits = new Portraits();

	private string _moodFolder;

	private int _moodIdx;
	// 0.58.18 — «다른 인물로 갔다 오면 표정이 풀린다»(사용자): 초상 폴더별로 마지막 표정 인덱스를 기억해 돌아올 때 복원한다.
	private Dictionary<string, int> _moodByFolder = new Dictionary<string, int>(StringComparer.Ordinal);
	private Dictionary<string, List<KeyValuePair<string, string>>> _cycleCache = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
	private int _cycleCacheTruthVersion = -1;

	private float _portraitDiagAt = 7f;

	private float _portraitTruthAt = -15f;

	private float _dreamAt = -300f;

	private volatile bool _copyBusy;

	private string _copyMsg;

	private Vector2 _promptScroll;

	private Vector2 _logScroll;

	private Rect _window = new Rect(40f, 40f, 900f, 620f);

	private GUIStyle _wrap;

	private string _editBaseUrl = string.Empty;

	private string _editModel = string.Empty;

	private string _editKey = string.Empty;

	private string _editExtra = string.Empty;

	private string _editMaxTokens = string.Empty;

	private string _editTimeout = string.Empty;

	private string _editTemp = string.Empty;

	private string _editHistory = string.Empty;

	private string _editIntroParas = string.Empty;

	// [호감도 단계의 실제 대사](0.54.8) — BuildRelationLines가 만든 첫 관계 줄(머리말). favor 블록 헤더가 재사용한다.
	private string _relationHeadline = string.Empty;

	private readonly List<string> _models = new List<string>();

	private bool _modelBusy;

	private Vector2 _modelScroll;

	// 0.60.88 — 모델 목록은 연결이 확인된 것만 표시하고, «모델 연결 체크»로 그때그때 재확인한다.
	private bool _checkBusy;

	private readonly List<object[]> _checkResults = new List<object[]>(); // [모델, 연결 가능(bool), 비고]

	private string _checkUrl = string.Empty; // 체크 결과가 속한 API 주소

	private int _checkTargetCount; // 이번 체크에서 실제로 부르는 모델 수(확인 목록 기준)

	private string _checkSummary = string.Empty;

	private bool _checkConfirm; // «모델 연결 체크» 실행 전 확인 대화창 표시

	// 무료 제미나이 끊김 자동 복구(백그라운드): 1차 lite 재확인 → 2차 확인 모델 → 3차 전체 체크.
	private bool _geminiRecovering;

	private string _geminiRecoverPick; // 복구로 고른 새 모델(메인 스레드에서 적용)

	private string _geminiRecoverMsg; // 복구 결과 상태 문구(메인 스레드에서 적용)

	// GitHub Releases 자동 업데이트(승인 후에만 설치).
	private bool _updateBusy;
	private bool _updateChecked;
	private bool _updateConfirm;
	private UpdateChecker.Info _updateLatest;
	private string _updateStatus = string.Empty;

	private string _presetKind = string.Empty; // 마지막으로 고른 프리셋 종류: gemini / exaone / kaggle / local / paid / other
	private string _presetKeyUrl = string.Empty; // 유료 AI 키 발급 페이지 (paid 프리셋 선택 시)

	private readonly List<string> _log = new List<string>();

	private readonly List<object[]> _results = new List<object[]>();

	private readonly object _lock = new object();

	// 0.59.15 — «교정» 메뉴: 사람이 쓴 소설을 붙여넣으면 인물 대사·나레이션을 「활협전」(무협) 풍으로 다시 씀.
	private bool _showProof;

	private string _proofInput = string.Empty;

	private string _proofResult;

	private bool _proofBusy;

	private string _proofPhase = string.Empty; // 0.60.12 — 교정 파이프라인 단계 표시(백그라운드 스레드→UI 문자 참조 대입)

	private Vector2 _proofScroll;

	private readonly List<object[]> _proofResults = new List<object[]>();

	// 0.60.0 — «창작 지원» 패널: ①게임 내부 검색(대사·전기) ②말투 교정(0.59.15교정을 내부 탭으로) ③소설 작성(인물 선택+상황→다중 인물 소설).
	private bool _showStudio;

	private int _studioTab; // 0=검색 · 1=교정 · 2=작성

	private string _studioQuery = string.Empty;

	private string _studioWho = string.Empty; // 특정 인물만 뽑기(화자 id·이름·변형 id)

	private bool _studioPick;

	private Vector2 _studioPickScroll;

	private int _studioScope = 2; // 0=대사 1=전기 2=둘 다

	private List<GameSearch.Hit> _studioHits;

	private Vector2 _studioHitsScroll;

	private bool _studioLangS; // 0.60.3 — 병렬 언어(간체·정체): 켜면 그 언어로도 검색되고 대역이 함께 보인다

	private bool _studioLangT;

	private bool _studioLangJ; // 0.60.4 — 일본어(형제 설치 트리 덤프 자동 인식)

	private bool _studioJpSec; // 0.60.5 — «일본어 모드»(LOM-JPMOD) 수령·설정 안내 섹션

	private string _jpModVer; // 0.60.5 — 감지된 설치 버전("?": 버전 파일 없음 · null: 미설치)

	private readonly List<string> _studioCast = new List<string>(); // 작성 탭 등장인물 id(최대 6)

	private string _studioCastFilter = string.Empty;

	private Vector2 _studioCastScroll;

	private string _studioScenario = string.Empty;

	private string _studioResult;

	private bool _studioBusy;

	private Vector2 _studioResultScroll;

	private readonly List<object[]> _studioResults = new List<object[]>();

	// 0.60.1 — «번역» 탭: 일반 번역이 아니라 «게임 내부 말투·어휘»를 쓰게 한다.
	// 참고 자료는 실제 게임 데이터 — 중국어 결과는 lean 의 한↔중 실대역 쌍,其余은 본편 한국어 말투 줄.
	private string _studioTrnText = string.Empty;

	private int _studioTrnLang; // 0=한국어 1=简体中文 2=繁體中文 3=日本語 4=English

	private string _studioTrnResult;

	private bool _studioTrnBusy;

	private Vector2 _studioTrnScroll;

	private readonly List<object[]> _studioTrnResults = new List<object[]>();

	// 0.60.2 — «추출»: 결과물을 지정 폴더(결과별 파일)나 지정 문서(.txt/.md — 이어서 기록)에 저장. 비우면 config/LOMChat/studio.
	private ConfigEntry<string> _studioOutDir;

	private ConfigEntry<bool> _studioAutoSave;

	private string _studioOutEdit = string.Empty;

	private static readonly Preset[] Presets = new Preset[]
	{
		// 순서: 제미나이 → 엑사원 → Kaggle → Colab → 로컬 AI → 유료. 딥시크 우회는 개발판만(전용 계정 · 정지 우려).
		// 0.60.84 — 제미니는 «무료»가 아님(무료 키도 있고 유료 등급도 있음) + 이 채팅에서는 출력이 약하므로 API 란으로.
		//          엑사원 모델명은 옛 EXAONE-2.5 → 현행 k-exaone (docs.exaone.ai/ko/docs/k-exaone, 401 실측 확인).
		new Preset("Gemini(API)", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.5-flash-lite", "키: https://aistudio.google.com/app/api-keys · 무료 키도 있고 유료 등급도 있음 · 이 채팅(긴 프롬프트·말투)에서는 무료 등급 출력이 약할 수 있음"),
		new Preset("EXAONE · K-EXAONE(한국인 한정 무료)", "https://api.exaone.ai/v1", "k-exaone", "한국인 한정 무료 · 키: https://docs.exaone.ai/ko/docs/overview · 추론이 항상 켜져 있어 느릴 수 있음 — 추가 JSON에 \"reasoning_effort\": \"low\" 권장 · MaxTokens는 추론 포함이라 2000 이상"),
		new Preset("Kaggle 무료 GPU(Qwen4)", "https://<tunnel>.trycloudflare.com/v1", "qwen4-35b-a3b-gsq-rco-iq2_s", "무료 GPU 임대 — 구글 신청 후 연결 대기(큐 30~60분+) · 주간 30시간 한도 · 세션 최대 12시간 · URL·키가 재시작마다 바뀜 · 키는 커널 로그에서 확인 후 [연결 테스트]. 지침: https://github.com/5thsun1-ux/free-gpu-api"),
		new Preset("Colab 무료 GPU(Inkling-2-Mini)", "https://<tunnel>.trycloudflare.com/v1", "inkling-2-mini-sq-10", "무료 T4 — 구글 계정 OAuth 승인 필요 · 용량 미보장 · 세션 종료 시 URL·키 변경 · 약 20 tok/s. 지침: https://github.com/5thsun1-ux/free-gpu-api/blob/main/docs/SETUP_256K.ko.md"),
#if !RELEASE
		new Preset("DeepSeek API 우회(무료 웹채팅)", "http://127.0.0.1:18081/v1", "deepseek-chat", "딥시크가 계속 로그온 상태여야 함 · ds-free-api 로컬 서버(server.py) 먼저 실행 + capture_cdp.py 세션 캡처. 전용 계정 필요(차단 우려)"),
		new Preset("DeepSeek API 우회 · 전문가(무료 웹채팅)", "http://127.0.0.1:18081/v1", "deepseek-expert", "딥시크가 계속 로그온 상태여야 함 · ds-free-api 로컬 서버(server.py) 먼저 실행 + capture_cdp.py 세션 캡처. 전용 계정 필요(차단 우려)"),
#endif
		new Preset("로컬 AI", "http://localhost:8888/v1", string.Empty, "에이전트에게 지시서를 넣어 세팅: https://github.com/5thsun1-ux/free-gpu-api/blob/main/local-ai/ · 키는 비워도 됨"),
		new Preset("OpenAI(유료)", "https://api.openai.com/v1", "gpt-5-mini", "이미 쓰고 있는 유료 AI가 있으면 여기를 설정"),
		new Preset("DeepSeek(유료)", "https://api.deepseek.com/v1", "deepseek-chat", "키 필요"),
		new Preset("Kimi(Moonshot, 유료)", "https://api.moonshot.ai/v1", "kimi-k2", "키 필요"),
		new Preset("GLM(Zhipu, 유료)", "https://open.bigmodel.cn/api/paas/v4", "glm-4.6", "키 필요"),
		new Preset("SiliconFlow(유료)", "https://api.siliconflow.cn/v1", "Qwen/Qwen3-32B", "키 필요"),
		new Preset("OpenRouter(유료)", "https://openrouter.ai/api/v1", "openai/gpt-5-mini", "키 필요"),
	};

	private int DataScope => Math.Max(0, Math.Min(2, _dataScope.Value));

	private int Quality => Math.Max(0, Math.Min(3, _quality.Value));

	// [말투 참고용 공식 대사]의 «추가 칸» 수(사용자 지정 값 0.54.8): 낮음 6 · 기본 12 · 높음 18 · 무제한 24.
	// 표정마다 1개씩은 이 값과 별도로 항상 배정되고, 이 값만 보유 대사 수 비례로 얹힌다(총개수 = 표정종류수 + 이 값).
	// 호감도 단계 실제 대사 블록(최대 12)은 별도 합산 — 예시 예산을 그쪽으로 옮겨 쓴다.
	// 예전에는 수동 입력 창 값이 그대로 쓰여 품질과 무관했다. 이제 cfg의 DialogueExamples는 참고용(미사용)이다.
	internal static int ExamplesForQuality(int quality)
	{
		switch (Math.Max(0, Math.Min(3, quality)))
		{
			case 1:
				return 6; // 품질별 블록 개수 축소 — 기본은 최소 프롬프트를 낮추기 위해 8→6.
			case 2:
				return 10;
			case 3:
				return 12;
			default:
				return 4;
		}
	}

	private int ExplainMode => Math.Max(0, Math.Min(1, _explain.Value));

	// BepInEx가 게임과 함께 띄우는 검은 콘솔 창(Logging.Console)을 숨긴다.
	// BepInEx.cfg에도 꺼 두어 다음 실행부터는 창 자체가 생기지 않게 한다.
	private static void HideBepInExConsole()
	{
		try
		{
			if (BepInEx.ConsoleManager.ConfigConsoleEnabled != null && BepInEx.ConsoleManager.ConfigConsoleEnabled.Value)
			{
				BepInEx.ConsoleManager.ConfigConsoleEnabled.Value = false;
			}
			if (BepInEx.ConsoleManager.ConsoleActive)
			{
				BepInEx.ConsoleManager.DetachConsole();
			}
		}
		catch
		{
		}
	}

	private void Awake()
	{
		HideBepInExConsole();
		string text = Path.Combine(Paths.ConfigPath, "LOMChat");
		try
		{
			Directory.CreateDirectory(text);
		}
		catch
		{
		}
		_baseUrl = ((BaseUnityPlugin)this).Config.Bind<string>("Api", "BaseUrl", "http://localhost:8888/v1", "OpenAI 호환 엔드포인트. 게임 안 [AI 설정] 화면에서도 바꿀 수 있습니다.");
		_apiKey = ((BaseUnityPlugin)this).Config.Bind<string>("Api", "ApiKey", string.Empty, "API 키. 로컬 서버면 비워두어도 됩니다.");
		_apiKeys = ((BaseUnityPlugin)this).Config.Bind<string>("Api", "ApiKeys", string.Empty, "제공업체별 API 키(정규화 URL<TAB>키, 줄 단위). ApiKey는 현재 저장 URL용 호환 키.");
		_model = ((BaseUnityPlugin)this).Config.Bind<string>("Api", "Model", string.Empty, "모델 이름. 서버가 서빙하는 이름과 정확히 같아야 합니다.");
		_temperature = ((BaseUnityPlugin)this).Config.Bind<float>("Api", "Temperature", 0.8f, "창의성(0~2).");
		_maxTokens = ((BaseUnityPlugin)this).Config.Bind<int>("Api", "MaxTokens", 400, "답변 최대 토큰. 추론을 끄면 300~600 이면 충분합니다.");
		_timeout = ((BaseUnityPlugin)this).Config.Bind<int>("Api", "TimeoutSeconds", 120, "요청 제한 시간(초).");
		_extraJson = ((BaseUnityPlugin)this).Config.Bind<string>("Api", "ExtraJson", string.Empty, "요청 본문에 끼워 넣을 JSON 조각. 예: \"chat_template_kwargs\": {\"enable_thinking\": false}");
		_hotkey = ((BaseUnityPlugin)this).Config.Bind<string>("General", "Hotkey", "F8", "창 열고 닫기 (Unity KeyCode 이름).");
		_fontScale = base.Config.Bind<float>("General", "FontScale", 3f, "글자·버튼 확대 배율(1=원본, 기본 3배, 최대 3배). 재시작 적용.");
		Theme.Scale = Mathf.Clamp(_fontScale.Value, 1f, 3f); // 4배 이상 저장돼 있으면 메뉴가 창 밖으로 나가므로 3배로 제한
		_installed = ((BaseUnityPlugin)this).Config.Bind<bool>("Install", "Installed", false, "첫 실행 설치 GUI 완료 여부. 완료하면 이후에는 바로 대화 창을 연다.");
		_packDir = ((BaseUnityPlugin)this).Config.Bind<string>("General", "PackDir", string.Empty, "비우면 config/LOMChat/pack(독립 사본) → config/LOMExtract/pack 순으로 찾습니다.");
		_autoExtract = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "AutoExtract", true, "팩이 하나도 없으면 게임 부팅 후 내장 추출기로 config\\LOMChat\\pack을 자동 생성합니다(외부 도구 불필요).");
		_extractAllLangs = ((BaseUnityPlugin)this).Config.Bind<bool>("Extract", "AllLanguages", true, "추출 시 게임의 언어별 문구 테이블(간체·정체 등)도 함께 덤프합니다. 언어 전환을 쓰려면 켜 두세요. 추출 중 게임 언어가 잠시 전환될 수 있습니다.");
		// 예전 수동 설정 자리 — 이제 품질 버튼이 개수를 정하지만, cfg에 설명만 남긴다(값은 읽지 않는다).
		((BaseUnityPlugin)this).Config.Bind<int>("General", "DialogueExamples", 30, "(예전 설정·미사용) 말투 예시 = 표정당 1개 + 품질별 추가칸(비례 배분: 낮음 6 · 기본 12 · 높음 18 · 무제한 24) + 감정·호감 블록 부족분 보전 + 호감도 단계 실제 대사 최대 12개.");
		_historyLines = ((BaseUnityPlugin)this).Config.Bind<int>("General", "HistoryLines", 8, "요청에 함께 보낼 최근 대화 줄 수(2~40).");
		_introParas = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "IntroParas", 2, "인물지로 넣을 문단 수(0~6).");
		_introChars = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "IntroChars", 600, "인물지 전체 글자 상한.");
		_worldRows = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "WorldRows", 3, "관련 설정 행 수(0~8).");
		_internalSearch = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "InternalSearch", true, "플레이어가 한 말의 단어로 게임 자료를 미리 찾아 프롬프트에 넣습니다(내부 검색).");
		_tools = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "Tools", true, "도구 호출. 켜면 자동 조회 근거가 부족할 때 모델이 game_search/web_search를 직접 호출할 수 있습니다(서버가 지원해야 하며, 미지원 시 자동으로 일반 요청으로 돌아갑니다).");
		_webSearch = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "WebSearch", false, "웹 검색 도구 허용. AI가 필요할 때 직접 검색합니다(0.57.9부터 자동 부착과 분리).");
		_autoWeb = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "AutoWeb", false, "외부 검색 자동 부착(미리 찾아 프롬프트에 넣음). 끄면 AI가 web_search 도구로만 검색합니다(0.57.9 기본: 끔 — 자동 결과에 엉뚱한 게 섞이는 문제).");
		_secretary = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "Secretary", false, "비서 모드. 켜면 요청 수행이 롤플레잉보다 우선합니다(인물 말투는 문체로만). 옛 애드온의 [비서] 토글.");
		_playerName = ((BaseUnityPlugin)this).Config.Bind<string>("General", "PlayerName", "조활", "플레이어 주인공 이름(프롬프트에서 「당신」으로 지칭).");
		_stageDirections = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "StageDirections", true, "동작·표정을 괄호 지문으로 쓰게 허용합니다.");
		_paragraphs = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "Paragraphs", 3, "답변 최대 문단 수(1~5).");
		_quality = ((BaseUnityPlugin)this).Config.Bind<int>("General", "Quality", 1, "품질(1회 프롬프트 예산). 0=낮음(4000) 1=기본(7000) 2=높음(12000) 3=무제한");
		_thinkingOff = ((BaseUnityPlugin)this).Config.Bind<bool>("Api", "ThinkingOff", true, "추론(thinking) 끄기를 요청합니다. 서버가 모르면 자동으로 빼고 다시 보냅니다.");
		_userName = ((BaseUnityPlugin)this).Config.Bind<string>("General", "UserName", "당문 제자", "인물이 부를 상대 이름.");
		_useWorld = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "UseWorldText", true, "세계관 문구에서 관련 설정을 찾아 넣습니다.");
		_dataScope = ((BaseUnityPlugin)this).Config.Bind<int>("General", "DataScope", 0, "내부 자료 수집 범위. 0=모두 1=현재 2=없음");
		_explain = ((BaseUnityPlugin)this).Config.Bind<int>("General", "Explain", 0, "설명 방식. 0=직접 1=간접(에둘러 말하고 방향만)");
		_spoiler = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "Spoiler", true, "(구버전 호환용) 실제 동작은 SpoilerMode를 씁니다.");

		_spoilerMode = ((BaseUnityPlugin)this).Config.Bind<int>("General", "SpoilerMode", 2, "스포일러 단계. 0=방향(최소화) 1=경험(플레이어가 겪은 범위만) 2=모두(전개·결말 말함).");

		_answerMode = ((BaseUnityPlugin)this).Config.Bind<int>("General", "AnswerMode", 1, "답변 모드. 0=빠른(자료만 짧게) 1=표준 2=사고(검토 후 길게, 검색 강제·시간 큼).");

		_hints = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "Hints", true, "힌트 시스템. 켜면 막힌 플레이어에게 정답 대신 한 걸음 힌트를 먼저 주도록 지시합니다.");
		_experienceItems = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "ExperienceItems", 60, "[당신과 조활이 함께 겪은 일]에 남길 기록 수(커피모드와 같은 기본 60. 초과 시 앞 10개+최근 것만). 세이브 진행이 필요하며 0이면 이 항목을 넣지 않습니다.");
		_memoryEnabled = ((BaseUnityPlugin)this).Config.Bind<bool>("Memory", "MemoryEnabled", true, "장기 기억(0.59.0) — «독립모드의 기억력». 사용자 발화의 «반복 2회 → 사용자 지침» HOOK과 [필수 HOOK]·[사용자 지침]·[장기 기억] 프롬프트 주입을 켜고 끕니다. 모든 것은 로컬 폴더(config/LOMChat/memory)에만 저장됩니다.");
		_memoryWiki = ((BaseUnityPlugin)this).Config.Bind<bool>("Memory", "MemoryWikiCompile", true, "초기 세팅에서 AI 서버로 지난 대화를 인물별 요약해 «장기 기억(wiki)»으로 정리합니다(세팅 시간의 대부분). 꺼 두거나 서버가 없으면 빠른 «구조 세팅»만 완료됩니다.");
		_memoryChars = ((BaseUnityPlugin)this).Config.Bind<int>("Memory", "MemoryPromptChars", 9000, "«사용자 지침»+«장기 기억» 프롬프트 주입 상한(글자 수). «사용자 지침»은 그 절반 이하로 잘라 넣습니다.");
		_autoRunHotkey = ((BaseUnityPlugin)this).Config.Bind<string>("General", "AutoRunHotkey", "F7", "실행키 — «자동 진행»이 꺼져 있어도 누르면 «이어가» 1회(Unity KeyCode 이름, 예: F7).");
		_autoRunDelay = ((BaseUnityPlugin)this).Config.Bind<int>("General", "AutoRunDelay", 3, "자동 진행 — 답변 후 이어가는 지연(초, 1~60).");
		_autoRunMax = ((BaseUnityPlugin)this).Config.Bind<int>("General", "AutoRunMax", 30, "자동 진행 한도 — 도달하면 멈춤(무한 루프 방지). 플레이어 입력 카운터 초기화.");
		_subAgents = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "SubAgents", false, "단체방 서브에이전트 모드 — «스토리 메인 에이전트 + 인물별 서브에이전트»(인물 수만큼 호출). 성능 부담이면 끄고 예전 «한 번에» 모드로.");
		_novelFormat = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "NovelFormat", false, "소설 형식 — 매 답변을 «자동 진행 소설» 한 대락처럼(서술+대화, 플레이어 입력 대기 없음).");
		// 0.60.2 — «창작 지원» 추출 위치/자동 저장(패널 안의 «추출» 줄에서 편집)
		_studioOutDir = ((BaseUnityPlugin)this).Config.Bind<string>("Studio", "OutDir", string.Empty, "«창작 지원» 결과 추출 위치 — 폴더(결과별 파일) 또는 문서(.txt/.md, 이어서 기록). 비우면 config/LOMChat/studio");
		_studioAutoSave = ((BaseUnityPlugin)this).Config.Bind<bool>("Studio", "AutoSave", false, "«교정»«소설 작성»«번역» 결과가 나오면 지정 위치로 자동 추출.");
		_studioOutEdit = _studioOutDir.Value ?? string.Empty;
		_storyBg = ((BaseUnityPlugin)this).Config.Bind<string>("Story", "Background", string.Empty, "배경 설명 — 사용자가 지정한 이 이야기의 무대. 비어 있지 않으면 프롬프트 [배경] 블록으로 주입.");
		_heardItems = ((BaseUnityPlugin)this).Config.Bind<int>("Prompt", "HeardItems", 30, "[당신이 전해 들은 일]에 남길 기록 수(커피모드와 같은 기본 30. 초과 시 앞 10개+최근 것만). 0이면 넣지 않습니다.");
		_moodTags = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "MoodTags", true, "표정 태그. 켜면 이 인물이 실제로 가진 전체 표정 코드를 프롬프트에 넣고, 답변 끝의 [mood: 코드]를 읽어 초상 그림을 바꿉니다. 끄면 ◀▶ 수동 전환만 됩니다.");
		_muteGameInput = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "MuteGameInput", true, "채팅 창을 열면 뒤의 게임이 키보드·마우스 입력에 반응하지 않게 합니다(채팅 입력에는 영향 없음). 채팅 중 게임 화면이 움직이는 게 싫다면 켜 두세요.");
	_recallHistory = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "RecallHistory", true, "질문을 보내면 «지금 열려 있는 이 대화» 안에서 최근 창에 밀려 안 보이는 먼저 한 말들을 찾아 답변 재료로 함께 보냅니다. [지난 대화]에 저장된 다른 대화(다른 날·다른 상황)는 절대 섞지 않아 기억이 뒤엉키지 않습니다. 원문을 지우는 압축이 아니라 두고 필요한 줄만 꺼내는 방식입니다.");
	_moodFirst = ((BaseUnityPlugin)this).Config.Bind<bool>("General", "MoodFirst", true, "«표정 사전» 모드 — 말투 예시를 표정별 블록으로 정리해 보여 주고, 답변 하나 안에서 «상황 판단 → 표정 결정 → 그 표정의 어휘만 사용 → 끝에 [mood: 코드]»를 마칩니다(호출은 1회). 별도 표정 선택 호출(2세션)은 폐지되었습니다. 끄면 혼합 예시 + 답변 끝에서 표정 선택.");
		// 언어 전환(0.53.0 — 맨 윗줄 버튼): 0=한국어 1=중국 간체 2=대만 정체 3=일본어 모드(JPMOD). 각 언어는 그 언어의 프롬프트·대사를 쓴다.
		_language = ((BaseUnityPlugin)this).Config.Bind<int>("General", "Language", 0, "언어 / Language / 言語. 0=한국어 1=중국 간체(简体) 2=대만 정체(繁體) 3=일본어 모드(JPMOD 설치 후 게임 언어를 日本語로). 프롬프트·자료·대사가 이 언어로 나갑니다.");
		_sessions = new SessionStore(Path.Combine(text, "sessions"));
		_pack = new PackLoader();
		bool flag = _pack.Locate(_packDir.Value);
		_packMissing = !flag;
		_storyLog = new StoryLog(_pack);
		// 팩에 빠져 있는 회차 기록은 커피모드와 같은 원본(게임 언어 테이블)에서 즉석으로 읽는다.
		_storyLog.LiveText = GameProgress.LegendText;
		GameProgress.Log = delegate(string m)
		{
			Log(m);
		};
		// 언어 전환 배선(0.53.0) — 현재 언어 적용 + 자료 테이블 경로 + 문파 표시명 해석.
		Lang.Cur = Lang.Normalize((_language != null) ? _language.Value : 0);
		TextSource.Log = delegate(string m)
		{
			Log(m);
		};
		TextSource.Configure(_pack.Root);
		RelationText.FactionName = DelegateFactionName;
		_pack.EnsureLineCounts(); // «3줄 이하 숨김»이 실제 대사 수를 보도록 먼저 채운다
		ApplyRealNames(); // 0.59.3 — 인명사전: 실명 교체는 BuildGroups «전에»
		BuildGroups();
		for (int i = 0; i < _pack.Diag.Count; i++)
		{
			base.Logger.LogInfo((object)("[pack] " + _pack.Diag[i]));
		}
		_status = string.Empty; // 부팅·팩 상태 메시지는 화면에 띄우지 않는다(자동 설치·추출).
		LoadEditFromConfig();
		base.Logger.LogInfo((object)("LOMChat " + PluginVersion + " 로드 · " + _status));
		NameBook.Build(_pack.Root); // 추출 인명사전(lean 4언어 Character/<id> + enums) — 위키 출처 폐지
		base.Logger.LogInfo((object)("[인명사전] " + NameBook.Summary()));
		base.Logger.LogInfo((object)("[chat] 대상 " + LlmClient.Normalize(_baseUrl.Value) + " · 모델 " + _model.Value));
		ReportLanguageDiagnostics(); // 부팅 시 언어가 한국어 아니면 즉시 진단 (클릭 안 해도 로그에 남음)
		// 채팅 창 열림 중에 게임이 키·클릭을 못 읽게 하는 패치 — 실패해도 대화 기능에는 영향 없다.
		base.Logger.LogInfo((object)("[입력] 창 열림 시 게임 입력 봉쇄: " + InputMute.Install()));
	}

	// 제공업체별 키 저장소 파싱: 정규화 URL<TAB>키 줄 단위.
	private Dictionary<string, string> LoadApiKeys()
	{
		Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
		string raw = (_apiKeys != null) ? (_apiKeys.Value ?? string.Empty) : string.Empty;
		foreach (string line in raw.Split('\n'))
		{
			int tab = line.IndexOf('\t');
			if (tab > 0)
			{
				map[line.Substring(0, tab).Trim()] = line.Substring(tab + 1);
			}
		}
		return map;
	}

	// 저장 키: 주소 기반(정규화 URL). Kaggle·Colab 플레이스홀더 URL은 프리셋 종류로 구분한다(ApplyPreset).
	private static string KeyStorageForUrl(string url)
	{
		return LlmClient.Normalize(url);
	}

	private string ApiKeyFor(string storageKey)
	{
		if (string.IsNullOrEmpty(storageKey))
		{
			return string.Empty;
		}
		string key;
		if (LoadApiKeys().TryGetValue(storageKey, out key))
		{
			return key ?? string.Empty;
		}
		// 이전 단일 키 마이그레이션: 저장된 베이스 URL과 같으면 옛 키를 그 제공업체 것으로 간주한다.
		if (_apiKey != null && !string.IsNullOrEmpty(_apiKey.Value) && string.Equals(storageKey, KeyStorageForUrl(_baseUrl.Value), StringComparison.Ordinal))
		{
			return _apiKey.Value;
		}
		return string.Empty;
	}

	private void SaveApiKey(string storageKey, string key)
	{
		if (string.IsNullOrEmpty(storageKey) || _apiKeys == null)
		{
			return;
		}
		Dictionary<string, string> map = LoadApiKeys();
		if (string.IsNullOrEmpty(key))
		{
			map.Remove(storageKey);
		}
		else
		{
			map[storageKey] = key;
		}
		StringBuilder sb = new StringBuilder();
		foreach (KeyValuePair<string, string> kv in map)
		{
			if (sb.Length > 0)
			{
				sb.Append('\n');
			}
			sb.Append(kv.Key).Append('\t').Append(kv.Value);
		}
		_apiKeys.Value = sb.ToString();
	}

	private void LoadEditFromConfig()
	{
		_editBaseUrl = _baseUrl.Value ?? string.Empty;
		_editModel = _model.Value ?? string.Empty;
		_editKey = ApiKeyFor(KeyStorageForUrl(_editBaseUrl));
		_baseUrlKeyLoaded = KeyStorageForUrl(_editBaseUrl);
		_editExtra = _extraJson.Value ?? string.Empty;
		_editMaxTokens = _maxTokens.Value.ToString(CultureInfo.InvariantCulture);
		_editTimeout = _timeout.Value.ToString(CultureInfo.InvariantCulture);
		_editTemp = _temperature.Value.ToString("0.##", CultureInfo.InvariantCulture);
		_editHistory = _historyLines.Value.ToString(CultureInfo.InvariantCulture);
		_editIntroParas = _introParas.Value.ToString(CultureInfo.InvariantCulture);
	}

	private void Update()
	{
		// 시작 시 1회: 새 릴리스가 있는지 백그라운드에서 확인(있으면 배너로 알림, 설치는 승인 후에만).
		if (!_updateChecked)
		{
			_updateChecked = true;
			StartUpdateCheck();
		}
		// 팩이 없는 설치(커피모드·LOMExtract 미설치 포함)면 게임 준비되는 대로 자동 추출 시작 (0.53.6).
		if (_packMissing && !_extractBusy && !_extractAutoTried && _autoExtract != null && _autoExtract.Value && Time.realtimeSinceStartup >= _extractNextCheck)
		{
			_extractNextCheck = Time.realtimeSinceStartup + 2f;
			if (ExtractReady())
			{
				_extractAutoTried = true; // 자동 시도는 1회 — 실패하면 [자료 추출] 버튼으로 재시도
				BeginExtract();
			}
		}
		// 0.59.1 — 자동 진행 타이머: [자동]이 켜져 있으면 답변마다 지연 후 «이어가»(실행키 = 즉시 1회).
		if (_autoRun && _autoNextAt > 0.0 && !_busy && _current != null && Time.unscaledTime >= _autoNextAt)
		{
			_autoNextAt = 0.0;
			TriggerAutoStep(false);
		}
		// sleep-time dreaming(Letta) — 응답이 없을 때(유휴) 백그라운드에서 Mental Model 통합.
		//   세션 종료 improve와 같은 ImproveOnSessionEnd를 5분마다 한 번씩만 시도한다.
		if (!_busy && _memoryEnabled != null && _memoryEnabled.Value && _current != null
			&& Time.unscaledTime - _dreamAt > 300f)
		{
			_dreamAt = Time.unscaledTime;
			string key = ActiveKey();
			Thread dream = new Thread((ThreadStart)delegate
			{
				try
				{
					LlmClient c = BuildClient(useEdit: false);
					MemoryStore.ImproveOnSessionEnd(key, delegate(string sys, string usr)
					{
						return c.Send(new List<ChatMsg>
						{
							new ChatMsg("system", sys),
							new ChatMsg("user", usr)
						});
					});
				}
				catch
				{
				}
			});
			dream.IsBackground = true;
			dream.Start();
		}
		// 창이 열려 있는 동안만 봉쇄. 설정으로 끌 수 있고, 이 모드의 F8 토글은 Event 기반이라 항상 살아 있다.
		InputMute.Muted = _showWindow && (_muteGameInput == null || _muteGameInput.Value);
		if (!_portraits.Scanned && Time.unscaledTime - _portraitDiagAt > 5f)
		{
			_portraitDiagAt = Time.unscaledTime;
			_portraits.PackRoot = (_pack != null) ? _pack.Root : null; // 0.59.17 — 지목 지도(portraits.txt)가 있는 팩 루트
			_portraits.Diag = delegate(string m)
			{
				Log(m);
				try
				{
					base.Logger.LogInfo((object)m);
				}
				catch
				{
				}
			};
			_portraits.Scan();
		}
		// 초상 스캔 성공 후 지목 지도 보충(0.60.21): 타이틀 화면 추출 때는 StoryCharacterConfig가
		//   없어 초상 항목이 0개로 남는다. 게임이 로드된 뒤 한 번 더 뽑아 portraits.txt를 채운다.
		if (_portraits.Scanned && _pack != null && Time.unscaledTime - _portraitTruthAt > 15f)
		{
			_portraitTruthAt = Time.unscaledTime;
			TryExtractPortraits();
		}
		// 0.59.15 — «교정» 비동기 결과 소비(매 프레임; 조기 return 없이).
		lock (_lock)
		{
			if (_proofResults.Count > 0)
			{
				object[] pr = _proofResults[0];
				_proofResults.RemoveAt(0);
				_proofBusy = false;
				string prErr = (string)pr[1];
				string prResult = (string)pr[0];
				if (!string.IsNullOrEmpty(prErr))
				{
					_proofResult = null;
					_status = L10n.T("prf.fail") + " · " + prErr;
					Log("[교정 실패] " + prErr);
				}
				else if (string.IsNullOrEmpty(prResult))
				{
					_proofResult = null;
					_status = L10n.T("prf.fail_empty");
					Log("[교정] 빈 응답");
				}
				else
				{
					_proofResult = prResult.Trim();
					Log("[교정 완료] " + _proofResult.Length + "자");
					StudioAutoSave("studio_proof", _proofResult); // 0.60.2
				}
			}
		}
		// 0.60.0 — «소설 작성» 비동기 결과 소비(«교정»과 같은 방식).
		lock (_lock)
		{
			if (_studioResults.Count > 0)
			{
				object[] sr = _studioResults[0];
				_studioResults.RemoveAt(0);
				_studioBusy = false;
				string sErr = (string)sr[1];
				string sRes = (string)sr[0];
				if (!string.IsNullOrEmpty(sErr))
				{
					_studioResult = null;
					_status = L10n.T("prf.fail") + " · " + sErr;
					Log("[창작 실패] " + sErr);
				}
				else if (string.IsNullOrEmpty(sRes))
				{
					_studioResult = null;
					_status = L10n.T("prf.fail_empty");
					Log("[창작] 빈 응답");
				}
				else
				{
					_studioResult = sRes.Trim();
					Log("[창작 완료] " + _studioResult.Length + "자");
					StudioAutoSave("studio_novel", _studioResult); // 0.60.2
				}
			}
			if (_studioTrnResults.Count > 0) // 0.60.1 — «번역» 결과
			{
				object[] tr = _studioTrnResults[0];
				_studioTrnResults.RemoveAt(0);
				_studioTrnBusy = false;
				string trErr = (string)tr[1];
				string trRes = (string)tr[0];
				if (!string.IsNullOrEmpty(trErr))
				{
					_studioTrnResult = null;
					_status = L10n.T("prf.fail") + " · " + trErr;
					Log("[번역 실패] " + trErr);
				}
				else if (string.IsNullOrEmpty(trRes))
				{
					_studioTrnResult = null;
					_status = L10n.T("prf.fail_empty");
					Log("[번역] 빈 응답");
				}
				else
				{
					_studioTrnResult = trRes.Trim();
					Log("[번역 완료] " + _studioTrnResult.Length + "자");
					StudioAutoSave("studio_translate", StudioTrnBody()); // 0.60.2
				}
			}
		}
		string copyMsg = null;
		lock (_lock)
		{
			copyMsg = _copyMsg;
			if (copyMsg != null)
			{
				_copyMsg = null;
			}
		}
		if (copyMsg != null)
		{
			_copyBusy = false;
			_status = copyMsg;
			if (copyMsg.StartsWith("독립 팩 완료"))
			{
				ReloadPack();
			}
			return;
		}
		// 제미나이 자동 복구 결과 적용(워커가 고른 모델·문구를 메인 스레드에서 반영).
		lock (_lock)
		{
			if (!string.IsNullOrEmpty(_geminiRecoverPick))
			{
				string pick = _geminiRecoverPick;
				_geminiRecoverPick = null;
				_model.Value = pick;
				_editModel = pick;
				try { ((BaseUnityPlugin)this).Config.Save(); } catch { }
				Log("[제미나이 복구] 모델 전환: " + pick);
			}
			if (!string.IsNullOrEmpty(_geminiRecoverMsg))
			{
				string msg = _geminiRecoverMsg;
				_geminiRecoverMsg = null;
				_status = msg;
				Log(msg);
			}
		}
		object[] array = null;
		lock (_lock)
		{
			if (_results.Count > 0)
			{
				array = _results[0];
				_results.RemoveAt(0);
			}
		}
		if (array == null)
		{
			return;
		}
		_busy = false;
		bool flag = (bool)array[0];
		string text = (string)array[1];
		string text2 = (string)array[2];
		string text3 = ((array.Length <= 3) ? null : ((string)array[3]));
		if (!string.IsNullOrEmpty(text3))
		{
			string[] array2 = text3.Split('\n');
			for (int i = 0; i < array2.Length; i++)
			{
				Log(array2[i]);
			}
		}
		if (flag)
		{
			if (text != null && text.StartsWith("연결 성공"))
			{
				_status = L10n.T("st.connect_ok");
				Log(text);
				return;
			}
			text = CleanReply(text); // 0.58.14 — (괄호) 지문·[1] "…" 선택지는 지시만으로는 안 막혀 결정적으로 걷어낸다.
			if (LlmClient.IsInterruptMarker(text)) // 0.58.15 — 중계소가 «사용자 중단»을 답변으로 돌려주는 경우: 저장·재전송 금지(문맥 오염 차단)
			{
				Log("[답변 폐기] 서버 주입 중단 마커 — 히스토리에 남기지 않음");
				return;
			}
			// 답변 끝의 [mood: 코드]를 읽어 초상 표정을 바꾸고 태그는 본문에서 지운다. 코드 목록은 이 인물의 전체 표정(자동 스캔).
			if (_moodTags != null && _moodTags.Value && !string.IsNullOrEmpty(text))
			{
				try
				{
					string moodFolder = PortraitFor(_currentGroup);
					if (moodFolder != null)
					{
						List<string> moods = MoodsFor(_currentGroup, moodFolder);
						int moodIdx;
						text = MoodTags.Strip(text, moods, out moodIdx);
						if (moodIdx >= 0 && moodIdx < moods.Count)
						{
							_moodFolder = moodFolder;
							_moodIdx = moodIdx;
							_moodByFolder[moodFolder] = moodIdx; // 0.58.18 — 대사에 나온 표정을 기억 (다른 인물 갔다 와도 유지)
						}
					}
				}
				catch (Exception)
				{
				}
			}
			_history.Add(new ChatMsg("assistant", text));
			_status = string.Empty; // 완료 토큰 수 표시 제거.
			if (_current != null)
			{
				_sessions.Save(ActiveKey(), _history);
			}
			_chatScroll.y = float.MaxValue;
			if (_autoRun && _current != null) // 0.59.1 — 자동 진행: 답변을 받을 때마다 이어가 라운드를 예약한다
			{
				_autoRounds++;
				if (_autoRounds >= Math.Max(1, _autoRunMax.Value))
				{
					_autoRun = false;
					_autoNextAt = 0.0;
					_status = L10n.T("st.auto_stop");
					Log(_status);
				}
				else
				{
					_autoNextAt = Time.unscaledTime + Math.Max(1, _autoRunDelay.Value);
				}
			}
		}
		else
		{
			_status = Short(text2);
			Log(text2);
			base.Logger.LogWarning((object)("[chat] " + text2));
			// 무료 제미나이 끊김 — 백그라운드에서 모델 자동 복구(1차 lite 재확인 → 2차 확인 모델 → 3차 전체 체크).
			if (IsGeminiUrl(_baseUrl.Value))
			{
				StartGeminiRecovery();
			}
		}
	}

	private static KeyCode ParseKey(string name)
	{
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			return (KeyCode)Enum.Parse(typeof(KeyCode), name, ignoreCase: true);
		}
		catch
		{
			return (KeyCode)289;
		}
	}

	// 헤더 오른쪽: 현재 AI(제공업체·모델) · 컨텍스트 사용/한도 · 오늘 사용/일일 한도.
	private string HeaderAiStatus()
	{
		try
		{
			string url = (_baseUrl != null) ? (_baseUrl.Value ?? string.Empty) : string.Empty;
			string model = (_model != null) ? (_model.Value ?? string.Empty) : string.Empty;
			string provider;
			string lu = url.ToLowerInvariant();
			if (lu.Contains("generativelanguage.googleapis.com"))
			{
				provider = L10n.T("ui.preset_gemini");
			}
			else if (lu.Contains("api.exaone.ai"))
			{
				provider = L10n.T("ui.preset_exaone");
			}
			else if (lu.Contains("kaggle"))
			{
				provider = L10n.T("ui.preset_kaggle");
			}
			else if (lu.Contains("colab"))
			{
				provider = L10n.T("ui.preset_colab");
			}
			else
			{
				provider = LlmClient.Normalize(url);
				if (string.IsNullOrEmpty(provider))
				{
					provider = "-";
				}
			}
			if (string.IsNullOrEmpty(model))
			{
				model = "-";
			}
			// 컨텍스트 사용량 추정: 시스템 프롬프트 + 최근 대화 줄(요청에 보내는 범위).
			int used = _promptTokens;
			int take = (_historyLines != null) ? _historyLines.Value : 8;
			for (int i = Math.Max(0, _history.Count - take); i < _history.Count; i++)
			{
				used += PromptBuilder.EstimateTokens(_history[i].Content);
			}
			int ctxLimit = LlmClient.ContextLimitFor(model);
			int rpdLimit = lu.Contains("generativelanguage.googleapis.com") ? LlmClient.GeminiRpdLimitFor(model) : 0;
			string ctxText = (ctxLimit > 0) ? (used.ToString(CultureInfo.InvariantCulture) + "/" + ctxLimit.ToString(CultureInfo.InvariantCulture)) : "-";
			string dayText = (rpdLimit > 0) ? (LlmClient.DailyUseFor(model).ToString(CultureInfo.InvariantCulture) + "/" + rpdLimit.ToString(CultureInfo.InvariantCulture)) : "-";
			return L10n.F("ui.ai_status", provider, model, L10n.T("ui.context_label"), ctxText, L10n.T("ui.today_label"), dayText);
		}
		catch
		{
			return string.Empty;
		}
	}

	private void OnGUI()
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Invalid comparison between Unknown and I4
		//IL_0066: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Expected O, but got Unknown
		//IL_007c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		Event current = Event.current;
		if (current != null && (int)current.type == 4)
		{
			if (current.keyCode == ParseKey(_hotkey.Value) && (!TextFocused() || string.IsNullOrEmpty(Input.compositionString)))
			{
				_showWindow = !_showWindow;
				current.Use();
			}
			else if (current.keyCode == ParseKey(_autoRunHotkey.Value) && !TextFocused() && !_busy) // 0.59.1 — 실행키: «이어가» 1회
			{
				current.Use();
				TriggerAutoStep(true);
			}
		}
		if (!_showWindow)
		{
			return;
		}
		Theme.Ensure();
		GUISkin prevSkin = GUI.skin;
		GUI.skin = Theme.Skin;
		try
		{
			// 첫 실행 설치 GUI(팩 추출·기억 설정·AI API) — 완료 전까지는 대화 창 대신 이 창을 보여 준다.
			if (_installed != null && !_installed.Value)
			{
				float iw = Mathf.Min(Theme.S(560f), Mathf.Max(360f, (float)Screen.width - 40f));
				float ih = Mathf.Min(Theme.S(480f), Mathf.Max(280f, (float)Screen.height - 40f));
				Rect ir = new Rect(((float)Screen.width - iw) * 0.5f, ((float)Screen.height - ih) * 0.5f, iw, ih);
				GUI.Window(1097896, ir, DrawInstallWindow, L10n.T("ui.install_title"));
				return;
			}
			// 커피모드처럼 화면 전체를 덮는다. 이동·크기 조절은 없고 F8/X로 열고 닫는다.
			_window.x = 0f;
			_window.y = 0f;
			_window.width = (float)Screen.width;
			_window.height = (float)Screen.height;
			_window = GUI.Window(1097895, _window, new GUI.WindowFunction(DrawWindow), string.Empty);
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning((object)("GUI 오류: " + ex.Message));
		}
		finally
		{
			GUI.skin = prevSkin;
		}
	}

	private bool TextFocused()
	{
		return GUIUtility.keyboardControl != 0;
	}

	// 첫 실행 설치 GUI — 팩 추출 → 팩 로드(자료 추출) → 기억 설정 → 완료.
	// 0.60.82 — AI API 설정은 초기 설치에서 빼고 대화 창의 [AI 설정]에서 자세히 하도록 분리했다.
	private void DrawInstallWindow(int id)
	{
		// 0.60.81 — 빈 설치 창 원인 수정:
		//  · _wrap 은 DrawWindow 안에서만 초기화돼 설치 창에서는 null → GUILayout.Label 이 NullReferenceException.
		//  · _installStep 을 Layout/Repaint 도중에 바꾸면 같은 프레임의 컨트롤 수가 어긋나
		//    «Getting control N's position in a group with only M controls…» 예외로 창 내용이 그려지지 않는다.
		//    → 자동 전이는 Repaint 끝에서만, 최소 0.35초 머문 뒤 한 단계씩.
		if (_wrap == null)
		{
			_wrap = new GUIStyle(GUI.skin.label);
			_wrap.wordWrap = true;
		}
		if (Event.current.type == EventType.Repaint && !_installLogged)
		{
			_installLogged = true;
			Log("[설치창] 진입 step=" + _installStep + " packMissing=" + _packMissing + " pack=" + (_pack != null) + " memReady=" + MemoryStore.IsReady);
		}
		try
		{
			GUILayout.BeginVertical();
			_installScroll = GUILayout.BeginScrollView(_installScroll);
			GUILayout.Label(L10n.T("ui.install_hint"), Theme.Muted);
			if (!_installTimed)
			{
				_installStart = Time.realtimeSinceStartup;
				_installStepAt = _installStart;
				_installTimed = true;
			}
			float elapsed = Time.realtimeSinceStartup - _installStart;
			float sinceStep = Time.realtimeSinceStartup - _installStepAt;
			float pct = 0f;
			if (_installStep >= 3)
			{
				pct = 1f;
			}
			else if (_installStep == 0 && _extractBusy)
			{
				pct = Math.Min(0.40f, 0.40f * elapsed / 120f); // 팩 추출은 실측 약 113초 — 진행률 추정
			}
			else if (_installStep == 0)
			{
				pct = 0.02f;
			}
			else if (_installStep == 1)
			{
				pct = 0.45f;
			}
			else if (_installStep == 2)
			{
				pct = 0.55f + 0.40f * ((_memTotal > 0) ? ((float)_memItem / (float)_memTotal) : 0f);
			}
			int pctInt = Mathf.RoundToInt(pct * 100f);
			float remain = (pct > 0.01f && pct < 1f) ? elapsed * (1f - pct) / pct : 0f;
			GUILayout.Label(L10n.F("ui.install_progress", pctInt, FmtMinSec(elapsed), FmtMinSec(remain)), Theme.Name);
			Rect barRect = GUILayoutUtility.GetRect(0f, Theme.S(16f), GUILayout.ExpandWidth(true));
			GUI.Box(barRect, string.Empty);
			if (pct > 0f)
			{
				GUI.Box(new Rect(barRect.x + 1f, barRect.y + 1f, (barRect.width - 2f) * pct, barRect.height - 2f), string.Empty);
			}
			string[] names = new string[3] { L10n.T("ui.install_pack"), L10n.T("ui.install_load"), L10n.T("ui.install_mem") };
			for (int si = 0; si < names.Length; si++)
			{
				string mark = (si < _installStep) ? "✓ " : ((si == _installStep) ? "▶ " : "· ");
				GUILayout.Label(mark + names[si], Theme.Muted);
			}
			GUILayout.Space(Theme.S(8f));
			int nextStep = _installStep;
			if (_installStep == 0)
			{
				if (_packMissing)
				{
					GUILayout.Label(L10n.T("ui.install_pack_hint"), Theme.Muted);
					if (!_extractBusy && GUILayout.Button(L10n.T("ui.install_pack_start"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.install_pack_start")))))
					{
						BeginExtract();
					}
					if (_extractBusy)
					{
						GUILayout.Label(_status, Theme.Muted);
					}
				}
				else
				{
					nextStep = 1;
				}
			}
			else if (_installStep == 1)
			{
				if (_pack != null)
				{
					nextStep = 2;
				}
				else if (GUILayout.Button(L10n.T("ui.install_load_start"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.install_load_start")))))
				{
					ReloadPack();
				}
			}
			else if (_installStep == 2)
			{
				GUILayout.Label(L10n.T("ui.install_mem_hint"), Theme.Muted);
				if (_memRunning)
				{
					GUILayout.Label("세팅 " + _memStep + "/4 · " + _memStatus, Theme.Muted);
				}
				else if (MemoryStore.IsReady)
				{
					nextStep = 3;
				}
				else
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Button(L10n.T("ui.install_mem_start"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.install_mem_start")))))
					{
						StartMemorySetup();
					}
					if (GUILayout.Button(L10n.T("ui.mem_skip"), GUILayout.Width(BtnW(L10n.T("ui.mem_skip")))))
					{
						_installStep = 3;
						_installStepAt = Time.realtimeSinceStartup;
					}
					GUILayout.EndHorizontal();
				}
			}
			else
			{
				GUILayout.Label(L10n.T("ui.install_done_hint"), Theme.Name);
				GUILayout.Label(L10n.T("ui.install_api_later"), _wrap, Array.Empty<GUILayoutOption>());
				if (GUILayout.Button(L10n.T("ui.install_start_chat"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.install_start_chat")))))
				{
					_installed.Value = true;
					try
					{
						((BaseUnityPlugin)this).Config.Save();
					}
					catch
					{
					}
					_showWindow = true;
					_installStep = 0;
					_installStepAt = 0f;
					_installTimed = false;
					_installLogged = false;
				}
			}
			GUILayout.EndScrollView();
			GUILayout.EndVertical();
			GUI.DragWindow();
			// 자동 전이는 Repaint 끝에서만 한 단계 — Layout 과 Repaint 의 컨트롤 수를 같게 유지한다.
			if (nextStep != _installStep && Event.current.type == EventType.Repaint && sinceStep >= 0.35f)
			{
				_installStep = nextStep;
				_installStepAt = Time.realtimeSinceStartup;
				Log("[설치창] 단계 → " + _installStep);
			}
		}
		catch (Exception ex)
		{
			// GUI.Window 안 예외는 OnGUI 의 try/catch 로 전파되지 않고 Player.log 에만 남는다 — 여기서도 기록.
			Log("[설치창] 오류: " + ex.GetType().Name + " " + ex.Message);
		}
	}

	private static string FmtMinSec(float sec)
	{
		int s = Mathf.Max(0, Mathf.RoundToInt(sec));
		return (s / 60) + "분 " + (s % 60) + "초";
	}

	private void DrawWindow(int id)
	{
		float width = _window.width;
		float height = _window.height;
		if (_wrap == null)
		{
			_wrap = new GUIStyle(GUI.skin.label);
			_wrap.wordWrap = true;
		}
		GUILayout.BeginArea(new Rect(0f, Theme.S(34f), width, height - Theme.S(38f)));
		if (_showStudio) // 0.60.6 — «창작 지원»은 독립 전체화면: 채팅·게임 배경과 겹치지 않게 화면을 통째로 쓴다.
		{
			DrawStudioView(width, height);
		}
		else if (_tab == 0)
		{
			DrawChatTab(width, height);
		}
		else
		{
			DrawSettingsTab(width, height);
		}
		GUILayout.EndArea();
		if (GUI.Button(new Rect(width - Theme.S(42f), Theme.S(2f), Theme.S(38f), Theme.S(28f)), "X", Theme.Primary))
		{
			_showWindow = false;
		}
	}

	private static string Nz(string s, string fallback)
	{
		return (!string.IsNullOrEmpty(s)) ? s : fallback;
	}

	// 배율 있는 버튼/라벨 폭: 글자 실측 + 여백 (폰트를 키워도 잘림 없게 고정 px 대신 재기)
	private static float BtnW(string t)
	{
		return TextWidth(t) + Theme.S(26f);
	}

	private static float LabW(string t)
	{
		return TextWidth(t) + Theme.S(8f);
	}

	// 커피모드 첫 화면의 빈 대화 추천 질문(도움말 → 한국어 로컬라이즈).
	// 커피모드 첫 화면의 빈 대화 추천 질문 — 언어별로 ui.starterN 키로 해석(도움말 → 로컬라이즈).
	private string[] LocalizedStarters()
	{
		return new string[5] { L10n.T("ui.starter0"), L10n.T("ui.starter1"), L10n.T("ui.starter2"), L10n.T("ui.starter3"), L10n.T("ui.starter4") };
	}

	private void DrawChatTab(float W, float H)
	{
		// ── 상단 통합 스트립: 언어 · 모드 · 설명 · 검색 · 스포일러 · 답변 · 힌트 · 단체 · 글자 · 품질 (전부 누르면 바뀜) ──
		// 창 너비를 넘으면 다음 줄로 내린다(3배 글자에서도 메뉴가 화면 밖으로 나가지 않게).
		GUILayout.BeginHorizontal();
		float stripUsed = 0f;
		void StripRow(float w)
		{
			if (stripUsed > 0f && stripUsed + w > W - Theme.S(8f))
			{
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				stripUsed = 0f;
			}
			stripUsed += w;
		}
		// 언어 전환(0.53.0 — 요구 2-1): 누를 때마다 한국어 → 간체 → 정체 → 일본어 모드로 순환. 프롬프트·자료가 즉시 그 언어로 재조립된다.
		int langCur = Lang.Normalize((_language != null) ? _language.Value : 0);
		string langLabel = L10n.T("ui.lang") + " " + Lang.Label(langCur);
		StripRow(BtnW(langLabel));
		if (GUILayout.Button(langLabel, Theme.SegOn, GUILayout.Width(BtnW(langLabel))))
		{
			SetLanguage((langCur + 1) % 4);
		}
		bool secretary = _secretary.Value;
		StripRow(BtnW(L10n.T("ui.mode_secretary")));
		if (GUILayout.Button(secretary ? L10n.T("ui.mode_secretary") : L10n.T("ui.mode_roleplay"), GUILayout.Width(BtnW(L10n.T("ui.mode_secretary")))))
		{
			SetSecretary(!secretary);
		}
		bool indirect = ExplainMode == 1;
		StripRow(BtnW(L10n.T("ui.explain_ind")));
		if (GUILayout.Button(indirect ? L10n.T("ui.explain_ind") : L10n.T("ui.explain_dir"), GUILayout.Width(BtnW(L10n.T("ui.explain_ind")))))
		{
			SetExplain(indirect ? 0 : 1);
		}
		bool value2 = _internalSearch.Value;
		StripRow(BtnW(L10n.T("ui.internal_on")));
		if (GUILayout.Toggle(value2, (!value2) ? L10n.T("ui.internal_off") : L10n.T("ui.internal_on"), value2 ? Theme.SegOn : Theme.SegOff, GUILayout.Width(BtnW(L10n.T("ui.internal_on")))))
		{
			if (!value2)
			{
				_internalSearch.Value = true;
				SaveToggle();
			}
		}
		else if (value2)
		{
			_internalSearch.Value = false;
			SaveToggle();
		}
		bool value3 = _webSearch.Value;
		StripRow(BtnW(L10n.T("ui.web_on")));
		if (GUILayout.Toggle(value3, (!value3) ? L10n.T("ui.web_off") : L10n.T("ui.web_on"), value3 ? Theme.SegOn : Theme.SegOff, GUILayout.Width(BtnW(L10n.T("ui.web_on")))))
		{
			if (!value3)
			{
				_webSearch.Value = true;
				SaveToggle();
			}
		}
		else if (value3)
		{
			_webSearch.Value = false;
			SaveToggle();
		}
		int spMode = Mathf.Clamp(_spoilerMode.Value, 0, 2);
		string[] spNames = new string[3] { L10n.T("ui.sp0"), L10n.T("ui.sp1"), L10n.T("ui.sp2") };
		string spLabel = L10n.T("ui.spoiler") + " " + spNames[spMode];
		StripRow(BtnW(spLabel));
		if (GUILayout.Button(spLabel, GUILayout.Width(BtnW(spLabel))))
		{
			_spoilerMode.Value = (spMode + 1) % 3;
			SaveToggle();
			if (_current != null)
			{
				BuildSystem();
			}
		}
		int anMode = Mathf.Clamp(_answerMode.Value, 0, 2);
		string[] anNames = new string[3] { L10n.T("ui.an0"), L10n.T("ui.an1"), L10n.T("ui.an2") };
		string anLabel = L10n.T("ui.answer") + " " + anNames[anMode];
		StripRow(BtnW(anLabel));
		if (GUILayout.Button(anLabel, GUILayout.Width(BtnW(anLabel))))
		{
			_answerMode.Value = (anMode + 1) % 3;
			SaveToggle();
			if (_current != null)
			{
				BuildSystem();
			}
		}
		bool hints = _hints.Value;
		StripRow(BtnW(L10n.T("ui.hints_off")));
		if (GUILayout.Toggle(hints, (!hints) ? L10n.T("ui.hints_off") : L10n.T("ui.hints_on"), hints ? Theme.SegOn : Theme.SegOff, GUILayout.Width(BtnW(L10n.T("ui.hints_off")))))
		{
			if (!hints)
			{
				_hints.Value = true;
				SaveToggle();
				if (_current != null)
				{
					BuildSystem();
				}
			}
		}
		else if (hints)
		{
			_hints.Value = false;
			SaveToggle();
			if (_current != null)
			{
				BuildSystem();
			}
		}
		StripRow(BtnW(L10n.T("ui.group") + " 8"));
		if (GUILayout.Button(_groupMode ? (L10n.T("ui.group") + " " + _groupChat.Count) : L10n.T("ui.group"), ((_groupPicker || _groupMode) ? Theme.SegOn : GUI.skin.button), GUILayout.Width(BtnW(L10n.T("ui.group") + " 8"))))
		{
			_groupPicker = !_groupPicker;
		}
		GUILayout.Space(Theme.S(14f));
		stripUsed += Theme.S(14f);
		int fs = Mathf.Clamp(Mathf.RoundToInt(Theme.Scale), 1, 3);
		string fsLabel = L10n.F("ui.font", fs);
		StripRow(BtnW(L10n.F("ui.font", 3)));
		if (GUILayout.Button(fsLabel, GUILayout.Width(BtnW(L10n.F("ui.font", 3)))))
		{
			fs = ((fs >= 3) ? 1 : (fs + 1));
			Theme.Scale = fs;
			_fontScale.Value = fs;
			SaveToggle();
			_status = L10n.F("st.fontsize", fs);
			Log(_status);
		}
		GUILayout.Space(Theme.S(14f));
		stripUsed += Theme.S(14f);
		StripRow(LabW(L10n.T("ui.quality")));
		GUILayout.Label(L10n.T("ui.quality"), GUILayout.Width(LabW(L10n.T("ui.quality"))));
		for (int num2 = 3; num2 >= 0; num2--)
		{
			bool flag3 = Quality == num2;
			string qn = QualityName(num2);
			StripRow(BtnW(qn));
			if (GUILayout.Toggle(flag3, " " + qn + " ", flag3 ? Theme.SegOn : Theme.SegOff, GUILayout.Width(BtnW(qn))) && !flag3)
			{
				SetQuality(num2);
			}
		}
		GUILayout.FlexibleSpace();
		GUILayout.EndHorizontal();
		// ── 단체방 패널(맨 위 [단체방] 버튼): 새 단체방 만들기 + 기존 방 목록 입장 (커피모드식) ──
		if (_groupPicker)
		{
			GUILayout.BeginVertical();
			if (GUILayout.Button(L10n.T("ui.group_new"), Theme.Primary, GUILayout.Height(Theme.S(26f))))
			{
				_groupPicker = false;
				_newRoomSel.Clear();
				_newRoomSearch = string.Empty;
				_newRoomScroll = Vector2.zero;
				if (_current != null && !string.IsNullOrEmpty(_current.Id))
				{
					_newRoomSel.Add(_current.Id + "\x1f" + _current.Name);
				}
				_newRoomPicker = true;
			}
			List<string> rooms = ListRooms();
			for (int ri = 0; ri < rooms.Count && ri < 12; ri++)
			{
				if (GUILayout.Button(RoomRowLabel(rooms[ri]), GUILayout.Height(Theme.S(24f))))
				{
					_groupPicker = false;
					EnterRoom(rooms[ri]);
				}
			}
			if (rooms.Count == 0)
			{
				GUILayout.Label(L10n.T("ui.group_empty"), Theme.Muted);
			}
			GUILayout.BeginHorizontal();
			string grpClose = L10n.T("ui.close");
			if (GUILayout.Button(grpClose, GUILayout.Width(BtnW(grpClose))))
			{
				_groupPicker = false;
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}
		if (_newRoomPicker)
		{
			GUILayout.BeginVertical();
			GUILayout.Label(L10n.F("ui.group_new_pick", _newRoomSel.Count), Theme.SegOn);
			// 선택된 인물 슬롯(8칸, 한 줄): 누른 인물이 위 칸으로 올라가고, 칸을 누르면 빠진다.
			// 칸 폭은 화면 너비 W의 1/8로 고정(ExpandWidth는 내용 길이에 따라 달라진다).
			float cellW = W / 8f;
			List<string> selOrder = new List<string>(_newRoomSel);
			GUILayout.BeginHorizontal();
			for (int slot = 0; slot < 8; slot++)
			{
				if (slot < selOrder.Count)
				{
					// 선택 키는 id + 그룹명(분할 그룹은 같은 id를 공유) — 그룹명으로 표시한다.
					string key = selOrder[slot];
					int sep = key.IndexOf('\x1f');
					string nm = key;
					if (sep >= 0)
					{
						string gid = key.Substring(0, sep);
						string gname = key.Substring(sep + 1);
						foreach (Group sg in _groups)
						{
							if (sg.Name == gname && sg.Members.Exists((PersonaCard m) => m.Id == gid))
							{
								nm = GroupDisplayName(sg);
								break;
							}
						}
					}
					if (GUILayout.Button(nm + "  ✕", Theme.SegOn, GUILayout.Width(cellW), GUILayout.Height(Theme.S(28f))))
					{
						_newRoomSel.Remove(selOrder[slot]);
					}
				}
				else
				{
					GUILayout.Button("—", Theme.SegOff, GUILayout.Width(cellW), GUILayout.Height(Theme.S(28f)));
				}
			}
			GUILayout.EndHorizontal();
			// 인물 검색(300명 전수 스크롤 대신 이름·id로 좁혀서 선택)
			GUI.SetNextControlName("lomchat_newroom_search");
			_newRoomSearch = GUILayout.TextField(_newRoomSearch ?? string.Empty, GUILayout.Height(Theme.S(24f)));
			Rect searchRect = GUILayoutUtility.GetLastRect();
			if (string.IsNullOrEmpty(_newRoomSearch) && GUI.GetNameOfFocusedControl() != "lomchat_newroom_search" && Event.current.type == EventType.Repaint)
			{
				GUI.Label(new Rect(searchRect.x + Theme.S(8f), searchRect.y + Theme.S(4f), searchRect.width - Theme.S(16f), searchRect.height), L10n.T("ui.search"), Theme.Muted);
			}
			_newRoomScroll = GUILayout.BeginScrollView(_newRoomScroll, GUILayout.Height(Theme.S(180f)));
			List<Group> pickGroups = new List<Group>();
			foreach (Group pg in _groups)
			{
				PersonaCard rep = pg.Rep;
				string selKey = (rep != null) ? rep.Id + "\x1f" + pg.Name : null;
				if (rep == null || string.IsNullOrEmpty(rep.Id) || (selKey != null && _newRoomSel.Contains(selKey)))
				{
					continue;
				}
				if (!string.IsNullOrEmpty(_newRoomSearch))
				{
					bool hit = pg.Name.IndexOf(_newRoomSearch, StringComparison.OrdinalIgnoreCase) >= 0
						|| GroupDisplayName(pg).IndexOf(_newRoomSearch, StringComparison.OrdinalIgnoreCase) >= 0
						|| (rep.Name != null && rep.Name.IndexOf(_newRoomSearch, StringComparison.OrdinalIgnoreCase) >= 0)
						|| rep.Id.IndexOf(_newRoomSearch, StringComparison.OrdinalIgnoreCase) >= 0;
					if (!hit)
					{
						string cn;
						if (_pack.CnNames.TryGetValue(rep.Id, out cn) && cn != null && cn.IndexOf(_newRoomSearch, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
						}
					}
					if (!hit)
					{
						continue;
					}
				}
				pickGroups.Add(pg);
			}
			for (int ri = 0; ri < pickGroups.Count; ri += 8)
			{
				GUILayout.BeginHorizontal();
				for (int ci = ri; ci < pickGroups.Count && ci < ri + 8; ci++)
				{
					PersonaCard rep = pickGroups[ci].Rep;
					string label = GroupDisplayName(pickGroups[ci]);
					if (GUILayout.Button(label, GUILayout.Width(cellW), GUILayout.Height(Theme.S(26f))))
					{
						if (_newRoomSel.Count < 8)
						{
							_newRoomSel.Add(rep.Id + "\x1f" + pickGroups[ci].Name);
						}
						else
						{
							_status = L10n.T("ui.group_pick_max");
						}
					}
				}
				GUILayout.EndHorizontal();
			}
			GUILayout.EndScrollView();
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(L10n.T("ui.group_create"), Theme.Primary, GUILayout.Width(Theme.S(150f)), GUILayout.Height(Theme.S(26f))))
			{
				CreateGroupFromSelection();
			}
			if (GUILayout.Button(L10n.T("ui.close"), GUILayout.Width(Theme.S(80f))))
			{
				_newRoomPicker = false;
				_branchToGroupCut = -1; // 분기 취소 — 현재 대화는 그대로 둔다
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}
		if (_groupMode || _groupChat.Count > 0)
		{
			GUILayout.BeginHorizontal();
			if (_groupMode && _groupChat.Count > 0)
			{
				GUILayout.Label(L10n.F("ui.group_bar", _groupChat.Count) + ((_groupChat.Count > 4) ? L10n.T("ui.group_heavy") : string.Empty), Theme.SegOn);
				for (int gi2 = 0; gi2 < _groupChat.Count; gi2++)
				{
					PersonaCard gm = _groupChat[gi2];
					string gName = (gm != null) ? TextSource.CharacterName(gm.Id, gm.Name) : "?";
					string gLabel = gName + ((gm == _current) ? " ★" : string.Empty) + " ✕";
					if (GUILayout.Button(gLabel, Theme.Primary, GUILayout.Height(Theme.S(24f))) && gm != null)
					{
						RemoveGroupMember(gm);
					}
				}
				bool subOn = _subAgents.Value; // 0.59.1 — 서브에이전트 단체 모드 토글
				string subLabel = L10n.T("grp.subagent");
				if (GUILayout.Toggle(subOn, subLabel, (subOn ? Theme.SegOn : GUI.skin.button), GUILayout.Height(Theme.S(24f))) != subOn)
				{
					if (!subOn)
					{
						_subNotice = true; // 0.59.1 — 이 기능 진입 안내문(성능 조건·동작 방식)을 먼저 보여 준다
					}
					else
					{
						_subAgents.Value = true;
						SaveToggle();
					}
				}
				if (GUILayout.Button(L10n.T("ui.group_end"), GUILayout.Height(Theme.S(24f))))
				{
					LeaveGroupChat();
				}
			}
			else if (_groupChat.Count > 0)
			{
				GUILayout.Label(L10n.F("ui.group_waiting", _groupChat.Count), Theme.Muted);
			}
			GUILayout.EndHorizontal();
		}
		// 0.59.1 — 서브에이전트 «진입 안내문» (첫 켜기 때만, [켜기]/[끄기] 선택)
		if (_subNotice)
		{
			GUILayout.BeginVertical();
			GUILayout.Label(L10n.T("grp.subagent"), Theme.Muted);
			GUILayout.Label(L10n.T("grp.subagent_notice"), Theme.Muted);
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(L10n.T("grp.subagent_ok"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("grp.subagent_ok")))))
			{
				_subNotice = false;
				_subAgents.Value = true;
				SaveToggle();
			}
			if (GUILayout.Button(L10n.T("ui.close"), GUILayout.Width(BtnW(L10n.T("ui.close")))))
			{
				_subNotice = false; // 끔 — 예전 «한 번에 돌아가며» 답변
			}
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}
		float colW = Mathf.Min(Theme.S(168f), W * 0.195f);
		// 세 열 컨테이너 높이를 고정 → 각 열의 확장 요소가 이 높이로 맞춰져 이름표·표정줄·닫기줄 바닥이 항상 같은 선 (글자 배율 무관).
		float colsH = Mathf.Max(Theme.S(200f), H - Theme.S(90f));
		GUILayout.BeginHorizontal(GUILayout.Height(colsH));
		// ── 왼쪽: 인물 목록 + 하단 이름표(커피모드의 ◀이름▶ 빨간 배지) ──
		GUILayout.BeginVertical(GUILayout.Width(colW));
		string[] cats = new string[4] { L10n.T("ui.cat_all"), L10n.T("ui.cat_lovers"), L10n.T("ui.cat_ids"), L10n.T("ui.cat_noname") };
		float segW = (colW - Theme.S(10f)) / 4f;
		GUILayout.BeginHorizontal();
		for (int cf = 0; cf < 4; cf++)
		{
			bool con = _groupFilter == cf;
			if (GUILayout.Toggle(con, cats[cf], con ? Theme.SegOn : Theme.SegOff, GUILayout.Width(segW)) && !con)
			{
				_groupFilter = cf;
			}
		}
		GUILayout.EndHorizontal();
		List<Group> shown = ShownGroups();
		if (!IsRelease) // 배포판에는 인물 원자료 수(«인물 N · 원자료 조각 N»)를 숨긴다.
		{
			GUILayout.Label(L10n.F("ui.people_count", shown.Count, _pack.People.Count), Theme.Muted);
		}
		GUI.SetNextControlName("lomchat_filter");
		_filter = GUILayout.TextField(_filter ?? string.Empty, GUILayout.Width(colW - Theme.S(14f)));
		Rect filterRect = GUILayoutUtility.GetLastRect();
		if (string.IsNullOrEmpty(_filter) && GUI.GetNameOfFocusedControl() != "lomchat_filter" && Event.current.type == EventType.Repaint)
		{
			GUI.Label(new Rect(filterRect.x + Theme.S(8f), filterRect.y + Theme.S(4f), filterRect.width - Theme.S(16f), filterRect.height), L10n.T("ui.search"), Theme.Muted);
		}
		// 목록 스크롤은 남은 높이 전체 사용 → 아래 이름표 줄이 창 바닥에 정렬(글자 배율과 무관).
		_peopleScroll = GUILayout.BeginScrollView(_peopleScroll, GUILayout.Width(colW - Theme.S(8f)), GUILayout.ExpandHeight(true));
		int num = 0;
		foreach (Group g in shown)
		{
			if (num >= 400)
			{
				break;
			}
			num++;
			bool flag2 = g == _currentGroup;
			string dispName = GroupDisplayName(g);
			if (Lang.Cur != Lang.Ko && TextSource.HasHangul(dispName) && _badDrawLog.Add(g.Name + "|" + Lang.Cur))
			{
				Log("[그릴시점미해석] 그룹=" + g.Name + " 표시=" + dispName + " Rep=" + ((g.Rep != null) ? g.Rep.Id : "<null>") + " BaseId=" + (g.BaseId ?? "<null>") + " 멤버=" + string.Join(",", g.Members.ConvertAll((PersonaCard m) => m.Id).ToArray()));
			}
			string text2 = IsRelease ? dispName : dispName + ((g.Members.Count > 1) ? (" ×" + g.Members.Count) : string.Empty) + ((g.LinesTotal <= 0) ? string.Empty : ("  ·" + L10n.T("ui.line_word") + g.LinesTotal)); // 배포판: 이름만
			if (GUILayout.Toggle(flag2, text2, flag2 ? Theme.SegOn : GUI.skin.button, GUILayout.Width(colW - Theme.S(24f))) && !flag2)
			{
				SelectGroup(g);
			}
		}
		if (num == 0)
		{
			GUILayout.Label(L10n.T("ui.none"), Theme.Muted);
		}
		GUILayout.EndScrollView();
		GUILayout.BeginHorizontal(GUILayout.Height(Theme.S(32f)));
		if (GUILayout.Button("◀", Theme.Primary, GUILayout.Width(Theme.S(34f)), GUILayout.Height(Theme.S(30f))))
		{
			CyclePersona(-1);
		}
		GUILayout.Label((_current != null) ? PersonaLabel(_current) : L10n.T("ui.pick_person"), Theme.NamePlate, GUILayout.Height(Theme.S(30f)));
		if (GUILayout.Button("▶", Theme.Primary, GUILayout.Width(Theme.S(34f)), GUILayout.Height(Theme.S(30f))))
		{
			CyclePersona(1);
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
		// ── 오른쪽 전체(초상화+채팅) 위의 제목·동작 버튼줄 ──
		// 0.60.111 — 버튼줄을 초상화 부분까지 넓게 쓰고, 폭을 넘으면 다음 줄로 내린다(3배 확대에서 잘림 방지).
		GUILayout.BeginVertical();
		string headerNick = ((_current != null) ? PackLoader.TitleFor(_current.Id, _current.Title) : string.Empty); // 언어별 별호·칭호(탈백유란/夺魄幽兰 등)
		string headerTitle = ((_current != null) ? PersonaLabel(_current) : "LOMChat") + ((!string.IsNullOrEmpty(headerNick)) ? (" — " + headerNick) : string.Empty) + ("  v" + PluginVersion);
		GUILayout.BeginHorizontal();
		GUILayout.Label(headerTitle, Theme.Name);
		GUILayout.FlexibleSpace();
		GUILayout.Label(HeaderAiStatus(), Theme.Muted);
		GUILayout.EndHorizontal();
		float headerAvail = Mathf.Max(Theme.S(200f), W - colW - Theme.S(12f));
		GUILayout.BeginHorizontal();
		float actUsed = 0f;
		void ActRow(float w)
		{
			if (actUsed > 0f && actUsed + w > headerAvail)
			{
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				actUsed = 0f;
			}
			actUsed += w;
		}
		// 컨텍스트·프롬프트 토큰 표시 제거 — 자동 압축 + 장기 기억으로 저장되므로 화면에 띄우지 않는다.
		GUI.enabled = _current != null && !_busy;
		string newChatLabel = L10n.T("ui.new_chat");
		float newChatW = BtnW(newChatLabel);
		ActRow(newChatW);
		if (GUILayout.Button(newChatLabel, GUILayout.Width(newChatW)))
		{
			NewChat();
		}
		string pastLabel = L10n.T("ui.past") + (_showPast ? " ✕" : string.Empty);
		float pastW = BtnW(pastLabel);
		ActRow(pastW);
		if (GUILayout.Button(pastLabel, GUILayout.Width(pastW)))
		{
			_showPast = !_showPast;
			_pastList = null; // 열 때마다 최신 파일 목록으로 다시 채움
		}
		string exportLabel = L10n.T("ui.export");
		float exportW = BtnW(exportLabel);
		ActRow(exportW);
		if (GUILayout.Button(exportLabel, GUILayout.Width(exportW)))
		{
			ExportChat();
		}
		string groupLabel = (_current != null && _groupChat.Contains(_current)) ? (L10n.T("ui.group") + " " + _groupChat.Count + " ✕") : ((_groupChat.Count > 0) ? (L10n.T("ui.group_add") + " " + _groupChat.Count) : L10n.T("ui.group_add"));
		float groupW = BtnW(groupLabel);
		ActRow(groupW);
		if (GUILayout.Button(groupLabel, GUILayout.Width(groupW)))
		{
			ToggleGroupChat();
		}
		string delLabel = L10n.T("ui.del_conv");
		float delW = BtnW(delLabel);
		ActRow(delW);
		if (GUILayout.Button(delLabel, GUILayout.Width(delW)))
		{
			DeleteConversation();
		}
		GUI.enabled = true;
		string aiLabel = L10n.T("ui.ai") + ((_tab == 1) ? " ✕" : string.Empty);
		float aiW = BtnW(aiLabel);
		ActRow(aiW);
		if (GUILayout.Button(aiLabel, (_tab == 1) ? Theme.SegOn : GUI.skin.button, GUILayout.Width(aiW)))
		{
			_tab = ((_tab == 1) ? 0 : 1);
		}
		// 0.60.83 — 다른 상단 버튼(AI 설정 등)과 같은 버튼 형식으로: 활성일 때 ✕ 표시 + SegOn.
		string studioLabel = L10n.T("ui.studio") + (_showStudio ? " ✕" : string.Empty);
		float studioW = BtnW(studioLabel);
		ActRow(studioW);
		if (GUILayout.Button(studioLabel, _showStudio ? Theme.SegOn : GUI.skin.button, GUILayout.Width(studioW)))
		{
			_showStudio = !_showStudio;
		}
		if (!IsRelease) // 배포판은 시작 시 자동 설치되므로 기억 버튼을 없앤다.
		{
			string memLabelTop = L10n.T("ui.mem"); // 0.59.0 — 장기 기억 «초반 세팅» 화면
			float memW = BtnW(memLabelTop);
			ActRow(memW);
			if (GUILayout.Button(memLabelTop, GUILayout.Width(memW)))
			{
				_showMemory = !_showMemory;
			}
		}
		string sitLabel = L10n.T("ui.situation") + (_showNotes ? " ✕" : string.Empty); // 페르소나·상황·배경 메모 패널
		float sitW = BtnW(sitLabel);
		ActRow(sitW);
		if (GUILayout.Button(sitLabel, _showNotes ? Theme.SegOn : GUI.skin.button, GUILayout.Width(sitW)))
		{
			_showNotes = !_showNotes;
		}
		GUILayout.EndHorizontal();
		// 새 릴리스 배너 — 시작 시 백그라운드 확인 결과. 설치는 승인 후에만.
		if (_updateLatest != null)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label("새 버전 " + _updateLatest.Tag + " 이 있습니다 (현재 " + PluginVersion + ")", Theme.Name);
			GUILayout.FlexibleSpace();
			if (GUILayout.Button(_updateBusy ? "확인 중…" : "업데이트", Theme.Primary, GUILayout.Width(BtnW("업데이트"))))
			{
				_updateConfirm = true;
			}
			GUILayout.EndHorizontal();
		}
		else if (!string.IsNullOrEmpty(_updateStatus) && _updateStatus.StartsWith("업데이트 다운로드 실패"))
		{
			GUILayout.Label(_updateStatus, Theme.Muted);
		}
		if (_updateConfirm && _updateLatest != null)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label("LOMChat " + _updateLatest.Tag + " 로 업데이트합니다. 다운로드 후 게임이 재시작됩니다. 계속할까요?", _wrap);
			GUILayout.EndHorizontal();
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(_updateBusy ? "다운로드 중…" : "업데이트 설치", Theme.Primary, GUILayout.Width(BtnW("업데이트 설치"))))
			{
				InstallUpdate();
			}
			if (GUILayout.Button("나중에", GUILayout.Width(BtnW("나중에"))))
			{
				_updateConfirm = false;
			}
			GUILayout.EndHorizontal();
		}
		// ── 초상화(왼쪽) + 채팅(오른쪽) ──
		GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
		// ── 가운데: 초상화 + 표정(게임 원본 Addressables 그림) ──
		float porW = 0f;
		// 합친 그룹(염관삼살·호접쌍웅·천면인마)은 멤버 초상을 겹쳐 한 번에 보여준다(순환이 아니라 동시).
		if (_currentGroup != null && _currentGroup.Combined && _currentGroup.Members.Count > 1)
		{
			porW = Mathf.Min(Theme.S(280f), W * 0.235f);
			float step = porW * 0.45f;
			float eachW = porW * 0.6f;
			float multiW = eachW + step * (_currentGroup.Members.Count - 1);
			GUILayout.BeginVertical(GUILayout.Width(multiW));
			Rect box = GUILayoutUtility.GetRect(multiW, porW, Theme.S(80f), porW);
			if (Event.current.type == EventType.Repaint)
			{
				for (int mi = 0; mi < _currentGroup.Members.Count; mi++)
				{
					string mf = _portraits.Resolve(new List<string> { _currentGroup.Members[mi].Id }, _pack.CnNames);
					if (mf == null)
					{
						continue;
					}
					List<string> mm = _portraits.Moods(mf);
					string mmood = ((mm.Count > 0) ? mm[Portraits.DefaultMoodIndex(mm)] : "normal");
					Sprite msprite = _portraits.Get(mf, mmood);
					if ((UnityEngine.Object)(object)msprite == (UnityEngine.Object)null || (UnityEngine.Object)(object)msprite.texture == (UnityEngine.Object)null)
					{
						continue;
					}
					Texture tex = (Texture)(object)msprite.texture;
					float aspect = (float)Mathf.Max(1, msprite.rect.width) / (float)Mathf.Max(1, msprite.rect.height);
					float dh = Mathf.Min(box.height, eachW / aspect);
					float dw = dh * aspect;
					Rect r = new Rect(box.x + mi * step + (eachW - dw) * 0.5f, box.yMax - dh, dw, dh);
					GUI.DrawTexture(r, tex, ScaleMode.ScaleToFit);
				}
			}
			GUILayout.Space(Theme.S(6f));
			GUILayout.Label(_currentGroup.Name, Theme.SegOn, GUILayout.Height(Theme.S(32f)));
			GUILayout.EndVertical();
		}
		else
		{
		// 천면인마 합친 그룹(무상조사·화선아·우소매): 한 장만 내고, ◀ ▶로 인격×표정을 번갈아 보여준다(겹침 표시 아님).
		//   대표(첫 멤버)부터 시작 — 무상조사는 무념승(monk2)이 첫 항목이다.
		List<KeyValuePair<string, string>> cycleSlots = null;
		if (_currentGroup != null && _currentGroup.CycleMembers && _currentGroup.Members.Count > 1)
		{
			if (_cycleCacheTruthVersion != _portraits.TruthVersion)
			{
				_cycleCache.Clear();
				_cycleCacheTruthVersion = _portraits.TruthVersion;
			}
			string cycleKey = _currentGroup.Name + "|" + string.Join(",", _currentGroup.Members.ConvertAll((PersonaCard m) => m.Id).ToArray());
			if (!_cycleCache.TryGetValue(cycleKey, out cycleSlots))
			{
				cycleSlots = new List<KeyValuePair<string, string>>();
				foreach (PersonaCard cm in _currentGroup.Members)
				{
					// 공용 아트 설정이 있으면 그 표정들을 먼저 쓴다 — special813·813_1·813_2처럼
					//   표정 이름은 모두 normal이지만 파일(normal·normal_2·transparent_2)이 다른 경우를 놓치지 않게.
					List<string> sharedMoods = _portraits.SharedMoodsFor(cm.Id);
					string cf = _portraits.Resolve(new List<string> { cm.Id }, _pack.CnNames);
					if (cf == null)
					{
						Log("[순환초상] " + _currentGroup.Name + " · " + cm.Id + " → 폴더 없음");
						continue;
					}
					if (sharedMoods.Count > 0)
					{
						foreach (string sm in sharedMoods)
						{
							cycleSlots.Add(new KeyValuePair<string, string>(cf, sm));
						}
					}
					else
					{
						foreach (string cmMood in _portraits.Moods(cf))
						{
							cycleSlots.Add(new KeyValuePair<string, string>(cf, cmMood));
						}
					}
				}
				Log("[순환초상] " + _currentGroup.Name + " · 슬롯 " + cycleSlots.Count + "개: " + string.Join(", ", cycleSlots.ConvertAll((KeyValuePair<string, string> kv) => kv.Key + "/" + kv.Value).ToArray()));
				if (cycleSlots.Count == 0)
				{
					cycleSlots = null;
				}
				_cycleCache[cycleKey] = cycleSlots;
			}
		}
		string portraitFolder = (cycleSlots != null) ? null : PortraitFor(_currentGroup);
		if (cycleSlots != null || portraitFolder != null)
		{
			porW = Mathf.Min(Theme.S(280f), W * 0.235f);
			GUILayout.BeginVertical(GUILayout.Width(porW));
			List<string> moodList = (cycleSlots != null) ? cycleSlots.ConvertAll((KeyValuePair<string, string> kv) => kv.Value) : MoodsFor(_currentGroup, portraitFolder);
			string moodKey = (cycleSlots != null) ? ("cycle:" + _currentGroup.Name) : portraitFolder;
			if (_moodFolder != moodKey)
			{
				_moodFolder = moodKey;
				int remembered; // 0.58.18 — 그 인물이 «마지막으로 짓고 있던» 표정으로 돌아온다 (태그·수동 전환 모두 저장됨)
				_moodIdx = (_moodByFolder.TryGetValue(moodKey, out remembered) && remembered >= 0 && remembered < moodList.Count) ? remembered : 0;
			}
			if (_moodIdx >= moodList.Count)
			{
				_moodIdx = 0;
			}
			_moodByFolder[moodKey] = _moodIdx;
			string mood = ((moodList.Count > 0) ? moodList[_moodIdx] : "normal");
			Sprite sprite = (cycleSlots != null) ? _portraits.Get(cycleSlots[_moodIdx].Key, cycleSlots[_moodIdx].Value) : _portraits.Get(portraitFolder, mood);
			// 초상화 박스는 열의 남은 높이 전체를 차지 → 표정줄이 창 바닥(이름표·닫기줄 선)에 붙는다.
			Rect portraitRect = GUILayoutUtility.GetRect(porW - Theme.S(14f), porW - Theme.S(14f), Theme.S(80f), float.MaxValue);
			if (Event.current.type == EventType.Repaint && (UnityEngine.Object)(object)sprite != (UnityEngine.Object)null && (UnityEngine.Object)(object)sprite.texture != (UnityEngine.Object)null)
			{
				// 커피모드처럼 인물이 바닥에 서 있게: 비율을 지킨 그림을 박스 아래쪽에 붙인다.
				Texture texture2 = (Texture)(object)sprite.texture;
				float aspect = (float)Mathf.Max(1, sprite.rect.width) / (float)Mathf.Max(1, sprite.rect.height);
				float dw = portraitRect.width;
				float dh = dw / aspect;
				if (dh > portraitRect.height)
				{
					dh = portraitRect.height;
					dw = dh * aspect;
				}
				Rect bottomRect = new Rect(portraitRect.x + (portraitRect.width - dw) * 0.5f, portraitRect.yMax - dh, dw, dh);
				GUI.DrawTexture(bottomRect, texture2, ScaleMode.ScaleToFit);
			}
			GUILayout.Space(Theme.S(6f));
			GUILayout.BeginHorizontal(GUILayout.Width(porW), GUILayout.Height(Theme.S(32f)));
			GUI.enabled = moodList.Count > 1;
			GUILayout.FlexibleSpace();
			if (GUILayout.Button("◀", Theme.Primary, GUILayout.Width(Theme.S(34f)), GUILayout.Height(Theme.S(30f))) && moodList.Count > 1)
			{
				_moodIdx = (_moodIdx - 1 + moodList.Count) % moodList.Count;
			}
			string moodShort = ((mood.Length > 12) ? (mood.Substring(0, 12) + "…") : mood);
			GUILayout.Label(L10n.F("ui.mood", moodShort), Theme.SegOn, GUILayout.Height(Theme.S(30f)));
			if (GUILayout.Button("▶", Theme.Primary, GUILayout.Width(Theme.S(34f)), GUILayout.Height(Theme.S(30f))) && moodList.Count > 1)
			{
				_moodIdx = (_moodIdx + 1) % moodList.Count;
			}
			GUILayout.FlexibleSpace();
			GUI.enabled = true;
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}
		}
		// ── 오른쪽: 채팅 · 입력 · 도구줄 (제목·동작 버튼줄은 초상화 위 전체 폭 줄에 있음) ──
		GUILayout.BeginVertical();
		// ── 채팅 영역: 말풍선 (사용자 오른쪽 진한 종잇조각, 인물 왼쪽 밝은 조가) ──
		// 남은 높이 전체를 쓰도록 확장 → 입력줄·닫기줄이 세 열 바닥(이름표/표정줄 선)에 정렬. 로그/메모/프롬프트가 열리면 채팅이 자동으로 줄어듦.
		_chatScroll = GUILayout.BeginScrollView(_chatScroll, GUILayout.ExpandHeight(true));
		float maxW = Mathf.Max(Theme.S(120f), W - colW - porW - Theme.S(120f));
		for (int l = 0; l < _history.Count; l++)
		{
			ChatMsg chatMsg = _history[l];
			if (!(chatMsg.Role == "system"))
			{
				if (!(chatMsg.Role == "user"))
				{
					bool isLastAns = !_busy && chatMsg.Role == "assistant" && l == LastAssistantIndex();
					if (_editIdx == l)
					{
						GUILayout.Label(L10n.T("ui.edit_hint"), Theme.Name);
						_editText = GUILayout.TextArea(_editText ?? string.Empty, GUILayout.Height(Theme.S(90f)), GUILayout.MaxWidth(maxW));
						GUILayout.BeginHorizontal();
						string saveLabel = L10n.T("ui.save");
						if (GUILayout.Button(saveLabel, Theme.Primary, GUILayout.Width(BtnW(saveLabel))))
						{
							chatMsg.Content = _editText;
							_sessions.Save(ActiveKey(), _history);
							_editIdx = -1;
							_status = L10n.T("st.answer_saved");
						}
						string cancelLabel = L10n.T("ui.cancel");
						if (GUILayout.Button(cancelLabel, GUILayout.Width(BtnW(cancelLabel))))
						{
							_editIdx = -1;
						}
						GUILayout.EndHorizontal();
					}
					else if (_groupMode && _groupChat.Count > 1)
					{
						DrawGroupMessage(chatMsg.Content, maxW);
					}
					else
					{
						GUILayout.Label((_current != null) ? PersonaLabel(_current) : L10n.T("ui.helper"), Theme.Name);
						// 말풍선 폭에서 오른쪽 버튼(복사·분기·단체방) 폭을 먼저 빼 둔다 — 화면 밖으로 넘치지 않게.
						float btnSpace = BtnW(L10n.T("ui.copy")) + BtnW(L10n.T("ui.branch")) + BtnW(L10n.T("ui.group_branch")) + Theme.S(24f);
						GUILayout.BeginHorizontal();
						GUILayout.Label(chatMsg.Content, Theme.BubbleBot, GUILayout.Width(Theme.BubbleWidth(chatMsg.Content, Theme.BubbleBot, user: false, Mathf.Max(Theme.S(120f), maxW - btnSpace))));
						string copyLabel = L10n.T("ui.copy");
						if (GUILayout.Button(copyLabel, GUILayout.Width(BtnW(copyLabel))))
						{
							GUIUtility.systemCopyBuffer = chatMsg.Content;
							_status = L10n.T("st.answer_copied");
						}
						string branchLabel = L10n.T("ui.branch");
						if (GUILayout.Button(branchLabel, GUILayout.Width(BtnW(branchLabel))))
						{
							BranchFrom(l);
						}
						string gBranchLabel = L10n.T("ui.group_branch");
						if (GUILayout.Button(gBranchLabel, GUILayout.Width(BtnW(gBranchLabel))))
						{
							OpenGroupPickerFromBranch(l);
						}
						GUILayout.FlexibleSpace();
						GUILayout.EndHorizontal();
					}
					if (isLastAns && _editIdx != l)
					{
						GUILayout.BeginHorizontal();
						GUILayout.Space(Theme.S(8f));
						string regenLabel = L10n.T("ui.regen");
						if (GUILayout.Button(regenLabel, GUILayout.Width(BtnW(regenLabel))))
						{
							RegenerateLast();
						}
						string editLabel = L10n.T("ui.edit");
						if (GUILayout.Button(editLabel, GUILayout.Width(BtnW(editLabel))))
						{
							_editIdx = l;
							_editText = chatMsg.Content;
						}
						GUILayout.EndHorizontal();
					}
				}
				else
				{
					float btnSpace = BtnW(L10n.T("ui.copy")) + BtnW(L10n.T("ui.branch")) + BtnW(L10n.T("ui.group_branch")) + Theme.S(24f);
					GUILayout.BeginHorizontal();
					GUILayout.FlexibleSpace();
					string copyLabel2 = L10n.T("ui.copy");
					if (GUILayout.Button(copyLabel2, GUILayout.Width(BtnW(copyLabel2))))
					{
						GUIUtility.systemCopyBuffer = chatMsg.Content;
						_status = L10n.T("st.my_copied");
					}
					string branchLabel2 = L10n.T("ui.branch");
					if (GUILayout.Button(branchLabel2, GUILayout.Width(BtnW(branchLabel2))))
					{
						BranchFrom(l);
					}
					string gBranchLabel2 = L10n.T("ui.group_branch");
					if (GUILayout.Button(gBranchLabel2, GUILayout.Width(BtnW(gBranchLabel2))))
					{
						OpenGroupPickerFromBranch(l);
					}
					GUILayout.Label(chatMsg.Content, Theme.BubbleUser, GUILayout.Width(Theme.BubbleWidth(chatMsg.Content, Theme.BubbleUser, user: true, Mathf.Min(maxW * 0.78f, Mathf.Max(Theme.S(120f), maxW - btnSpace)))));
					GUILayout.EndHorizontal();
				}
			}
		}
		if (_busy)
		{
			string dots = new string('·', 1 + (int)(Time.realtimeSinceStartup * 2.5f) % 3);
			GUILayout.Label(L10n.F("ui.thinking", (_current != null) ? PersonaLabel(_current) : "AI") + dots, Theme.Name);
		}
		else if (_history.Count == 0)
		{
			GUILayout.Space(Theme.S(12f));
			GUILayout.Label((_current != null) ? L10n.T("ui.ask_hint") : L10n.T("ui.pick_first"), Theme.Muted);
			foreach (string starter in LocalizedStarters())
			{
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(starter, GUILayout.Width(TextWidth(starter) + Theme.S(24f))) && _current != null)
				{
					_input = starter;
					Send();
				}
				GUILayout.FlexibleSpace();
				GUILayout.EndHorizontal();
				GUILayout.Space(Theme.S(4f));
			}
		}
		GUILayout.EndScrollView();
		// ── 입력줄: 여러 줄 + Enter 전송(Shift+Enter 줄바꿈) · 오른쪽 큰 전송 버튼 ──
		GUILayout.BeginHorizontal();
		Event current = Event.current;
		bool enterPressed = false;
		if (current != null && current.type == EventType.KeyDown && (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter) && !current.shift && _aiInputId != 0 && GUIUtility.keyboardControl == _aiInputId)
		{
			enterPressed = true;
			current.Use();
		}
		GUI.SetNextControlName("lomchat_input");
		// maxlen 4000 — 예전 25자 상한 때문에 긴 질문 입력이 막혔다(0.53.9). 프롬프트 예산은 별도로 트림한다.
		_input = GUILayout.TextArea(_input ?? string.Empty, 4000, GUILayout.Height(Theme.S(40f)));
		Rect inputRect = GUILayoutUtility.GetLastRect();
		if (GUI.GetNameOfFocusedControl() == "lomchat_input")
		{
			_aiInputId = GUIUtility.keyboardControl;
		}
		bool canSend = !_busy && _current != null && !string.IsNullOrEmpty(_input.Trim());
		if (canSend && enterPressed)
		{
			Send();
		}
		bool autoOn2 = _autoRun; // 0.59.1 — 자동 진행 토글(전송 버튼 양옆)
		string autoLabel2 = L10n.T("ui.autorun");
		if (GUILayout.Toggle(autoOn2, autoLabel2, (autoOn2 ? Theme.SegOn : GUI.skin.button), GUILayout.Width(BtnW(autoLabel2)), GUILayout.Height(Theme.S(40f))) != autoOn2)
		{
			_autoRun = !autoOn2;
			_autoRounds = 0;
			_autoNextAt = 0.0;
			_status = (_autoRun ? L10n.T("st.auto_on") : L10n.T("st.auto_off"));
			Log(_status);
		}
		GUI.enabled = canSend;
		string sendLabel = L10n.T("ui.send");
		if (GUILayout.Button(sendLabel, Theme.Primary, GUILayout.Width(BtnW(sendLabel)), GUILayout.Height(Theme.S(40f))))
		{
			Send();
		}
		GUI.enabled = true;
		GUILayout.EndHorizontal();
		if (string.IsNullOrEmpty(_input) && GUI.GetNameOfFocusedControl() != "lomchat_input" && current != null && current.type == EventType.Repaint)
		{
			GUI.Label(new Rect(inputRect.x + Theme.S(10f), inputRect.y + Theme.S(8f), inputRect.width - Theme.S(20f), Theme.S(30f)), L10n.T("ui.input_hint"), Theme.Muted);
		}
		// ── 아래 도구줄 + 상태 한 줄(오른쪽) ──
		GUILayout.BeginHorizontal();
		string closeLabel = L10n.T("ui.close");
		if (GUILayout.Button(closeLabel, GUILayout.Width(BtnW(closeLabel))))
		{
			_showWindow = false;
		}
		if (!IsRelease) // 배포판에는 개발 전용(프롬프트 보기·로그) 토글을 숨긴다.
		{
			_showPrompt = GUILayout.Toggle(_showPrompt, L10n.T("ui.tab_prompt"), GUILayout.Width(BtnW(L10n.T("ui.tab_prompt").Trim())));
			_showLog = GUILayout.Toggle(_showLog, L10n.T("ui.tab_log"), GUILayout.Width(BtnW(L10n.T("ui.tab_log").Trim())));
		}
		// 메모·창작 지원·기억·자동은 위로/전송 옆으로 옮겼다.
		if (!IsRelease) // 배포판에는 팩 다시·자료 추출(개발·설치 도구)을 숨긴다.
		{
			string reloadLabel = L10n.T("ui.reload_pack");
			if (GUILayout.Button(reloadLabel, GUILayout.Width(BtnW(reloadLabel))))
			{
				ReloadPack();
			}
			string extractLabel = L10n.T("ui.extract");
			GUI.enabled = !_extractBusy;
			if (GUILayout.Button(extractLabel, GUILayout.Width(BtnW(extractLabel))))
			{
				BeginExtract();
			}
			GUI.enabled = true;
		}
		GUILayout.FlexibleSpace();
		GUILayout.Label(Short(_status), Theme.Muted);
		GUILayout.EndHorizontal();
		// 0.59.0 — 장기 기억이 아직 준비되지 않은 첫 화면이면 «초반 세팅» 안내를 한 번 띄운다(건너뛰면 다시 물리지 않음).
		if (!_memFirstAsk && _memoryEnabled.Value && !MemoryStore.IsReady)
		{
			_memFirstAsk = true;
			_showMemory = true;
			_memConfirm = true;
		}
		if (_showMemory)
		{
			DrawMemoryPanel();
		}
		if (_showNotes)
		{
			DrawNotes();
		}
		DrawLogAndPrompt();
		if (_showPast)
		{
			DrawPastList();
		}
		// 0.60.6 — «창작 지원»은 여기서 인라인으로 펼치지 않고 전체화면(DrawWindow의 분기)으로 전환한다.
		GUILayout.EndVertical(); // 채팅 열
		GUILayout.EndHorizontal(); // 초상화+채팅
		GUILayout.EndVertical(); // 제목·버튼줄 위 전체 폭 열
		GUILayout.EndHorizontal(); // colsH
	}

	private void CyclePersona(int dir)
	{
		List<Group> shown = ShownGroups();
		if (shown.Count == 0)
		{
			return;
		}
		int idx = (_currentGroup != null) ? shown.IndexOf(_currentGroup) : ((dir > 0) ? (-1) : 0);
		idx = ((idx < 0) ? ((dir > 0) ? 0 : (shown.Count - 1)) : ((idx + dir + shown.Count) % shown.Count));
		SelectGroup(shown[idx]);
	}

	private void CopyPackIndependent()
	{
		if (_copyBusy)
		{
			_status = string.Empty;
			return;
		}
		string src = _pack.Root;
		string dst = Path.Combine(Paths.ConfigPath, "LOMChat", "pack");
		if (string.IsNullOrEmpty(src) || !Directory.Exists(src))
		{
			_status = string.Empty;
			return;
		}
		if (string.Equals(Path.GetFullPath(src).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(dst).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
		{
			_status = string.Empty;
			return;
		}
		_copyBusy = true;
		_status = string.Empty;
		Thread thread = new Thread(delegate()
		{
			string msg;
			try
			{
				int num = CopyDirRecursively(src, dst);
				msg = "독립 팩 완료 (" + num + "개 파일 → config\\LOMChat\\pack). 이제 LOMChat은 자체 팩으로 동작합니다.";
			}
			catch (Exception ex)
			{
				msg = "팩 복사 실패: " + ex.Message;
			}
			lock (_lock)
			{
				_copyMsg = msg;
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private static int CopyDirRecursively(string src, string dst)
	{
		Directory.CreateDirectory(dst);
		int num = 0;
		string[] files = Directory.GetFiles(src);
		for (int i = 0; i < files.Length; i++)
		{
			string path = Path.Combine(dst, Path.GetFileName(files[i]));
			if (!File.Exists(path) || new FileInfo(path).Length != new FileInfo(files[i]).Length)
			{
				File.Copy(files[i], path, overwrite: true);
				num++;
			}
		}
		string[] directories = Directory.GetDirectories(src);
		for (int j = 0; j < directories.Length; j++)
		{
			num += CopyDirRecursively(directories[j], Path.Combine(dst, Path.GetFileName(directories[j])));
		}
		return num;
	}

	private void NewChat()
	{
		if (_current != null)
		{
			_sessions.StartNew(ActiveKey()); // 지금까지만 파일로 남고, 다음 저장부터 새 <인물__시각>.json에 이어 붙는다 — 지난 대화는 절대 교체되지 않음
			// 세션 종료 improve(cognee) — 방금 끝난 대화의 사실이 모델보다 새로우면 Mental Model 재생성.
			if (_memoryEnabled != null && _memoryEnabled.Value)
			{
				string key = ActiveKey();
				Thread imp = new Thread((ThreadStart)delegate
				{
					try
					{
						LlmClient c = BuildClient(useEdit: false);
						MemoryStore.ImproveOnSessionEnd(key, delegate(string sys, string usr)
						{
							return c.Send(new List<ChatMsg>
							{
								new ChatMsg("system", sys),
								new ChatMsg("user", usr)
							});
						});
					}
					catch
					{
					}
				});
				imp.IsBackground = true;
				imp.Start();
			}
		}
		_history.Clear();
		_systemPrompt = string.Empty;
		_noteStory = string.Empty;
		_editIdx = -1;
		_pastList = null;
		_status = L10n.T("st.new_chat");
	}

	// [지난 대화] 패널 — 이 인물(또는 방)의 모든 저장 대화를 최신순으로 띄운다.
	// 행을 누르면 그 대화를 창에 올린다(지금 대화도 자기 파일에 먼저 저장 — 아무것도 안 사라진다). '지우기'는 그 파일만 삭제.
	private void DrawPastList()
	{
		if (_current == null)
		{
			return;
		}
		string key = ActiveKey();
		if (_pastList == null || _pastFor != key)
		{
			_pastFor = key;
			_pastList = _sessions.ListConversations(key);
		}
		List<SessionStore.ConversationInfo> rows = _pastList; // 그리는 중 목록이 바뀌어도 이 프레임은 안전하게 훑는다
		GUILayout.BeginVertical();
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.F("ui.past_title", rows.Count), Theme.Name);
		GUILayout.FlexibleSpace();
		string pastClose = L10n.T("ui.close_x");
		if (GUILayout.Button(pastClose, GUILayout.Width(BtnW(pastClose))))
		{
			_showPast = false;
		}
		GUILayout.EndHorizontal();
		if (rows.Count == 0)
		{
			GUILayout.Label(L10n.T("ui.past_empty"), Theme.Muted);
			GUILayout.EndVertical();
			return;
		}
		_pastScroll = GUILayout.BeginScrollView(_pastScroll, GUILayout.Height(Theme.S(240f)));
		for (int pi = 0; pi < rows.Count; pi++)
		{
			SessionStore.ConversationInfo ci = rows[pi];
			bool isCurrent = _sessions.IsCurrent(key, ci.Stamp);
			string stampLabel = ((ci.Stamp.Length == 0) ? L10n.T("ui.old_format") : (ci.Mtime.ToString("MM-dd HH:mm")));
			string head = "\"" + ((ci.FirstUser.Length > 0) ? ci.FirstUser : L10n.T("ui.no_first")) + "\"";
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(stampLabel + " · " + head + " · " + L10n.F("ui.past_msgs", ci.Count) + (isCurrent ? L10n.T("ui.past_now") : ""), GUILayout.MinWidth(Theme.S(320f))))
			{
				_sessions.Save(key, _history); // 지금 대화를 자기 파일에 먼저 남기고 이동
				_history = _sessions.LoadStamp(key, ci.Stamp);
				_editIdx = -1;
				_pastList = null;
				_status = L10n.F("st.past_loaded", _history.Count);
				Log(_status);
			}
			GUI.contentColor = new Color(0.95f, 0.55f, 0.5f);
			string clearLabel = L10n.T("ui.clear");
			if (GUILayout.Button(clearLabel, GUILayout.Width(BtnW(clearLabel))))
			{
				bool wasCurrent = isCurrent;
				_sessions.DeleteStamp(key, ci.Stamp);
				_pastList = null;
				if (wasCurrent)
				{
					_history.Clear();
				}
				_status = L10n.T("st.past_deleted");
				Log(_status);
			}
			GUI.contentColor = Color.white;
			GUILayout.EndHorizontal();
		}
		GUILayout.EndScrollView();
		GUILayout.EndVertical();
	}

	private void DeleteConversation()
	{
		if (_current == null)
		{
			return;
		}
		_history.Clear();
		_systemPrompt = string.Empty;
		bool deleted = _sessions.DeleteCurrent(ActiveKey()); // «지금 이 대화» 파일만 삭제 — 다른 지난 대화는 건드리지 않음
		_pastList = null;
		_status = (deleted ? "이 대화 삭제 — 다른 지난 대화는 [지난 대화]에 그대로 남습니다" : "창만 비움 — 아직 저장본이 없는 대화입니다");
		Log(_status);
	}

	private string GroupKey()
	{
		List<string> ids = new List<string>();
		for (int i = 0; i < _groupChat.Count; i++)
		{
			if (_groupChat[i] != null)
			{
				ids.Add(_groupChat[i].Id);
			}
		}
		ids.Sort(StringComparer.Ordinal);
		return "단체+" + string.Join(",", ids);
	}

	private string ActiveKey()
	{
		if (_groupMode && _groupChat.Count > 1)
		{
			return GroupKey();
		}
		return (_current != null) ? _current.Id : string.Empty;
	}

	private void ToggleGroupChat()
	{
		if (_current == null)
		{
			return;
		}
		int idx = _groupChat.IndexOf(_current);
		if (idx >= 0)
		{
			if (!_groupMode)
			{
				_groupChat.RemoveAt(idx);
				_status = L10n.F("st.group_removed", _groupChat.Count);
				Log(_status);
				return;
			}
			RemoveGroupMember(_current);
			return;
		}
		if (_groupChat.Count >= 8)
		{
			_status = L10n.T("st.group_max8");
			return;
		}
		AddMemberToRoom(_current);
	}

	private void AddMemberToRoom(PersonaCard m)
	{
		if (m == null || _groupChat.Contains(m))
		{
			return;
		}
		string oldKey = (_groupMode && _groupChat.Count > 1) ? GroupKey() : null;
		if (oldKey != null)
		{
			_sessions.Save(oldKey, _history);
		}
		List<ChatMsg> carry = _history;
		_groupChat.Add(m);
		string key = GroupKey();
		List<ChatMsg> loaded = _sessions.Load(key);
		if (loaded.Count == 0 && carry != null && carry.Count > 0)
		{
			loaded = new List<ChatMsg>(carry);
		}
		_history = loaded;
		_groupMode = _groupChat.Count > 1;
		_editIdx = -1;
		BuildSystem();
		_sessions.Save(key, _history);
		RememberRoom(key);
		_status = (_groupMode ? "단체방 입장 — " : "단체방 대기 — ") + _groupChat.Count + "명: " + string.Join(", ", _groupChat.ConvertAll((PersonaCard c) => c.Name));
		Log(_status);
	}

	private void RemoveGroupMember(PersonaCard m)
	{
		if (m == null || !_groupChat.Contains(m))
		{
			return;
		}
		string oldKey = (_groupMode && _groupChat.Count > 1) ? GroupKey() : null;
		if (oldKey != null)
		{
			_sessions.Save(oldKey, _history);
		}
		_groupChat.Remove(m);
		if (_groupChat.Count <= 1)
		{
			_groupMode = false;
			if (_current == null || m.Id == _current.Id)
			{
				_current = _groupChat.Count switch { > 0 => _groupChat[0], _ => null };
			}
			if (_current != null)
			{
				_history = _sessions.Load(_current.Id);
				LoadNotes(_current);
			}
			else
			{
				_history.Clear();
			}
			if (_current != null)
			{
				BuildSystem();
			}
			_status = L10n.F("st.group_left", (_current != null) ? PersonaLabel(_current) : string.Empty);
		}
		else
		{
			string newKey = GroupKey();
			List<ChatMsg> loaded = _sessions.Load(newKey);
			if (loaded.Count == 0)
			{
				loaded = new List<ChatMsg>(_history);
			}
			_history = loaded;
			if (_current != null && _groupChat.FindIndex((PersonaCard c) => c.Id == _current.Id) < 0)
			{
				_current = _groupChat[0];
				LoadNotes(_current);
			}
			BuildSystem();
			_sessions.Save(newKey, _history);
			_status = m.Name + " 퇴장 — 남은 인원 " + _groupChat.Count;
		}
		Log(_status);
	}

	private void LeaveGroupChat()
	{
		if (!_groupMode && _groupChat.Count == 0)
		{
			return;
		}
		if (_groupMode && _groupChat.Count > 1)
		{
			_sessions.Save(GroupKey(), _history);
		}
		string soloId = (_groupChat.Count > 0 && _groupChat[0] != null) ? _groupChat[0].Id : ActiveKey();
		_groupChat.Clear();
		_groupMode = false;
		if (!string.IsNullOrEmpty(soloId))
		{
			_history = _sessions.Load(soloId);
		}
		else
		{
			_history.Clear();
		}
		if (_current != null)
		{
			BuildSystem();
		}
		_status = L10n.T("st.group_ended");
		Log(_status);
	}

	private void EnterRoom(string key)
	{
		string[] ids = key.Substring(3).Split(',');
		List<PersonaCard> members = new List<PersonaCard>();
		for (int i = 0; i < ids.Length; i++)
		{
			PersonaCard c = _pack.Find(ids[i]);
			if (c != null && !members.Contains(c))
			{
				members.Add(c);
			}
		}
		if (members.Count == 0)
		{
			_status = L10n.T("st.group_nodata");
			return;
		}
		if (_groupMode && _groupChat.Count > 1)
		{
			_sessions.Save(GroupKey(), _history);
		}
		_groupChat.Clear();
		_groupChat.AddRange(members);
		_groupMode = members.Count > 1;
		List<ChatMsg> loaded = _sessions.Load(key);
		if (loaded.Count == 0 && _history.Count > 0)
		{
			loaded = new List<ChatMsg>(_history);
		}
		_history = loaded;
		if (_current == null || _groupChat.FindIndex((PersonaCard c) => c.Id == _current.Id) < 0)
		{
			_current = _groupChat[0];
			LoadNotes(_current);
		}
		_editIdx = -1;
		BuildSystem();
		_sessions.Save(key, _history);
		RememberRoom(key);
		_status = L10n.F("st.group_entered", members.Count, string.Join(", ", members.ConvertAll((PersonaCard c) => { string ln = LocalizedNameOf(c.Id); return (!string.IsNullOrEmpty(ln)) ? ln : c.Name; })));
		Log(_status);
	}

	private string RoomIndexFile()
	{
		return Path.Combine(_sessions.Dir, "_방목록.txt");
	}

	private List<string> ListRooms()
	{
		if (_roomsCache != null)
		{
			return _roomsCache;
		}
		List<string> list = new List<string>();
		try
		{
			if (File.Exists(RoomIndexFile()))
			{
				string[] arr = File.ReadAllLines(RoomIndexFile(), Encoding.UTF8);
				for (int i = 0; i < arr.Length; i++)
				{
					string t = arr[i].Trim();
					if (t.StartsWith("단체+") && !list.Contains(t))
					{
						list.Add(t);
					}
				}
			}
		}
		catch
		{
		}
		list.Sort(delegate(string a, string b)
		{
			return RoomTime(b).CompareTo(RoomTime(a));
		});
		_roomsCache = list;
		return list;
	}

	private void RememberRoom(string key)
	{
		try
		{
			if (!ListRooms().Contains(key))
			{
				File.AppendAllText(RoomIndexFile(), key + "\n", Encoding.UTF8);
				_roomsCache.Add(key);
			}
		}
		catch
		{
		}
	}

	private string RoomNames(string key)
	{
		string[] ids = key.Substring(3).Split(',');
		List<string> names = new List<string>();
		for (int i = 0; i < ids.Length && names.Count < 4; i++)
		{
			PersonaCard c = _pack.Find(ids[i]);
			names.Add((c != null) ? TextSource.CharacterName(c.Id, c.Name) : ids[i]);
		}
		string joined = string.Join(", ", names.ToArray());
		if (ids.Length > 4)
		{
			joined = joined + " +" + (ids.Length - 4);
		}
		return joined;
	}

	private void NewGroupRoom()
	{
		if (_current == null)
		{
			_status = L10n.T("ui.pick_person");
			return;
		}
		if (_groupMode && _groupChat.Count > 1)
		{
			_sessions.Save(GroupKey(), _history);
		}
		_groupChat.Clear();
		_groupChat.Add(_current);
		_groupMode = false;
		_history.Clear();
		_editIdx = -1;
		if (_current != null)
		{
			BuildSystem();
		}
		_status = L10n.T("st.group_room_new");
		Log(_status);
	}

	// 채팅 도중 분기 → 단체방: 메시지에서 단체방 버튼을 누르면 그 지점까지의 기록을 단체방으로 넘긴다.
	private int _branchToGroupCut = -1; // -1 = 분기 아님

	private void OpenGroupPickerFromBranch(int idx)
	{
		if (_busy || _current == null || idx < 0 || idx >= _history.Count)
		{
			return;
		}
		int cut = idx;
		if (_history[idx].Role != "user")
		{
			cut = -1;
			for (int j = idx - 1; j >= 0; j--)
			{
				if (_history[j].Role == "user")
				{
					cut = j;
					break;
				}
			}
			if (cut < 0)
			{
				return;
			}
		}
		_groupPicker = false;
		_newRoomSel.Clear();
		_newRoomSearch = string.Empty;
		_newRoomScroll = Vector2.zero;
		_newRoomSel.Add(_current.Id + "\x1f" + _current.Name);
		_branchToGroupCut = cut;
		_newRoomPicker = true;
	}

	private void CreateGroupFromSelection()
	{
		if (_newRoomSel.Count < 2)
		{
			_status = L10n.T("ui.group_pick_min");
			return;
		}
		if (_newRoomSel.Count > 8)
		{
			_status = L10n.T("ui.group_pick_max");
			return;
		}
		List<PersonaCard> members = new List<PersonaCard>();
		foreach (string sel in _newRoomSel)
		{
			int sep = sel.IndexOf('\x1f');
			string id = (sep >= 0) ? sel.Substring(0, sep) : sel;
			PersonaCard c = _pack.Find(id);
			if (c != null && !members.Contains(c))
			{
				members.Add(c);
			}
		}
		if (members.Count < 2)
		{
			_status = L10n.T("st.group_nodata");
			return;
		}
		if (_groupMode && _groupChat.Count > 1)
		{
			_sessions.Save(GroupKey(), _history);
		}
		_groupChat.Clear();
		_groupChat.AddRange(members);
		_groupMode = true;
		_newRoomPicker = false;
		string key = GroupKey();
		if (_branchToGroupCut >= 0)
		{
			// 대화 도중 분기: 현재 대화는 파일로 남기고, 분기 지점까지의 기록만 단체방의 새 대화로 넘긴다.
			_sessions.Save(ActiveKey(), _history);
			List<ChatMsg> branched = _history.GetRange(0, Math.Min(_branchToGroupCut, _history.Count));
			_branchToGroupCut = -1;
			_sessions.StartNew(key);
			_history = branched;
		}
		else
		{
			List<ChatMsg> loaded = _sessions.Load(key);
			if (loaded.Count == 0)
			{
				loaded = new List<ChatMsg>();
			}
			_history = loaded;
		}
		_current = _groupChat[0];
		LoadNotes(_current);
		_editIdx = -1;
		BuildSystem();
		_sessions.Save(key, _history);
		RememberRoom(key);
		_status = L10n.F("st.group_entered", members.Count, string.Join(", ", members.ConvertAll((PersonaCard c) => { string ln = LocalizedNameOf(c.Id); return (!string.IsNullOrEmpty(ln)) ? ln : c.Name; })));
		Log(_status);
	}

	private DateTime RoomTime(string key)
	{
		// 단체방 목록 정렬 — 그 키의 어떤 대화 파일이든 가장 최근 수정 시각(여러 개 저장되는 구조)
		return _sessions.LatestWrite(key);
	}

	private string RoomRowLabel(string key)
	{
		string[] ids = key.Substring(3).Split(',');
		string label = L10n.F("ui.room_row", ids.Length, RoomNames(key));
		DateTime t = RoomTime(key);
		if (t != DateTime.MinValue)
		{
			label = label + " · " + t.ToString("MM-dd HH:mm");
		}
		return label;
	}

	private string GroupRulesText()
	{
		StringBuilder groupSb = new StringBuilder();
		string n1 = null;
		string n2 = null;
		for (int gi = 0; gi < _groupChat.Count; gi++)
		{
			PersonaCard gc = _groupChat[gi];
			if (gc == null)
			{
				continue;
			}
			string gIntro = ((gc.Intro != null && gc.Intro.Count > 0) ? gc.Intro[0] : string.Empty);
			if (Lang.Cur != Lang.Ko && !string.IsNullOrEmpty(gc.Id))
			{
				string locGI = TextSource.Get("CharacterIntro0/" + gc.Id);
				if (!string.IsNullOrEmpty(locGI))
				{
					gIntro = locGI;
				}
			}
			if (gIntro.Length > 120)
			{
				gIntro = gIntro.Substring(0, 120) + "…";
			}
			groupSb.Append("- ").Append(TextSource.CharacterName(gc.Id, gc.Name));
			if (_current != null && gc.Id == _current.Id)
			{
				groupSb.Append(L10n.T("grp.main"));
			}
			if (!string.IsNullOrEmpty(gIntro))
			{
				groupSb.Append(": ").Append(gIntro);
			}
			try
			{
				List<string[]> sample = _pack.LinesMany(new List<string> { gc.Id }, 2);
				for (int sl = 0; sl < sample.Count && sl < 2; sl++)
				{
					string ln = PackLoader.Unesc(sample[sl][1]);
					if (Lang.Cur != Lang.Ko)
					{
						ln = TextSource.Get("Story/" + sample[sl][0]); // 번역 없으면 그 예시 줄 생략(섞임 방지)
						if (string.IsNullOrEmpty(ln))
						{
							continue;
						}
					}
					if (ln.Length > 60)
					{
						ln = ln.Substring(0, 60) + "…";
					}
					groupSb.Append(L10n.T("grp.tone")).Append(ln);
				}
			}
			catch
			{
			}
			groupSb.Append('\n');
			if (n1 == null)
			{
				n1 = TextSource.CharacterName(gc.Id, gc.Name);
			}
			else if (n2 == null && n1 != TextSource.CharacterName(gc.Id, gc.Name))
			{
				n2 = TextSource.CharacterName(gc.Id, gc.Name);
			}
		}
		string na = n1 ?? L10n.T("grp.personA");
		string nb = n2 ?? n1 ?? L10n.T("grp.personB");
		string example = L10n.F("grp.ex_a", na) + "\n" + L10n.F("grp.ex_b", nb);
		return L10n.T("grp.head") + groupSb.ToString()
			+ L10n.T("grp.format") + example
			+ L10n.T("grp.rule1");
	}

	private static string EnsureSpeakerPrefix(string content, List<PersonaCard> members, PersonaCard fallback)
	{
		if (string.IsNullOrEmpty(content))
		{
			return content;
		}
		string[] lines = content.Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			string t = lines[i].TrimStart(' ', '*', '「', '"', '\'', '-', '·', '\r');
			for (int j = 0; j < members.Count; j++)
			{
				PersonaCard mc = members[j];
				if (mc == null || string.IsNullOrEmpty(mc.Name))
				{
					continue;
				}
				if (t.StartsWith(mc.Name, StringComparison.Ordinal))
				{
					string after = t.Substring(mc.Name.Length).TrimStart('」', '"', '\'', ' ');
					if (after.Length > 0 && (after[0] == ':' || after[0] == '：'))
					{
						return content;
					}
				}
			}
		}
		if (fallback != null && !string.IsNullOrEmpty(fallback.Name))
		{
			return fallback.Name + ": " + content;
		}
		return content;
	}

	private int LastAssistantIndex()
	{
		for (int i = _history.Count - 1; i >= 0; i--)
		{
			if (_history[i].Role == "assistant")
			{
				return i;
			}
		}
		return -1;
	}

	private void RegenerateLast()
	{
		if (_busy || _current == null || _history.Count == 0)
		{
			return;
		}
		int a = LastAssistantIndex();
		int u = -1;
		for (int j = a - 1; j >= 0; j--)
		{
			if (_history[j].Role == "user")
			{
				u = j;
				break;
			}
		}
		if (u < 0)
		{
			_status = L10n.T("st.regen_noq");
			return;
		}
		string text = _history[u].Content;
		_history.RemoveRange(u, _history.Count - u);
		_editIdx = -1;
		_input = text;
		Send();
	}

	// 채팅 도중 분기 — 현재 대화를 파일로 남기고, 선택한 메시지 이전까지로 잘라 새 대화(새 스탬프 파일)로 이어간다.
	//   사용자 메시지에서 분기하면 그 질문부터 다시, 인물(assistant) 메시지에서 분기하면 그 직전 사용자 질문부터 다시 쓴다.
	private void BranchFrom(int idx)
	{
		if (_busy || _current == null || idx < 0 || idx >= _history.Count)
		{
			return;
		}
		int cut = idx;
		if (_history[idx].Role != "user")
		{
			cut = -1;
			for (int j = idx - 1; j >= 0; j--)
			{
				if (_history[j].Role == "user")
				{
					cut = j;
					break;
				}
			}
			if (cut < 0)
			{
				return;
			}
		}
		_sessions.Save(ActiveKey(), _history); // 원본 대화 보존
		_history.RemoveRange(cut, _history.Count - cut);
		_sessions.StartNew(ActiveKey()); // 다음 저장부터 새 분기 파일
		if (_history.Count > 0)
		{
			_sessions.Save(ActiveKey(), _history);
		}
		_editIdx = -1;
		_status = L10n.T("st.branch_done");
	}

	// 단체 답변을 「이름:」 말머리로 쪼개 화자 아이콘과 함께 그린다(커피모드 스타일).
	private void DrawGroupMessage(string content, float maxW)
	{
		string[] lines = (content ?? string.Empty).Split('\n');
		List<string> segText = new List<string>();
		List<PersonaCard> segCard = new List<PersonaCard>();
		StringBuilder buf = null;
		PersonaCard bufCard = null;
		for (int i = 0; i < lines.Length; i++)
		{
			string rest;
			PersonaCard who = MatchSpeaker(lines[i], out rest);
			if (who != null)
			{
				if (buf != null && buf.Length > 0)
				{
					segText.Add(buf.ToString());
					segCard.Add(bufCard);
				}
				buf = new StringBuilder();
				buf.Append(rest);
				bufCard = who;
			}
			else
			{
				if (buf == null)
				{
					buf = new StringBuilder();
					bufCard = _current;
				}
				if (buf.Length > 0)
				{
					buf.Append('\n');
				}
				buf.Append(lines[i]);
			}
		}
		if (buf != null && buf.Length > 0)
		{
			segText.Add(buf.ToString());
			segCard.Add(bufCard);
		}
		for (int sg = 0; sg < segText.Count; sg++)
		{
			PersonaCard sc = segCard[sg];
			string st = segText[sg];
			if (st.Trim().Length == 0)
			{
				continue;
			}
			GUILayout.BeginHorizontal();
			Texture2D icon = CardIcon(sc);
			if (icon != null)
			{
				Rect iconRect = GUILayoutUtility.GetRect(Theme.S(54f), Theme.S(70f), GUILayout.Width(Theme.S(54f)), GUILayout.Height(Theme.S(70f)));
				GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
			}
			GUILayout.BeginVertical();
			string whoLabel = ((sc != null) ? TextSource.CharacterName(sc.Id, sc.Name) : ((_current != null) ? PersonaLabel(_current) : L10n.T("ui.none"))) + (((sc != null && _current != null) && sc.Id == _current.Id) ? " ★" : string.Empty);
			GUILayout.Label(whoLabel, Theme.Name);
			GUILayout.Label(st, Theme.BubbleBot, GUILayout.Width(Theme.BubbleWidth(st, Theme.BubbleBot, user: false, Mathf.Max(Theme.S(120f), maxW - Theme.S(80f) - BtnW(L10n.T("ui.copy")) - Theme.S(16f)))));
			string copyLabel3 = L10n.T("ui.copy");
			if (GUILayout.Button(copyLabel3, GUILayout.Width(BtnW(copyLabel3))))
			{
				GUIUtility.systemCopyBuffer = content;
				_status = L10n.T("st.answer_copied");
			}
			GUILayout.EndVertical();
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
		}
	}

	private PersonaCard MatchSpeaker(string line, out string rest)
	{
		rest = line;
		if (string.IsNullOrEmpty(line) || !_groupMode)
		{
			return null;
		}
		string t = line.TrimStart(' ', '\u3000', '-', '·', '*', '「', '"', '\'');
		for (int i = 0; i < _groupChat.Count; i++)
		{
			PersonaCard c = _groupChat[i];
			if (c == null || string.IsNullOrEmpty(c.Name))
			{
				continue;
			}
			if (t.StartsWith(c.Name, StringComparison.Ordinal))
			{
				string after = t.Substring(c.Name.Length).TrimStart('」', '"', '\'', ' ');
				if (after.Length > 0 && (after[0] == ':' || after[0] == '：'))
				{
					rest = after.Substring(1).Trim();
					return c;
				}
			}
		}
		return null;
	}

	private Texture2D CardIcon(PersonaCard c)
	{
		if (c == null || string.IsNullOrEmpty(c.Id))
		{
			return null;
		}
		Texture2D cached;
		if (_iconCache.TryGetValue(c.Id, out cached))
		{
			return cached;
		}
		string folder = null;
		Group foundGroup = null;
		for (int i = 0; i < _groups.Count && folder == null; i++)
		{
			for (int j = 0; j < _groups[i].Members.Count; j++)
			{
				if (_groups[i].Members[j].Id == c.Id)
				{
					folder = PortraitFor(_groups[i]);
					foundGroup = _groups[i];
					break;
				}
			}
		}
		Texture2D tex = null;
		if (folder != null)
		{
			List<string> moods = MoodsFor(foundGroup, folder);
			if (moods.Count > 0)
			{
				Sprite sp = _portraits.Get(folder, moods[Portraits.DefaultMoodIndex(moods)]);
				if (sp != null && (UnityEngine.Object)(object)sp.texture != (UnityEngine.Object)null)
				{
					tex = sp.texture;
				}
			}
		}
		_iconCache[c.Id] = tex;
		return tex;
	}

	private void DeleteLastExchange()
	{
		int num = _history.Count - 1;
		while (num >= 0 && _history[num].Role == "assistant")
		{
			_history.RemoveAt(num);
			num--;
		}
		if (num >= 0 && _history[num].Role == "user")
		{
			_history.RemoveAt(num);
		}
		if (_current != null)
		{
			_sessions.Save(_current.Id, _history);
		}
		_status = L10n.T("st.swapped_last");
	}

	private void ExportChat()
	{
		try
		{
			StringBuilder stringBuilder = new StringBuilder();
			stringBuilder.Append("LOMChat — ").Append((_current != null) ? PersonaLabel(_current) : string.Empty).Append(" · ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append("\n\n");
			foreach (ChatMsg chatMsg in _history)
			{
				if (!(chatMsg.Role == "system"))
				{
					stringBuilder.Append((!(chatMsg.Role == "user")) ? (((_current != null) ? PersonaLabel(_current) : "AI") + ": ") : (Nz(_userName.Value, L10n.T("ui.me")) + ": "));
					stringBuilder.Append(chatMsg.Content).Append("\n\n");
				}
			}
			string dir = Path.Combine(Paths.ConfigPath, "LOMChat");
			Directory.CreateDirectory(dir);
			string path = Path.Combine(dir, "chat_" + ((_current != null) ? _current.Id : "session") + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
			File.WriteAllText(path, stringBuilder.ToString(), new UTF8Encoding(false));
			_status = L10n.F("st.exported", Path.GetFileName(path));
		}
		catch (Exception ex)
		{
			_status = L10n.F("st.export_fail", ex.Message);
		}
	}

	private void DrawNotes()
	{
		if (_current == null)
		{
			GUILayout.Label(L10n.T("ui.note_pick"), Array.Empty<GUILayoutOption>());
			return;
		}
		GUILayout.Label(L10n.T("ui.note_fixed"), Array.Empty<GUILayoutOption>());
		_notePersona = GUILayout.TextArea(_notePersona ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(56f)) });
		GUILayout.Label(L10n.T("ui.note_situation"), Array.Empty<GUILayoutOption>());
		_noteStory = GUILayout.TextArea(_noteStory ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(56f)) });
		GUILayout.Label(L10n.T("bg.label"), Array.Empty<GUILayoutOption>()); // 0.59.1 — 배경 설명(전역 — «이 이야기의 무대»)
		string newBg = GUILayout.TextArea(_storyBg.Value ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(56f)) });
		if (newBg != (_storyBg.Value ?? string.Empty))
		{
			_storyBg.Value = newBg;
			SaveToggle();
		}
		GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
		string noteSave = L10n.T("ui.note_save");
		if (GUILayout.Button(noteSave, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(BtnW(noteSave)) }))
		{
			SaveNotes();
		}
		string noteBlank = L10n.T("ui.note_blank");
		if (GUILayout.Button(noteBlank, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(BtnW(noteBlank)) }))
		{
			_notePersona = string.Empty;
			_noteStory = string.Empty;
			SaveNotes();
		}
		GUILayout.Label(Path.Combine(Paths.ConfigPath, "LOMChat", "notes"), _wrap, Array.Empty<GUILayoutOption>());
		GUILayout.EndHorizontal();
	}

	// 0.59.15 — «교정» 패널: 남이 쓴 소설을 붙여넣어 인물 대사·나레이션을 「활협전」 풍 산문으로 다시 씀.
	// 0.60.0 — «창작 지원» 안의 「말투 교정」 탭으로 흡수(hosted=true면 자체 헤더 없이 탭 안에만 그려짐).
	private void DrawProofPanel(bool hosted)
	{
		GUILayout.BeginVertical();
		if (!hosted)
		{
			GUILayout.BeginHorizontal();
			GUILayout.Label(L10n.T("prf.title"), Theme.Name);
			GUILayout.FlexibleSpace();
			string proofClose = L10n.T("ui.close_x");
			if (GUILayout.Button(proofClose, GUILayout.Width(BtnW(proofClose))))
			{
				_showProof = false;
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.Label(L10n.T("prf.input_hint"), Theme.Muted);
		_proofInput = GUILayout.TextArea(_proofInput ?? string.Empty, GUILayout.Height(Theme.S(90f)));
		GUILayout.BeginHorizontal();
		GUI.enabled = !_proofBusy;
		string proofRun = L10n.T("prf.run");
		if (GUILayout.Button(proofRun, Theme.Primary, GUILayout.Width(BtnW(proofRun))))
		{
			RunProof();
		}
		GUI.enabled = true;
		if (_proofBusy)
		{
			GUILayout.Label(L10n.T("prf.busy") + (string.IsNullOrEmpty(_proofPhase) ? string.Empty : " · " + _proofPhase), Theme.Muted); // 0.60.12 — 단계 표시
		}
		GUILayout.EndHorizontal();
		GUILayout.Label(L10n.T("prf.output"), Theme.Name);
		_proofScroll = GUILayout.BeginScrollView(_proofScroll, GUILayout.Height(Theme.S(140f)));
		if (string.IsNullOrEmpty(_proofResult))
		{
			GUILayout.Label(L10n.T("prf.output_empty"), Theme.Muted);
		}
		else
		{
			for (int po = 0; po < _proofResult.Length; po += 1200) // 0.59.15 — 긴 글은 컨트롤당 1200자로 분할 — 프레임당 글자판(글리프) 재생성·거대 배치 억제
			{
				GUILayout.Label(_proofResult.Substring(po, Math.Min(1200, _proofResult.Length - po)), _wrap);
			}
		}
		GUILayout.EndScrollView();
		GUILayout.BeginHorizontal();
		GUI.enabled = !string.IsNullOrEmpty(_proofResult);
		string proofCopy = L10n.T("prf.copy");
		if (GUILayout.Button(proofCopy, GUILayout.Width(BtnW(proofCopy))))
		{
			GUIUtility.systemCopyBuffer = _proofResult;
			_status = L10n.T("prf.copied");
			Log(_status);
		}
		GUI.enabled = true;
		string proofSave = L10n.T("studio.save"); // 0.60.2 — 추출
		GUI.enabled = !string.IsNullOrEmpty(_proofResult);
		if (GUILayout.Button(proofSave, GUILayout.Width(BtnW(proofSave))))
		{
			StudioSaveButton("studio_proof", _proofResult);
		}
		GUI.enabled = true;
		string proofClear = L10n.T("prf.clear");
		if (GUILayout.Button(proofClear, GUILayout.Width(BtnW(proofClear))))
		{
			_proofResult = null;
			_proofInput = string.Empty;
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	// ── 0.60.2 — «창작 지원» 추출(저장) ─────────────────────────────────────────────────
	//   대상은 Studio/OutDir 설정 — 폴더면 결과별 파일(studio_<kind>_<타임스탬프>.txt),
	//   .txt/.md 문서면 이어서 기록. 비우면 config/LOMChat/studio 기본. 파일명은 UI 언어와 무관하게 ASCII.
	private string StudioOutTarget()
	{
		string d = ((_studioOutDir != null) ? _studioOutDir.Value : null) ?? string.Empty;
		d = d.Trim();
		if (d.Length == 0)
		{
			d = Path.Combine(BepInEx.Paths.ConfigPath, Path.Combine("LOMChat", "studio"));
		}
		return d;
	}

	// true=성공(pathOrErr에 경로). false=실패(pathOrErr에 사유). 문서 모드는 헤더 붙여 append.
	private bool StudioSave(string kind, string body, out string pathOrErr)
	{
		pathOrErr = string.Empty;
		try
		{
			string full = Path.GetFullPath(StudioOutTarget());
			string header = "# " + kind + " · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n";
			string ext = (Path.GetExtension(full) ?? string.Empty).ToLowerInvariant();
			if (ext == ".txt" || ext == ".md")
			{
				string dir = Path.GetDirectoryName(full);
				if (!string.IsNullOrEmpty(dir))
				{
					Directory.CreateDirectory(dir);
				}
				File.AppendAllText(full, header + (body ?? string.Empty).Trim() + "\n\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
				pathOrErr = full;
				return true;
			}
			Directory.CreateDirectory(full);
			string file = Path.Combine(full, kind + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
			File.WriteAllText(file, header + (body ?? string.Empty).Trim() + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
			pathOrErr = file;
			return true;
		}
		catch (Exception ex)
		{
			pathOrErr = ex.Message;
			return false;
		}
	}

	// «저장» 단추 공통 처리 — 성공 시 경로, 실패 시 사유를 상태줄에.
	private void StudioSaveButton(string kind, string body)
	{
		if (string.IsNullOrEmpty(body))
		{
			return;
		}
		string p;
		if (StudioSave(kind, body, out p))
		{
			_status = L10n.F("studio.saved", p);
		}
		else
		{
			_status = L10n.F("studio.save_fail", p);
		}
		Log(_status);
	}

	private void StudioAutoSave(string kind, string body)
	{
		if (_studioAutoSave == null || !_studioAutoSave.Value)
		{
			return;
		}
		StudioSaveButton(kind, body);
	}

	// 번역 추출 본문 — 결과 언어 + 원문 + 번역문 한 문서로.
	private string StudioTrnBody()
	{
		return "[" + TrnLangLabel(_studioTrnLang) + "]\n" + (_studioTrnText ?? string.Empty).Trim() + "\n───\n" + _studioTrnResult;
	}

	private void SaveStudioOutConfig()
	{
		try
		{
			((BaseUnityPlugin)this).Config.Save();
		}
		catch
		{
		}
	}

	// ── 0.60.0 — «창작 지원» 패널 ──────────────────────────────────────────────────────
	//   ①게임 내부 검색: 본편 대사·전기 원문을 키워드로 찾아 그대로 출력(AI 호출 없음)
	//   ②말투 교정: 0.59.15 «교정»을 탭으로 흡수
	//   ③소설 작성: 등장인물(≤6)+상황 → 인물 프로필·실제 말표본을 묶어 한 번에 소설로 씀
	// 0.60.5 — 일본어 모드(LOM-JPMOD, 자작 모드) 공식 배포 페이지 — 모드의 자체 README에 적힌 최신 안정 릴리스 주소.
	private const string JPMOD_URL = "https://github.com/LOM-JPMOD/lom-jp-mod-releases/releases/tag/stable";

	// 0.60.5 — 게임 루트의 형제 트리를 훑어 일본어 모드 설치 여부를 감지한다(표지: BepInEx\plugins\LOM_JP).
	// 실행 버전 파일(runtime-version.txt)이 읽히면 그 값, 설치됨이지만 버전은 모르면 "?", 미설치면 null. (ASCII 경로만 다룸)
	private static string FindJpModInstall()
	{
		try
		{
			string root = Path.GetDirectoryName(Application.dataPath);
			foreach (string sib in Directory.GetDirectories(root))
			{
				string mark = Path.Combine(Path.Combine(Path.Combine(sib, "BepInEx"), "plugins"), "LOM_JP");
				if (!Directory.Exists(mark)) continue;
				string vf = Path.Combine(Path.Combine(mark, "active"), "runtime-version.txt");
				try
				{
					if (File.Exists(vf))
					{
						string v = File.ReadAllText(vf).Trim();
						if (v.Length > 0) return v;
					}
				}
				catch { }
				return "?";
			}
		}
		catch { }
		return null;
	}

	// 0.60.6 — «창작 지원» 전체화면 뷰: 화면 전체를 불투명한 종이 배경(box)으로 깔고 패널을 올린다.
	//          채팅 도구줄 인라인 접기는 폐지 — 게임 화면과 겹쳐 안 보인다는 사용자 지적 대응. 헤더 «닫기×»로 채팅 복귀.
	private void DrawStudioView(float W, float H)
	{
		GUI.Box(new Rect(0f, 0f, W, H), string.Empty);
		GUILayout.BeginVertical();
		GUILayout.Space(Theme.S(6f));
		DrawStudioPanel();
		GUILayout.FlexibleSpace();
		GUILayout.EndVertical();
	}

	// 0.60.7 — 화자 표시 통일: 인물 카드(persona) 실명을 우선 쓰고, 없는 id만 원문 노출.
	//          내레이션은 페르소나에 없는 가상 화자라 라벨로 처리한다(전체 대사의 ~5.6%).
	private string StudioWhoName(string who)
	{
		if (string.IsNullOrEmpty(who))
		{
			return string.Empty;
		}
		if (string.Equals(who, "narrative", StringComparison.Ordinal))
		{
			return L10n.T("studio.who_narration");
		}
		var pc = _pack.Find(who);
		string fb = ((pc != null) && !string.IsNullOrEmpty(pc.Name)) ? pc.Name : who;
		return TextSource.CharacterName(who, fb);
	}

	private void DrawStudioPanel()
	{
		GUILayout.BeginVertical();
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.T("ui.studio"), Theme.Name);
		if (IsRelease && _studioTab == 2)
		{
			_studioTab = 0; // 배포판에는 소설 작성(자동 작성 소설)을 빼 둔다.
		}
		for (int tb = 0; tb < 4; tb++)
		{
			if (IsRelease && tb == 2)
			{
				continue;
			}
			string tbk = "studio.tab_" + ((tb == 0) ? "search" : ((tb == 1) ? "proof" : ((tb == 2) ? "write" : "translate")));
			bool tbOn = _studioTab == tb;
			string tbLabel = L10n.T(tbk);
			if (GUILayout.Toggle(tbOn, tbLabel, (tbOn ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(tbLabel))) && !tbOn)
			{
				_studioTab = tb;
			}
		}
		GUILayout.FlexibleSpace();
		string stClose = L10n.T("ui.close_x");
		if (GUILayout.Button(stClose, GUILayout.Width(BtnW(stClose))))
		{
			SaveStudioOutConfig(); // 0.60.2 — «추출» 줄에서 지운 설정 변경을 닫을 때 반영
			_showStudio = false;
		}
		GUILayout.EndHorizontal();
		if (_studioTab == 0)
		{
			DrawStudioSearch();
		}
		else if (_studioTab == 1)
		{
			DrawProofPanel(true);
		}
		else if (_studioTab == 2)
		{
			DrawStudioWrite();
		}
		else
		{
			DrawStudioTranslate();
		}
		// 0.60.2 — 추출 대상(모든 탭 공통): 폴더 또는 .txt/.md 문서. 비우면 config/LOMChat/studio.
		GUILayout.Label(L10n.T("studio.out_hint"), Theme.Muted);
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.T("studio.out_label"), Theme.Muted);
		string noEdit = GUILayout.TextField(_studioOutEdit ?? string.Empty, GUILayout.Width(Theme.S(230f)));
		if (!string.Equals(noEdit, _studioOutEdit, StringComparison.Ordinal))
		{
			_studioOutEdit = noEdit;
			if (_studioOutDir != null)
			{
				_studioOutDir.Value = noEdit; // 설정 저장은 «적용»/패널 닫을 때 — 키마다 파일 쓰지 않음
			}
		}
		string outApply = L10n.T("studio.out_apply");
		if (GUILayout.Button(outApply, GUILayout.Width(BtnW(outApply))))
		{
			SaveStudioOutConfig();
			_status = L10n.F("studio.out_set", StudioOutTarget());
			Log(_status);
		}
		bool autoOn = _studioAutoSave != null && _studioAutoSave.Value; // 0.60.2 — 결과 자동 추출
		string autoLabel = L10n.T("studio.autosave");
		if (GUILayout.Toggle(autoOn, autoLabel, (autoOn ? Theme.SegOn : GUI.skin.button), GUILayout.Width(BtnW(autoLabel))) != autoOn)
		{
			_studioAutoSave.Value = !autoOn;
			SaveStudioOutConfig();
		}
		GUILayout.EndHorizontal();
		// 0.60.5 — 일본어 모드(LOM-JPMOD) 수령·설정 안내: 일본어 모드가 없거나 구버전인 사용자도
		//          여기서 설치 상태를 확인하고 다운로드·설정할 수 있게 한다. 이 플러그인은 모드를 «함께» 실행하기만 한다.
		string jpsLabel = L10n.T("studio.jp_toggle");
		if (GUILayout.Toggle(_studioJpSec, jpsLabel, (_studioJpSec ? Theme.SegOn : GUI.skin.button), GUILayout.Width(BtnW(jpsLabel))) != _studioJpSec)
		{
			_studioJpSec = !_studioJpSec;
			if (_studioJpSec) _jpModVer = FindJpModInstall(); // 열 때마다 재감지 — 설치·갱신은 바깥에서 일어나므로
		}
		if (_studioJpSec)
		{
			bool jpData = GameSearch.HasJapanese(_pack.Root);
			string jpMsg = jpData ? L10n.T("studio.jp_ok") : (!string.IsNullOrEmpty(_jpModVer) ? L10n.F("studio.jp_installed", _jpModVer) : L10n.T("studio.jp_none"));
			GUILayout.BeginHorizontal();
			GUILayout.Label(jpMsg, (jpData ? Theme.Name : Theme.Muted));
			string jpOpen = L10n.T("studio.jp_open");
			if (GUILayout.Button(jpOpen, GUILayout.Width(BtnW(jpOpen)))) Application.OpenURL(JPMOD_URL);
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.Label(L10n.T("studio.jp_g1"), Theme.Muted);
			GUILayout.Label(L10n.T("studio.jp_g2"), Theme.Muted);
			GUILayout.Label(L10n.T("studio.jp_g3"), Theme.Muted);
		}
		GUILayout.EndVertical();
	}

	// 대화창 인물 목록(ShownGroups)과 같은 기준 — _studioWho로 검색해 선택 패널에 띄운다.
	private List<Group> StudioShownGroups()
	{
		List<Group> list = new List<Group>();
		string f = (_studioWho ?? string.Empty).Trim();
		foreach (Group g in _groups)
		{
			if (f.Length > 0)
			{
				bool hit = g.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0
					|| GroupDisplayName(g).IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
				if (!hit)
				{
					foreach (PersonaCard m in g.Members)
					{
						if ((m.Id != null && m.Id.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0) || (m.Name != null && m.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0))
						{
							hit = true;
							break;
						}
						string cn;
						if (!string.IsNullOrEmpty(m.Id) && _pack != null && _pack.CnNames.TryGetValue(m.Id, out cn) && !string.IsNullOrEmpty(cn) && cn.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
							break;
						}
						string loc = NameBook.Name(m.Id, TextSource.LangKey(Lang.Cur), null);
						if (!string.IsNullOrEmpty(loc) && loc.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
							break;
						}
					}
				}
				if (!hit)
				{
					continue;
				}
			}
			list.Add(g);
		}
		return list;
	}

	private void DrawStudioSearch()
	{
		GUILayout.BeginVertical();
		GUILayout.Label(L10n.T("studio.query_hint"), Theme.Muted);
		GUILayout.BeginHorizontal();
		for (int sc = 0; sc < 3; sc++)
		{
			string sck = (sc == 0) ? "studio.scope_lines" : ((sc == 1) ? "studio.scope_bio" : "studio.scope_all");
			bool scOn = _studioScope == sc;
			string scLabel = L10n.T(sck);
			if (GUILayout.Toggle(scOn, scLabel, (scOn ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(scLabel))) && !scOn)
			{
				_studioScope = sc;
				_studioHits = null; // 조건이 바뀌면 결과 갱신
			}
		}
		string nq = GUILayout.TextField(_studioQuery ?? string.Empty);
		if (!string.Equals(nq, _studioQuery, StringComparison.Ordinal))
		{
			_studioQuery = nq;
			_studioHits = null;
		}
		GUILayout.EndHorizontal();
		// 특정 인물만 뽑기 — 대화창 인물 목록과 같은 검색·선택으로 고른다.
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.T("studio.who_hint"), Theme.Muted);
		string nw = GUILayout.TextField(_studioWho ?? string.Empty, GUILayout.ExpandWidth(true));
		if (!string.Equals(nw, _studioWho, StringComparison.Ordinal))
		{
			_studioWho = nw;
			_studioHits = null;
		}
		if (GUILayout.Button(L10n.T("studio.who_pick"), GUILayout.Width(BtnW(L10n.T("studio.who_pick")))))
		{
			_studioPick = !_studioPick;
		}
		if (GUILayout.Button(L10n.T("studio.who_clear"), GUILayout.Width(BtnW(L10n.T("studio.who_clear")))))
		{
			_studioWho = string.Empty;
			_studioPick = false;
			_studioHits = null;
		}
		GUILayout.EndHorizontal();
		if (_studioPick)
		{
			_studioPickScroll = GUILayout.BeginScrollView(_studioPickScroll, GUILayout.Height(Theme.S(180f)));
			foreach (Group pg in StudioShownGroups())
			{
				string pickLabel = GroupDisplayName(pg) + " · " + L10n.T("studio.who_lines") + " " + pg.LinesTotal;
				if (GUILayout.Button(pickLabel))
				{
					_studioWho = (pg.Rep != null) ? pg.Rep.Id : pg.BaseId; // 화자 id로 고정 — 변형 id도 같은 인물로 묶인다
					_studioPick = false;
					_studioHits = null;
				}
			}
			GUILayout.EndScrollView();
		}
		// 0.60.3 — 병렬 언어: 켠 언어로도 동시에 검색되고, 같은 문장의 대역이 결과에 함께 실린다.
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.T("studio.lang_hint"), Theme.Muted);
		string lgS = L10n.T("studio.lang_btn_s");
		if (GUILayout.Toggle(_studioLangS, lgS, (_studioLangS ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(lgS))) != _studioLangS)
		{
			_studioLangS = !_studioLangS;
			_studioHits = null;
		}
		string lgT = L10n.T("studio.lang_btn_t");
		if (GUILayout.Toggle(_studioLangT, lgT, (_studioLangT ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(lgT))) != _studioLangT)
		{
			_studioLangT = !_studioLangT;
			_studioHits = null;
		}
		string lgJ = L10n.T("studio.lang_btn_j"); // 0.60.4 — 일본어
		if (GUILayout.Toggle(_studioLangJ, lgJ, (_studioLangJ ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(lgJ))) != _studioLangJ)
		{
			_studioLangJ = !_studioLangJ;
			_studioHits = null;
			if (_studioLangJ && _pack != null && !GameSearch.HasJapanese(_pack.Root))
			{
				_status = L10n.T("studio.j_missing");
				Log(_status);
			}
		}
		GUILayout.FlexibleSpace();
		GUILayout.EndHorizontal();
		if (_studioHits == null && ((_studioQuery ?? string.Empty).Trim().Length >= 2 || !string.IsNullOrWhiteSpace(_studioWho)) && _pack != null)
		{
			_studioHits = GameSearch.Query(_pack, _pack.Root, _studioQuery, _studioScope, 60, _studioLangS, _studioLangT, _studioLangJ, _studioWho); // 입력이 바뀐 프레임에만 돈다(전수 스캔 ~ 수십 ms)
		}
		if (!string.IsNullOrEmpty(_studioQuery) && _studioQuery.Trim().Length < 2)
		{
			GUILayout.Label(L10n.T("studio.too_short"), Theme.Muted);
		}
		else if (_studioHits != null)
		{
			GUILayout.Label(L10n.F("studio.hits", _studioHits.Count), Theme.Muted);
			_studioHitsScroll = GUILayout.BeginScrollView(_studioHitsScroll, GUILayout.Height(Theme.S(220f)));
			if (_studioHits.Count == 0)
			{
				GUILayout.Label(L10n.T("studio.none"), Theme.Muted);
			}
			for (int hi = 0; hi < _studioHits.Count; hi++)
			{
				GameSearch.Hit h = _studioHits[hi];
				string who = StudioWhoName(h.Who); // 0.60.7 — 대사 행도 페르소나 실명(한국어)으로 보여 준다
				string meta = ((h.Kind == "bio") ? L10n.T("studio.tag_bio") : L10n.T("studio.tag_line")) + " · " + who + ((!string.IsNullOrEmpty(h.Mood)) ? (" · " + L10n.T("studio.tag_mood") + " " + h.Mood) : string.Empty); // 0.60.3 — «화자 · 표정»만 (키는 숨김)
				GUILayout.Label(meta, Theme.Muted);
				GUILayout.Label(L10n.T("studio.lang_ko") + ": " + GameSearch.Clip(h.TextKo, 300), _wrap);
				if (_studioLangS && !string.IsNullOrEmpty(h.TextS))
				{
					GUILayout.Label(L10n.T("studio.lang_s") + ": " + GameSearch.Clip(h.TextS, 300), _wrap);
				}
				if (_studioLangT && !string.IsNullOrEmpty(h.TextT))
				{
					GUILayout.Label(L10n.T("studio.lang_t") + ": " + GameSearch.Clip(h.TextT, 300), _wrap);
				}
				if (_studioLangJ && !string.IsNullOrEmpty(h.TextJ))
				{
					GUILayout.Label(L10n.T("studio.lang_j") + ": " + GameSearch.Clip(h.TextJ, 300), _wrap);
				}
			}
			GUILayout.EndScrollView();
			GUILayout.BeginHorizontal();
			string stCopy = L10n.T("prf.copy");
			GUI.enabled = _studioHits.Count > 0;
			if (GUILayout.Button(stCopy, GUILayout.Width(BtnW(stCopy))))
			{
				GUIUtility.systemCopyBuffer = StudioSearchDump();
				_status = L10n.T("prf.copied");
				Log(_status);
			}
			GUI.enabled = true;
			string stSave = L10n.T("studio.save"); // 0.60.2 — 검색 결과 추출
			if (GUILayout.Button(stSave, GUILayout.Width(BtnW(stSave))))
			{
				StudioSaveButton("studio_search", L10n.T("studio.query_hdr") + ": " + (_studioQuery ?? string.Empty) + "\n" + StudioSearchDump());
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndVertical();
	}

	// 0.60.3 — 검색 결과 사본(복사/추출 공용): «화자 · 표정» 메타줄 + 켜진 언어별 원문. 키는 싣지 않는다.
	private string StudioSearchDump()
	{
		StringBuilder cb = new StringBuilder();
		for (int cj = 0; cj < _studioHits.Count; cj++)
		{
			GameSearch.Hit h2 = _studioHits[cj];
			string who2 = StudioWhoName(h2.Who); // 0.60.7 — 복사/추출도 화면과 동일하게 실명
			cb.Append(L10n.T((h2.Kind == "bio") ? "studio.tag_bio" : "studio.tag_line")).Append(" · ").Append(who2);
			if (!string.IsNullOrEmpty(h2.Mood))
			{
				cb.Append(" · ").Append(L10n.T("studio.tag_mood")).Append(" ").Append(h2.Mood);
			}
			cb.Append('\n').Append(L10n.T("studio.lang_ko")).Append(": ").Append(GameSearch.Clip(h2.TextKo, 300)).Append('\n');
			if (_studioLangS && !string.IsNullOrEmpty(h2.TextS))
			{
				cb.Append(L10n.T("studio.lang_s")).Append(": ").Append(GameSearch.Clip(h2.TextS, 300)).Append('\n');
			}
			if (_studioLangT && !string.IsNullOrEmpty(h2.TextT))
			{
				cb.Append(L10n.T("studio.lang_t")).Append(": ").Append(GameSearch.Clip(h2.TextT, 300)).Append('\n');
			}
			if (_studioLangJ && !string.IsNullOrEmpty(h2.TextJ))
			{
				cb.Append(L10n.T("studio.lang_j")).Append(": ").Append(GameSearch.Clip(h2.TextJ, 300)).Append('\n');
			}
		}
		return cb.ToString();
	}

	private void DrawStudioWrite()
	{
		GUILayout.BeginVertical();
		if (_pack == null)
		{
			GUILayout.Label(L10n.T("studio.none"), Theme.Muted);
			GUILayout.EndVertical();
			return;
		}
		GUILayout.Label(L10n.T("studio.cast_hint"), Theme.Muted);
		GUILayout.BeginHorizontal();
		_studioCastFilter = GUILayout.TextField(_studioCastFilter ?? string.Empty, GUILayout.Width(Theme.S(160f)));
		GUILayout.Label(L10n.T("studio.cast_filter"), Theme.Muted);
		GUILayout.Label(_studioCast.Count + "/6", Theme.Muted);
		GUILayout.FlexibleSpace();
		GUILayout.EndHorizontal();
		_studioCastScroll = GUILayout.BeginScrollView(_studioCastScroll, GUILayout.Height(Theme.S(120f)));
		int shown = 0;
		string flt = (_studioCastFilter ?? string.Empty).Trim();
		GUILayout.BeginHorizontal();
		for (int pi = 0; pi < _pack.People.Count && shown < 300; pi++)
		{
			PersonaCard pc = _pack.People[pi];
			if (pc == null || string.IsNullOrEmpty(pc.Id) || pc.LineCount < 3)
			{
				continue;
			}
			string pn = TextSource.CharacterName(pc.Id, pc.Name);
			if (flt.Length > 0 && pn.IndexOf(flt, StringComparison.OrdinalIgnoreCase) < 0 && pc.Id.IndexOf(flt, StringComparison.OrdinalIgnoreCase) < 0)
			{
				continue;
			}
			bool on = _studioCast.Contains(pc.Id);
			if (GUILayout.Button(pn + ((on) ? " ✓" : string.Empty), (on ? Theme.SegOn : GUI.skin.button), GUILayout.Width(Theme.S(120f))))
			{
				if (on)
				{
					_studioCast.Remove(pc.Id);
				}
				else if (_studioCast.Count < 6)
				{
					_studioCast.Add(pc.Id);
				}
				else
				{
					_status = string.Empty; // 소설 작성(배포판 삭제 기능) 관련 표시 제거.
				}
			}
			shown++;
			if (shown % 4 == 0)
			{
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
			}
		}
		GUILayout.EndHorizontal();
		if (shown == 0)
		{
			GUILayout.Label(L10n.T("studio.cast_none"), Theme.Muted);
		}
		GUILayout.EndScrollView();
		GUILayout.Label(L10n.T("studio.scenario_hint"), Theme.Muted);
		_studioScenario = GUILayout.TextArea(_studioScenario ?? string.Empty, GUILayout.Height(Theme.S(70f)));
		GUILayout.BeginHorizontal();
		GUI.enabled = !_studioBusy;
		string stGo = L10n.T("studio.go");
		if (GUILayout.Button(stGo, Theme.Primary, GUILayout.Width(BtnW(stGo))))
		{
			RunStudio();
		}
		GUI.enabled = true;
		if (_studioBusy)
		{
			GUILayout.Label(L10n.T("studio.busy"), Theme.Muted);
		}
		bool novOn = _novelFormat.Value; // 0.59.1 — «소설 형식» 채팅 주입(툴바에서 이동)
		string novLabel = L10n.T("studio.novel_opt");
		if (GUILayout.Toggle(novOn, novLabel, (novOn ? Theme.SegOn : GUI.skin.button), GUILayout.Width(BtnW(novLabel))) != novOn)
		{
			_novelFormat.Value = !novOn;
			SaveToggle();
			if (_current != null)
			{
				BuildSystem();
			}
		}
		GUILayout.EndHorizontal();
		GUILayout.Label(L10n.T("studio.result"), Theme.Name);
		_studioResultScroll = GUILayout.BeginScrollView(_studioResultScroll, GUILayout.Height(Theme.S(140f)));
		if (string.IsNullOrEmpty(_studioResult))
		{
			GUILayout.Label(L10n.T("studio.result_empty"), Theme.Muted);
		}
		else
		{
			for (int so = 0; so < _studioResult.Length; so += 1200)
			{
				GUILayout.Label(_studioResult.Substring(so, Math.Min(1200, _studioResult.Length - so)), _wrap);
			}
		}
		GUILayout.EndScrollView();
		GUILayout.BeginHorizontal();
		GUI.enabled = !string.IsNullOrEmpty(_studioResult);
		string stCopy2 = L10n.T("prf.copy");
		if (GUILayout.Button(stCopy2, GUILayout.Width(BtnW(stCopy2))))
		{
			GUIUtility.systemCopyBuffer = _studioResult;
			_status = L10n.T("prf.copied");
			Log(_status);
		}
		GUI.enabled = true;
		string stSave2 = L10n.T("studio.save"); // 0.60.2 — 소설 추출(등장인물·상황 헤더 포함)
		GUI.enabled = !string.IsNullOrEmpty(_studioResult);
		if (GUILayout.Button(stSave2, GUILayout.Width(BtnW(stSave2))))
		{
			StringBuilder nh = new StringBuilder();
			if (_studioCast.Count > 0)
			{
				nh.Append(L10n.T("studio.cast_hdr")).Append(": ");
				for (int nk = 0; nk < _studioCast.Count; nk++)
				{
					PersonaCard npc = _pack.Find(_studioCast[nk]);
					nh.Append(TextSource.CharacterName(_studioCast[nk], (npc != null) ? npc.Name : _studioCast[nk]));
					if (nk < _studioCast.Count - 1)
					{
						nh.Append(" · ");
					}
				}
				nh.Append('\n');
			}
			string sc = (_studioScenario ?? string.Empty).Trim();
			if (sc.Length > 0)
			{
				nh.Append(L10n.T("studio.scen_hdr")).Append(": ").Append((sc.Length > 200) ? (sc.Substring(0, 200) + "…") : sc).Append('\n');
			}
			StudioSaveButton("studio_novel", ((nh.Length > 0) ? (nh + "\n") : string.Empty) + _studioResult);
		}
		GUI.enabled = true;
		string stClear = L10n.T("prf.clear");
		if (GUILayout.Button(stClear, GUILayout.Width(BtnW(stClear))))
		{
			_studioResult = null;
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	// 「소설 작성」 워커 — 선택 인물의 전기 요약+실제 대사 말표본을 user 메시지에 묶어 한 번에 보낸다.
	private void RunStudio()
	{
		if (_studioBusy)
		{
			return;
		}
		string scen = (_studioScenario ?? string.Empty).Trim();
		if (_studioCast.Count == 0 || scen.Length == 0)
		{
			_status = L10n.T("studio.empty");
			Log(_status);
			return;
		}
		_studioBusy = true;
		_studioResult = null;
		StringBuilder cast = new StringBuilder();
		for (int ci = 0; ci < _studioCast.Count; ci++)
		{
			string cid = _studioCast[ci];
			PersonaCard card = _pack.Find(cid);
			if (card == null)
			{
				continue;
			}
			cast.Append("◆ ").Append(TextSource.CharacterName(cid, card.Name));
			string castTitle = PackLoader.TitleFor(cid, card.Title);
			if (!string.IsNullOrEmpty(castTitle))
			{
				cast.Append(" — ").Append(castTitle);
			}
			cast.Append('\n');
			if (card.Intro != null && card.Intro.Count > 0)
			{
				string intro = string.Join(" ", card.Intro.ToArray()).Replace("\r", " ").Replace("\n", " ");
				if (intro.Length > 260)
				{
					intro = intro.Substring(0, 260) + "…";
				}
				cast.Append("  전기: ").Append(intro).Append('\n');
			}
			List<string> samples = GameSearch.StyleSamples(_pack, cid, 6);
			if (samples.Count > 0)
			{
				cast.Append("  실제 말투 보기:\n");
				for (int si = 0; si < samples.Count; si++)
				{
					cast.Append("    «").Append(samples[si]).Append("»\n");
				}
			}
			string castDict = StyleDict.Block(_pack.Root, card.Name, cid); // 0.60.13 — 말투 사전(전수 실측) 규칙 병기
			if (castDict.Length > 0)
			{
				cast.Append(castDict).Append('\n');
			}
		}
		string user = "[" + L10n.T("studio.cast_hdr") + "]\n" + cast + "\n[" + L10n.T("studio.scen_hdr") + "]\n" + scen;
		Thread thread = new Thread((ThreadStart)delegate
		{
			string result = null;
			string err = null;
			try
			{
				LlmClient client = BuildClient(useEdit: false);
				client.TimeoutSeconds = Math.Max(client.TimeoutSeconds, 180);
				List<ChatMsg> req = new List<ChatMsg>();
				req.Add(new ChatMsg("system", StudioSysWrite())); // 0.60.11 — 캐릭터 채팅 프롬프트 기준 조립(채팅 아님·소설 작성)
				req.Add(new ChatMsg("user", user));
				result = client.Send(req);
			}
			catch (Exception ex)
			{
				err = ex.Message;
			}
			string r = result;
			string e = err;
			lock (_lock)
			{
				_studioResults.Add(new object[2] { r, e });
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private static readonly string[] TrnLangs = new string[5] { "한국어", "简体中文", "繁體中文", "日本語", "English" };

	private static readonly string[] TrnLangKeys = new string[5] { "ko", "zh-hans", "zh-hant", "ja", "en" };

	// 0.60.18 — «전체(입력 언어 제외)」 버튼(인덱스 5): 원문에서 입력 언어를 판정해 그 외 전 언어로 번역한다.
	private const int TrnAll = 5;

	private string TrnLangLabel(int i)
	{
		return i >= 0 && i < TrnLangs.Length ? TrnLangs[i] : L10n.T("studio.trn.lang_all");
	}

	// 0.60.18 — 스크립트 기반 입력 언어 판정: 가나→일본어, 한글→한국어, 한자만→간체/정체(상용 대립자 비교), 라틴만→영어.
	// 판정 불가(-1)면 제외 없이 전 언어 번역. 한국어 문장에 한자가 섞여도 한글이 보이면 한국어로 본다.
	private static int TrnDetectLang(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return -1;
		}
		int hang = 0;
		int kana = 0;
		int cjk = 0;
		int lat = 0;
		foreach (char c in s)
		{
			if ((c >= '\uAC00' && c <= '\uD7A3') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F'))
			{
				hang++;
			}
			else if ((c >= '\u3040' && c <= '\u30FF') || (c >= '\uFF66' && c <= '\uFF9D'))
			{
				kana++;
			}
			else if (c >= '\u4E00' && c <= '\u9FFF')
			{
				cjk++;
			}
			else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
			{
				lat++;
			}
		}
		if (kana > 0)
		{
			return 3; // 일본어 — 가나 자체가 신호(한자 혼용 무관)
		}
		if (hang > 0)
		{
			return 0; // 한국어
		}
		if (cjk > 0)
		{
			// 간체/정체 가림 — 한쪽으로만 쓰는 상용 대립자를 센다. 동률·무표식은 간체로 본다(화자 비율·게임 간체 원문 관행).
			string hant = "們國學說對時為來這沒經濟體開關語車馬鳥龍點鐵驗發門問見報場讓邊錢鐘";
			string hans = "们国学说对时为来这没经济体开关语车马鸟龙点铁验发门问见报场让边钱钟";
			int a = 0;
			int b = 0;
			foreach (char c in s)
			{
				if (hant.IndexOf(c) >= 0)
				{
					a++;
				}
				if (hans.IndexOf(c) >= 0)
				{
					b++;
				}
			}
			return a > b ? 2 : 1;
		}
		if (lat > 0)
		{
			return 4; // 영어(라틴 문자)
		}
		return -1;
	}

	// 0.60.18 — 한 언어 번역 요청 하나. 참고 표본(중국어권은 lean 한↔중 실대역 쌍, 그 외 본편 한국어 말투 줄)을 붙인다.
	private string TrnRequest(int lang, string src, string root)
	{
		StringBuilder rb = new StringBuilder();
		if (lang == 1 || lang == 2)
		{
			List<string[]> pairs = GameSearch.Pairs(root, lang == 2, 24);
			if (pairs.Count > 0)
			{
				rb.Append(L10n.T("studio.trn.ref_note_pairs")).Append('\n');
				for (int pi = 0; pi < pairs.Count; pi++)
				{
					rb.Append("- ").Append(pairs[pi][1]).Append("  ⇄  ").Append(pairs[pi][2]).Append('\n');
				}
			}
		}
		if (rb.Length == 0)
		{
			List<string> lines = GameSearch.StyleLines(root, 24);
			rb.Append(L10n.T("studio.trn.ref_note_lines")).Append('\n');
			for (int li = 0; li < lines.Count; li++)
			{
				rb.Append("- ").Append(lines[li]).Append('\n');
			}
		}
		string user = "[" + L10n.T("studio.trn_ref_hdr") + "]\n" + rb + "\n[" + L10n.T("studio.trn_src_hdr") + "]\n" + src;
		LlmClient client = BuildClient(useEdit: false);
		client.TimeoutSeconds = Math.Max(client.TimeoutSeconds, 180);
		List<ChatMsg> req = new List<ChatMsg>();
		req.Add(new ChatMsg("system", L10n.T("studio.trn.sys." + TrnLangKeys[lang])));
		req.Add(new ChatMsg("user", user));
		return client.Send(req);
	}

	// 0.60.1 — «번역» 탭 UI — 원문 붙여넣기 → 결과 언어 선택 → «게임 말투 번역».
	private void DrawStudioTranslate()
	{
		GUILayout.BeginVertical();
		if (_pack == null)
		{
			GUILayout.Label(L10n.T("studio.none"), Theme.Muted);
			GUILayout.EndVertical();
			return;
		}
		GUILayout.Label(L10n.T("studio.trn_hint"), Theme.Muted);
		GUILayout.BeginHorizontal();
		GUILayout.Label(L10n.T("studio.trn_lang_label"), Theme.Muted);
		for (int tl = 0; tl <= TrnAll; tl++) // 0.60.18 — «전체(입력 언어 제외)」 6번째 선택지
		{
			string tlLabel = TrnLangLabel(tl);
			bool tlOn = _studioTrnLang == tl;
			if (GUILayout.Toggle(tlOn, tlLabel, (tlOn ? Theme.SegOn : Theme.SegOff), GUILayout.Width(BtnW(tlLabel))) && !tlOn)
			{
				_studioTrnLang = tl;
			}
		}
		GUILayout.EndHorizontal();
		_studioTrnText = GUILayout.TextArea(_studioTrnText ?? string.Empty, GUILayout.Height(Theme.S(90f)));
		GUILayout.BeginHorizontal();
		GUI.enabled = !_studioTrnBusy;
		string trnGo = L10n.T("studio.trn.go");
		if (GUILayout.Button(trnGo, Theme.Primary, GUILayout.Width(BtnW(trnGo))))
		{
			RunStudioTrn();
		}
		GUI.enabled = true;
		if (_studioTrnBusy)
		{
			GUILayout.Label(L10n.T("studio.busy"), Theme.Muted);
		}
		GUILayout.EndHorizontal();
		GUILayout.Label(L10n.T("studio.trn_result"), Theme.Name);
		_studioTrnScroll = GUILayout.BeginScrollView(_studioTrnScroll, GUILayout.Height(Theme.S(150f)));
		if (string.IsNullOrEmpty(_studioTrnResult))
		{
			GUILayout.Label(L10n.T("studio.trn_result_empty"), Theme.Muted);
		}
		else
		{
			for (int to = 0; to < _studioTrnResult.Length; to += 1200)
			{
				GUILayout.Label(_studioTrnResult.Substring(to, Math.Min(1200, _studioTrnResult.Length - to)), _wrap);
			}
		}
		GUILayout.EndScrollView();
		GUILayout.BeginHorizontal();
		GUI.enabled = !string.IsNullOrEmpty(_studioTrnResult);
		string trnCopy = L10n.T("prf.copy");
		if (GUILayout.Button(trnCopy, GUILayout.Width(BtnW(trnCopy))))
		{
			GUIUtility.systemCopyBuffer = _studioTrnResult;
			_status = L10n.T("prf.copied");
			Log(_status);
		}
		GUI.enabled = true;
		string trnSave = L10n.T("studio.save"); // 0.60.2 — 번역 추출(결과 언어·원문 포함)
		GUI.enabled = !string.IsNullOrEmpty(_studioTrnResult);
		if (GUILayout.Button(trnSave, GUILayout.Width(BtnW(trnSave))))
		{
			StudioSaveButton("studio_translate", StudioTrnBody());
		}
		GUI.enabled = true;
		string trnClear = L10n.T("prf.clear");
		if (GUILayout.Button(trnClear, GUILayout.Width(BtnW(trnClear))))
		{
			_studioTrnResult = null;
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	// 0.60.1 — «게임 말투 번역» 워커 — 참고 표본(중국가는 lean 실대역 쌍, 나머지는 본편 한국어 말투 줄)을
	// user 메시지에 붙여 보낸다. 표본 준비(lean 두 테이블 읽기)는 워커 스레드에서 — UI 멈춤 없음.
	private void RunStudioTrn()
	{
		if (_studioTrnBusy)
		{
			return;
		}
		string src = (_studioTrnText ?? string.Empty).Trim();
		if (src.Length == 0)
		{
			_status = L10n.T("studio.trn.empty");
			Log(_status);
			return;
		}
		_studioTrnBusy = true;
		_studioTrnResult = null;
		int lang = _studioTrnLang;
		string root = _pack.Root;
		Thread thread = new Thread((ThreadStart)delegate
		{
			string result = null;
			string err = null;
			try
			{
				if (lang != TrnAll)
				{
					result = TrnRequest(lang, src, root);
				}
				else
				{
					// 0.60.18 — «전체(입력 언어 제외)」: 판정된 입력 언어를 뺀 나머지 언어로 순차 번역, 언어 제목으로 묶어 하나로 합친다.
					// 한 언어가 실패해도 블록에 사유를 적고 계속 진행한다(전부 실패만 실패로 본다).
					int skip = TrnDetectLang(src);
					StringBuilder all = new StringBuilder();
					int done = 0;
					int tries = 0;
					for (int ti = 0; ti < TrnLangs.Length; ti++)
					{
						if (ti == skip)
						{
							continue;
						}
						tries++;
						all.Append("━━━━ ").Append(TrnLangs[ti]).Append(" ━━━━\n");
						try
						{
							all.Append(TrnRequest(ti, src, root).Trim()).Append("\n\n");
							done++;
						}
						catch (Exception exl)
						{
							all.Append("※ ").Append(L10n.T("studio.trn.lang_fail")).Append(": ").Append(exl.Message).Append("\n\n");
						}
					}
					if (done == 0 && tries > 0)
					{
						err = all.ToString().Trim();
					}
					else
					{
						result = all.ToString().Trim();
					}
				}
			}
			catch (Exception ex)
			{
				err = ex.Message;
			}
			string r = result;
			string e = err;
			lock (_lock)
			{
				_studioTrnResults.Add(new object[2] { r, e });
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private void DrawSettingsTab(float W, float H)
	{
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_005d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0717: Unknown result type (might be due to invalid IL or missing references)
		//IL_072f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0734: Unknown result type (might be due to invalid IL or missing references)
		GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
		// 0.60.111 — 왼쪽 열(제공업체 버튼 + 안내 설명)을 통째로 스크롤한다. 3배 확대에서 설명이 창 아래로 잘리던 문제.
		GUILayout.BeginVertical((GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(210f)) });
		// 가로 스크롤은 끄고 세로만 — 내용 폭이 뷰포트보다 넓어져 버튼·설명이 좌우로 잘리던 문제.
		_providerGuideScroll = GUILayout.BeginScrollView(_providerGuideScroll, false, true, (GUILayoutOption[])(object)new GUILayoutOption[2]
		{
			GUILayout.Width(Theme.S(200f)),
			GUILayout.ExpandHeight(true)
		});
		// 모든 라벨·버튼 폭을 고정해 내용 폭이 뷰포트를 넘지 않게 한다.
		GUILayout.Label(L10n.T("ui.providers_title"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		for (int i = 0; i < Presets.Length; i++)
		{
			string presetName = PresetDisplayName(Presets[i]);
			if (GUILayout.Button(presetName, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) }))
			{
				ApplyPreset(Presets[i]);
			}
		}
		GUILayout.Label(L10n.T("ui.provider_free"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		GUILayout.Label(L10n.T("ui.provider_gpu"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		GUILayout.Label(L10n.T("ui.provider_local"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		GUILayout.Label(L10n.T("ui.provider_paid"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
#if !RELEASE
		GUILayout.Label(L10n.T("ui.provider_ds"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
#endif
		GUILayout.Label(L10n.T("ui.provider_cost"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		GUILayout.Label(L10n.T("ui.claude_note"), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(188f)) });
		GUILayout.EndScrollView();
		GUILayout.EndVertical();
		// 0.60.111 — 오른쪽 열도 통째로 스크롤한다. 버튼·필드가 창 밖으로 잘리던 문제.
		GUILayout.BeginVertical(Array.Empty<GUILayoutOption>());
		_settingsScroll = GUILayout.BeginScrollView(_settingsScroll, false, true, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.ExpandHeight(true) });
		float setAvail = Mathf.Max(Theme.S(300f), W - Theme.S(222f));
		float setUsed = 0f;
		void SetRow(float w)
		{
			if (setUsed > 0f && setUsed + w > setAvail)
			{
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				setUsed = 0f;
			}
			setUsed += w;
		}
		GUILayout.BeginHorizontal();
		string backLabel = L10n.T("ui.back_chat");
		SetRow(BtnW(backLabel));
		if (GUILayout.Button(backLabel, Theme.SegOff, GUILayout.Width(BtnW(backLabel))))
		{
			_tab = 0;
		}
		if (!IsRelease) // 배포판에는 팩 독립 복사를 숨긴다.
		{
			string copyLabel = L10n.T("ui.copy_pack");
			SetRow(BtnW(copyLabel));
			if (GUILayout.Button(copyLabel, GUILayout.Width(BtnW(copyLabel))))
			{
				CopyPackIndependent();
			}
		}
		string glBtn = L10n.T("ui.guidelines");
		SetRow(BtnW(glBtn));
		if (GUILayout.Button(glBtn, _showGuidelines ? Theme.SegOn : GUI.skin.button, GUILayout.Width(BtnW(glBtn))))
		{
			_showGuidelines = !_showGuidelines;
		}
		string updLabel = _updateBusy ? L10n.T("ui.update_checking") : L10n.T("ui.update_check");
		SetRow(BtnW(updLabel));
		if (GUILayout.Button(updLabel, GUILayout.Width(BtnW(updLabel))))
		{
			_updateChecked = true;
			StartUpdateCheck();
			_updateStatus = L10n.T("ui.update_checking");
		}
		GUILayout.EndHorizontal();
		GUILayout.Label(_copyBusy ? L10n.T("ui.copying_pack") : L10n.F("ui.current_pack", _pack.Root), _wrap);
		if (_updateLatest != null)
		{
			GUILayout.Label(L10n.F("ui.new_version", _updateLatest.Tag, PluginVersion), Theme.Name);
		}
		else if (!string.IsNullOrEmpty(_updateStatus))
		{
			GUILayout.Label(_updateStatus, Theme.Muted);
		}
		if (_showGuidelines)
		{
			// 공식 가이드라인 열람(현재 언어판). 공개판=배포물용 안내문, 개발 감사판=후속 개발자용 대조 기록.
			GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(L10n.T("ui.gl_public"), _guidelineView == 0 ? Theme.SegOn : GUI.skin.button, GUILayout.Width(Theme.S(90f))))
			{
				_guidelineView = 0;
			}
			if (!IsRelease && GUILayout.Button(L10n.T("ui.gl_audit"), _guidelineView == 1 ? Theme.SegOn : GUI.skin.button, GUILayout.Width(Theme.S(116f))))
			{
				_guidelineView = 1;
			}
			GUILayout.Label((IsRelease || _guidelineView == 0) ? L10n.T("ui.gl_hint_pub") : L10n.T("ui.gl_hint_audit"), Theme.Muted);
			GUILayout.EndHorizontal();
			_guidelinesScroll = GUILayout.BeginScrollView(_guidelinesScroll, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(280f)) });
			GUILayout.Label((IsRelease || _guidelineView == 0) ? Guidelines.PublicText : Guidelines.Text, _wrap, Array.Empty<GUILayoutOption>());
			GUILayout.EndScrollView();
		}
		// 0.60.95 — 프리셋별 다음 행동 안내: 제미나이·엑사원은 키 발급창만, 구글 무료 GPU·로컬 AI는 에이전트에게 지시서.
		if (_presetKind == "gemini" || _presetKind == "exaone")
		{
			string keyUrl = (_presetKind == "gemini") ? "https://aistudio.google.com/app/api-keys" : "https://docs.exaone.ai/ko/docs/overview";
			GUILayout.Label(L10n.T("ui.guide_key"), _wrap, Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(keyUrl, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(460f)) }))
			{
				Application.OpenURL(keyUrl);
			}
		}
		else if (_presetKind == "paid")
		{
			GUILayout.Label(L10n.T("ui.guide_key"), _wrap, Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(_presetKeyUrl, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(460f)) }))
			{
				Application.OpenURL(_presetKeyUrl);
			}
		}
		else if (_presetKind == "kaggle" || _presetKind == "colab" || _presetKind == "local")
		{
			GUILayout.Label(L10n.T("ui.guide_agent"), _wrap, Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(L10n.T("ui.guide_copy"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(120f)) }))
			{
				GUIUtility.systemCopyBuffer = L10n.F("ui.guide_prompt", GuideUrl(_presetKind));
				_status = L10n.T("ui.guide_copied");
			}
			GUILayout.Label(L10n.T("ui.guide_agent_noagent"), _wrap, Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(L10n.T("ui.guide_opencode_install"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(160f)) }))
			{
				Application.OpenURL("https://opencode.ai");
			}
		}
		GUILayout.Label(L10n.T("ui.api_addr_hint"), Array.Empty<GUILayoutOption>());
		GUI.SetNextControlName("lomchat_baseurl");
		_editBaseUrl = GUILayout.TextField(_editBaseUrl ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(24f)) });
		// 주소 칸을 벗어나면(포커스 해제) 그 주소의 제공업체 키로 전환한다 — 타이핑 도중에는 건드리지 않는다.
		if (GUI.GetNameOfFocusedControl() != "lomchat_baseurl" && !string.Equals(KeyStorageForUrl(_editBaseUrl), _baseUrlKeyLoaded, StringComparison.Ordinal))
		{
			_baseUrlKeyLoaded = KeyStorageForUrl(_editBaseUrl);
			_editKey = ApiKeyFor(_baseUrlKeyLoaded);
		}
		GUILayout.Label(L10n.F("ui.actual_request", LlmClient.Normalize(_editBaseUrl)), Array.Empty<GUILayoutOption>());
		GUILayout.Label(L10n.T("ui.model_hint"), Array.Empty<GUILayoutOption>());
		_editModel = GUILayout.TextField(_editModel ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(24f)) });
		GUILayout.Label(L10n.T("ui.api_key_hint"), Array.Empty<GUILayoutOption>());
		_editKey = GUILayout.PasswordField(_editKey ?? string.Empty, '●', (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(24f)) });
		if (!IsRelease) // 배포판에는 MaxTokens부터 아래 설정(진단·되돌리기까지)을 숨긴다 — 주소·모델·키만 남긴다.
		{
		GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
		GUILayout.Label("MaxTokens", (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(90f)) });
		_editMaxTokens = GUILayout.TextField(_editMaxTokens ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(70f)) });
		GUILayout.Label(L10n.T("ui.timeout_sec"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(90f)) });
		_editTimeout = GUILayout.TextField(_editTimeout ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(60f)) });
		GUILayout.Label("Temperature", (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(90f)) });
		_editTemp = GUILayout.TextField(_editTemp ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(60f)) });
		GUILayout.EndHorizontal();
		_useWorld.Value = GUILayout.Toggle(_useWorld.Value, L10n.T("ui.world_toggle"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(300f)) });
		GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
		GUILayout.Label(L10n.T("ui.output_reasoning"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(70f)) });
		if (GUILayout.Button(L10n.T("ui.follow_quality"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(96f)) }))
		{
			QualityValues(Quality, out var _, out var maxTokens, out var _, out var _);
			SetMaxTokens(maxTokens);
		}
		bool value = _thinkingOff.Value;
		bool flag = GUILayout.Toggle(value, L10n.T("ui.thinking_off"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(160f)) });
		if (flag != value)
		{
			_thinkingOff.Value = flag;
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			_status = string.Empty; // 하드코딩 표시 제거.
			Log(_status);
		}
		GUILayout.EndHorizontal();
		GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
		GUILayout.Label(L10n.T("ui.chat_lines"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(70f)) });
		_editHistory = GUILayout.TextField(_editHistory ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(48f)) });
		GUILayout.Label(L10n.F("ui.examples_n", ExamplesForQuality(Quality)), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(140f)) });
		bool recallVal = _recallHistory.Value;
		bool recallFlag = GUILayout.Toggle(recallVal, L10n.T("ui.recall_history"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(116f)) });
		if (recallFlag != recallVal)
		{
			_recallHistory.Value = recallFlag;
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			_status = string.Empty; // 하드코딩 표시 제거.
			Log(_status);
		}
		bool mfVal = _moodFirst.Value;
		bool mfFlag = GUILayout.Toggle(mfVal, L10n.T("ui.mood_dict"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(96f)) });
		if (mfFlag != mfVal)
		{
			_moodFirst.Value = mfFlag;
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			_status = string.Empty; // 하드코딩 표시 제거.
			Log(_status);
		}
		GUILayout.Label(L10n.T("ui.intro_paras"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(74f)) });
		_editIntroParas = GUILayout.TextField(_editIntroParas ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(48f)) });
		GUILayout.Label(L10n.F("ui.prompt_tokens", _promptTokens), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(140f)) });
		GUILayout.EndHorizontal();
		GUILayout.Label(L10n.T("ui.extra_json"), Array.Empty<GUILayoutOption>());
		_editExtra = GUILayout.TextField(_editExtra ?? string.Empty, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(24f)) });
		} // !IsRelease — MaxTokens·추론·대화 줄 설정은 개발판 전용. 저장·테스트·모델 버튼은 배포판도 쓴다.
		// 0.60.111 — 저장·테스트·모델 버튼 줄도 폭을 넘으면 다음 줄로(3배 확대에서 잘림 방지).
		setUsed = 0f;
		GUILayout.BeginHorizontal();
		string saveLabel = L10n.T("ui.save");
		SetRow(BtnW(saveLabel));
		if (GUILayout.Button(saveLabel, GUILayout.Width(BtnW(saveLabel)), GUILayout.Height(Theme.S(28f))))
		{
			SaveSettings();
		}
		string testLabel = L10n.T("ui.test_conn");
		SetRow(BtnW(testLabel));
		if (GUILayout.Button(testLabel, GUILayout.Width(BtnW(testLabel)), GUILayout.Height(Theme.S(28f))))
		{
			Test();
		}
		GUI.enabled = !_modelBusy;
		string modelsLabel = (!_modelBusy) ? L10n.T("ui.model_list") : L10n.T("ui.querying");
		SetRow(BtnW(modelsLabel));
		if (GUILayout.Button(modelsLabel, GUILayout.Width(BtnW(modelsLabel)), GUILayout.Height(Theme.S(28f))))
		{
			FetchModels();
		}
		GUI.enabled = !_checkBusy && _models.Count > 0;
		string checkLabel = (!_checkBusy) ? L10n.T("ui.check_models") : L10n.T("ui.checking");
		SetRow(BtnW(checkLabel));
		if (GUILayout.Button(checkLabel, GUILayout.Width(BtnW(checkLabel)), GUILayout.Height(Theme.S(28f))))
		{
			_checkConfirm = true;
		}
		GUI.enabled = true;
		if (!IsRelease)
		{
			string diagLabel = L10n.T("ui.diag");
			SetRow(BtnW(diagLabel));
			if (GUILayout.Button(diagLabel, GUILayout.Width(BtnW(diagLabel)), GUILayout.Height(Theme.S(28f))))
			{
				_showLog = true;
				Log("── " + diagLabel + " ──");
				string text = _pack.DiagReport();
				string[] array = text.Split('\n');
				for (int j = 0; j < array.Length; j++)
				{
					Log(array[j]);
				}
				_status = L10n.T("st.diag_log");
			}
			string restoreLabel = L10n.T("ui.restore");
			SetRow(BtnW(restoreLabel));
			if (GUILayout.Button(restoreLabel, GUILayout.Width(BtnW(restoreLabel)), GUILayout.Height(Theme.S(28f))))
			{
				LoadEditFromConfig();
				_status = L10n.T("st.cfg_reloaded");
			}
		}
		GUILayout.EndHorizontal();
		// 제미나이 무료 배정 안내 — [모델 연결 체크] 버튼 바로 아래에 둬서 눈에 띄게.
		if (_presetKind == "gemini")
		{
			GUILayout.Label(L10n.T("ui.guide_gemini_free"), _wrap, Array.Empty<GUILayoutOption>());
		}
		// 0.60.89 — 모델 연결 체크는 실행 전 확인: 목록의 모든 모델을 하나씩 호출한다.
		if (_checkConfirm)
		{
			GUILayout.Label(L10n.F("ui.check_warn", CheckTargets(_editBaseUrl).Length), _wrap, Array.Empty<GUILayoutOption>());
			GUILayout.BeginHorizontal(Array.Empty<GUILayoutOption>());
			if (GUILayout.Button(L10n.T("ui.check_confirm"), Theme.Primary, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(160f)) }))
			{
				_checkConfirm = false;
				CheckModels();
			}
			if (GUILayout.Button(L10n.T("ui.cancel"), (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(80f)) }))
			{
				_checkConfirm = false;
			}
			GUILayout.EndHorizontal();
		}
		// 0.60.88 — 연결이 확인된 모델만 표시 (체크 결과 우선, 없으면 실측 확인 목록). 개발판·배포판 공통.
		if (_models.Count > 0)
		{
			List<string> shown = new List<string>();
			bool fromCheck = false;
			lock (_lock)
			{
				if (_checkResults.Count > 0 && string.Equals(_checkUrl, _editBaseUrl, StringComparison.OrdinalIgnoreCase))
				{
					for (int ci = 0; ci < _checkResults.Count; ci++)
					{
						if ((bool)_checkResults[ci][1])
						{
							shown.Add((string)_checkResults[ci][0]);
						}
					}
					fromCheck = true;
				}
			}
			if (!fromCheck)
			{
				HashSet<string> verified = VerifiedModelsFor(_editBaseUrl);
				if (verified != null)
				{
					for (int vi = 0; vi < _models.Count; vi++)
					{
						if (verified.Contains(ModelBare(_models[vi])))
						{
							shown.Add(_models[vi]);
						}
					}
				}
				else
				{
					shown.AddRange(_models);
				}
			}
			if (shown.Count > 0)
			{
				GUILayout.Label(L10n.F("ui.models_checked", shown.Count, _models.Count), Array.Empty<GUILayoutOption>());
				_modelScroll = GUILayout.BeginScrollView(_modelScroll, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(70f)) });
				for (int k = 0; k < shown.Count; k++)
				{
					if (GUILayout.Button(shown[k], (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Width(Theme.S(420f)) }))
					{
						_editModel = shown[k];
					}
				}
				GUILayout.EndScrollView();
			}
			else if (_checkBusy)
			{
				GUILayout.Label(L10n.F("ui.checking_models", ((_checkTargetCount > 0) ? _checkTargetCount : _models.Count)), Theme.Muted);
			}
			else
			{
				GUILayout.Label(L10n.T("ui.no_checked_models"), Theme.Muted);
			}
		}
		if (!string.IsNullOrEmpty(_checkSummary))
		{
			GUILayout.Label(_checkSummary, Theme.Muted);
		}
		// 제미나이 무료 티어 사용량 — 모델별 1분(RPM·TPM)·오늘(RPD) 쓴 횟수.
		if (IsGeminiUrl(_editBaseUrl))
		{
			GUILayout.Label(L10n.T("ui.gemini_usage"), Theme.Name);
			foreach (LlmClient.ModelUsage u in LlmClient.GeminiUsage())
			{
				string mark = (string.Equals(u.Model, _editModel, StringComparison.OrdinalIgnoreCase)) ? " ●" : string.Empty;
				GUILayout.Label(L10n.F("ui.gemini_usage_line", u.Model + mark, u.UsedThisMinute, u.RpmLimit, u.TokensThisMinute, u.TpmLimit, u.UsedToday, u.RpdLimit), Theme.Muted);
			}
		}
		GUILayout.Label(Short(_status), _wrap, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(34f)) });
		DrawLogAndPrompt();
		GUILayout.EndScrollView(); // 오른쪽 열 스크롤
		GUILayout.EndVertical();
		GUILayout.EndHorizontal();
	}

	private void FetchModels()
	{
		if (_modelBusy)
		{
			return;
		}
		_modelBusy = true;
		_status = L10n.F("st.models_query", LlmClient.Normalize(_editBaseUrl) + "/models");
		string url = _editBaseUrl;
		string key = _editKey;
		int timeout = 20;
		if (int.TryParse(_editTimeout, out var result) && result > 5)
		{
			timeout = Math.Min(result, 30);
		}
		Thread thread = new Thread((ThreadStart)delegate
		{
			string text = null;
			string[] array = null;
			try
			{
				array = LlmClient.ListModels(url, key, timeout);
			}
			catch (Exception ex)
			{
				text = ex.Message;
			}
			lock (_lock)
			{
				_models.Clear();
				_checkResults.Clear(); // 새 목록이면 이전 체크 결과는 무효
				_checkUrl = string.Empty;
				_checkSummary = string.Empty;
				if (array != null)
				{
					for (int i = 0; i < array.Length; i++)
					{
						_models.Add(array[i]);
					}
				}
				_modelBusy = false;
				if (text == null)
				{
					_results.Add(new object[4]
					{
						true,
						"연결 성공 · 모델 " + _models.Count + "개 확인",
						null,
						null
					});
				}
				else
				{
					_results.Add(new object[3] { false, null, text });
				}
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// 0.60.88 — 모델 목록은 «지금 연결이 확인된 것만» 보여 준다.
	//          아직 체크 전이면 실측으로 확인된 모델만, 체크 후에는 그때의 결과만.
	private static string ModelBare(string id)
	{
		string t = (id ?? string.Empty).Trim();
		return t.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? t.Substring(7) : t;
	}

	private static HashSet<string> VerifiedModelsFor(string baseUrl)
	{
		string u = (baseUrl ?? string.Empty).ToLowerInvariant();
		if (u.Contains("generativelanguage.googleapis.com"))
		{
			// free-gpu-api docs/GEMINI.ko.md 2026-12-31: 등록 16개 중 채팅용 13개(판정 2·전사 1 제외).
			// gemini-flash-lite-latest는 서버가 최신 flash-lite로 알아서 돌리는 별칭 — 맨 앞에 둔다.
			// gemma-4-31b-it은 12-30 타임아웃이었으나 12-31 재프로브에서 200 응답(6.1초) 확인.
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"gemini-flash-lite-latest", "gemini-3.1-flash-lite", "gemini-3.1-flash-lite-preview",
				"gemini-2.5-flash", "gemini-3.5-flash-lite", "gemma-4-31b-it",
				"gemini-3-flash-preview", "gemini-3.5-flash", "gemma-4-26b-a4b-it",
				"gemini-3.8-flash", "gemini-3.6-flash", "gemini-helium", "gemini-4-hydrogen"
			};
		}
		if (u.Contains("api.exaone.ai"))
		{
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "k-exaone" };
		}
#if !RELEASE
		if (u.Contains("127.0.0.1:18081") || u.Contains("localhost:18081"))
		{
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "deepseek-chat", "deepseek-expert" };
		}
#endif
		if (u.Contains("trycloudflare.com"))
		{
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "qwen4-35b-a3b-gsq-rco-iq2_s", "inkling-2-mini-sq-10" };
		}
		return null;
	}

	// 체크 대상 — 실측 확인 목록(VerifiedModelsFor)이 있는 제공업체는 그 모델만(제미나이 5개).
	// 전체 75개에 다 부르면 시간·토큰이 과도하므로, 확인된 모델만으로 자동 체크한다.
	private string[] CheckTargets(string baseUrl)
	{
		HashSet<string> verified = VerifiedModelsFor(baseUrl);
		if (verified == null)
		{
			lock (_lock)
			{
				return _models.ToArray();
			}
		}
		string[] arr = new string[verified.Count];
		verified.CopyTo(arr);
		return arr;
	}

	// «모델 연결 체크» — 대상 모델(확인 목록 우선)에 작은 요청을 보내 지금 실제로 응답하는지 확인한다.
	private void CheckModels()
	{
		if (_checkBusy || _modelBusy || _models.Count == 0)
		{
			return;
		}
		_checkBusy = true;
		string url = _editBaseUrl;
		string key = _editKey;
		string[] models = CheckTargets(url);
		if (models.Length == 0)
		{
			_checkBusy = false;
			return;
		}
		_checkTargetCount = models.Length;
		Thread thread = new Thread((ThreadStart)delegate
		{
			List<object[]> rows = new List<object[]>();
			int okCount = 0;
			for (int i = 0; i < models.Length; i++)
			{
				string note = string.Empty;
				bool ok = false;
				try
				{
					LlmClient client = new LlmClient();
					client.BaseUrl = url;
					client.ApiKey = key;
					client.Model = models[i];
					client.MaxTokens = 64; // 사고 모델이 사고 토큰에 답이 다 먹혀 빈 응답으로 오판되는 것 방지
					client.Temperature = 0.0;
					client.TimeoutSeconds = 20;
					client.ExtraJson = MergeExtra(string.Empty, _thinkingOff.Value, url);
					string reply = client.Send(new List<ChatMsg> { new ChatMsg("user", "ok") });
					ok = !string.IsNullOrEmpty(reply);
					if (ok)
					{
						okCount++;
						note = "ok";
					}
					else
					{
						note = "빈 응답";
					}
				}
				catch (Exception ex)
				{
					note = Short(ex.Message);
				}
				rows.Add(new object[3] { models[i], ok, note });
			}
			lock (_lock)
			{
				_checkResults.Clear();
				_checkResults.AddRange(rows);
				_checkUrl = url;
				_checkBusy = false;
				_checkSummary = "모델 연결 체크 완료: " + models.Length + "개 중 " + okCount + "개 연결 가능";
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private static bool IsGeminiUrl(string url)
	{
		return !string.IsNullOrEmpty(url) && url.IndexOf("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	// 제미나이 모델 하나를 작은 요청으로 연결 확인하고, 결과를 체크 목록 행으로 남긴다.
	private bool ProbeGeminiModel(string url, string key, string model, List<object[]> rows)
	{
		bool ok = false;
		string note = string.Empty;
		try
		{
			LlmClient client = new LlmClient();
			client.BaseUrl = url;
			client.ApiKey = key;
			client.Model = model;
			client.MaxTokens = 64; // 사고 모델이 사고 토큰에 답이 다 먹혀 빈 응답으로 오판되는 것 방지
			client.Temperature = 0.0;
			client.TimeoutSeconds = 20;
			client.ExtraJson = MergeExtra(string.Empty, _thinkingOff.Value, url);
			ok = !string.IsNullOrEmpty(client.Send(new List<ChatMsg> { new ChatMsg("user", "ok") }));
			note = ok ? "ok" : "빈 응답";
		}
		catch (Exception ex)
		{
			note = Short(ex.Message);
		}
		rows.Add(new object[3] { model, ok, note });
		return ok;
	}

	// 무료 제미나이 끊김 자동 복구(백그라운드): ① gemini-flash-lite-latest(서버가 최신 flash-lite로 선택) 재확인
	//   ② 안 되면 무료 티어 채팅 모델 순회 ③ 그래도 안 되면 전체 모델 목록을 받아 전수 체크.
	//   연결되는 모델이 있으면 _model/_editModel에 넣고(메인 스레드에서 적용), 없으면 상태 문구만 남긴다.
	private void StartGeminiRecovery()
	{
		if (_geminiRecovering)
		{
			return;
		}
		_geminiRecovering = true;
		string url = _baseUrl.Value;
		string key = ApiKeyFor(KeyStorageForUrl(url));
		string cur = _model.Value;
		Thread thread = new Thread((ThreadStart)delegate
		{
			List<object[]> rows = new List<object[]>();
			string pick = null;
			try
			{
				if (ProbeGeminiModel(url, key, "gemini-flash-lite-latest", rows))
				{
					pick = "gemini-flash-lite-latest";
				}
				else
				{
					HashSet<string> verified = VerifiedModelsFor(url);
					if (verified != null)
					{
						// 채팅용 13개(1차에서 이미 본 별칭 제외): 빠른 500-RPD flash-lite → 14,400-RPD
						// gemma(입력 분당 16K) → 20-RPD flash 순.
						foreach (string m in new string[] { "gemini-3.1-flash-lite", "gemini-3.1-flash-lite-preview", "gemini-2.5-flash", "gemini-3.5-flash-lite", "gemma-4-31b-it", "gemini-3-flash-preview", "gemini-3.5-flash", "gemma-4-26b-a4b-it", "gemini-3.8-flash", "gemini-3.6-flash", "gemini-helium", "gemini-4-hydrogen" })
						{
							if (verified.Contains(m) && ProbeGeminiModel(url, key, m, rows))
							{
								pick = m;
								break;
							}
						}
					}
					if (pick == null)
					{
						try
						{
							string[] all = LlmClient.ListModels(url, key, 20);
							if (all != null)
							{
								foreach (string m in all)
								{
									if (string.Equals(m, "gemini-flash-lite-latest", StringComparison.OrdinalIgnoreCase)
										|| string.Equals(ModelBare(m), "gemini-flash-lite-latest", StringComparison.OrdinalIgnoreCase)
										|| string.Equals(m, "gemini-3.5-flash-lite", StringComparison.OrdinalIgnoreCase)
										|| string.Equals(ModelBare(m), "gemini-3.5-flash-lite", StringComparison.OrdinalIgnoreCase)
										|| string.Equals(m, cur, StringComparison.OrdinalIgnoreCase))
									{
										continue;
									}
									if (ProbeGeminiModel(url, key, m, rows))
									{
										pick = m;
										break;
									}
								}
							}
						}
						catch
						{
						}
					}
				}
			}
			catch (Exception ex)
			{
				Log("[제미나이 복구] 예외: " + ex.Message);
			}
			lock (_lock)
			{
				if (rows.Count > 0)
				{
					_checkResults.Clear();
					_checkResults.AddRange(rows);
					_checkUrl = url;
					_checkSummary = L10n.F("st.gemini_recover_checked", rows.Count);
				}
				_geminiRecovering = false;
				if (!string.IsNullOrEmpty(pick) && !string.Equals(pick, cur, StringComparison.OrdinalIgnoreCase))
				{
					_geminiRecoverPick = pick;
					_geminiRecoverMsg = L10n.F("st.gemini_recovered", pick);
				}
				else if (pick != null)
				{
					_geminiRecoverMsg = L10n.T("st.gemini_recovered_same");
				}
				else
				{
					_geminiRecoverMsg = L10n.T("st.gemini_recover_fail");
				}
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// GitHub Releases 최신 릴리스 조회(백그라운드). 새 버전이면 _updateLatest에 보관 — 설치는 승인 후에만.
	private void StartUpdateCheck()
	{
		if (_updateBusy)
		{
			return;
		}
		_updateBusy = true;
		Thread thread = new Thread((ThreadStart)delegate
		{
			UpdateChecker.Info info = UpdateChecker.FetchLatest();
			lock (_lock)
			{
				if (info != null && UpdateChecker.CompareVersions(info.Version, PluginVersion) > 0)
				{
					_updateLatest = info;
				}
				else
				{
					_updateStatus = "최신 버전입니다 (" + PluginVersion + ")";
				}
				_updateBusy = false;
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// 승인 후: 새 DLL 다운로드 → 게임 종료 후 교체·재시작 배치 실행 → 게임 종료.
	private void InstallUpdate()
	{
		if (_updateLatest == null || _updateBusy)
		{
			return;
		}
		_updateBusy = true;
		UpdateChecker.Info info = _updateLatest;
		string dest = Path.Combine(BepInEx.Paths.PluginPath, IsRelease ? ("LOMChat_" + info.Version + "_release.dll") : ("LOMChat_" + info.Version + ".dll"));
		string currentDll = string.Empty;
		try
		{
			currentDll = typeof(ChatPlugin).Assembly.Location;
		}
		catch
		{
		}
		Thread thread = new Thread((ThreadStart)delegate
		{
			bool ok = UpdateChecker.DownloadAndScheduleInstall(info, dest, currentDll);
			lock (_lock)
			{
				_updateBusy = false;
				_updateConfirm = false;
			}
			if (ok)
			{
				UnityEngine.Application.Quit();
			}
			else
			{
				_updateStatus = "업데이트 다운로드 실패 — 기존 버전 그대로입니다.";
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	private void DrawLogAndPrompt()
	{
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_004e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e9: Unknown result type (might be due to invalid IL or missing references)
		// 도구줄(1열)의 [로그] 토글이 이 패널을 열고 닫는다 — 중복 토글 제거(0.25.0).
		if (!IsRelease && _showLog)
		{
			_logScroll = GUILayout.BeginScrollView(_logScroll, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(88f)) });
			for (int i = 0; i < _log.Count; i++)
			{
				GUILayout.Label(_log[i], _wrap, Array.Empty<GUILayoutOption>());
			}
			if (_log.Count == 0)
			{
				GUILayout.Label("(기록 없음)", Array.Empty<GUILayoutOption>());
			}
			GUILayout.EndScrollView();
		}
		if (!IsRelease && _showPrompt && _tab == 0)
		{
			_promptScroll = GUILayout.BeginScrollView(_promptScroll, (GUILayoutOption[])(object)new GUILayoutOption[1] { GUILayout.Height(Theme.S(110f)) });
			GUILayout.TextArea((!string.IsNullOrEmpty(_systemPrompt)) ? _systemPrompt : "(인물을 고르면 만들어집니다)", Array.Empty<GUILayoutOption>());
			GUILayout.EndScrollView();
		}
	}

	private void SetMaxTokens(int v)
	{
		_maxTokens.Value = v;
		_editMaxTokens = v.ToString(CultureInfo.InvariantCulture);
		try
		{
			((BaseUnityPlugin)this).Config.Save();
		}
		catch
		{
		}
		_status = string.Empty; // MaxTokens 표시 제거(프롬프트·토큰 관련).
		Log(_status);
	}

	// 프리셋 버튼 표시명 — URL·모델로 판별해 현재 언어의 L10n 키를 쓴다(원본 Name은 한국어).
	private static string PresetDisplayName(Preset p)
	{
		string u = (p.Url ?? string.Empty).ToLowerInvariant();
		if (u.Contains("generativelanguage.googleapis.com"))
		{
			return L10n.T("ui.preset_gemini");
		}
		if (u.Contains("api.exaone.ai"))
		{
			return L10n.T("ui.preset_exaone");
		}
		if (u.Contains("trycloudflare.com"))
		{
			return ((p.Name ?? string.Empty).IndexOf("Colab", StringComparison.OrdinalIgnoreCase) >= 0) ? L10n.T("ui.preset_colab") : L10n.T("ui.preset_kaggle");
		}
		if (u.Contains("127.0.0.1:18081"))
		{
			return ((p.Model ?? string.Empty).IndexOf("expert", StringComparison.OrdinalIgnoreCase) >= 0) ? L10n.T("ui.preset_ds_expert") : L10n.T("ui.preset_ds_chat");
		}
		if (u.Contains("localhost:8888"))
		{
			return L10n.T("ui.preset_local");
		}
		if (u.Contains("api.openai.com"))
		{
			return L10n.T("ui.preset_openai");
		}
		if (u.Contains("api.deepseek.com"))
		{
			return L10n.T("ui.preset_deepseek");
		}
		if (u.Contains("api.moonshot.ai"))
		{
			return L10n.T("ui.preset_kimi");
		}
		if (u.Contains("open.bigmodel.cn"))
		{
			return L10n.T("ui.preset_glm");
		}
		if (u.Contains("api.siliconflow.cn"))
		{
			return L10n.T("ui.preset_siliconflow");
		}
		if (u.Contains("openrouter.ai"))
		{
			return L10n.T("ui.preset_openrouter");
		}
		return p.Name ?? string.Empty;
	}

	private void ApplyPreset(Preset p)
	{
		_editBaseUrl = p.Url;
		if (!string.IsNullOrEmpty(p.Model))
		{
			_editModel = p.Model;
		}
		// Kaggle·Colab은 플레이스홀더 URL이 같으므로 종류별 키 칸을 쓴다.
		string storageKey = (p.Url ?? string.Empty).Contains("<tunnel>")
			? ("preset:" + (((p.Name ?? string.Empty).IndexOf("Colab", StringComparison.OrdinalIgnoreCase) >= 0) ? "colab" : "kaggle"))
			: KeyStorageForUrl(p.Url);
		_editKey = ApiKeyFor(storageKey); // 그 제공업체의 키만 불러온다(없으면 비움)
		_baseUrlKeyLoaded = storageKey;
		string u = (p.Url ?? string.Empty).ToLowerInvariant();
		_presetKind = u.Contains("generativelanguage.googleapis.com") ? "gemini"
			: (u.Contains("api.exaone.ai") ? "exaone"
			: (u.Contains("trycloudflare.com") ? ((p.Name ?? string.Empty).IndexOf("Colab", StringComparison.OrdinalIgnoreCase) >= 0 ? "colab" : "kaggle")
			: ((u.Contains("127.0.0.1:11434") || u.Contains("localhost:8888")) ? "local" : "other")));
		_presetKeyUrl = u.Contains("api.openai.com") ? "https://platform.openai.com/api-keys"
			: (u.Contains("api.deepseek.com") ? "https://platform.deepseek.com/api_keys"
			: (u.Contains("platform.moonshot") ? "https://platform.moonshot.ai/console/api-keys"
			: (u.Contains("open.bigmodel.cn") ? "https://open.bigmodel.cn/console/apikey"
			: (u.Contains("api.siliconflow.cn") ? "https://cloud.siliconflow.com/account/ak"
			: (u.Contains("openrouter.ai") ? "https://openrouter.ai/keys" : string.Empty)))));
		if (!string.IsNullOrEmpty(_presetKeyUrl))
		{
			_presetKind = "paid";
		}
		_status = string.Empty; // 하드코딩 프리셋 선택 줄 제거.
	}

	// 에이전트에게 건네줄 지시서 주소 — 현재 언어판으로 (원본은 한국어).
	private static string GuideUrl(string kind)
	{
		string suffix = (Lang.Cur == Lang.ZhCn) ? ".zh-CN.md" : ((Lang.Cur == Lang.ZhTw) ? ".zh-TW.md" : ((Lang.Cur == Lang.Ja) ? ".ja.md" : ((Lang.Cur == Lang.Ko) ? ".ko.md" : ".md")));
		if (kind == "kaggle")
		{
			return "https://github.com/5thsun1-ux/free-gpu-api/blob/main/README" + suffix;
		}
		if (kind == "colab")
		{
			return "https://github.com/5thsun1-ux/free-gpu-api/blob/main/docs/SETUP_256K" + suffix;
		}
		return "https://github.com/5thsun1-ux/free-gpu-api/blob/main/local-ai/LOCAL_AI_AGENT_GUIDE" + suffix;
	}

	private void SaveSettings()
	{
		_baseUrl.Value = (_editBaseUrl ?? string.Empty).Trim();
		_model.Value = (_editModel ?? string.Empty).Trim();
		_apiKey.Value = _editKey ?? string.Empty; // 현재 저장 URL용 단일 키 호환 유지
		SaveApiKey(!string.IsNullOrEmpty(_baseUrlKeyLoaded) ? _baseUrlKeyLoaded : KeyStorageForUrl(_editBaseUrl), _editKey ?? string.Empty); // 그 제공업체 키 칸에만 저장
		_baseUrlKeyLoaded = KeyStorageForUrl(_editBaseUrl);
		_extraJson.Value = (_editExtra ?? string.Empty).Trim();
		if (int.TryParse(_editMaxTokens, out var result) && result > 0)
		{
			_maxTokens.Value = result;
		}
		if (int.TryParse(_editTimeout, out result) && result > 5)
		{
			_timeout.Value = result;
		}
		if (int.TryParse(_editHistory, out result) && result >= 2)
		{
			_historyLines.Value = Math.Min(40, result);
		}
		if (int.TryParse(_editIntroParas, out result) && result >= 0)
		{
			_introParas.Value = Math.Min(6, result);
		}
		if (float.TryParse(_editTemp, NumberStyles.Float, CultureInfo.InvariantCulture, out var result2))
		{
			_temperature.Value = Mathf.Clamp(result2, 0f, 2f);
		}
		try
		{
			((BaseUnityPlugin)this).Config.Save();
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning((object)("설정 저장 실패: " + ex.Message));
		}
		LoadEditFromConfig();
		if (_current != null)
		{
			BuildSystem();
		}
		_status = L10n.F("st.saved_url", LlmClient.Normalize(_baseUrl.Value), Nz(_model.Value, "-"));
		Log(_status);
		base.Logger.LogInfo((object)("[chat] 설정 저장 " + _status));
	}

	private void QualityValues(int q, out int budget, out int maxTokens, out int history, out int inputCap)
	{
		switch (q)
		{
		// budget = 기초(시스템) 프롬프트 예산(5~6천), maxTokens = 출력 토큰만 제한.
		// 입력 토큰은 inputCap까지 히스토리를 늘렸다가 넘으면 오래된 줄부터 압축(제거)한다(Send).
		case 0:
			budget = 5500;
			maxTokens = 1600; // 출력 한도 상향 — 턴당 입력 증가분도 커지므로 입력 한계도 넓혀 30턴에 한 번 압축되게
			history = 40;
			inputCap = 32000; // 기초 5,500 + 30턴 × 약 900토큰
			break;
		case 2:
			budget = 9000;
			maxTokens = 3200;
			history = 40;
			inputCap = 256000;
			break;
		case 3:
			budget = 0;
			maxTokens = 0;
			history = 40;
			inputCap = 0;
			break;
		default:
			budget = 6000;
			maxTokens = 2000;
			history = 40;
			inputCap = 128000;
			break;
		}
	}

	internal static string QualityName(int q)
	{
		return q switch
		{
			0 => L10n.T("ui.q0"), 
			2 => L10n.T("ui.q2"), 
			3 => L10n.T("ui.q3"), 
			_ => L10n.T("ui.q1"), 
		};
	}

	private void SetQuality(int q)
	{
		if (_quality.Value != q)
		{
			_quality.Value = q;
			QualityValues(q, out var budget, out var maxTokens, out var history, out var inputCap);
			_maxTokens.Value = maxTokens;
			_historyLines.Value = history;
			_editMaxTokens = maxTokens.ToString(CultureInfo.InvariantCulture);
			_editHistory = history.ToString(CultureInfo.InvariantCulture);
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			if (_current != null)
			{
				BuildSystem();
			}
			_status = string.Empty; // 품질 프롬프트·토큰 표시 제거.
			Log(_status);
		}
	}

	internal static string ScopeName(int s)
	{
		return s switch
		{
			1 => L10n.T("st.sc_now"), 
			2 => L10n.T("st.sc_none"), 
			_ => L10n.T("st.sc_all"), 
		};
	}

	internal static string ExplainName(int e)
	{
		return (e != 1) ? L10n.T("st.ex_indirect") : L10n.T("st.ex_direct");
	}

	private void SetDataScope(int v)
	{
		if (_dataScope.Value != v)
		{
			_dataScope.Value = v;
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			if (_current != null)
			{
				BuildSystem();
			}
			_status = L10n.F("st.scope_set", ScopeName(v)) + ((v != 2) ? string.Empty : L10n.T("st.scope_off"));
			Log(_status);
		}
	}

	private void SaveToggle()
	{
		try
		{
			((BaseUnityPlugin)this).Config.Save();
		}
		catch
		{
		}
		_status = L10n.F("st.search_saved", L10n.T((!_internalSearch.Value) ? "st.off" : "st.on"), L10n.T((!_webSearch.Value) ? "st.off" : "st.on"));
		Log(_status);
	}

	private void SetSecretary(bool on)
	{
		if (_secretary.Value != on)
		{
			_secretary.Value = on;
			if (on && _maxTokens.Value > 0 && _maxTokens.Value < 3000)
			{
				_maxTokens.Value = 4000;
				_editMaxTokens = "4000";
			}
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			if (_current != null)
			{
				BuildSystem();
			}
			_status = string.Empty; // 하드코딩 표시 제거.
			Log(_status);
		}
	}

	private void SetExplain(int v)
	{
		if (_explain.Value != v)
		{
			_explain.Value = v;
			try
			{
				((BaseUnityPlugin)this).Config.Save();
			}
			catch
			{
			}
			if (_current != null)
			{
				BuildSystem();
			}
			_status = L10n.F("st.explain_set", ExplainName(v));
			Log(_status);
		}
	}

	// 언어 전환(0.53.0 — 요구 2-1): 맨 윗줄 버튼이 호출. 설정에 저장하고 시스템 프롬프트를 곧장 그 언어로 재조립한다.
	// 이미 열려 있는 다른 대화는 다음에 열릴 때(또는 다음 Send의 fresh 조합 때) 새 언어를 반영한다.
	private void SetLanguage(int v)
	{
		v = Lang.Normalize(v);
		if (_language.Value == v && Lang.Cur == v)
		{
			return;
		}
		_language.Value = v;
		Lang.Cur = v;
		try
		{
			((BaseUnityPlugin)this).Config.Save();
		}
		catch
		{
		}
		if (_current != null)
		{
			BuildSystem();
		}
		_status = L10n.F("st.lang", Lang.Label(v));
		Log(_status);
		ReportLanguageDiagnostics();
	}

	// 0.53.2 언어 진단 — 그 언어의 자료 테이블을 곧장 올리고, 인물 이름이 id로 몇 개 해석되는지 세어 로그에 남긴다.
	// 부팅 시(Language≠0)와 언어 전환 때 모두 호출해, 세션 로그만으로 정상 여부를 판별할 수 있게 한다.
	private void ReportLanguageDiagnostics()
	{
		int v = Lang.Cur;
		if (v == 0 || _pack == null || _pack.People.Count == 0)
		{
			return;
		}
		int tableKeys = TextSource.WarmUp();
		int resolved = 0;
		for (int pi2 = 0; pi2 < _pack.People.Count; pi2++)
		{
			PersonaCard pp2 = _pack.People[pi2];
			string nm2 = TextSource.CharacterName(pp2.Id, pp2.Name);
			if (!string.IsNullOrEmpty(nm2) && !TextSource.HasHangul(nm2))
			{
				resolved++;
			}
		}
		Log("[언어] " + Lang.Label(v) + " · 자료 " + ((v == 3) ? (((tableKeys > 0) ? "JPMOD 런타임 활성" : "JPMOD 미활성(간체 폴백)")) : (tableKeys + "키")) + " · 이름 id 해석 " + resolved + "/" + _pack.People.Count);
		// 한글로 남은 그룹 진단 — 표시명이 왜 안 바뀌었는지(Rep/BaseId/조회 결과)를 한 번에 본다.
		int bad = 0;
		foreach (Group gg in _groups)
		{
			string disp = GroupDisplayName(gg);
			if (TextSource.HasHangul(disp))
			{
				bad++;
				if (bad <= 30)
				{
					string repId = (gg.Rep != null) ? gg.Rep.Id : "<null>";
					Log("[이름미해석] 그룹=" + gg.Name + " 표시=" + disp + " Rep=" + repId + " BaseId=" + (gg.BaseId ?? "<null>")
						+ " Rep조회=" + (LocalizedNameOf(repId) ?? "<null>")
						+ " Base조회=" + (LocalizedNameOf(gg.BaseId) ?? "<null>")
						+ " 멤버=" + string.Join(",", gg.Members.ConvertAll((PersonaCard m) => m.Id).ToArray()));
				}
			}
		}
		if (bad > 0)
		{
			Log("[이름미해석] 총 " + bad + "개 그룹이 한글로 남음");
		}
	}

	private static bool Matches(PersonaCard c, string filter)
	{
		if (string.IsNullOrEmpty(filter))
		{
			return true;
		}
		if (c.Id != null && c.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return true;
		}
		if (c.Name != null && c.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return true;
		}
		return false;
	}

	// ── 내장 자료 추출(0.53.6) — LOMExtract 플러그인 없이 config\LOMChat\pack을 직접 만든다 ──
	private static bool ExtractReady()
	{
		try
		{
			Type type = LOMExtract.GameBridge.FindType("Mortal.Core.LocalizationManager");
			if (type == null)
			{
				type = LOMExtract.GameBridge.FindTypeBySimpleName("LocalizationManager");
			}
			if (type == null)
			{
				return false;
			}
			object obj = LOMExtract.GameBridge.Instance(type);
			return obj != null && LOMExtract.GameBridge.Member(obj, "LocaleResolver") != null;
		}
		catch
		{
			return false;
		}
	}

	// 지목 지도 보충(0.60.21): StoryCharacterConfig가 로드된 뒤 초상 목록만 뽑아 portraits.txt에 쓴다.
	//   타이틀 화면 추출에서 0개였던 경우를 메운다. 항목이 아직 없으면 다음 주기에 재시도(15초 간격).
	private void TryExtractPortraits()
	{
		try
		{
			LOMExtract.PortraitSource ps = new LOMExtract.PortraitSource();
			ps.Read();
			if (ps.Rows.Count == 0)
			{
				return; // 아직 미로드 — 다음 주기 재시도
			}
			List<string[]> rows = new List<string[]>();
			for (int i = 0; i < ps.Rows.Count; i++)
			{
				rows.Add(new string[3] { ps.Rows[i].Id, ps.Rows[i].Expr, ps.Rows[i].Address });
			}
			LOMExtract.Pack.WriteRows(Path.Combine(_pack.Root, "portraits.txt"), rows, "id\t표정\t주소");
			Log("[초상] 지목 지도 보충 " + ps.Rows.Count + "항목 → portraits.txt");
			_portraits.PackRoot = _pack.Root;
			_portraits.ReloadTruth();
		}
		catch (Exception ex)
		{
			Log("[초상] 지목 지도 보충 실패: " + ex.Message);
		}
	}

	private void BeginExtract()
	{
		if (_extractBusy)
		{
			return;
		}
		_extractBusy = true;
		_status = string.Empty;
		Log(_status);
		try
		{
			StartCoroutine(RunExtract());
		}
		catch (Exception ex)
		{
			_extractBusy = false;
			_status = string.Empty;
			Log(_status);
		}
	}

	private System.Collections.IEnumerator RunExtract()
	{
		string root = Path.Combine(Paths.ConfigPath, "LOMChat", "pack");
		LOMExtract.ExtractOptions opt = new LOMExtract.ExtractOptions
		{
			Root = root,
			Lean = true,
			Enums = true,
			Persona = true,
			Portraits = true,
			Assets = true,
			Story = true,
			World = true,
			AllLanguages = _extractAllLangs == null || _extractAllLangs.Value
		};
		System.Collections.IEnumerator it = LOMExtract.ExtractRunner.Run(this, opt);
		while (true)
		{
			bool moved;
			try
			{
				moved = it.MoveNext();
			}
			catch (Exception ex)
			{
				_extractBusy = false;
				_status = string.Empty;
				Log("[추출] 실패: " + ex);
				yield break;
			}
			if (!moved)
			{
				break;
			}
			yield return it.Current;
		}
	}

	// IExtractHost — 추출 코드가 진행 상황을 알려 온다. 내부 진행 라벨은 한글이라 한국어 외 언어에서는 혼합 금지 원칙에 따라 한 줄로만 보여 준다.
	void LOMExtract.IExtractHost.SetProgress(string text)
	{
		if (Lang.Cur == Lang.Ko && !string.IsNullOrEmpty(text))
		{
			_status = string.Empty;
		}
		else
		{
			_status = string.Empty;
		}
	}

	void LOMExtract.IExtractHost.FinishExtract(string root, string coverage, string summary)
	{
		_extractBusy = false;
		try
		{
			base.Logger.LogInfo((object)("LOMChat [추출] 완료 · 팩: " + root));
			if (!string.IsNullOrEmpty(summary))
			{
				string[] lines = summary.Split('\n');
				for (int i = 0; i < lines.Length; i++)
				{
					base.Logger.LogInfo((object)("  [추출] " + lines[i]));
				}
			}
		}
		catch
		{
		}
		_status = string.Empty;
		Log(_status);
		ReloadPack(); // 새 팩(config\LOMChat\pack) 즉시 반영 — _packMissing도 ReloadPack에서 갱신
	}

	// 0.59.3 — 인명사전 적용: 팩 로딩 직후, BuildGroups «전에» 실명 교체(배역→인명 이동이/groups·프롬프트에 자동 반영되도록).
	private void ApplyRealNames()
	{
		try
		{
			int num = 0;
			foreach (PersonaCard p2 in _pack.People)
			{
				if (p2 != null && !string.IsNullOrEmpty(p2.Id))
				{
					string realName;
					if (RealNameById.TryGetValue(p2.Id, out realName) && !string.IsNullOrEmpty(realName) && p2.Name != realName)
					{
						p2.Name = realName;
						num++;
					}
				}
			}
			if (num > 0)
			{
				Log("[인명사전] 대명사·배역 중 실명을 밝힌 인물 " + num + "명 → 인명 전환");
			}
		}
		catch
		{
		}
	}

	private void ReloadPack()
	{
		_pack = new PackLoader();
		bool flag = _pack.Locate(_packDir.Value);
		_packMissing = !flag;
		TextSource.Configure(_pack.Root); // 언어 전환 자료 테이블도 새 팩 경로를 가리키게
		GameSearch.Invalidate(); // 0.60.0 — «창작 지원» 검색 색인은 새 팩에서 다시 만든다
		_storyLog = new StoryLog(_pack);
		_storyLog.LiveText = GameProgress.LegendText;
		_moodMapCache.Clear();
		_pack.EnsureLineCounts(); // «3줄 이하 숨김»이 실제 대사 수를 보도록 먼저 채운다
		ApplyRealNames(); // 0.59.3 — 인명사전: 실명 교체는 BuildGroups «전에»
		BuildGroups();
		// 팩 준비·인물 수 상태 메시지는 화면에 띄우지 않는다(로그에만 남김).
		Log((!flag) ? "팩을 찾지 못했습니다" : ("팩 다시 읽음 · 인물 " + _groups.Count + "명 (원자료 조각 " + _pack.People.Count + ")"));
		_status = string.Empty;
	}

	private string NotePath(string id, string kind)
	{
		string text = Path.Combine(Paths.ConfigPath, "LOMChat", "notes");
		try
		{
			Directory.CreateDirectory(text);
		}
		catch
		{
		}
		return Path.Combine(text, id + "." + kind + ".txt");
	}

	private void LoadNotes(PersonaCard c)
	{
		_noteFor = ((c != null) ? c.Id : string.Empty);
		_notePersona = string.Empty;
		_noteStory = string.Empty;
		if (c == null || string.IsNullOrEmpty(c.Id))
		{
			return;
		}
		try
		{
			if (File.Exists(NotePath(c.Id, "persona")))
			{
				_notePersona = File.ReadAllText(NotePath(c.Id, "persona"), Encoding.UTF8);
			}
			// 상황설정은 '이번 대화창 전용'으로 바뀌어 파일에서 읽지 않는다(항상 빈칸 시작).
		}
		catch (Exception ex)
		{
			base.Logger.LogWarning((object)("메모 읽기 실패: " + ex.Message));
		}
	}

	private void SaveNotes()
	{
		if (_current == null)
		{
			return;
		}
		try
		{
			File.WriteAllText(NotePath(_current.Id, "persona"), _notePersona ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			BuildSystem();
			_status = L10n.T("st.note_saved");
			Log(_status);
		}
		catch (Exception ex)
		{
			_status = L10n.F("st.note_fail", ex.Message);
		}
	}

	private void Select(PersonaCard c)
	{
		_current = c;
		_editIdx = -1;
		if (!_groupMode)
		{
			_history = _sessions.Load(c.Id);
		}
		LoadNotes(c);
		BuildSystem();
		_status = L10n.F("st.lines_loaded", _history.Count);
	}

	private void BuildSystem()
	{
		if (_current == null)
		{
			_systemPrompt = string.Empty;
			return;
		}
		int dataScope = DataScope;
		int explainMode = ExplainMode;
		List<string> moodCodes = MoodCodesNow(); // 이 인물이 가진 표정 코드 — 예시 샘플링 필터와 프롬프트 주입에 함께 쓴다
		List<string[]> list = null;
		List<string[]> list2;
		List<string[]> favorEarly = null;
		if (dataScope == 2)
		{
			list2 = new List<string[]>();
			Log("[자료] 없음 — 수집 생략(인물지·대사·세계관 미포함)");
		}
		else
		{
			List<string> idsForLines = ((_currentGroup != null && _currentGroup.Members.Count > 1) ? _currentGroup.MemberIds : new List<string> { _current.Id });
			List<string[]> pool = LinesPool(idsForLines);
			// [호감도 단계의 실제 대사](0.54.9) — 말투 샘플링 전에 먼저 확보한다. 감정·호감 블록이 12개를 못 채우면 그 부족분을 비율별 추가에 얹는다(사용자 규칙).
			favorEarly = PickFavorExamples();
			int favorShort = GroupToneNow(moodCodes) ? Math.Max(0, 12 - (favorEarly?.Count ?? 0)) : 0;
			list2 = PickExamples(pool, idsForLines, ExamplesForQuality(Quality), moodCodes, favorShort);
			if (_useWorld != null && _useWorld.Value)
			{
				string name = (string.IsNullOrEmpty(_current.Name) ? _current.Id : _current.Name);
				list = _pack.SearchWorld(name, _current.Id, (Quality == 0) ? 6 : ((Quality == 1) ? 12 : ((Quality == 2) ? 24 : 30)));
				string lastWorldReason = _pack.LastWorldReason;
				if (list.Count == 0)
				{
					Log("[세계관] " + (lastWorldReason ?? "0건"));
				}
				else
				{
					Log("[세계관] " + list.Count + "건 넣음" + ((!string.IsNullOrEmpty(lastWorldReason)) ? (" (" + lastWorldReason + ")") : string.Empty));
				}
			}
			Log("[자료] " + ScopeName(dataScope) + " · 대사 풀 " + pool.Count + "건 → 표정 예시 " + list2.Count + "건 · 세계관 " + (list?.Count ?? 0) + "건");
		}
		Log("[설명] " + ExplainName(explainMode));
		QualityValues(Quality, out var budget, out var _, out var _, out var _);
		PromptOptions promptOptions = new PromptOptions();
		promptOptions.DataScope = dataScope;
		promptOptions.Explain = explainMode;
		promptOptions.TokenBudget = budget;
		promptOptions.Examples = list2.Count; // 표정당 1 + 추가칸으로 채워진 실제 개수
		promptOptions.IntroParas = (Quality == 0) ? 4 : ((Quality == 1) ? 6 : 9);
		promptOptions.IntroUnlock = ComputeIntroUnlock(_current);
		promptOptions.WorldRows = (Quality == 0) ? 6 : ((Quality == 1) ? 12 : ((Quality == 2) ? 24 : 30));
		promptOptions.Secretary = _secretary.Value;
		promptOptions.Spoiler = _spoiler.Value;
		promptOptions.SpoilerLevel = Mathf.Clamp(_spoilerMode.Value, 0, 2);
		promptOptions.PersonaNote = ((_current == null || !(_noteFor == _current.Id)) ? string.Empty : _notePersona);
		if (string.IsNullOrEmpty(promptOptions.PersonaNote) && _currentGroup != null && _currentGroup.PersonaNotes != null)
		{
			string langKey = (Lang.Cur == Lang.Ja) ? "ja" : ((Lang.Cur == Lang.ZhCn) ? "zh_cn" : ((Lang.Cur == Lang.ZhTw) ? "zh_tw" : "ko"));
			string groupPersona;
			if (_currentGroup.PersonaNotes.TryGetValue(langKey, out groupPersona))
			{
				promptOptions.PersonaNote = string.IsNullOrEmpty(_currentGroup.SectLabel) ? groupPersona : ("소속: " + _currentGroup.SectLabel + ". " + groupPersona);
			}
		}
		promptOptions.StoryNote = ((_current == null || !(_noteFor == _current.Id)) ? string.Empty : _noteStory);
		promptOptions.PlayerName = _playerName.Value;
		promptOptions.UserName = _userName.Value;
		promptOptions.StageDirections = _stageDirections.Value;
		promptOptions.Paragraphs = Math.Max(1, Math.Min(5, _paragraphs.Value));
		List<string> withLog;
		List<string> heardLog;
		string gameDate;
		BuildStoryLogs(out withLog, out heardLog, out gameDate);
		promptOptions.WithLog = withLog;
		promptOptions.HeardLog = heardLog;
		promptOptions.GameDate = gameDate;
		promptOptions.RelationLines = BuildRelationLines();
		promptOptions.RelationHeadline = _relationHeadline ?? string.Empty;
		promptOptions.FavorExampleKeys = favorEarly; // 샘플링 전에 확보한 것 그대로(부족분 계산과 렌더가 같은 목록을 봄)
		promptOptions.FlagRows = PickFlagRows(); // [공략 진행 — 이벤트 플래그](0.56.0) — 히로인이 아니면 null
		int q = Quality; // 품질별 최근 자료 개수 — 낮음은 최소 프롬프트를, 높음은 맥락을 지킨다.
		promptOptions.RecentChat = RecentGameLines((q == 0) ? 3 : 6); // [게임 안의 최근 대화](0.58.17)
		promptOptions.RecentWithMe = RecentWithPartnerLines((q == 0) ? 6 : ((q == 1) ? 12 : 24)); // [화자와의 최근 대화](0.58.17)
		promptOptions.LastMood = ResolveNowMood(); // [지금 감정](0.58.15)
		promptOptions.LastMoodLines = NowMoodExampleLines(_lastMoodResolved, (q == 0) ? 4 : ((q == 1) ? 8 : 12)); // 전체 풀에서 그 표정의 실제 대사
		promptOptions.RecentStory = RecentGameStoryLines((q == 0) ? 4 : ((q == 1) ? 8 : 12)); // [게임 안의 최근 이야기](0.57.8)
		promptOptions.MoodCodes = moodCodes;
		promptOptions.GroupMoodTone = GroupToneNow(moodCodes); // «표정 사전» —cached 시스템 프롬프트도 같은 방식으로 조립
		promptOptions.Tools = _tools.Value && ((promptOptions.DataScope != 2 && _internalSearch.Value) || _webSearch.Value); // [도구 호출] 절 노출 기준(Send와 동일)
		if (_memoryEnabled.Value) // 0.59.0 — [필수 HOOK]+[사용자 지침]+[장기 기억] (로컬 MemoryStore)
		{
			int memCap = Math.Min(Math.Max(1000, _memoryChars.Value), (Quality == 0) ? 3000 : ((Quality == 1) ? 6000 : 9000));
			promptOptions.MemoryOn = true;
			promptOptions.MemoryGuidelines = MemoryStore.GuidelinesText(Math.Min(4000, memCap / 2));
			promptOptions.MemoryFacts = MemoryStore.FactsText(memCap, null, ActiveKey());
		}
		promptOptions.NovelBlock = NovelText(); // 0.59.1 — 소설 형식 + 배경 설명
		_lastLines = list2;
		_lastWorld = list;
		_lastOpt = promptOptions;
		_systemPrompt = PromptBuilder.System(_current, list2, list, _userName.Value, promptOptions);
		_lastGroupSuffix = ((_groupMode && _groupChat.Count > 1) ? GroupRulesText() : string.Empty);
		_systemPrompt = _systemPrompt + _lastGroupSuffix;
		int anM = Mathf.Clamp(_answerMode.Value, 0, 2);
		if (anM == 0)
		{
			_systemPrompt = _systemPrompt + L10n.T("pb.an_fast");
		}
		else if (anM == 2)
		{
			_systemPrompt = _systemPrompt + L10n.T("pb.an_think");
		}
		if (_hints.Value)
		{
			_systemPrompt = _systemPrompt + L10n.T("pb.hints");
		}
		_promptTokens = PromptBuilder.EstimateTokens(_systemPrompt);
		Log("[프롬프트] ≈" + _promptTokens + "토큰" + ((budget != 0) ? (" / 예산 " + budget) : " (무제한)"));
		if (!string.IsNullOrEmpty(PromptBuilder.LastBreakdown)) // 0.58.16 — 블록별 글자 수 실측(길이 줄이기 감사용)
		{
			Log(PromptBuilder.LastBreakdown);
		}
	}

	// 인물지 개방 판정(0.54.3) — 게임 소셜 창이 만남 여부와 호감도 등급으로 열어 둔 인물지 문단 수만 프롬프트에 반영한다(규칙: GameProgress.IntroUnlockCount).
	// 관계 수치(persona json의 member)가 없는 인물·스냅샷 실패는 -1 = 제한 없음(팩 자료 그대로). 게임 화면과 같은 근거로 같은 결과를 낸다.
	private int ComputeIntroUnlock(PersonaCard card)
	{
		try
		{
			if (card == null || string.IsNullOrEmpty(card.MemberName) || DataScope == 2)
			{
				return -1;
			}
			GameProgress.Snapshot snapshot = GameProgress.Capture();
			if (snapshot == null)
			{
				return -1;
			}
			int k = GameProgress.IntroUnlockCount(card.MemberName, snapshot);
			int v = 0;
			snapshot.Relationship.TryGetValue(card.MemberName, out v);
			Log("[인물지] " + card.Name + " — " + ((k == 0) ? "미등록(만남 없음)" : ("개방 " + k + "/4 문단 · 호감 " + v)) + ((snapshot.Prologue && k >= 2) ? " (서장 제한)" : string.Empty));
			return k;
		}
		catch (Exception)
		{
			return -1;
		}
	}

	// [관계와 수치](0.52.0) — 커피모드가 대화에 반영하던 «인물이 조활에게 느끼는 호감도»·«심상»·문파 호감도를 같은 자리에서 넣어 준다.
	// 0.53.0 — 마음에 둔 사람(心上人) 줄 추가 + 인물·문파 표시명을 현재 언어로 해석한다.
	// 게임 데이터(리플렉션)에 접근하므로 메인 스레드 전용. 세이브 전·실패 시 null만 돌려 주고 대화는 그대로 동작한다.
	private List<string> BuildRelationLines()
	{
		try
		{
			if (_current == null || DataScope == 2)
			{
				return null;
			}
			GameProgress.Snapshot snapshot = GameProgress.Capture();
			if (snapshot == null)
			{
				return null;
			}
			List<string[]> participants = new List<string[]>();
			AddRelationParticipant(participants, _current);
			if (_groupMode && _groupChat != null)
			{
				for (int i = 0; i < _groupChat.Count; i++)
				{
					AddRelationParticipant(participants, _groupChat[i]);
				}
			}
			string loverName = LoverDisplayName(snapshot.LoverIndex);
			// 교류 수준(0.54.7) — 인물지 개방 문단 수(게임 화면과 동일 판정, ComputeIntroUnlock)를 멤버별로 담아 관계 줄에 덧붙인다.
			Dictionary<string, int> interact = new Dictionary<string, int>(StringComparer.Ordinal);
			AddInteractLevel(interact, _current);
			if (_groupMode && _groupChat != null)
			{
				for (int i = 0; i < _groupChat.Count; i++)
				{
					AddInteractLevel(interact, _groupChat[i]);
				}
			}
			List<string> relLines = RelationText.Format(snapshot.Relationship, snapshot.Mental, snapshot.Factions, participants, PromptBuilder.ResolvePlayerName(_playerName.Value), loverName, interact);
			// favor 블록 헤더용 머리말 — 첫 대사 줄(«X가 조활에게 느끼는 호감도: N/100 — 단계»)을 그대로 재사용해 같은 수치가 두 번 안 갈리도록 쓴다.
			_relationHeadline = string.Empty;
			if (relLines != null && relLines.Count > 0)
			{
				for (int r2 = 0; r2 < relLines.Count; r2++)
				{
					if (relLines[r2] != null && relLines[r2].Contains("/100"))
					{
						_relationHeadline = relLines[r2];
						break;
					}
				}
			}
			return relLines;
		}
		catch (Exception)
		{
			return null;
		}
	}

	// 마음에 둔 사람 표시 이름 — 세이브 값 0~8은 RelationText.LoverIds 순서(게임 Story/M_Lover_00~08 대응표). 범위 밖이면 줄 생략.
	private string LoverDisplayName(int? loverIndex)
	{
		if (loverIndex < 0 || loverIndex > RelationText.LoverIds.Length - 1)
		{
			return null;
		}
		string id = RelationText.LoverIds[loverIndex.Value];
		string fallback = null;
		try
		{
			PersonaCard c = _pack.Find(id);
			if (c != null)
			{
				fallback = c.Name;
			}
		}
		catch
		{
		}
		return TextSource.CharacterName(id, fallback ?? id);
	}

	// 문파 표시명 — 게임 언어 테이블 Flag/Name/<code>(«청성파 호감도» 식)에서 접미사(호감도…)를 떼고 쓴다. 한국어 모드는 null → 표의 한국어.
	private static string DelegateFactionName(string code)
	{
		string t = TextSource.Get("Flag/Name/" + code);
		if (string.IsNullOrEmpty(t))
		{
			return null;
		}
		string suffix = L10n.T("rel.favor_suffix").Trim();
		if (suffix.Length > 0 && t.EndsWith(suffix))
		{
			t = t.Substring(0, t.Length - suffix.Length).Trim();
		}
		return t;
	}

	// [호감도 단계의 실제 대사](0.54.8) — 개인방·게임 데이터 허용 시에만. 지금 호감도로 이미 열린 이벤트(조건 DB 게이트)에서
	// 이 인물이 초상 올리고 한 말 최대 12개를 고른다(FavorLines). 예산: 아래 말투 예시(표정당 1 + 품질 비례 6/12/18/24)와 별도 합산.
	// 반환은 { 대사 키, 팩 원문 } 쌍 — 한국어는 팩 원문이 정답(TextSource.Ko는 null이라 렌더 시 번역 조회로만 가면 전 줄 드롭됨, 0.55.0 교정).
	private List<string[]> PickFavorExamples()
	{
		try
		{
			if (_current == null || DataScope == 2 || _groupMode)
			{
				return null;
			}
			string id = _current.Id;
			if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(_current.MemberName))
			{
				Log("[호감 대사] " + _current.Name + " — 스킵: id/멤버명 빈값 (id=" + id + " · member=" + _current.MemberName + ")");
				return null;
			}
			GameProgress.Snapshot snapshot = GameProgress.Capture();
			if (snapshot == null || snapshot.Relationship == null)
			{
				Log("[호감 대사] " + _current.Name + " — 스킵: 게임 진행 스냅샷 없음");
				return null;
			}
			int favor;
			if (!snapshot.Relationship.TryGetValue(_current.MemberName, out favor))
			{
				Log("[호감 대사] " + _current.Name + " — 스킵: Relationship에 " + _current.MemberName + " 키 없음");
				return null;
			}
			List<string> keys = FavorLines.ForMember(_pack.Root, id, favor, _pack);
			if (keys == null || keys.Count == 0)
			{
				Log("[호감 대사] " + _current.Name + " — 이 단계 열린 이벤트 대사 없음 (호감 " + favor + " · " + FavorLines.SourceStatus() + " · " + FavorLines.LastDiag + ")");
				return null;
			}
			Dictionary<string, string> textByKey = new Dictionary<string, string>(StringComparer.Ordinal);
			List<string[]> pool = _pack.Lines(id, 0);
			for (int i = 0; i < pool.Count; i++)
			{
				string[] row = pool[i];
				if (row != null && row.Length >= 2 && !string.IsNullOrEmpty(row[0]) && !textByKey.ContainsKey(row[0]))
				{
					textByKey[row[0]] = row[1];
				}
			}
			List<string[]> pairs = new List<string[]>();
			for (int k = 0; k < keys.Count; k++)
			{
				string t;
				if (!string.IsNullOrEmpty(keys[k]) && textByKey.TryGetValue(keys[k], out t) && !string.IsNullOrEmpty(t))
				{
					pairs.Add(new string[2] { keys[k], t });
				}
			}
			if (pairs.Count == 0)
			{
				Log("[호감 대사] " + _current.Name + " — 키는 찾았으나 팩에 표시 텍스트 없음 (" + keys.Count + "키)");
				return null;
			}
			Log("[호감 대사] " + _current.Name + " — " + pairs.Count + "개 (호감 " + favor + ")");
			return pairs;
		}
		catch (Exception ex)
		{
			Log("[호감 대사] 예외: " + ex.Message);
			return null;
		}
	}

	// [최근 대화](0.57.4) — 가장 최근 왕복(플레이어/인물 각 2줄)을 세션 기록에서 그대로 옮겨 적는다. 재시작·새 창 후에도 «방금 이런 대화를 했다»가 프롬프트에 남는다.
	private static List<string[]> RecentPairs(List<ChatMsg> hist)
	{
		List<string[]> outp = new List<string[]>();
		if (hist == null || hist.Count == 0)
		{
			return outp;
		}
		for (int i = hist.Count - 1; i >= 0 && outp.Count < 4; i--)
		{
			ChatMsg m2 = hist[i];
			if (m2 == null || m2.Role == "system")
			{
				continue;
			}
			string body = (m2.Content ?? string.Empty);
			body = System.Text.RegularExpressions.Regex.Replace(body, "\\[mood:[^\\]]*\\]", "");
			body = System.Text.RegularExpressions.Regex.Replace(body, "\\{[^{}]*\\}", " ");
			body = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
			if (body.Length > 120)
			{
				body = body.Substring(0, 120) + "…";
			}
			if (body.Length == 0)
			{
				continue;
			}
			outp.Insert(0, new string[2] { (m2.Role == "user") ? L10n.T("pb.recent_you") : L10n.T("pb.recent_me"), body });
		}
		return outp;
	}

	// [게임 안의 최근 이야기](0.57.8) — 세이브 LegendInfo 기록에서 가장 최근 «일어난 일»(0.57.5의 그 내레이션 방식).
	// [게임 안의 최근 대화]와 병렬로 쓴다: 이야기=무슨 일이 있었는지, 대화=그 안에서 무슨 말을 했는지.
	// 경험 기록([당신과 조활이 함께 겪은 일])과 다른 점 — 전 회차가 아니라 기록 키 목록 «뒤쪽»만 훑고, 인물 동석 판정 없이 최신 그대로 최대 max개(중복 제거·150자).
	private List<string> RecentGameStoryLines(int max)
	{
		List<string> outp = new List<string>();
		try
		{
			if (_storyLog == null || DataScope == 2)
			{
				return outp; // 게임 데이터 금지 설정에서는 뽑지 않는다(경험 기록과 같은 규칙)
			}
			GameProgress.Snapshot snap = GameProgress.Capture();
			if (snap == null || snap.StoryKeys == null || snap.StoryKeys.Count == 0)
			{
				return outp;
			}
			_storyLog.Override = ((Lang.Cur != Lang.Ko) ? LegendOverride : null);
			List<string> keys = snap.StoryKeys;
			HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
			for (int i = keys.Count - 1; i >= 0 && outp.Count < max; i--)
			{
				bool live;
				string text = _storyLog.Resolve(keys[i], out live);
				if (string.IsNullOrEmpty(text))
				{
					continue;
				}
				text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
				while (text.IndexOf("  ") >= 0)
				{
					text = text.Replace("  ", " ");
				}
				if (text.Length > 300) // LegendInfo 사건 문단은 길다 — 150자는 한복판에서 잘랐다(0.58.10).
				{
					text = text.Substring(0, 300) + "…";
				}
				if (text.Length == 0 || !seen.Add(text))
				{
					continue;
				}
				outp.Insert(0, text);
			}
			Log("[게임 안의 최근 이야기] " + outp.Count + "줄 확보");
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// [게임 안의 최근 대화](0.57.6) — AI 대화창도 내레이션 요약도 아니라, 게임 안에서 조활과 이 인물이 실제로 주고받은
	// «게임 안의 최근 대화» — 게임 회상 로그(StoryLogData.Entries)가 있으면 그것만 쓴다. 화면에 실제로 나온 대사만 담기는, 회차를 보증하는 유일한 원본이다.
	// 회상 로그가 비면 블록을 내지 않는다(0.58.6): LegendInfo 저널은 분기·재부팅을 넘어 누적되고(read-only journal이 아님) 읽은 색인은 계정 전체 기준이라,
	// 대사 파일에서 «최근»을 짜깁기하면 다른 회차·다른 분기의 대사가 반드시 새어 나온다. 없는 편이 낫다 — 사용자 실증 3회(2026-11-22~24).
	private string _lastAnchorKey = string.Empty; // RecentWithPartnerLines가 세워 두는 «그 인물 마지막 발언» 키 — 같은 화면에서 표정을 찾을 때 쓴다.
	private List<string> _lastWindowKeys = new List<string>(); // 0.58.15 — [화자와의 최근 대화] 창 안의 모든 발화 키(오래된→최신). 앵커가 normal일 때 표정을 거슬러 찾는 데 쓴다.
	private string _lastMoodResolved = string.Empty; // 0.58.15 — ResolveNowMood()의 결과값(전송 경로 초기화자에서 LastMoodLines가 참조)

	// 대사 키 → «그 대사를 할 때 지은 표정» 코드(0.58.12). lua 마커 매핑(LineMoods)을 대본 단위로 캐시해 다시 읽지 않는다.
	// 답변 후처리(0.58.14) — 모델이 게임 UI를 흉내 내는 형식을 걷어낸다: ① (괄호) 행동·상황 지문 ② [1] "…" 번호 선택지.
	// 0.58.13의 금지 지시를 이 모델이 무시하고 재현해서 결정적으로 제거한다(사용자 실측). 답변 끝의 [mood: 코드]는 그대로 둔다.
	private string CleanReply(string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return text;
		}
		string t2 = text;
		// ① 선택지 줄 — "[1] "…"" · "1) …" · "- [2] 「…」" 등(번호 뒤 인용부호가 붙은 줄만 본다)
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?m)^\\s*(?:[-*]\\s*)?(?:\\[\\d{1,2}\\]|\\d{1,2}[.)])\\s*[\"“”「『].{0,300}$", "");
		// ② 괄호 지문 — 줄 시작의 (…)는 물론 문장 사이에 낀 (…)도 제거(이 모드는 답변에 괄호 지문을 쓰지 않는다)
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?m)^\\s*[（(][^）)\\n]{1,300}[）)]\\s*", "");
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "[ \t]*[（(](?=[^）)\\n]{2,160}[）)])[^\n（()）]*[）)]", "");
		// ③ 서버 주입 중단 마커 줄(0.58.15) — "[Response interrupted by user]" 류. 대사가 아니라 문맥 오염만 시킨다(세션 json 실측).
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?im)^\\s*[\\[【]\\s*(?:The response\\s+)?(?:Response\\s+)?interrupted by user\\s*[\\]】]\\s*\\n?", "");
		// ④ 날조 «조회 결과» 블록(0.58.15) — 헤더 + 그 아래 최대 6줄. 실제 답변에는 이 헤더가 절대 안 나온다(모델이 프롬프트 형식을 흉내 낸 것).
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?m)^\\s*[\\[【]\\s*(?:게임 자료 조회 결과|游戏资料查询结果|遊戲資料查詢結果|ゲーム資料の検索結果|외부 검색 결과)\\s*[\\]】][^\\n]*(?:\\n(?!\\s*$)[^\\n]*){0,6}", "");
		// ⑤ 행두 화자 id 라벨(0.58.15) — [sister1] · [girl5]. ':'이 없어야 매칭되므로 답변 끝의 [mood: 코드]는 그대로 남는다.
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?m)^\\s*[\\[【][a-z][a-zA-Z0-9_]{1,23}[\\]】]\\s*", "");
		// ⑥ 마크업 가비지(0.58.18) — 모델이 아바타 SVG 코드 같은 «코드»를 뱉는 경우(원본 자료에 없는 순수 환각, special831 실측).
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?is)<\\s*svg[^>]*>.*?<\\s*/\\s*svg\\s*>", "");
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "(?im)^\\s*[\"'\\(\\[]?[^\\n]*(?:w3\\.org/200[01]/svg|viewBox=|xmlns=)[^\\n]*[\"'\\)\\]]?\\s*\\n?", "");
		// ⑦ 한자 혼입(0.58.18) — 한국어 모드 답변에 중국어가 섞이면(「跟着 갈」 실측) 한자 덩어리를 지운다. [mood: 코드]는 ASCII라 안전.
		if (Lang.Cur == Lang.Ko)
		{
			t2 = System.Text.RegularExpressions.Regex.Replace(t2, "[\\u4e00-\\u9fff]+", "");
		}
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "[ \t]{2,}", " ");
		t2 = System.Text.RegularExpressions.Regex.Replace(t2, "\n{3,}", "\n\n").Trim();
		if (t2.Length == 0)
		{
			return text.Trim(); // 싹 지워지면 원문 유지 — 빈 답변보다는 낫다
		}
		if (t2 != text.Trim())
		{
			Log("[답변 정리] 대사 외 형식 제거 — " + (text.Length - t2.Length) + "자 (괄호 지문·번호 선택지)");
		}
		return t2;
	}

	private string MoodCodeOfKey(string key)
	{
		try
		{
			if (string.IsNullOrEmpty(key) || _pack == null)
			{
				return string.Empty;
			}
			// 대본 이름은 dialogue.txt 3열이 정답이다(0.58.3). 회상 키는 D_ 접두인데 ScriptOfLoose는 Ch_/Act_만 ch로 바꿔
			// story/lua/ch8_7_2_1.lua 를 못 찾았다(0.58.14 실측 — lua에는 표정이 실제로 존재: girl5 sad2 · sister1 normal).
			string sc = _pack.ScriptForKey(key);
			if (string.IsNullOrEmpty(sc))
			{
				sc = ScriptOfLoose(key);
			}
			if (string.IsNullOrEmpty(sc))
			{
				return string.Empty;
			}
			string ck = "script:" + sc;
			Dictionary<string, string> m;
			if (!_moodMapCache.TryGetValue(ck, out m))
			{
				m = LineMoods.MapForScripts(_pack.Root, new List<string> { sc });
				_moodMapCache[ck] = m;
			}
			string v;
			return m.TryGetValue(key, out v) ? v : string.Empty;
		}
		catch (Exception)
		{
			return string.Empty;
		}
	}

	// [지금 감정](0.58.15) — 앵커(그 인물 마지막 발화)의 표정. normal이거나 미확인이면 같은 대화창에서 «최근의 비(非)normal 표정»을 거슬러 찾는다.
	// normal은 감정 정보가 없어 그대로 주면 «아무것도 안 준 것»과 같았다(0.58.14 실측 — 사용자: 감정이 넘어가지 않는다). 창 안에 정말 없으면 앵커 값을 그대로 둔다.
	private string ResolveNowMood()
	{
		string mood = MoodCodeOfKey(_lastAnchorKey);
		string src = _lastAnchorKey ?? string.Empty;
		if (string.IsNullOrEmpty(mood) || mood == "normal")
		{
			for (int i = _lastWindowKeys.Count - 1; i >= 0; i--)
			{
				string k = _lastWindowKeys[i];
				if (string.IsNullOrEmpty(k) || k == _lastAnchorKey)
				{
					continue;
				}
				string m2 = MoodCodeOfKey(k);
				if (!string.IsNullOrEmpty(m2) && m2 != "normal")
				{
					mood = m2;
					src = k;
					break;
				}
			}
		}
		_lastMoodResolved = mood ?? string.Empty;
		Log("[지금 감정] 앵커 " + (string.IsNullOrEmpty(_lastAnchorKey) ? "(키 없음)" : _lastAnchorKey) + " → 표정 " + (string.IsNullOrEmpty(_lastMoodResolved) ? "(해석 실패 — 블록 생략)" : _lastMoodResolved) + ((_lastMoodResolved.Length > 0 && src != (_lastAnchorKey ?? string.Empty)) ? " (앵커 normal/미확인 → 창 근거: " + src + ")" : ""));
		return _lastMoodResolved;
	}

	// [지금 감정] 대사 줄(0.58.15) — 말투 샘플(37줄)이 아니라 인물 «전체 대사 풀»에서 같은 표정의 줄만 최대 max개 뽑는다.
	// 언어는 UI 설정을 따른다(비한국어는 Story/<키> 해석, 번역 없으면 그 줄 버림). lua 매핑은 PickExamples와 같은 캐시 키를 쓴다.
	private List<string> NowMoodExampleLines(string mood, int max)
	{
		List<string> res = new List<string>();
		try
		{
			if (_current == null || _pack == null || string.IsNullOrEmpty(mood))
			{
				return res;
			}
			List<string> ids = ((_currentGroup != null && _currentGroup.Members.Count > 1) ? _currentGroup.MemberIds : new List<string> { _current.Id });
			List<string[]> pool = LinesPool(ids);
			string cacheKey = string.Join(",", ids);
			Dictionary<string, string> moodOf;
			if (!_moodMapCache.TryGetValue(cacheKey, out moodOf))
			{
				HashSet<string> scriptSet = new HashSet<string>(StringComparer.Ordinal);
				for (int i = 0; i < pool.Count; i++)
				{
					if (pool[i].Length > 2 && !string.IsNullOrEmpty(pool[i][2]))
					{
						scriptSet.Add(pool[i][2]);
					}
				}
				moodOf = LineMoods.MapForScripts(_pack.Root, new List<string>(scriptSet));
				_moodMapCache[cacheKey] = moodOf;
			}
			List<string[]> rows = LinesForMood(pool, moodOf, mood, max);
			for (int r = 0; r < rows.Count; r++)
			{
				string tx = ((rows[r].Length <= 1) ? string.Empty : rows[r][1]);
				if (Lang.Cur != Lang.Ko && rows[r].Length > 0)
				{
					tx = TextSource.Get("Story/" + rows[r][0]) ?? string.Empty; // 비한국어는 그 언어로 해석(혼언 방지)
				}
				tx = (tx ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
				if (tx.Length > 300)
				{
					tx = tx.Substring(0, 300) + "…";
				}
				if (tx.Length > 0)
				{
					res.Add(tx);
				}
			}
		}
		catch (Exception)
		{
		}
		return res;
	}

	// 화자 id → 표시 이름(0.58.11). 한글 모드는 Character/<id>가 원리상 비어 id가 그대로出新하므로 팩 인물 카드 이름을 쓰고,
	// 나머지 언어는 게임 언어 테이블을 먼저 쓴다. 둘 다 없으면 폴백(보통 id) — 빈칸보다는 낫다.
	private string SpeakerDisplayName(string sid, string fallback)
	{
		if (string.IsNullOrEmpty(sid))
		{
			return L10n.T("qf.narration");
		}
		string t2 = TextSource.CharacterName(sid, null);
		if (!string.IsNullOrEmpty(t2))
		{
			return t2;
		}
		PersonaCard c = (_pack != null) ? _pack.Find(sid) : null;
		if (c != null && !string.IsNullOrEmpty(c.Name))
		{
			return c.Name;
		}
		return (!string.IsNullOrEmpty(fallback)) ? fallback : sid;
	}

	// [화자와의 최근 대화](0.58.11·24줄로 확대 0.58.17) — 회상에서 이 인물과 마지막으로 말 나눈 지점 앞뒤 최대 24줄(윗 20 · 그 말 · 아랫 3).
	// 사용자 요구: «이 블록이 나와의 대화를 기억한다는 감각의 핵심» — 다른 블록을 줄여 이 창을 최우선으로 넓힌다.
	// [게임 안의 최근 대화]는 화면 맨 끝이라 상대와 무관한 장면이 잡힐 수 있어 보완하는 용도이며, 둘 다 같은 회상 원본(이번 회차 보증)이다.
	private List<string> RecentWithPartnerLines(int max)
	{
		List<string> outp = new List<string>();
		try
		{
			if (_current == null || DataScope == 2)
			{
				return outp;
			}
			string anchorKey;
			List<string> windowKeys;
			List<string[]> rows = GameProgress.RecentDialogueAroundLastWith(_current.Id ?? string.Empty, max, StoryKeyToText, out anchorKey, out windowKeys);
			_lastAnchorKey = anchorKey ?? string.Empty;
			_lastWindowKeys = (windowKeys != null) ? windowKeys : new List<string>();
			if (rows == null || rows.Count < 2)
			{
				return outp;
			}
			string youName0 = TextSource.CharacterName("player", "조활");
			string meName0 = TextSource.CharacterName(_current.Id, _current.Name);
			int chars = 0;
			for (int q = 0; q < rows.Count; q++)
			{
				string body = rows[q][1];
				if (body.Length > 300)
				{
					body = body.Substring(0, 300) + "…";
				}
				chars += body.Length;
				string sid = rows[q][0];
				string who = (sid == "player") ? youName0 : ((sid == _current.Id) ? meName0 : SpeakerDisplayName(sid, sid));
				outp.Add(who + ": " + body);
			}
			Log("[화자와의 최근 대화] " + outp.Count + "줄 · 총 " + chars + "자");
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// 회상 로그(Type==Story)의 Key → 표시 본문(0.58.7). 언어 테이블(TextSource) 우선, 없으면 팩 dialogue.txt 원문(Unesc).
	private string StoryKeyToText(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return string.Empty;
		}
		string k = key.StartsWith("Story/") ? key.Substring(6) : key;
		string t2 = TextSource.Get("Story/" + k);
		if (string.IsNullOrEmpty(t2))
		{
			t2 = PackLoader.Unesc(_pack.DialogueForKey(k));
		}
		return t2 ?? string.Empty;
	}

	private List<string> RecentGameLines(int max)
	{
		List<string> outp = new List<string>();
		try
		{
			if (_current == null || DataScope == 2)
			{
				return outp; // 게임 데이터 금지 설정에서는 뽑지 않는다(경험 기록과 같은 규칙)
			}
			// ① 게임 자체 회상 로그(Mortal.Core.StoryLogData.Entries) — 화면에 실제로 출력된 대사만 담기는, 회차를 보증하는 유일한 원본.
			// 본문이 비어 있으면 Key로 해석(StoryKeyToText). 화자 필터 없이 회상 전체를 쓴다 — 라벨만 실제 화자(player=조활/meId=상대/그 외=인물명/없음=나레이션).
			List<string[]> real = GameProgress.RecentStoryDialogue(max, StoryKeyToText);
			if (real != null && real.Count >= 2)
			{
				string youName0 = TextSource.CharacterName("player", "조활");
				string meName0 = TextSource.CharacterName(_current.Id, _current.Name);
				int chars = 0; // 실제 주입량(상한 적용 후 합계) — «줄 수만 많고 내용은 잘려 있다»를 로그로 바로 구분하기 위해(2026-11-24).
				for (int q = 0; q < real.Count; q++)
				{
					string body = real[q][1];
					if (body.Length > 300) // 회상은 문맥 그 자체 — 팩 전체에서 300자 초과 행은 1건뿐이라 실질적으로 안 자른다(옛 120자는 8.3% 절단).
					{
						body = body.Substring(0, 300) + "…";
					}
					chars += body.Length;
					string sid = real[q][0];
					string who = (sid == "player") ? youName0 : ((sid == _current.Id) ? meName0 : SpeakerDisplayName(sid, sid));
					outp.Add(who + ": " + body);
				}
				Log("[게임 안의 최근 대화] " + outp.Count + "줄 · 총 " + chars + "자 · 회상 로그");
				return outp;
			}
			// ② 합성 폴백 제거(0.58.6) — «이번 회차»를 보증할 데이터가 없어 중단한다(실측):
			//    LegendInfo 저널은 세이브 재부팅·분기 리로드를 넘어 누적되고(read-only 아님), «읽은 대사» 색인은 계정 전체 기준이다.
			//    현 회차(하트사람=girl5 우소매)의 저널 끝 6~30번에서 Ch_8_3_1_1·Ch_8_4_8_1가 발견되었고(2026-11-24), 이 키들은 디스크상 옛 세이브(Legend_003·Save_auto_battle)에만 있었다.
			//    (참고 — 그 두 대본은 당묵령 분기가 아니라 용상·하후란·당승 등이 나오는 집단전/당포의 중심 장면이다. 화자 분포 실측으로 정정.)
			//    대본 짜깁기는 다른 회차 노출을 막는 방법이 없음이 확인됐다. 회상 로그가 채워지는 환경에서만 위 ①으로 나온다.
			if (!_recentSynthOffLogged)
			{
				_recentSynthOffLogged = true;
				Log("[게임 안의 최근 대화] 회상 로그 없음 — 다른 회차 누수 방지를 위해 대본 합성 중지(블록 생략)");
			}
			return outp;
		}
		catch (Exception)
		{
		}
		return outp;
	}

	// 기록 키 → 대본 이름: 뒤쪽 분절을 하나씩 잘어가며 대사 색인에 있는 가장 긴 접두사를 찾는다(S0208_06_02_004 → S0208_06_02).
	private string ScriptOf(string key)
	{
		if (string.IsNullOrEmpty(key) || _pack == null)
		{
			return string.Empty;
		}
		for (int i = key.Length - 1; i > 0; i--)
		{
			if (key[i] == '_')
			{
				string pre = key.Substring(0, i);
				if (_pack.HasScript(pre))
				{
					return pre;
				}
			}
		}
		return string.Empty;
	}

	// 대본 이름 정규화 해석(0.58.3) — 키 세 가지 변형을 모두 이해한다: 대사 키는 ch를 빼고(D_8_7_2_1_218 ↔ ch8_7_2_1), 기록 키는 Ch_를 붙인다(Ch_5_2_2_004).
	// 이걸 안 쓰면 ch 계열이 «대본 특정 실패»로 fail-open 통과해 회차 필터가 무력해졌다(2026-11-27 실측). 반환값은 팩에 실재하는 대본 이름.
	private string ScriptOfLoose(string key)
	{
		if (string.IsNullOrEmpty(key) || _pack == null)
		{
			return string.Empty;
		}
		for (int i = key.Length - 1; i > 0; i--)
		{
			if (key[i] != '_')
			{
				continue;
			}
			string pre = key.Substring(0, i);
			if (_pack.HasScript(pre))
			{
				return pre;
			}
			if (pre.StartsWith("Ch_") && _pack.HasScript("ch" + pre.Substring(3)))
			{
				return "ch" + pre.Substring(3);
			}
			if (pre.StartsWith("Act_") && _pack.HasScript("act" + pre.Substring(4)))
			{
				return "act" + pre.Substring(4);
			}
			if (!pre.StartsWith("ch") && !pre.StartsWith("Ch") && _pack.HasScript("ch" + pre))
			{
				return "ch" + pre;
			}
		}
		return string.Empty;
	}

	// [공략 진행 — 이벤트 플래그](0.56.0) — 여주인공(9인)만 대상. FlagTable의 코드 목록을 세이브에서 읽어 { 표시명, 코드, 값, 진행형 } 줄로 만든다.
	// 판정 불가(어느 테이블에도 없는 코드)는 버리고 개수만 로그에 남긴다. 개인방·게임 데이터 허용 시에만 — 단체방에서는 각자 줄이 섞이므로 뺀다.
	private List<string[]> PickFlagRows()
	{
		try
		{
			if (_current == null || DataScope == 2 || _groupMode)
			{
				return null;
			}
			string baseId = FlagTable.BaseId(_current.Id);
			if (!FlagTable.IsHeroine(baseId))
			{
				return null; // 히로인 외 인물은 플래그 표 자체가 없다
			}
			List<string[]> rows = FlagTable.ForHeroine(baseId);
			if (rows.Count == 0)
			{
				return null;
			}
			List<string[]> outp = new List<string[]>();
			int unknown = 0;
			for (int i = 0; i < rows.Count; i++)
			{
				string fcode = rows[i][1];
				if (fcode.Length > 0 && (fcode[0] == 'A' || fcode[0] == 'H'))
				{
					continue; // 0.57.2 — A=«공용 이벤트 기록» 카운터, H=문파 호감도 수치(이미 [관계와 수치]에 표시) → 자리만 잡아먹는 노이즈라 프롬프트에서 뺀다
				}
				int? st = GameProgress.TryFlagState(rows[i][1]);
				if (!st.HasValue)
				{
					unknown++;
					continue;
				}
				outp.Add(new string[4] { rows[i][0], rows[i][1], st.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), rows[i][2] });
			}
			Log("[플래그] " + _current.Name + " — " + outp.Count + "/" + rows.Count + "개 판정" + ((unknown > 0) ? (" · 세이브에 없음 " + unknown + "개") : string.Empty));
			return (outp.Count > 0) ? outp : null;
		}
		catch (Exception ex)
		{
			Log("[플래그] 예외: " + ex.Message);
			return null;
		}
	}

	// 교류 수준(0.54.7) — 인물지 개방 문단 수를 멤버 이름 키로 저장. 판정은 게임 소셜 창과 동일한 ComputeIntroUnlock(-1/0이면 줄 생략).
	private void AddInteractLevel(Dictionary<string, int> interact, PersonaCard card)
	{
		if (card == null || string.IsNullOrEmpty(card.MemberName))
		{
			return;
		}
		int k = ComputeIntroUnlock(card);
		if (k >= 1 && k <= 4 && !interact.ContainsKey(card.MemberName))
		{
			interact[card.MemberName] = k;
		}
	}

	// persona json의 "member"(RelationshipStatType 열거 멤버)를 가진 인물만 관계 줄 대상에 참여시킨다.
	// 쌍 = [멤버 이름(한자), 인물 id, 현재 언어 표시 이름]. p[1]은 RelationText.ScaleGroup의 눈금 판정용 — 0.54.4까지는 여기에 표시 이름을 넣어 판정이 항상 실패했다(0.54.5 교정).
	private static void AddRelationParticipant(List<string[]> participants, PersonaCard card)
	{
		if (card == null || string.IsNullOrEmpty(card.MemberName) || string.IsNullOrEmpty(card.Name))
		{
			return;
		}
		participants.Add(new string[3] { card.MemberName, card.Id, TextSource.CharacterName(card.Id, card.Name) });
	}

	// 커피모드의 [당신과 조활이 함께 겪은 일]/[당신이 전해 들은 일]에 해당하는 항목을 이번 세이브 진행으로 계산한다.
	// 게임 데이터(리플렉션)에 접근하므로 메인 스레드에서만 호출할 것(BuildSystem·Send 진입부). 워커 스레드에서는 결과를 미리 받아 쓴다.
	// 세이브가 없거나 실패하면 null만 돌려 주고 대화는 그대로 동작한다(커피모드도 세이브 전에는 이 항목들이 비어 있다).
	// 대사 전체 풀(전부 · 텍스트 키로 중복 제거). LoadLines가 인물 파일을 내부 캐시하므로 전체 읽기 비용은 처음 한 번뿐이다.
	private List<string[]> LinesPool(List<string> ids)
	{
		List<string[]> merged = new List<string[]>();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		HashSet<string> keyFilter = (_currentGroup != null) ? _currentGroup.KeyFilter : null;
		for (int i = 0; i < ids.Count; i++)
		{
			List<string[]> part = _pack.Lines(ids[i], 0);
			for (int j = 0; j < part.Count; j++)
			{
				if (keyFilter != null && !keyFilter.Contains(part[j][0]))
				{
					continue;
				}
				if (seen.Add(part[j][0]))
				{
					merged.Add(part[j]);
				}
			}
		}
		return merged;
	}

	// «표정 사전» 단일 세션 적용 여부(2026-11-19 요구 1-4) — 토글 켬 + 개인방 + 표정 2종 이상일 때만.
	// 단체방은 인물 여러 명의 표정을 하나로 정을 수 없어 기존 방식(혼합 예시 + 끝 태그)을 쓴다.
	private bool GroupToneNow(List<string> moodCodes)
	{
		if (_moodFirst != null && !_moodFirst.Value)
		{
			return false;
		}
		if (_groupMode && _groupChat.Count > 1)
		{
			return false;
		}
		return moodCodes != null && moodCodes.Count > 1;
	}

	internal static List<string[]> LinesForMood(List<string[]> pool, Dictionary<string, string> moodOf, string mood, int max)
	{
		List<string[]> result = new List<string[]>();
		if (pool == null || moodOf == null || string.IsNullOrEmpty(mood) || max <= 0)
		{
			return result;
		}
		List<string[]> all = new List<string[]>();
		for (int i = 0; i < pool.Count; i++)
		{
			string[] row = pool[i];
			if (row == null || row.Length < 2 || row[1].Length == 0)
			{
				continue;
			}
			string m;
			if (moodOf.TryGetValue(row[0], out m) && m == mood)
			{
				all.Add(row);
			}
		}
		if (all.Count == 0)
		{
			return result;
		}
		if (all.Count <= max)
		{
			return all;
		}
		for (int j = 0; j < max; j++)
		{
			result.Add(all[(int)((long)j * all.Count / max)]);
		}
		return result;
	}

	// 말투 예시 고르기 — 대사 풀을 «어떤 표정을 짓고 한 말»로 묶은 뒤 표정당 1개씩 + extra칸을 비례 배분해 샘플링한다(LineMoods.Sample).
	// boost(0.54.9): 호감 블록이 12에 못 미친 칸 수 — 비율별 추가에 얹는다. 감정 블록도 12에 못 차면 그 부족분을 같은 자원으로 채운다.
	// lua 표정 매핑은 인물 집합당 한 번 만들어 캐시하고, 첫 계산 때 표정별 보유 대사 수를 로그로 남긴다.
	private List<string[]> PickExamples(List<string[]> pool, List<string> ids, int extra, List<string> moodCodes, int boost = 0)
	{
		try
		{
			string cacheKey = string.Join(",", ids);
			Dictionary<string, string> moodOf;
			if (!_moodMapCache.TryGetValue(cacheKey, out moodOf))
			{
				HashSet<string> scriptSet = new HashSet<string>(StringComparer.Ordinal);
				for (int i = 0; i < pool.Count; i++)
				{
					string[] row = pool[i];
					if (row.Length > 2 && !string.IsNullOrEmpty(row[2]))
					{
						scriptSet.Add(row[2]);
					}
				}
				moodOf = LineMoods.MapForScripts(_pack.Root, new List<string>(scriptSet));
				_moodMapCache[cacheKey] = moodOf;
				Log("[표정 말투] " + LineMoods.Describe(pool, moodOf));
			}
			HashSet<string> known = null;
			if (moodCodes != null && moodCodes.Count > 1)
			{
				known = new HashSet<string>(moodCodes, StringComparer.Ordinal);
			}
			List<string[]> res = LineMoods.Sample(pool, moodOf, extra + boost, known);
			// 부족분 보전(0.54.9) — 감정 블록(첫 12줄)이 표정 배분만으로도 안 차면(표정 종류가 적은 인물), 호감 부족 칸과 합쳐 풀 순서로 채운다.
			if (GroupToneNow(moodCodes))
			{
				int need = Math.Max(boost, 12 - res.Count);
				if (need > 0)
				{
					HashSet<string> got = new HashSet<string>(StringComparer.Ordinal);
					for (int i = 0; i < res.Count; i++)
					{
						if (res[i] != null && res[i].Length > 0)
						{
							got.Add(res[i][0]);
						}
					}
					int filled = 0;
					for (int i = 0; i < pool.Count && filled < need; i++)
					{
						string[] row = pool[i];
						if (row == null || row.Length < 2 || row[1].Length == 0)
						{
							continue;
						}
						if (got.Add(row[0]))
						{
							res.Add(row);
							filled++;
						}
					}
					if (filled > 0)
					{
						Log("[예시 부족분 보전] 감정 블록 12까지 " + filled + "개 추가(호감 부족 " + boost + "칸 포함)");
					}
				}
			}
			return res;
		}
		catch (Exception ex)
		{
			Log("[표정 말투] 샘플링 실패 — 예전 방식으로 계속: " + ex.Message);
			List<string[]> fallback = new List<string[]>();
			for (int i = 0; i < pool.Count && fallback.Count < extra + boost; i++)
			{
				fallback.Add(pool[i]);
			}
			return fallback;
		}
	}

	private void BuildStoryLogs(out List<string> with, out List<string> heard, out string gameDate)
	{
		with = null;
		heard = null;
		gameDate = string.Empty;
		try
		{
			if (_storyLog == null || _current == null || DataScope == 2)
			{
				return;
			}
			int withCap = Math.Min(30, Math.Max(0, _experienceItems.Value)); // 0.58.16 — 60건이 프롬프트를 크게 부풀렸다(사용자 길이 지적) → 최근 30건으로 상한
			int heardCap = Math.Max(0, _heardItems.Value);
			if (withCap == 0 && heardCap == 0)
			{
				return;
			}
			GameProgress.Snapshot snapshot = GameProgress.Capture();
			if (snapshot == null || snapshot.StoryKeys.Count == 0)
			{
				return;
			}
			List<string> ids = new List<string>();
			List<string> names = new List<string>();
			// 언어 전환 — 기록 텍스트를 그 언어로 해석하도록 StoryLog에 지시(한국어 모드는 null → 팩+실시간 기존 경로).
			_storyLog.Override = (Lang.Cur != Lang.Ko) ? LegendOverride : null;
			if (_groupMode && _groupChat != null && _groupChat.Count > 1)
			{
				for (int i = 0; i < _groupChat.Count; i++)
				{
					if (!string.IsNullOrEmpty(_groupChat[i].Id))
					{
						ids.Add(_groupChat[i].Id);
					}
					string dn = TextSource.CharacterName(_groupChat[i].Id, _groupChat[i].Name);
					if (!string.IsNullOrEmpty(dn) && !names.Contains(dn))
					{
						names.Add(dn);
					}
				}
			}
			else
			{
				ids.Add(_current.Id);
				string dn = TextSource.CharacterName(_current.Id, _current.Name);
				if (!string.IsNullOrEmpty(dn))
				{
					names.Add(dn);
				}
			}
			_storyLog.Build(ids, names, snapshot.StoryKeys, out with, out heard, withCap, heardCap);
			gameDate = snapshot.Date ?? string.Empty;
			Log("[경험 기록] 세이브 " + snapshot.StoryKeys.Count + "키 · 함께 겪은 " + with.Count + "건 · 전해 들은 " + heard.Count + "건");
			for (int dg = 0; dg < _storyLog.Diag.Count; dg++)
			{
				Log("[경험 기록] " + _storyLog.Diag[dg]); // 텍스트 해결 출처·마지막 키들 — «강릉 이후 끊김» 등 원인 규명용
			}
			_storyLog.Diag.Clear();
		}
		catch (Exception ex)
		{
			with = null;
			heard = null;
			Log("[경험 기록] 계산 실패: " + ex.Message);
		}
	}

	// 언어 전환 — 회차 기록(LegendInfo/<키>)을 현재 언어로 해석. 번역 없으면 빈 문자열 → StoryLog가 그 기록 생략.
	private string LegendOverride(string key)
	{
		return TextSource.Get("LegendInfo/" + key);
	}

	// 이 인물이 실제로 가진 전체 표정 코드(초상 폴더에서 자동 스캔한 목록). 메인 스레드에서만 호출할 것(PortraitFor가 Addressables를 건드릴 수 있다).
	// 표정이 0~1개면 지시할 이유가 없으므로 null.
	private List<string> MoodCodesNow()
	{
		try
		{
			if (_moodTags == null || !_moodTags.Value || _portraits == null)
			{
				return null;
			}
			string folder = PortraitFor(_currentGroup);
			if (folder == null)
			{
				return null;
			}
			List<string> moods = MoodsFor(_currentGroup, folder);
			return (moods != null && moods.Count > 1) ? moods : null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static string MergeExtra(string baseExtra, bool thinkingOff, string baseUrl)
	{
		string text = (baseExtra ?? string.Empty).Trim();
		if (!thinkingOff)
		{
			return text;
		}
		// 0.60.85 — EXAONE(K-EXAONE)은 추론이 항상 켜져 있고 enable_thinking을 거부한다(400 «invalid request to model», 실측).
		//          reasoning_effort: "low"로 보내 응답을 빠르게 한다.
		if (baseUrl != null && baseUrl.IndexOf("exaone.ai", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			if (text.IndexOf("reasoning_effort", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return text;
			}
			return (text.Length == 0) ? "\"reasoning_effort\": \"low\"" : text + ", \"reasoning_effort\": \"low\"";
		}
		if (text.IndexOf("enable_thinking", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return text;
		}
		if (text.Length == 0)
		{
			return "\"chat_template_kwargs\": {\"enable_thinking\": false}";
		}
		return text + ", \"chat_template_kwargs\": {\"enable_thinking\": false}";
	}

	private LlmClient BuildClient(bool useEdit)
	{
		LlmClient llmClient = new LlmClient();
		if (useEdit)
		{
			llmClient.BaseUrl = _editBaseUrl;
			llmClient.ApiKey = _editKey;
			llmClient.Model = _editModel;
			llmClient.ExtraJson = MergeExtra(_editExtra, _thinkingOff.Value, _editBaseUrl);
			llmClient.MaxTokens = ((!int.TryParse(_editMaxTokens, out var result) || result <= 0) ? 600 : result);
			llmClient.TimeoutSeconds = ((!int.TryParse(_editTimeout, out result) || result <= 5) ? 60 : result);
			llmClient.Temperature = ((!float.TryParse(_editTemp, NumberStyles.Float, CultureInfo.InvariantCulture, out var result2)) ? 0.8f : result2);
		}
		else
		{
			llmClient.BaseUrl = _baseUrl.Value;
			llmClient.ApiKey = ApiKeyFor(KeyStorageForUrl(_baseUrl.Value)); // 저장된 URL의 제공업체 키
			llmClient.Model = _model.Value;
			llmClient.ExtraJson = MergeExtra(_extraJson.Value, _thinkingOff.Value, _baseUrl.Value);
			llmClient.MaxTokens = _maxTokens.Value;
			llmClient.TimeoutSeconds = _timeout.Value;
			llmClient.Temperature = _temperature.Value;
		}
		return llmClient;
	}

	// ── 도구 호출(0.53.8) — 모델이 자동 조회로 부족하다고 느낄 때 직접 실행하는 게임/웹 조회 ──

	private static string BuildToolsJson(bool withGame, bool withWeb, bool withMemory = false)
	{
		List<string> items = new List<string>();
		if (withGame)
		{
			items.Add("{\"type\":\"function\",\"function\":{\"name\":\"game_search\",\"description\":" + Json.Str(L10n.T("tool.game.desc"))
				+ ",\"parameters\":{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.query.desc"))
				+ "}},\"required\":[\"query\"]}}}");
		}
		if (withWeb)
		{
			items.Add("{\"type\":\"function\",\"function\":{\"name\":\"web_search\",\"description\":" + Json.Str(L10n.T("tool.web.desc"))
				+ ",\"parameters\":{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.query.desc"))
				+ "}},\"required\":[\"query\"]}}}");
		}
		if (withMemory) // langmem hot path — 모델이 대화 중 직접 기억을 검색·저장한다
		{
			items.Add("{\"type\":\"function\",\"function\":{\"name\":\"memory_search\",\"description\":" + Json.Str(L10n.T("tool.memory_search.desc"))
				+ ",\"parameters\":{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.query.desc"))
				+ "}},\"required\":[\"query\"]}}}");
			items.Add("{\"type\":\"function\",\"function\":{\"name\":\"memory_save\",\"description\":" + Json.Str(L10n.T("tool.memory_save.desc"))
				+ ",\"parameters\":{\"type\":\"object\",\"properties\":{\"fact\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.fact.desc"))
				+ "}},\"required\":[\"fact\"]}}}");
			items.Add("{\"type\":\"function\",\"function\":{\"name\":\"memory_correct\",\"description\":" + Json.Str(L10n.T("tool.memory_correct.desc"))
				+ ",\"parameters\":{\"type\":\"object\",\"properties\":{\"old\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.old.desc"))
				+ "},\"new\":{\"type\":\"string\",\"description\":" + Json.Str(L10n.T("tool.new.desc"))
				+ "}},\"required\":[\"old\",\"new\"]}}}");
		}
		return "[" + string.Join(",", items.ToArray()) + "]";
	}

	private static string GetToolQuery(string argsJson)
	{
		object root = Json.Parse(argsJson);
		string q = (root != null) ? (Json.GetStr(root, "query") ?? Json.GetStr(root, "q") ?? Json.GetStr(root, "text")) : null;
		if (string.IsNullOrEmpty(q) && root is Dictionary<string, object> dict)
		{
			foreach (KeyValuePair<string, object> kv in dict)
			{
				if (kv.Value is string s && !string.IsNullOrEmpty(s))
				{
					q = s;
					break;
				}
			}
		}
		return (q ?? string.Empty).Trim();
	}

	// «이번 회차» 대사 필터(0.58.2) — 스포일러 경계 0·1에서 적용. 두 조건을 동시에 통과해야 한다:
	//   ① 대본 ∈ 이번 회차 기록이 만든 대본 집합 — 단 기록 키는 _NNN(3자리) 종료만 인정한다. 맨 코드(S0702_01)는 «이벤트 해제/해결» 표식이지
	//      «그 대사를 봤다»가 아니라서, 넣으면 플레이어가 못 본 S0701·S0702 전체가 통과했다(2026-11-22 실측 — 회차 장면 358 vs 기록 전용 316).
	//   ② 키 ∈ 계정 «읽은 대사» 색인(ReadStorySystem) — 값이 Boolean이라 «읽었는가»만 알 수 있으므로 교집합으로만 쓴다.
	//      이 조건이 지나간 대본 안의 «안 고른 분기 행»까지 걷어낸다. 읽은 색인을 못 구하면 ①만 적용.
	// 회상 로그 키(라인 단위)가 쓸 만하면 그 위 단계에서 그것만으로 판정한다. 전부 불가면 null = 필터 없음.
	private Func<string, bool> BuildSeenFilter(out string desc)
	{
		desc = "색인 없음";
		try
		{
			List<string> dl = GameProgress.StoryLogKeys();
			int okD = 0;
			for (int i = 0; i < dl.Count && i < 20; i++)
			{
				if (dl[i].StartsWith("D_") || dl[i].StartsWith("N_"))
				{
					okD++;
				}
			}
			if (dl.Count >= 20 && okD >= 10) // 키가 실제 대사 키(D_/N_) 규격일 때만 라인 단위 신뢰
			{
				HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
				for (int i = 0; i < dl.Count; i++)
				{
					set.Add(dl[i]);
				}
				desc = "회차 대사 색인 " + set.Count + "건(라인)";
				return delegate(string k) { return set.Contains(k); };
			}
			if (_pack != null)
			{
				HashSet<string> runSc = new HashSet<string>(StringComparer.Ordinal);
				GameProgress.Snapshot snap = GameProgress.Capture();
				if (snap != null && snap.StoryKeys != null)
				{
					for (int i = 0; i < snap.StoryKeys.Count; i++)
					{
						string rk = snap.StoryKeys[i];
						if (!RecordNodeKey(rk))
						{
							continue; // 맨 코드는 «그 대본을 봤다»의 증거로 쓰지 않는다
						}
						for (int j2 = rk.Length - 1; j2 > 0; j2--)
						{
							if (rk[j2] == '_')
							{
								AddScriptNorm(runSc, rk.Substring(0, j2));
							}
						}
					}
				}
				if (runSc.Count > 0)
				{
					HashSet<string> read = GameProgress.SeenStoryKeys(); // 계정 전체 «읽은» 색인(Boolean 표 — 읽었는지 여부만 안다)
					if (!_dicSampleLogged)
					{
						_dicSampleLogged = true;
						Log("[필터 진단] 읽은-색인 표본: " + GameProgress.DicSample());
					}
					desc = "회차 장면 " + runSc.Count + "개 ∩ 읽은 색인 " + ((read != null) ? read.Count.ToString() : "없음");
					return delegate(string k)
					{
						string s = _pack.ScriptForKey(k); // 0.58.3 — dialogue.txt 대본 열이 정답(접두사 추론 불가 키까지 특정)
						if (s.Length == 0)
						{
							s = ScriptOfLoose(StripKeyPrefix(k)); // 색인에 없는 키만 추론 경로(ch 생략·Ch_ 변형)
						}
						if (s.Length > 0 && !runSc.Contains(s))
						{
							return false; // 이번 회차 기록에 없는 대본
						}
						return read == null || read.Contains(k); // 읽은 적 없는 행(안 고른 분기 포함) 제외
					};
				}
			}
		}
		catch (Exception)
		{
		}
		return null;
	}

	// 기록 키 규격 = _NNN(숫자 3자리) 종료. «S0702_01» 같은 맨 코드(이벤트 표식)와 구분한다.
	private static bool RecordNodeKey(string k)
	{
		if (string.IsNullOrEmpty(k))
		{
			return false;
		}
		int p = k.LastIndexOf('_');
		if (p <= 0 || k.Length - p - 1 != 3)
		{
			return false;
		}
		for (int i = p + 1; i < k.Length; i++)
		{
			if (k[i] < '0' || k[i] > '9')
			{
				return false;
			}
		}
		return true;
	}

	// 키 끝의 줄 번호(_NNN) 정수(0.58.4) — 기록 키와 대사 키가 같은 번호 체계라 «어디까지 봤나» 앵커에 쓴다.
	private static int NodeNum(string k)
	{
		if (string.IsNullOrEmpty(k))
		{
			return 0;
		}
		int p = k.LastIndexOf('_');
		if (p < 0 || p >= k.Length - 1)
		{
			return 0;
		}
		int v = 0;
		for (int i = p + 1; i < k.Length && i <= p + 4; i++)
		{
			char c = k[i];
			if (c < '0' || c > '9')
			{
				return 0;
			}
			v = v * 10 + (c - '0');
		}
		return v;
	}

	// 진단(0.58.4): 이번 회차의 실제 LegendInfo 목록을 파일로 남긴다(사후 감사) — 실패해도 채팅에 영향 없다.
	private void DumpStoryKeys(List<string> keys)
	{
		if (IsRelease)
		{
			return; // 배포판에는 디버그 덤프를 남기지 않는다.
		}
		try
		{
			if (_pack == null || string.IsNullOrEmpty(_pack.Root))
			{
				return;
			}
			string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(_pack.Root, ".."));
			using (System.IO.StreamWriter w = new System.IO.StreamWriter(System.IO.Path.Combine(dir, "debug_storykeys.txt"), false, System.Text.Encoding.UTF8))
			{
				w.WriteLine("# " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + keys.Count + " keys");
				for (int i = 0; i < keys.Count; i++)
				{
					w.WriteLine(keys[i]);
				}
			}
		}
		catch (Exception)
		{
		}
	}

	private bool _dicSampleLogged;

	private bool _recentSynthOffLogged;

	// 기록 키(또는 접두사)가 가리키는 대본 이름을 정규화해 회차 장면 집합에 더한다 — 팩에 실제로 있는 이름만 담는다.
	private void AddScriptNorm(HashSet<string> set, string p)
	{
		if (string.IsNullOrEmpty(p))
		{
			return;
		}
		if (_pack.HasScript(p))
		{
			set.Add(p);
			return;
		}
		string n = p;
		if (n.StartsWith("Ch_"))
		{
			n = "ch" + n.Substring(3);
		}
		else if (n.StartsWith("Act_"))
		{
			n = "act" + n.Substring(4);
		}
		if (_pack.HasScript(n))
		{
			set.Add(n);
			return;
		}
		string l = n.ToLowerInvariant();
		if (_pack.HasScript(l))
		{
			set.Add(l);
		}
	}

	// 대사 키(D_/N_/T_…)에서 접두를 벗겨 기록 키와 같은 모양으로 만든다.
	private static string StripKeyPrefix(string key)
	{
		if (string.IsNullOrEmpty(key) || key.Length <= 2 || key[1] != '_')
		{
			return key;
		}
		char c = key[0];
		return ((c == 'D' || c == 'N' || c == 'T') ? key.Substring(2) : key);
	}

	// 대사 키(D_/N_/T_ 접두)가 회차 기록 접두사 집합에 속하는지 — 대본 단위 매칭.
	private static bool SeenPrefix(HashSet<string> pre, string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return false;
		}
		string k = ((key.Length > 2 && (key[0] == 'D' || key[0] == 'N' || key[0] == 'T') && key[1] == '_') ? key.Substring(2) : key);
		if (pre.Contains(k))
		{
			return true;
		}
		for (int i = k.Length - 1; i > 0; i--)
		{
			if (k[i] == '_' && pre.Contains(k.Substring(0, i)))
			{
				return true;
			}
		}
		return false;
	}

	// 도구용 게임 조회 — 자동 조회와 같은 엔진(pack + QueryFormat)의 경량판. 워커 스레드에서 호출된다.
	private string RunGameSearch(string q, PackLoader pack, HashSet<string> sceneNames, Func<string, bool> seen)
	{
		if (string.IsNullOrEmpty(q))
		{
			return string.Empty;
		}
		List<string> keys = Retriever.Keywords(q, 3);
		if (keys.Count == 0)
		{
			keys.Add(q.Trim());
		}
		StringBuilder sb = new StringBuilder();
		HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
		int n = 0;
		for (int i = 0; i < keys.Count && n < 5; i++)
		{
			List<string[]> rows = pack.SearchDialogueRanked(keys[i], 4, sceneNames);
			for (int j = 0; j < rows.Count && n < 5; j++)
			{
				if (seen != null && !seen(rows[j][0]))
				{
					continue; // 도구 조회도 같은 스포일러 경계
				}
				string text = PackLoader.Unesc(rows[j][1]);
				if (Lang.Cur != Lang.Ko)
				{
					text = TextSource.Get("Story/" + rows[j][0]);
					if (string.IsNullOrEmpty(text))
					{
						continue;
					}
				}
				if (text.Length > 160)
				{
					text = text.Substring(0, 160) + "…";
				}
				string blockOut;
				bool inSc;
				if (QueryFormat.TryDialogueHit(pack, keys[i], rows[j][0], text, sceneNames, shown, out blockOut, out inSc, seen))
				{
					sb.Append(blockOut);
					n++;
				}
			}
			List<string[]> worldRows = pack.SearchWorld(keys[i], null, 1);
			for (int k = 0; k < worldRows.Count && n < 5; k++)
			{
				if (worldRows[k].Length >= 4)
				{
					string text5 = PackLoader.Unesc(worldRows[k][3]);
					if (text5.Length > 160)
					{
						text5 = text5.Substring(0, 160) + "…";
					}
					sb.Append("- [").Append(worldRows[k][0]).Append("] ").Append(worldRows[k][1]).Append(": ").Append(text5).Append('\n');
					n++;
				}
			}
		}
		return sb.ToString();
	}

	private string RunWebSearch(string q)
	{
		if (string.IsNullOrEmpty(q))
		{
			return string.Empty;
		}
		List<string[]> rows = Retriever.SearchWeb(q, 5);
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < rows.Count; i++)
		{
			sb.Append("- ").Append(rows[i][0]).Append(": ").Append(rows[i][1]).Append('\n');
		}
		return sb.ToString();
	}

	private void Test()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		LlmClient probe = BuildClient(useEdit: true);
		_status = L10n.F("st.testing", probe.Endpoint);
		List<ChatMsg> req = new List<ChatMsg>();
		req.Add(new ChatMsg("user", "연결 확인. 'ok' 라고만 답하세요."));
		Thread thread = new Thread((ThreadStart)delegate
		{
			bool flag = false;
			string text = null;
			string text2 = null;
			try
			{
				string text3 = probe.Send(req);
				flag = !string.IsNullOrEmpty(text3);
				if (flag)
				{
					text = "연결 성공 · " + probe.Model + " · 응답: " + ((text3.Length <= 60) ? text3 : (text3.Substring(0, 60) + "…"));
				}
				else
				{
					text2 = "빈 응답";
				}
			}
			catch (Exception ex)
			{
				text2 = "연결 실패 · " + ex.Message;
			}
			lock (_lock)
			{
				_results.Add(new object[4] { flag, text, text2, null });
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// 0.59.15 — «교정» 워커: 소설을 system(prf.sys) + user(원문)으로 보내 다시 쓴 본문만 받고 _proofResults에 저장.
	// 0.60.11 — «창작 지원» system 프롬프트 조립: 캐릭터 채팅의 [말하는 법] 계약과 같은 조각을 공유하고
	//          역할 머리만 갈아끼운다 — «캐릭터 채팅이 아니라, 이 말투로 교정하는 것» / «채팅이 아니라 소설을 작성하는 것».
	//          규칙 조각(별표 금지 pb.say_nomd, 맥락 확장 pb.hook2)은 채팅과 문자 그대로 동일.
	private string StudioSysProof(string input)
	{
		return L10n.T("studio.role_proof")
			+ L10n.T("studio.say_hdr")
			+ L10n.T("studio.say_style")
			+ ProofVoiceSamples(input)
			+ L10n.T("pb.say_nomd")
			+ L10n.T("pb.hook2")
			+ L10n.T("studio.out_guard");
	}

	private static string StudioSysWrite()
	{
		return L10n.T("studio.role_write")
			+ L10n.T("studio.say_hdr")
			+ L10n.T("studio.say_len_write")
			+ L10n.T("studio.say_style")
			+ L10n.T("studio.say_basis")
			+ L10n.T("studio.say_legend") // 0.60.16 — 사건 하나(한 턴)가 끝나면 본문 꼬리에 «전기» — 사서 위국 화법
			+ L10n.T("pb.say_nomd")
			+ L10n.T("pb.hook2")
			+ L10n.T("studio.out_guard");
	}

	// 0.60.10 — «말투 교정» 인물별 원문 표본: 입력에 이름이 나온 인물의 실제 대사(동명 페르소나 전 변형의
	//          story\lines)를 system 프롬프트에 심는다. 사용자 지적 — 우소매(본매·반말)·엽운상 같은 인물 말을
	//          프롬프트의 «하십시오체» 강제가 하오체로 뭉개고 있었다. 기준은 게임 원문이다.
	private string ProofVoiceSamples(string input)
	{
		StringBuilder cb = new StringBuilder();
		List<string> seen = new List<string>();
		for (int pi = 0; pi < _pack.People.Count && seen.Count < 4; pi++)
		{
			string nm = (_pack.People[pi].Name ?? string.Empty).Trim();
			if (nm.Length < 2 || seen.Contains(nm) || input.IndexOf(nm, StringComparison.Ordinal) < 0)
			{
				continue;
			}
			List<string> samples = new List<string>();
			for (int pj = 0; pj < _pack.People.Count && samples.Count < 8; pj++)
			{
				if (!string.Equals((_pack.People[pj].Name ?? string.Empty).Trim(), nm, StringComparison.Ordinal))
				{
					continue;
				}
				List<string> ss = GameSearch.StyleSamples(_pack, _pack.People[pj].Id, 3);
				for (int sk = 0; sk < ss.Count && samples.Count < 8; sk++)
				{
					if (!samples.Contains(ss[sk]))
					{
						samples.Add(ss[sk]);
					}
				}
			}
			seen.Add(nm);
			if (samples.Count == 0)
			{
				continue;
			}
			cb.Append('«').Append(nm).Append('»').Append('\n');
			for (int sj = 0; sj < samples.Count; sj++)
			{
				cb.Append("- ").Append(samples[sj]).Append('\n');
			}
		}
		if (cb.Length == 0)
		{
			return string.Empty;
		}
		return "\n" + L10n.T("prf.sys_voice_hdr") + cb + L10n.T("prf.sys_voice_tail");
	}

	private void RunProof()
	{
		if (_proofBusy)
		{
			return;
		}
		string input = (_proofInput ?? string.Empty).Trim();
		if (input.Length == 0)
		{
			_status = L10n.T("prf.empty");
			Log(_status);
			return;
		}
		_proofBusy = true;
		_proofResult = null;
		_proofPhase = L10n.T("prf.phase_scan"); // 0.60.12 — 단계 표시(사용자 절차: ①전체 스캔 ②③한 명씩 처음부터 끝까지 변환 ④나레이션 후 출력)
		Thread thread = new Thread((ThreadStart)delegate
		{
			string result = null;
			string err = null;
			try
			{
				LlmClient client = BuildClient(useEdit: false); // 0.59.15 — 클라이언트 빌드도 스레드 안에서 — 예외 시 busy 안 남김
				client.TimeoutSeconds = Math.Max(client.TimeoutSeconds, 180); // 소설은 길다 — 타임아웃을 넉넉히
				List<string[]> cast = ProofScanCast(input); // ① 전체 스캔 — 카드 등록 화자(등장 순)·대사용례 수
				if (cast.Count == 0)
				{
					Log("[교정] " + L10n.T("prf.scan_none"));
					_proofPhase = L10n.T("prf.scan_none");
					List<ChatMsg> req1 = new List<ChatMsg>();
					req1.Add(new ChatMsg("system", StudioSysProof(input))); // 0.60.11 — 캐릭터 채팅 프롬프트 기준 조립(채팅 아님·이 말투로 교정)
					req1.Add(new ChatMsg("user", input));
					result = client.Send(req1);
				}
				else
				{
					string cur = input;
					int total = cast.Count + 1; // +나레이션 통과
					Log("[교정] 인식 화자: " + string.Join(", ", cast.ConvertAll(( string[] c2) => c2[0] + "(" + c2[2] + ")").ToArray()));
					for (int pc = 0; pc < cast.Count; pc++) // ②③ 한 명씩 — 그 인물의 대사를 앞에서부터 뒤까지 전부 변환하고 다음으로
					{
						string nm = cast[pc][0];
						_proofPhase = L10n.F("prf.phase_conv", pc + 1, total, nm);
						string voice = ProofVoiceBlock(nm); // 실제 대사 보기 + 캐릭터 채팅과 같은 StyleRules(자칭·타칭·어미) 규칙
						if (voice.Length == 0)
						{
							Log("[교정] «" + nm + "» — 말투 재료 부족(대사용례 5줄 미만) — 원문 유지");
							continue;
						}
						string got = ProofPass(client, L10n.T("studio.role_proof") + L10n.F("prf.conv.sys", nm) + L10n.T("pb.say_nomd") + L10n.T("studio.out_guard"),
							voice + L10n.F("prf.conv_body", nm) + cur, cur, nm);
						if (got != null)
						{
							cur = got;
						}
					}
					_proofPhase = L10n.F("prf.phase_narr", total, total); // ④ 마지막 나레이션 통과 후 출력
					// 0.60.13 — 나레이션 규칙도 사전 실측(어미·존댓말 구성·금지 어미)을 얹는다.
					string narrDict = StyleDict.Block(_pack.Root, "나레이션", "narrative");
					string gotN = ProofPass(client, L10n.T("prf.narr.sys") + narrDict + L10n.T("pb.say_nomd") + L10n.T("studio.out_guard"), cur, cur, "나레이션");
					if (gotN != null)
					{
						cur = gotN;
					}
					result = cur;
					Log("[교정] 완료 · " + cur.Length + "자");
				}
			}
			catch (Exception ex)
			{
				err = ex.Message;
			}
			string r = result;
			string e = err;
			lock (_lock)
			{
				_proofResults.Add(new object[2] { r, e });
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// 0.60.12 — 교정 ①전체 스캔: 입력에 등장한(카드 등록된) 화자를 등장 순서로 — {이름, id목록, 대사용례 수}.
	private List<string[]> ProofScanCast(string input)
	{
		List<string> names = new List<string>();
		for (int pi = 0; pi < _pack.People.Count && names.Count < 6; pi++)
		{
			string nm = (_pack.People[pi].Name ?? string.Empty).Trim();
			if (nm.Length < 2 || names.Contains(nm) || input.IndexOf(nm, StringComparison.Ordinal) < 0)
			{
				continue;
			}
			names.Add(nm);
		}
		names.Sort((a, b) => input.IndexOf(a, StringComparison.Ordinal).CompareTo(input.IndexOf(b, StringComparison.Ordinal))); // 등장 순
		List<string[]> outp = new List<string[]>();
		for (int q = 0; q < names.Count; q++)
		{
			int exN = 0;
			for (int pj = 0; pj < _pack.People.Count; pj++)
			{
				if (string.Equals((_pack.People[pj].Name ?? string.Empty).Trim(), names[q], StringComparison.Ordinal))
				{
					exN += Math.Min(240, _pack.Lines(_pack.People[pj].Id, 0).Count);
				}
			}
			outp.Add(new string[3] { names[q], string.Empty, exN.ToString() });
		}
		return outp;
	}

	// 0.60.12 — 인물 하나의 «말투 재료»: 실제 대사 보기(원문 10줄) + 캐릭터 채팅 [말투]와 동일 광물 규칙
	//          (StyleRules.Build — 자칭·타칭·어미 통계 + 사극체 금지). 재 료가 적으면 빈 문자열.
	private string ProofVoiceBlock(string name)
	{
		List<string> all = new List<string>();
		for (int pj = 0; pj < _pack.People.Count; pj++)
		{
			if (!string.Equals((_pack.People[pj].Name ?? string.Empty).Trim(), name, StringComparison.Ordinal))
			{
				continue;
			}
			List<string[]> lines = _pack.Lines(_pack.People[pj].Id, 240);
			for (int li = 0; li < lines.Count; li++)
			{
				string[] row = lines[li];
				string t = ((row != null && row.Length >= 2) ? (row[1] ?? string.Empty) : string.Empty);
				t = System.Text.RegularExpressions.Regex.Replace(t, "\\{[^{}]*\\}", " ").Replace("\\r\\n", " ").Replace("\\n", " ").Trim();
				if (t.Length >= 8 && t.Length <= 90) // 0.60.12 — «와하하하» 같은 감탄 전용 줄은 어미 통계 오염 — 제외
				{
					all.Add(t);
				}
			}
		}
		if (all.Count < 5)
		{
			return string.Empty;
		}
		StringBuilder cb = new StringBuilder();
		cb.Append(L10n.F("prf.conv_examples", name)).Append('\n');
		int step = Math.Max(1, all.Count / 10);
		for (int si = 0; si < all.Count && si < 240; si += step)
		{
			cb.Append("- ").Append(all[si]).Append('\n');
		}
		// 0.60.13 — 말투 사전(원문 전수 실측) 우선: 사전 히트 시 원장 규칙, 없으면 즉석 광물(StyleRules)로 폴백.
		string dictId = null;
		for (int qj = 0; qj < _pack.People.Count; qj++)
		{
			if (string.Equals((_pack.People[qj].Name ?? string.Empty).Trim(), name, StringComparison.Ordinal))
			{
				dictId = _pack.People[qj].Id;
				break;
			}
		}
		string dict = StyleDict.Block(_pack.Root, name, dictId);
		if (dict.Length > 0)
		{
			cb.Append(dict);
		}
		else
		{
			cb.Append(StyleRules.Build(all, PromptBuilder.ResolvePlayerName(_playerName.Value)));
		}
		return cb.ToString();
	}

	// 0.60.12 — 교정 통과 하나: 실패·이상 응답이면 null(이전 본문 유지 — 파이프라인 중단 없이 다음 인물로).
	private string ProofPass(LlmClient client, string sys, string user, string prev, string who)
	{
		try
		{
			List<ChatMsg> req = new List<ChatMsg>();
			req.Add(new ChatMsg("system", sys));
			req.Add(new ChatMsg("user", user));
			string r = client.Send(req);
			r = (r ?? string.Empty).Trim();
			if (r.Length == 0 || r == prev.Trim())
			{
				Log("[교정] «" + who + "» — 응답 없음/원문 그대로 — 이 통과 건너뜀");
				return null;
			}
			if (r.Length < Math.Min(prev.Length, 60) / 2) // 통째로 잘아 먹은 폭주 방지 — 본문은 원문 길이에 근사해야 한다
			{
				Log("[교정] «" + who + "» — 응답이 원문에 비해 지나치게 짧음(" + r.Length + "/" + prev.Length + ") — 이 통과 건너뜀");
				return null;
			}
			return r;
		}
		catch (Exception ex)
		{
			Log("[교정] «" + who + "» 통과 실패: " + ex.Message + " — 원문 유지");
			return null;
		}
	}

	// ── 장기 기억 «초반 세팅» 화면 (0.59.0) — «독립모드의 기억력» 프로젝트 ────────────────
	//   요구: PC 성능에 따라 수십 분~수 시간 명시 · 로컬 폴더에서만 동작 명시 · 원치 않으면 설정 없이 사용 가능(건너뛰기) · 진행도 표시.
	private void DrawMemoryPanel()
	{
		GUILayout.BeginVertical();
		GUILayout.Label(L10n.T("ui.mem_title"), Theme.Muted);
		if (_memRunning)
		{
			GUILayout.Label("세팅 " + _memStep + "/4 · " + _memStatus, Theme.Muted);
			Rect progressRect = GUILayoutUtility.GetRect(0f, Theme.S(16f), GUILayout.ExpandWidth(true));
			float frac = ((_memTotal > 0) ? ((float)_memItem / (float)_memTotal) : 0f);
			GUI.Box(progressRect, string.Empty);
			if (frac > 0f)
			{
				GUI.Box(new Rect(progressRect.x + 1f, progressRect.y + 1f, (progressRect.width - 2f) * frac, progressRect.height - 2f), string.Empty);
			}
			GUILayout.BeginHorizontal();
			if (GUILayout.Button(L10n.T("ui.mem_stop"), GUILayout.Width(BtnW(L10n.T("ui.mem_stop")))))
			{
				_memCancel = true;
			}
			GUILayout.EndHorizontal();
		}
		else
		{
			GUILayout.Label(L10n.T("ui.mem_status") + " " + MemoryStore.StatusLine(), Theme.Muted);
			if (!string.IsNullOrEmpty(_memStatus))
			{
				GUILayout.Label(_memStatus, Theme.Muted);
			}
			if (_memConfirm)
			{
				GUILayout.Label(L10n.T("ui.mem_warn"), Theme.Muted);
				GUILayout.Label(L10n.T("ui.mem_server_note"), Theme.Muted);
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(L10n.T("ui.mem_start"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.mem_start")))))
				{
					StartMemorySetup();
				}
				if (GUILayout.Button(L10n.T("ui.mem_skip"), GUILayout.Width(BtnW(L10n.T("ui.mem_skip")))))
				{
					_memConfirm = false; // «건너뛰기» — 세팅 없이 대화. HOOK(반복→지침)은 대화 중 계속 축적된다.
				}
				GUILayout.EndHorizontal();
			}
			else
			{
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(L10n.T("ui.mem_start"), GUILayout.Width(BtnW(L10n.T("ui.mem_start")))))
				{
					_memConfirm = true;
				}
				if (GUILayout.Button(L10n.T("ui.mem_open"), GUILayout.Width(BtnW(L10n.T("ui.mem_open")))))
				{
					try
					{
						System.Diagnostics.Process.Start("explorer.exe", MemoryStore.Root);
					}
					catch
					{
					}
				}
				GUILayout.EndHorizontal();
				// forget(cognee) — 현재 인물(대화방)의 장기 기억만 지운다(두 번 누르면 실행).
				if (_current != null)
				{
					GUILayout.BeginHorizontal();
					if (_memForgetConfirm)
					{
						GUILayout.Label(L10n.T("ui.mem_forget_confirm"), Theme.Muted);
						if (GUILayout.Button(L10n.T("ui.mem_forget"), Theme.Primary, GUILayout.Width(BtnW(L10n.T("ui.mem_forget")))))
						{
							bool ok = MemoryStore.Forget(ActiveKey());
							_memForgetConfirm = false;
							_memStatus = ok ? L10n.T("ui.mem_forget") + " ✓" : L10n.T("ui.mem_forget") + " (없음)";
						}
					}
					else if (GUILayout.Button(L10n.T("ui.mem_forget"), GUILayout.Width(BtnW(L10n.T("ui.mem_forget")))))
					{
						_memForgetConfirm = true;
					}
					GUILayout.EndHorizontal();
				}
			}
		}
		GUILayout.BeginHorizontal();
		if (GUILayout.Button(L10n.T("ui.close"), GUILayout.Width(BtnW(L10n.T("ui.close")))))
		{
			_showMemory = false;
		}
		GUILayout.EndHorizontal();
		GUILayout.EndVertical();
	}

	// 초기 세팅 워커 — 구조 세팅(폴더·색인·반복 승격)은 항상, wiki 요약은 서버가 답할 때만(수십 분~수 시간의 대부분이 여기).
	private void StartMemorySetup()
	{
		if (_memRunning)
		{
			return;
		}
		_memRunning = true;
		_memCancel = false;
		_memStep = 0;
		_memItem = 0;
		_memTotal = 0;
		_memStatus = string.Empty;
		Thread thread = new Thread((ThreadStart)delegate
		{
			Func<string, string, string> llm = null;
			if (_memoryWiki.Value)
			{
				try
				{
					LlmClient client = BuildClient(useEdit: false);
					client.MaxTokens = 600;
					client.TimeoutSeconds = Math.Max(client.TimeoutSeconds, 180);
					llm = delegate(string sys, string user)
					{
						return client.Send(new List<ChatMsg>
						{
							new ChatMsg("system", sys),
							new ChatMsg("user", user)
						});
					};
					if (!MemoryStore.ProbeLlm(llm))
					{
						llm = null;
						Log("[기억] " + L10n.T("ui.mem_noserver"));
					}
				}
				catch
				{
					llm = null;
					Log("[기억] " + L10n.T("ui.mem_noserver"));
				}
			}
			MemoryStore.RunSetup(
				delegate(int step, int item, int total, string st)
				{
					_memStep = step;
					_memItem = item;
					_memTotal = total;
					_memStatus = st;
				},
				delegate
				{
					return _memCancel;
				},
				llm,
				delegate(string m)
				{
					Log("[기억] " + m);
				});
			_memRunning = false;
			_memStatus = (_memCancel ? L10n.T("ui.mem_cancelled") : L10n.T("ui.mem_done"));
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// ── 0.59.1 — 자동 진행·서브에이전트 단체·소설 형식·배경 설명 ──────────────────────────
	// 실행키(기본 F7) «자동 진행» 토글: 플레이어 발화 없이 «이어가» — 계속 지시는 히스토리에 남기지 않고
	// 이번 요청의 system급 user 메시지로만 보낸다. 서브에이전트 단체 모드에서는 «메인(방향)→인물별 호출» 라운드로 나간다.

	private void TriggerAutoStep(bool manual)
	{
		if (_busy || _current == null)
		{
			return;
		}
		string cont = (_novelFormat.Value ? L10n.T("cont.note_novel") : L10n.T("cont.note"));
		Send(cont);
		if (manual)
		{
			_status = L10n.T("st.auto_step");
		}
	}

	// «소설 형식 + 배경 설명» 주입 텍스트 — BuildSystem(미리보기)과 Send(전송) 양 경로가 채운다.
	private string NovelText()
	{
		StringBuilder sb = new StringBuilder();
		if (_novelFormat.Value)
		{
			sb.Append(L10n.T("pb.novel_rules"));
		}
		string bg = _storyBg.Value;
		if (!string.IsNullOrEmpty(bg) && !string.IsNullOrEmpty(bg.Trim()))
		{
			sb.Append(L10n.T("pb.bg_hdr"));
			sb.Append(bg.Trim()).Append('\n');
		}
		return sb.ToString();
	}

	// 서브에이전트 라운드용 히스토리 요약 — 최근 40 메시지 «화자: 내용(200자)».
	private string SubDigest(List<ChatMsg> history)
	{
		StringBuilder sb = new StringBuilder();
		int start = Math.Max(0, history.Count - 40);
		for (int i = start; i < history.Count; i++)
		{
			ChatMsg m = history[i];
			if (m == null || string.IsNullOrEmpty(m.Content) || m.Role == "system")
			{
				continue;
			}
			string who = ((m.Role == "user") ? _userName.Value : "…");
			string body = m.Content.Replace('\n', ' ').Replace('\r', ' ');
			if (body.Length > 200)
			{
				body = body.Substring(0, 200) + "…";
			}
			sb.Append(who).Append(": ").Append(body).Append('\n');
		}
		return sb.ToString();
	}

	// 서브에이전트 시스템 프롬프트용 인물 소개·말투 예시(짧게) — GroupRulesText의 인물 행과 같은 재료.
	private string SubIntro(PersonaCard c)
	{
		StringBuilder sb = new StringBuilder();
		try
		{
			string intro = ((c.Intro != null && c.Intro.Count > 0) ? c.Intro[0] : string.Empty);
			if (Lang.Cur != Lang.Ko && !string.IsNullOrEmpty(c.Id))
			{
				string loc = TextSource.Get("CharacterIntro0/" + c.Id);
				if (!string.IsNullOrEmpty(loc))
				{
					intro = loc;
				}
			}
			if (intro.Length > 160)
			{
				intro = intro.Substring(0, 160) + "…";
			}
			if (!string.IsNullOrEmpty(intro))
			{
				sb.Append("- ").Append(intro).Append('\n');
			}
			List<string[]> sample = _pack.LinesMany(new List<string> { c.Id }, 2);
			for (int i = 0; i < sample.Count && i < 2; i++)
			{
				string ln = PackLoader.Unesc(sample[i][1]);
				if (Lang.Cur != Lang.Ko)
				{
					ln = TextSource.Get("Story/" + sample[i][0]);
					if (string.IsNullOrEmpty(ln))
					{
						continue;
					}
				}
				if (ln.Length > 60)
				{
					ln = ln.Substring(0, 60) + "…";
				}
				sb.Append(L10n.T("grp.tone")).Append(ln).Append('\n');
			}
		}
		catch
		{
		}
		return sb.ToString();
	}

	// 서브에이전트 라운드(워커 스레드) — ① «스토리 메인 에이전트»가 장면 방향(1~2줄)을 정하고
	// ② 각 인물 «서브에이전트»가 자기 말투대로 1회씩 호출되어 «이름:…» 형태로 이어 붙는다.
	// 실패한 인물만 건너뛰고, 병합 결과는 기존 완료 경로(_results)를 그대로 탄다.
	private void RunSubAgentRound(LlmClient client, List<PersonaCard> members, List<ChatMsg> history, string contNote)
	{
		StringBuilder log = new StringBuilder();
		bool ok = false;
		string combined = null;
		string err = null;
		try
		{
			client.TimeoutSeconds = Math.Max(client.TimeoutSeconds, 180);
			client.MaxTokens = Math.Max(client.MaxTokens, 800);
			string digest = SubDigest(history);
			string novel = NovelText();
			StringBuilder roster = new StringBuilder();
			for (int mi = 0; mi < members.Count; mi++)
			{
				if (members[mi] == null)
				{
					continue;
				}
				roster.Append("- ").Append(TextSource.CharacterName(members[mi].Id, members[mi].Name))
					.Append(((members[mi] == _current) ? L10n.T("grp.main") : string.Empty)).Append('\n');
			}
			string direction = client.Send(new List<ChatMsg>
			{
				new ChatMsg("system", L10n.T("grp.director_sys")),
				new ChatMsg("user", novel + "[방 인물 명단]\n" + roster.ToString() + "[최근 대화]\n" + digest + (contNote ?? string.Empty))
			});
			if (string.IsNullOrEmpty(direction))
			{
				err = "서브에이전트 라운드 — 메인(디렉터) 응답 없음";
			}
			else
			{
				direction = direction.Trim();
				if (direction.Length > 400)
				{
					direction = direction.Substring(0, 400) + "…";
				}
				log.Append("[서브에이전트] 메인 방향: ").Append(direction.Replace('\n', ' ')).Append('\n');
				StringBuilder all = new StringBuilder();
				for (int mi = 0; mi < members.Count; mi++)
				{
					if (members[mi] == null)
					{
						continue;
					}
					string nm = TextSource.CharacterName(members[mi].Id, members[mi].Name);
					string reply = client.Send(new List<ChatMsg>
					{
						new ChatMsg("system", L10n.F("grp.sub_sys", nm) + "\n" + SubIntro(members[mi])),
						new ChatMsg("user", novel + "[메인 에이전트 방향] " + direction + "\n[최근 대화]\n" + digest)
					});
					if (string.IsNullOrEmpty(reply))
					{
						log.Append("[서브에이전트] ").Append(nm).Append(" — 빈 응답(건너뜀)\n");
						continue;
					}
					all.Append(nm).Append(": ").Append(reply.Trim()).Append("\n\n");
					log.Append("[서브에이전트] ").Append(nm).Append(" — ").Append(reply.Length).Append("자\n");
				}
				combined = all.ToString().TrimEnd();
				ok = combined.Length > 0;
				if (!ok)
				{
					err = "서브에이전트 라운드 — 서브에이전트 전원 빈 응답";
				}
			}
		}
		catch (Exception ex)
		{
			err = ex.Message;
		}
		lock (_lock)
		{
			_results.Add(new object[4] { ok, combined, err, log.ToString() });
		}
	}

	private void Send(string contNote = null)
	{
		if (_current == null || (string.IsNullOrEmpty(_input) && string.IsNullOrEmpty(contNote)))
		{
			return;
		}
		if (string.IsNullOrEmpty(_systemPrompt))
		{
			BuildSystem();
		}
		string text = _input.Trim();
		_input = string.Empty;
		if (text.Length > 0) // 0.59.1 — «이어가» 요청(contNote)은 히스토리에 남기지 않는다
		{
			_history.Add(new ChatMsg("user", text));
			_autoRounds = 0; // 0.59.1 — 플레이어 입력 = 자동 진행 한도 카운터 초기화
			try // 0.59.0 — 장기 기억 HOOK ①: «반복 2회 → 사용자 지침» 자동 승격(로컬 색인)
			{
				string memNote = MemoryStore.OnUserMessage(text, ActiveKey());
				if (memNote != null)
				{
					Log(memNote);
				}
			}
			catch
			{
			}
		}
		_status = L10n.T("st.requesting");
		_busy = true;
		PromptOptions baseOpt = _lastOpt;
		List<string[]> lines = _lastLines;
		List<string[]> world = _lastWorld;
		string userName = _userName.Value;
		PersonaCard card = _current;
		bool doInternal = _internalSearch.Value && baseOpt != null && baseOpt.DataScope != 2;
		bool doWeb = _webSearch.Value;
		bool doWebAuto = _autoWeb != null && _autoWeb.Value; // 0.57.9 — 자동 부착만 조절(도구는 _webSearch가 허용)
		// 스포일러 경계 0·1 = «경험한 것만»(0.58.0 — 회차 단위): 이번 세이브의 회상 로그 키 우선, 없으면 이번 회차 기록 접두사. 워커에 넘기기 전에 메인 스레드에서 준비한다.
		Func<string, bool> seenKeys = null;
		if (baseOpt != null && Mathf.Clamp(_spoilerMode.Value, 0, 2) <= 1)
		{
			string seenDesc;
			seenKeys = BuildSeenFilter(out seenDesc);
			Log("[조회·필터] " + seenDesc + ((seenKeys == null) ? " — 통과(판단 불가)" : ""));
		}
		PackLoader pack = _pack;
		List<ChatMsg> history = new List<ChatMsg>(_history);
		List<PersonaCard> groupShot = _groupMode ? new List<PersonaCard>(_groupChat) : new List<PersonaCard>();
		// 예전 대화 검색 재료 — 범위는 «지금 열려 있는 대화 파일 하나»(2026-11-19 요구: 다른 회차·다른 상황의 대화와 섞지 않음).
		bool doRecall = _recallHistory == null || _recallHistory.Value;
		string recallFile = _sessions.CurrentFileName(ActiveKey()); // 이 대화가 아직 저장이 안 되면 null → 검색 없음(당연히 기억도 없음)
		List<string> recallScope = new List<string>(); // 조회 결과 화자 필터(sceneNames)용 인물 id 목록
		if (_current != null && !string.IsNullOrEmpty(_current.Id))
		{
			recallScope.Add(_current.Id);
		}
		for (int gs = 0; gs < groupShot.Count; gs++)
		{
			if (groupShot[gs] != null && !string.IsNullOrEmpty(groupShot[gs].Id) && !recallScope.Contains(groupShot[gs].Id))
			{
				recallScope.Add(groupShot[gs].Id);
			}
		}
		HashSet<string> recallDupes = new HashSet<string>(StringComparer.Ordinal);
		for (int h0 = 0; h0 < history.Count; h0++)
		{
			if (history[h0] != null)
			{
				recallDupes.Add(history[h0].Content ?? string.Empty);
			}
		}
		string sessionsDir = _sessions.Dir;
		// 지금 대화방 인물 이름 집합 — [게임 자료 조회 결과] 필터용: 검색된 대사 앞뒤 5줄 안에 이 방 인물이
		// 화자로 한 번이라도 나온 장면만 남긴다(2026-11-19 요구 — 무관한 다른 인물 대사 제거).
		HashSet<string> sceneNames = new HashSet<string>(StringComparer.Ordinal);
		for (int sn = 0; sn < recallScope.Count; sn++)
		{
			string sid = recallScope[sn];
			if (string.IsNullOrEmpty(sid))
			{
				continue;
			}
			sceneNames.Add(sid);
			try
			{
				PersonaCard sc = _pack.Find(sid);
				if (sc != null && !string.IsNullOrEmpty(sc.Name))
				{
					sceneNames.Add(sc.Name);
				}
			}
			catch
			{
			}
		}
		LlmClient client = BuildClient(useEdit: false);
		// 0.59.1 — 서브에이전트 단체: «스토리 메인 에이전트(방향) + 인물별 서브에이전트(각 1회 호출)». 병합 답변은 같은 완료 경로를 탄다.
		if (_subAgents.Value && _groupMode && _groupChat != null && _groupChat.Count > 1)
		{
			List<PersonaCard> members = new List<PersonaCard>(_groupChat);
			List<ChatMsg> histCopy = new List<ChatMsg>(history);
			string contCopy = contNote;
			Thread subThread = new Thread((ThreadStart)delegate
			{
				RunSubAgentRound(client, members, histCopy, contCopy);
			});
			subThread.IsBackground = true;
			subThread.Start();
			return;
		}
		int anMode2 = Mathf.Clamp(_answerMode.Value, 0, 2);
		if (anMode2 == 0)
		{
			doInternal = false;
			client.MaxTokens = Math.Min(client.MaxTokens, 350);
		}
		else if (anMode2 == 2)
		{
			client.MaxTokens = Math.Max(client.MaxTokens, 1600);
		}
		// 도구 호출(0.53.8) — 자동 조회가 켜진 채널만 도구로도 노출한다(웹검색이 꺼진 마당에 웹 도구를 쥐여 주지 않는다).
		//   메모리 도구는 장기 기억이 켜져 있으면 조회 채널과 무관하게 노출한다(langmem hot path).
		bool memTools = _memoryEnabled != null && _memoryEnabled.Value;
		bool toolsOn = _tools.Value && (doInternal || doWeb || memTools);
		if (toolsOn)
		{
			client.ToolsEnabled = true;
			client.ToolsJson = BuildToolsJson(doInternal, doWeb, memTools);
		}
		// 커피모드는 매 요청 직전 세이브에서 경험 기록을 다시 읽는다(Experiences). 여기서는 메인 스레드에서 미리 계산해 워커에 넘긴다.
		List<string> freshWith;
		List<string> freshHeard;
		string freshDate;
		BuildStoryLogs(out freshWith, out freshHeard, out freshDate);
		List<string> freshRelation = BuildRelationLines(); // 관계·수치도 매 요청 직전 세이브에서 새로(커피모드와 동일 동작)
		List<string> freshMoods = MoodCodesNow(); // 초상 스캔이 첫 화면 이후 완료되는 경우를 위해 매 요청 때 새로 확보
		// «표정 사전» 단일 세션(2026-11-19 요구 1-4) — 표정 선택 별도 호출은 폐지.
		// 한 번의 호출에서 예시를 표정별 블록으로 제시하고, 상황 판단 → 표정 결정 → 그 어휘 사용 → 끝 태그를 한꺼번에 지시한다.
		bool groupTone = GroupToneNow(freshMoods);
		Thread thread = new Thread((ThreadStart)delegate
		{
			StringBuilder stringBuilder = new StringBuilder();
			string text2 = null;
			string text3 = null;
			List<string> recallLines = null;
			try
			{
				List<string> list = Retriever.Keywords(text, 6); // 0.57.4 — 인사어 스톱 후에도 실단어가 남도록 4→6
				if (doInternal && list.Count > 0)
				{
					StringBuilder stringBuilder2 = new StringBuilder();
					int num = 0;
					HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
					HashSet<string> shownCtx = new HashSet<string>(StringComparer.Ordinal); // 인접 대사가 두 블록에 겹쳐 나오지 않게
					// 후보 수집 — «대화방 인물이 그 장면 말함/그 자리에 있음» 순위(SearchDialogueRanked).
					// 예전 방식은 파일 순 앞쪽 3건만 줘서 초장면 동음("…육포도 있고", 청포도 빙수)가 자리를 다 먹고,
					// 뒤쪽의 진짜 포도 장면(양양 S2321 등)은 아예 못 뽑았다(2026-11-19 포도 사건).
					// 항목 = { 키워드, key, 자른 텍스트, 순위번호|'U'(사용됨) }.
					List<string[]> cand = new List<string[]>();
					List<bool> candIn = new List<bool>(); // 그 히트가 대화방 인물 장면인지(TryDialogueHit의 inScene과 같은 기준)
					for (int i = 0; i < list.Count; i++)
					{
						List<string[]> rows = pack.SearchDialogueRanked(list[i], 6, sceneNames);
						for (int j = 0; j < rows.Count; j++)
						{
							if (seenKeys != null && !seenKeys(rows[j][0]))
							{
								continue; // 스포일러 경계 — 이번 회차에서 보지 않은 대사(미래 분기 포함)는 후보에서 빠진다
							}
							string text4 = PackLoader.Unesc(rows[j][1]);
							// 언어 전환 — 히트 본문을 그 언어의 Story/<키>로 교체. 번역 없으면 후보에서 제외(비한국어에 한글 섞임 방지).
							if (Lang.Cur != Lang.Ko)
							{
								text4 = TextSource.Get("Story/" + rows[j][0]);
								if (string.IsNullOrEmpty(text4))
								{
									continue;
								}
							}
							if (text4.Length > 160)
							{
								text4 = text4.Substring(0, 160) + "…";
							}
							if (hashSet.Add(text4))
							{
								cand.Add(new string[4] { list[i], rows[j][0], text4, j.ToString() });
								candIn.Add(QueryFormat.InScene(pack, rows[j][0], sceneNames));
							}
						}
					}
					// 대사 블록 기억 — 히트 키의 블록(마지막 줄 번호 제외 접두사)에 자신이 말했으면 «말함»,
					//   블록에 등장만 했으면 «들음»으로 장기 기억에 남긴다(다음 프롬프트부터 FactsText가 주입).
					if (_memoryEnabled != null && _memoryEnabled.Value && card != null)
					{
						try
						{
							BlockMemory.RecordHits(pack, cand, card.Id);
						}
						catch
						{
						}
					}
					// 1패스 — 대화방 인물 장면 우선. 키워드별 라운드 로빈(앞 키워드가 자리를 다 채워 뒤 키워드의
					// «포도»가 묻히는 일 방지 — 2026-11-19 요구: 포도도 요요만큼 중요한 단어다).
					for (int round = 0; round < 6 && num < 8; round++)
					{
						for (int c = 0; c < cand.Count && num < 8; c++)
						{
							if (!candIn[c] || cand[c][3] != round.ToString())
							{
								continue;
							}
							string blockOut;
							bool inSc;
							if (QueryFormat.TryDialogueHit(pack, cand[c][0], cand[c][1], cand[c][2], sceneNames, shownCtx, out blockOut, out inSc, seenKeys))
							{
								cand[c][3] = "U";
								stringBuilder2.Append(blockOut);
								num++;
							}
						}
					}
					// 세계관 사실 행 — 예전처럼 키워드당 최대 2건(잔행은 0.16 시절 동작 유지).
					for (int i = 0; i < list.Count; i++)
					{
						if (num >= 8)
						{
							break;
						}
						List<string[]> list3 = pack.SearchWorld(list[i], null, 2);
						for (int k = 0; k < list3.Count; k++)
						{
							if (num >= 8)
							{
								break;
							}
							if (list3[k].Length >= 4)
							{
								string text5 = PackLoader.Unesc(list3[k][3]);
								if (text5.Length > 160)
								{
									text5 = text5.Substring(0, 160) + "…";
								}
								if (hashSet.Add(text5))
								{
									stringBuilder2.Append("- [").Append(list3[k][0]).Append("] ")
										.Append(list3[k][1])
										.Append(": ")
										.Append(text5)
										.Append('\n');
									num++;
								}
							}
						}
					}
					// 2패스 — 다른 인물 장면은 최대 3건만, 〔다른 자리 — 참고〕 라벨로 보충.
					// (예전엔 화자 필터로 전부 버려서 «포도가 검색 결과에서 사라짐» — 남의 장면도 사실 정보로는 쓸모 있다.)
					int offUsed = 0;
					for (int c = 0; c < cand.Count && num < 8 && offUsed < 3; c++)
					{
						if (candIn[c] || cand[c][3] == "U")
						{
							continue;
						}
						string blockOut2;
						bool inSc2;
						if (QueryFormat.TryDialogueHit(pack, cand[c][0], cand[c][1], cand[c][2], sceneNames, shownCtx, out blockOut2, out inSc2, seenKeys))
						{
							cand[c][3] = "U";
							stringBuilder2.Append(blockOut2);
							num++;
							offUsed++;
						}
					}
					if (stringBuilder2.Length > 0)
					{
						text2 = stringBuilder2.ToString();
					}
					StringBuilder usedK = new StringBuilder(); // 0.58.2 — 어떤 행이 통과했는지 다음 진단용으로 남긴다
					for (int uk = 0; uk < cand.Count && uk < 14; uk++)
					{
						if (cand[uk][3] == "U")
						{
							if (usedK.Length > 0)
							{
								usedK.Append(" | ");
							}
							usedK.Append(cand[uk][1]);
						}
					}
					stringBuilder.Append("[조회·내부] ").Append(string.Join(", ", list.ToArray())).Append(" → ")
						.Append(num)
						.Append("건")
						.Append(usedK.Length > 0 ? (" — " + usedK.ToString()) : string.Empty)
						.Append('\n');
				}
				else if (doInternal)
				{
					stringBuilder.Append("[조회·내부] 검색어 없음\n");
				}
				if (doWebAuto && list.Count > 0)
				{
					List<string[]> list4 = Retriever.SearchWeb(text, 5);
					if (list4.Count > 0)
					{
						StringBuilder stringBuilder3 = new StringBuilder();
						for (int l = 0; l < list4.Count; l++)
						{
							stringBuilder3.Append("- ").Append(list4[l][0]).Append(": ")
								.Append(list4[l][1])
								.Append('\n');
						}
						text3 = stringBuilder3.ToString();
					}
					stringBuilder.Append("[조회·외부] ").Append(list4.Count).Append("건\n");
				}
				if (doRecall)
				{
					// 예전 대화 기록 전체에서 이번 질문어로 검색 — 원문은 그대로 두고 인용만 뽑는다(압축·삭제 없음).
					recallLines = ArchiveSearch.Search(sessionsDir, text, recallFile, recallDupes, 8);
					stringBuilder.Append("[조회·예전 대화] ").Append(recallLines.Count).Append("건\n");
				}
			}
			catch (Exception ex)
			{
				stringBuilder.Append("[조회] 실패: ").Append(ex.Message).Append('\n');
			}
			string content = _systemPrompt;
			try
			{
				if (baseOpt != null && (text2 != null || text3 != null || (recallLines != null && recallLines.Count > 0)))
				{
					PromptOptions o = new PromptOptions
					{
						DataScope = baseOpt.DataScope,
						Explain = baseOpt.Explain,
						TokenBudget = baseOpt.TokenBudget,
						Examples = baseOpt.Examples,
						IntroParas = baseOpt.IntroParas,
						IntroUnlock = baseOpt.IntroUnlock,
						WorldRows = baseOpt.WorldRows,
						PlayerName = baseOpt.PlayerName,
						UserName = baseOpt.UserName,
						StageDirections = baseOpt.StageDirections,
						Paragraphs = baseOpt.Paragraphs,
						Secretary = baseOpt.Secretary,
						Spoiler = baseOpt.Spoiler,
						SpoilerLevel = baseOpt.SpoilerLevel,
						PersonaNote = baseOpt.PersonaNote,
						StoryNote = baseOpt.StoryNote,
						InternalHits = text2,
						WebHits = text3,
						WithLog = ((freshWith != null) ? freshWith : baseOpt.WithLog),
						HeardLog = ((freshHeard != null) ? freshHeard : baseOpt.HeardLog),
						GameDate = (!string.IsNullOrEmpty(freshDate)) ? freshDate : baseOpt.GameDate,
						RelationLines = ((freshRelation != null) ? freshRelation : baseOpt.RelationLines),
						FavorExampleKeys = baseOpt.FavorExampleKeys, // [호감도 단계의 실제 대사](0.54.8) — 도구 재조립에서도 같은 예시 유지
						RelationHeadline = baseOpt.RelationHeadline,
						RecentChat = RecentGameLines(6), // [게임 안의 최근 대화](0.58.17) — 화자 창 24줄 확대의 재원
						RecentWithMe = RecentWithPartnerLines(24), // [화자와의 최근 대화](0.58.17) — 전송 직전 회상 기준, 최대 24줄
						LastMood = ResolveNowMood(), // [지금 감정](0.58.15) — RecentWithMe 평가 직후여야 함(앵커/창 키 의존). normal이면 창에서 거슬러 찾음
						LastMoodLines = NowMoodExampleLines(_lastMoodResolved, 12), // 전체 풀에서 그 표정의 실제 대사 최대 12개

						RecentStory = RecentGameStoryLines(12), // [게임 안의 최근 이야기](0.57.8)
						FlagRows = baseOpt.FlagRows, // [공략 진행 — 이벤트 플래그](0.57.1) — 이 사본에서 빠지면 자동조회가 붙은 실제 전송 프롬프트에서만 블록이 사라진다
						MoodCodes = ((freshMoods != null) ? freshMoods : baseOpt.MoodCodes),
						Recall = recallLines,
						GroupMoodTone = groupTone, // «표정 사전» — 예시를 표정 블록으로, 답 안에서 표정 결정(단일 세션)
						Tools = toolsOn, // [도구 호출] 절 — 실제로 tools를 보내는 요청에만 문구를 넣는다
						MemoryOn = _memoryEnabled.Value, // 0.59.0 — 전송 직전 새로 읽는다
						MemoryGuidelines = (_memoryEnabled.Value ? MemoryStore.GuidelinesText(Math.Min(4000, Math.Max(1000, _memoryChars.Value) / 2)) : string.Empty),
						MemoryFacts = (_memoryEnabled.Value ? MemoryStore.FactsText(Math.Max(1000, _memoryChars.Value), text, ActiveKey()) : string.Empty),
						NovelBlock = NovelText(), // 0.59.1 — 소설 형식 + 배경 설명(전송 직전 새로 읽음)
					};
					content = PromptBuilder.System(card, lines, world, userName, o) + _lastGroupSuffix;
				}
			}
			catch (Exception ex2)
			{
				stringBuilder.Append("[프롬프트] 실패: ").Append(ex2.Message).Append('\n');
			}
			List<ChatMsg> list5 = new List<ChatMsg>
			{
				new ChatMsg("system", content)
			};
			int num2 = Math.Max(2, Math.Min(40, _historyLines.Value));
			int num3 = Math.Max(0, history.Count - num2);
			for (int m = num3; m < history.Count; m++)
			{
				if (groupShot != null && groupShot.Count > 1 && history[m].Role == "assistant")
				{
					list5.Add(new ChatMsg("assistant", EnsureSpeakerPrefix(history[m].Content, groupShot, card)));
				}
				else
				{
					list5.Add(history[m]);
				}
			}
			// 입력 토큰은 inputCap까지 히스토리를 늘렸다가, 넘으면 오래된 줄부터 압축(요청에서만 제거 — _history 원본은 그대로).
			QualityValues(Quality, out var _, out var _, out var _, out var inputCap2);
			if (inputCap2 > 0)
			{
				int dropped = 0;
				while (list5.Count > 2)
				{
					int total = 0;
					for (int ti = 0; ti < list5.Count; ti++)
					{
						total += PromptBuilder.EstimateTokens(list5[ti].Content);
					}
					if (total <= inputCap2)
					{
						break;
					}
					list5.RemoveAt(1); // system 다음(가장 오래된 히스토리)부터
					dropped++;
				}
				if (dropped > 0)
				{
					Log("[입력 압축] 입력 한계 " + inputCap2 + " 초과 — 오래된 히스토리 " + dropped + "줄 압축(원본 대화는 저장 그대로)");
				}
			}
			if (!string.IsNullOrEmpty(contNote)) // 0.59.1 — 자동 진행 «이어가» 지시: 히스토리 저장 안 함(요청마다 재주입)
			{
				list5.Add(new ChatMsg("user", contNote));
			}
			bool flag = false;
			string text6 = null;
			string text7 = null;
			try
			{
				text6 = client.SendWithTools(list5, delegate(string toolName, string toolArgs)
				{
					// 메모리 도구(langmem hot path) — 조회 채널과 무관하게 장기 기억이 켜져 있으면 동작한다.
					if (toolName == "memory_search")
					{
						string mq = GetToolQuery(toolArgs);
						List<string> hits = MemoryStore.SearchFacts(mq ?? string.Empty, ActiveKey(), 5);
						if (hits.Count == 0)
						{
							return L10n.T("tool.noresult");
						}
						stringBuilder.Append("[기억] memory_search '").Append(mq).Append("' → ").Append(hits.Count).Append("건\n");
						return string.Join("\n", hits.ToArray());
					}
					if (toolName == "memory_save")
					{
						object root = Json.Parse(toolArgs);
						string fact = (root != null) ? (Json.GetStr(root, "fact") ?? Json.GetStr(root, "text")) : null;
						bool ok = MemoryStore.SaveFact(ActiveKey(), fact ?? string.Empty);
						stringBuilder.Append("[기억] memory_save ").Append(ok ? "저장" : "실패").Append('\n');
						return ok ? "saved" : L10n.T("tool.noresult");
					}
					if (toolName == "memory_correct")
					{
						object root = Json.Parse(toolArgs);
						string oldT = (root != null) ? Json.GetStr(root, "old") : null;
						string newT = (root != null) ? Json.GetStr(root, "new") : null;
						bool ok = MemoryStore.CorrectFact(ActiveKey(), oldT ?? string.Empty, newT ?? string.Empty);
						stringBuilder.Append("[기억] memory_correct ").Append(ok ? "교정" : "실패").Append('\n');
						return ok ? "corrected" : L10n.T("tool.noresult");
					}
					string q = GetToolQuery(toolArgs);
					if ((toolName == "web_search" && !doWeb) || (toolName != "web_search" && !doInternal))
					{
						return L10n.T("tool.noresult"); // 꺼진 채널의 도구가 호출된 적처럼 거른다 — 설정 위반 지시 없음
					}
					string res = (toolName == "web_search") ? RunWebSearch(q) : RunGameSearch(q, pack, sceneNames, seenKeys);
					if (string.IsNullOrEmpty(res))
					{
						stringBuilder.Append("[도구] ").Append(toolName).Append(" '").Append(q).Append("' → 0건\n");
						return L10n.T("tool.noresult");
					}
					stringBuilder.Append("[도구] ").Append(toolName).Append(" '").Append(q).Append("' → 사용\n");
					return res;
				});
				flag = !string.IsNullOrEmpty(text6);
				if (flag && _memoryEnabled != null && _memoryEnabled.Value)
				{
					// mem0식 ADD-only 사실 추출 — 응답을 막지 않는 백그라운드 스레드(실패해도 대화에는 영향 없음).
					string exUser = text;
					string exAsst = text6;
					string exKey = ActiveKey();
					Thread exThread = new Thread((ThreadStart)delegate
					{
						try
						{
							LlmClient exClient = BuildClient(useEdit: false);
							int added = MemoryStore.ExtractFacts(exUser, exAsst, exKey, delegate(string sys, string usr)
							{
								return exClient.Send(new List<ChatMsg>
								{
									new ChatMsg("system", sys),
									new ChatMsg("user", usr)
								});
							});
							if (added > 0)
							{
								Log("[기억] 사실 추출 +" + added + "건 → " + exKey);
							}
						}
						catch
						{
						}
					});
					exThread.IsBackground = true;
					exThread.Start();
				}
				if (!flag)
				{
					text7 = "빈 응답";
				}
				if (!string.IsNullOrEmpty(client.LastNote))
				{
					stringBuilder.Append("[알림] ").Append(client.LastNote).Append('\n');
				}
			}
			catch (Exception ex3)
			{
				text7 = ex3.Message;
			}
			lock (_lock)
			{
				_results.Add(new object[4]
				{
					flag,
					text6,
					text7,
					stringBuilder.ToString()
				});
			}
		});
		thread.IsBackground = true;
		thread.Start();
	}

	// 화면에 보이는 인물 이름표(0.53.1 언어화): Name 부분을 그 언어의 Character/<id>로 해석, (id)는 그대로 유지.
	private static string PersonaLabel(PersonaCard p)
	{
		if (p == null)
		{
			return string.Empty;
		}
		if (IsRelease) // 배포판: 이름 뒤 캐릭터 키를 숨긴다.
		{
			if (Lang.Cur != Lang.Ko)
			{
				string rn = LocalizedNameOf(p.Id);
				if (!string.IsNullOrEmpty(rn))
				{
					return rn;
				}
			}
			return !string.IsNullOrEmpty(p.Name) ? p.Name : p.Id;
		}
		if (Lang.Cur == Lang.Ko || string.IsNullOrEmpty(p.Name))
		{
			return p.Label;
		}
		string n = LocalizedNameOf(p.Id);
		if (n == null)
		{
			return p.Label;
		}
		return (!string.IsNullOrEmpty(p.Id)) ? (n + " (" + p.Id + ")") : n;
	}

	// 인물 목록 표시명(0.53.1 언어화) — 대표 멤버의 Character/<id>를 그 언어로 해석. 없으면 팩 이름 그대로.
	private static string GroupDisplayName(Group g)
	{
		if (g == null)
		{
			return string.Empty;
		}
		if (Lang.Cur == Lang.Ko)
		{
			return g.Name;
		}
		// 분할 그룹(아구/청사노괴·비낭자/명옥 등)은 같은 id를 공유하므로 id 조회로는 한 이름으로만 보인다.
		// PersonaNotes 첫머리의 언어별 이름이 그룹 고유의 이름이다(예: zh_cn "阿狗 — …").
		string head = PersonaNoteHead(g, TextSource.LangKey(Lang.Cur));
		if (!string.IsNullOrEmpty(head) && !TextSource.HasHangul(head))
		{
			return head;
		}
		// 합친 그룹(염관삼살·호접쌍웅·무상조사)은 멤버 id의 lean 이름이 아니라 그룹 이름 자체가 언어별 표기.
		string gloc;
		if (GroupNameLoc.TryGetValue(g.Name, out var locRow) && locRow.TryGetValue(TextSource.LangKey(Lang.Cur), out gloc) && !string.IsNullOrEmpty(gloc))
		{
			return gloc;
		}
		// 0.53.4 — 대표 id → 기반 id → 멤버 전원을 돌려 그 언어 테이블의 첫 비한글 이름을 채택한다.
		string n = LocalizedNameOf((g.Rep != null) ? g.Rep.Id : null);
		if (n == null)
		{
			n = LocalizedNameOf(g.BaseId);
		}
		for (int mi = 0; n == null && mi < g.Members.Count; mi++)
		{
			n = LocalizedNameOf(g.Members[mi].Id);
		}
		return (n != null) ? n : g.Name;
	}

	// PersonaNotes[lang] 첫머리(「이름 — 설명」의 이름 부분). 괄호 설명은 떼고 첫 이름만 쓴다.
	private static string PersonaNoteHead(Group g, string langKey)
	{
		if (g == null || g.PersonaNotes == null)
		{
			return null;
		}
		string note;
		if (!g.PersonaNotes.TryGetValue(langKey, out note) || string.IsNullOrEmpty(note))
		{
			return null;
		}
		int dash = note.IndexOf('—');
		string head = (dash > 0) ? note.Substring(0, dash) : note;
		int paren = head.IndexOf('(');
		if (paren > 0)
		{
			head = head.Substring(0, paren);
		}
		head = head.Trim();
		return (head.Length > 0) ? head : null;
	}

	// 합친 그룹의 언어별 이름(멤버 id lean 이름과 다른 그룹 고유 명칭).
	private static readonly Dictionary<string, Dictionary<string, string>> GroupNameLoc =
		new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
		{
			{ "염관삼살", new Dictionary<string, string>(StringComparer.Ordinal) { { "zh_cn", "杀人三煞" }, { "zh_tw", "殺人三煞" }, { "ja", "殺人三煞" } } },
			{ "호접쌍웅", new Dictionary<string, string>(StringComparer.Ordinal) { { "zh_cn", "蝴蝶双雄" }, { "zh_tw", "蝴蝶雙雄" }, { "ja", "蝴蝶雙雄" } } },
			{ "무상조사", new Dictionary<string, string>(StringComparer.Ordinal) { { "zh_cn", "无相祖师" }, { "zh_tw", "無相祖師" }, { "ja", "無相祖師" } } },
			{ "무념승", new Dictionary<string, string>(StringComparer.Ordinal) { { "zh_cn", "无念僧" }, { "zh_tw", "無念僧" }, { "ja", "無念僧" } } },
		};

	private static string LocalizedNameOf(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		// 대사 근거 실명(NameBook.RealNames) 최우선 — lean Character/<id>가 배역명인 경우에도 언어별 실명으로 변환.
		string real = NameBook.RealName(id, TextSource.LangKey(Lang.Cur));
		if (!string.IsNullOrEmpty(real) && !TextSource.HasHangul(real))
		{
			return real;
		}
		string t = TextSource.Get("Character/" + id);
		if (!string.IsNullOrEmpty(t) && !TextSource.HasHangul(t))
		{
			return t;
		}
		// 런타임 테이블에 없는 id(일본어 모드에서 한국어로 남던 경우) — lean 4언어 파일 인명사전 폴백.
		// 변형 id(brother4_1·trainee101_2 등)는 테이블에 없어 기반 id(brother4·trainee101)까지 내려가며 찾는다.
		string tryId = id;
		while (!string.IsNullOrEmpty(tryId))
		{
			string nb = NameBook.Name(tryId, TextSource.LangKey(Lang.Cur), null);
			if (!string.IsNullOrEmpty(nb) && !TextSource.HasHangul(nb))
			{
				return nb;
			}
			int us = tryId.LastIndexOf('_');
			if (us <= 0)
			{
				break;
			}
			string suffix = tryId.Substring(us + 1);
			bool variant = suffix.Length > 0 && suffix.All((char c) => char.IsLetterOrDigit(c));
			if (!variant)
			{
				break;
			}
			tryId = tryId.Substring(0, us);
		}
		return null;
	}

	// 커피모드 명단 기준 병합: 같은 한글 이름의 변형 id(artist1/2/3 등)를 한 인물로 합친다.
	// 분류: 연인=공식 10인(AiPersona.All), 인명=이름이 유일한 인물, 비인명=id를 여러 개 공유하는 일반인.
	private sealed class Group
	{
		internal string Name;

		internal List<PersonaCard> Members = new List<PersonaCard>();

		internal PersonaCard Rep;

		internal int LinesTotal;

		internal int Cat;

		internal string OfficialKey;

		internal string BaseId;

		internal bool Solo;

		internal string PortraitFolder;

		internal bool PortraitResolved;

		internal int PortraitTruthVersion = -1;

		// 0.59.2 — 번호 배역 분리: «이름 (번호)» 표시에 쓰는 기반 이름과 원본 id.
		internal string SplitBase;

		internal string SplitId;

		// 같은 id(태그)를 공유하는 두 인격(청사노괴/아구)을 대사 키로 나눈다: null이면 전체, 아니면 이 키들만.
		internal HashSet<string> KeyFilter;

		// 그룹 전용 하드코딩 페르소나(언어 키 → 텍스트). PersonaSupplement 표보다 우선한다.
		internal Dictionary<string, string> PersonaNotes;

		// 합친 그룹: 초상은 첫 id(BaseId)의 폴더를 우선해 쓴다(지목 지도 첫 id가 다른 인격 폴더로 쏠리는 것 방지).
		internal bool PortraitFirstId;

		// 어린 시절 등 특정 장면 전용 그룹: 그 장면에서 실제로 지목된 표정만 보여 준다(성인 표정 섞임 방지).
		internal HashSet<string> PortraitMoods;

		// 어린 시절 전용 폴더(예: Girl6_小蘭_幼年) — Resolve 대신 이 폴더를 그대로 쓴다.
		//   어린 일러스트는 성인 폴더와 별개 폴더에 있고, Lua 지목은 표정 이름만이라 id로 찾을 수 없다.
		internal string PortraitFolderOverride;
		internal bool PortraitUseShared; // 전용 폴더를 결합 키(folder|id)로 — 공유 아트 매핑(_sharedAddr) 경유. 학수(아학협)만.
		internal string SectLabel; // 페르소나에 붙일 소속(문파명 또는 기타) — PersonaNotes 앞에 표기.
		internal int OfficialSub; // 연인 탭에서 본체(0) 아래에 오는 인격(1) 순번.

		// 합친 그룹(염관삼살·호접쌍웅·천면인마): 멤버 초상을 겹쳐 동시 표시한다.
		internal bool Combined;

		// 천면인마처럼 한 사람이 여러 인격으로 갈리는 합친 그룹: 초상·대사문은 한 인격씩 번갈아 보여준다.
		internal bool CycleMembers;

		internal int CycleIdx;

		internal List<string> MemberIds
		{
			get
			{
				List<string> list = new List<string>();
				foreach (PersonaCard member in Members)
				{
					list.Add(member.Id);
				}
				return list;
			}
		}
	}

	private static readonly string[] OfficialIds = new string[12] { "player", "sister1", "girl1", "girl2", "girl3", "girl4", "girl5", "girl6", "girl7", "girl8", "girl9", "brother1" };

	// 연인 탭 순번: 조활 → 당묵령 → 걸 1~9 → 당포의.
	private static readonly string[] OfficialOrder = new string[12] { "player", "sister1", "girl1", "girl2", "girl3", "girl4", "girl5", "girl6", "girl7", "girl8", "girl9", "brother1" };

	// 인명 탭 문파 순: 삼대세가(당문·남궁·상관) → 육대문파(숭산·전진·아미·청성·점창·공동) →
	//   대방파(개방·창방·백사방·비석방) → 궁루(금향궁·천등루·화염산검각) → 마교(니교·극락교) →
	//   기타 집단(영남파·행화림) → 기타 강호인 → 기타 인물.
	private static int SectRankOf(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return 99;
		}
			if (id == "special834") return 7; // 단지수 - 청성파
		if (id == "special827") return 11; // 강란 - 창방 방주
		if (id == "special829") return 20; // 여자영 - 화성사소(기타 강호인)
		// 남궁세가(당씨 가문원 포함 - 당문보다 먼저 판정)
		if (id == "special101" || id == "special102" || id == "special103" || id == "special104" || id == "special833"
			|| id == "special835" || id == "special835_1" || id == "elder101" || id == "women411"
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 101, 104)))
		{
			return 2;
		}
		// 당문
		if (id.StartsWith("brother", StringComparison.Ordinal) || id == "sister1" || id.StartsWith("trainee_girl", StringComparison.Ordinal)
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 1, 14))
			|| id == "special999" || id == "special802") // 신유(新有) = 당문
		{
			return 1;
		}
		// 상관세가 (special832 당방=당문, special4 번소천·special401 왕이장=개방, special408 상무우=아미파, special826 석명=숭산파는 이름/개방 판정으로 제외)
		if (id == "special407" || id == "special402" || id == "special402_1" || id == "special402_2" || id == "special402_3")
		{
			return 3;
		}
		// 숭산파
		if (id == "monk1" || id == "monk2"
			|| (id.StartsWith("daoshi", StringComparison.Ordinal) && IsNum(id.Substring(6), 331, 335))
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 331, 335)))
		{
			return 4;
		}
		// 전진파
		if (id == "daoshi341" || (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 341, 345)))
		{
			return 5;
		}
		// 아미파
		if (id == "dio1" || id == "big_trainee_girl_1"
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 321, 324)))
		{
			return 6;
		}
		// 청성파
		if (id == "daoshi311" || id == "daoshi312" || id == "daoshi313"
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 311, 315)))
		{
			return 7;
		}
		// 점창파
		if (id == "girl2_3" || id == "girl2_4" || id == "special3" // 엽운추·엽운주 = 점창파
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 301, 305)))
		{
			return 8;
		}
		// 공동파
		if (id == "girl4" || id == "girl5" || id == "girl6" || id == "girl7" || id == "girl8" || id == "girl9"
			|| (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 201, 227)))
		{
			return 9;
		}
		// 개방
		if (id.StartsWith("beggar", StringComparison.Ordinal) || id.StartsWith("oldbeggar", StringComparison.Ordinal)
			|| id == "special401" || id == "special809" || id == "special4")
		{
			return 10;
		}
		// 창방
		if (id == "special827" || (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 111, 113)))
		{
			return 11;
		}
		// 백사방
		if (id.StartsWith("pirate", StringComparison.Ordinal) || id == "special1" || id == "special1_1")
		{
			return 12;
		}
		// 비석방 - ghost 접두사는 니교와 겹치므로 이름/특수 id로만 판정
		// 금향궁
		if (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 491, 496))
		{
			return 14;
		}
		// 천등루
		if (id == "special212" || id == "special216" || id == "daoshi313" || id == "monk2")
		{
			return 15;
		}
		// 화염산검각
		if (id.StartsWith("blacksmith", StringComparison.Ordinal))
		{
			return 16;
		}
		// 니교
		if (id.StartsWith("ghost", StringComparison.Ordinal))
		{
			return 17;
		}
		// 영남파
		if (id.StartsWith("trainee", StringComparison.Ordinal) && IsNum(id.Substring(7), 361, 371))
		{
			return 19;
		}
		// 행화림
		if (id == "girl1" || id == "special999_1")
		{
			return 20;
		}
		// 기타 강호인(화성사소 - 양룡원 - 소속 미상 강호인)
		if (id == "hero1" || id == "hero2" || id == "trainee345" || id == "trainee345_1" || id == "trainee323" || id == "trainee323_1"
			|| id == "trainee335" || id == "trainee335_1" || id == "trainee215" || id == "trainee215_1" || id == "special828")
		{
			return 21;
		}
		return 99;
	}

	private static bool IsNum(string s, int lo, int hi)
	{
		int n;
		return s.Length > 0 && int.TryParse(s, out n) && n >= lo && n <= hi;
	}

	// 그룹 이름 기반 문파 순위(위키 TOC 소속 - 순서만 참고, 이름은 게임 파싱 표시명 기준).
	private static int SectRankOfGroup(Group g)
	{
		if (g == null) return 99;
		string n = NormName(g.Name);
		if (n == "무상조사" || n == "화선아" || n == "양현기" || n == "천면인마") return 15;
		if (n == "당방" || n == "당중령" || n == "당대경" || n == "신유") return 1; // 당문 (special832 당방, special802 신유 등)
		if (n == "왕이장" || n == "이부귀" || n == "번소천" || n == "화이" || n == "청사노괴" || n == "아구") return 10; // 개방
		if (n == "석명" || n == "각혜" || n == "각성" || n == "복온") return 4; // 숭산파 (special826 석명 등)
		if (n == "강란") return 11;
		if (n == "단지수") return 7;
		if (n == "여자영" || n == "방진천" || n == "제임" || n == "진서" || n == "성계" || n == "염관삼살") return 21;
		if (n == "호리화" || n == "하람" || n == "위국" || n == "욱죽" || n == "하후란" || n == "우소매" || n == "공작") return 9;
		if (n == "화이" || n == "번소천" || n == "청사노괴" || n == "아구") return 10;
		if (n == "온부인" || n == "화중선" || n == "명옥" || n == "용상" || n == "비낭자" || n == "성설") return 14;
		if (n == "적오" || n == "해무진" || n == "상무우") return 6;
		if (n == "회소" || n == "벽파자" || n == "청허자" || n == "불평" || n == "추박" || n == "철관도인" || n == "신도룡") return 7;
		if (n == "관운객" || n == "청해생" || n == "서광휘" || n == "성홍년" || n == "노적") return 8;
		if (n == "단순청" || n == "내신자" || n == "철비룡" || n == "철비응") return 16;
		if (n == "임지항" || n == "진굴" || n == "미구관" || n == "원단") return 19;
		if (n == "서행" || n == "서생" || n == "서용" || n == "만리붕정") return 20;
		if (g.Members.Count == 0) return 99;
		return SectRankOf(g.Members[0].Id);
	}

	// 위키 TOC 순서(문파 내): 이름 - 순번. 없으면 999.
	private static readonly Dictionary<string, int> SectOrder = new Dictionary<string, int>(StringComparer.Ordinal)
	{
		{ "당중령", 0 },
		{ "당포의", 1 },
		{ "당쟁", 2 },
		{ "당승", 3 },
		{ "당유원", 4 },
		{ "당묵령", 5 },
		{ "당방", 6 },
		{ "당선아", 7 },
		{ "당민화", 8 },
		{ "당수수", 9 },
		{ "당우", 10 },
		{ "당익", 11 },
		{ "당천", 12 },
		{ "당호", 13 },
		{ "당대경", 14 },
		{ "조활", 15 },
		{ "당수홍", 16 },
		{ "당삼", 17 },
		{ "조화", 18 },
		{ "자금수", 19 },
		{ "전공사", 20 },
		{ "당촉", 21 },
		{ "당소루", 22 },
		{ "당릉", 23 },
		{ "당록", 24 },
		{ "당분", 25 },
		{ "남궁횡", 26 },
		{ "남궁원", 27 },
		{ "남궁부인", 28 },
		{ "남궁심", 29 },
		{ "남궁천", 30 },
		{ "남궁위", 31 },
		{ "남궁을", 32 },
		{ "남궁병", 33 },
		{ "남궁정", 34 },
		{ "남궁지", 35 },
		{ "남궁량", 36 },
		{ "남궁우", 37 },
		{ "남궁기", 38 },
		{ "상관준", 39 },
		{ "상관형", 40 },
		{ "강란", 41 },
		{ "주오", 42 },
		{ "서용", 43 },
		{ "허대경", 44 },
		{ "각혜", 45 },
		{ "각성", 46 },
		{ "석명", 47 },
		{ "복온", 48 },
		{ "각공", 49 },
		{ "구처기", 50 },
		{ "윤지평", 51 },
		{ "학대통", 52 },
		{ "구지양", 53 },
		{ "왕철", 54 },
		{ "마옥", 55 },
		{ "왕처일", 56 },
		{ "상무우", 57 },
		{ "해무진", 58 },
		{ "적오", 59 },
		{ "상지수사", 60 },
		{ "원승풍", 61 },
		{ "온무외", 62 },
		{ "온무하", 63 },
		{ "추박", 64 },
		{ "철관도인", 65 },
		{ "회소", 66 },
		{ "불평", 67 },
		{ "신도룡", 68 },
		{ "벽파자", 69 },
		{ "청허자", 70 },
		{ "단지수", 71 },
		{ "곡산우사", 72 },
		{ "조규", 73 },
		{ "내신자", 74 },
		{ "관운객", 75 },
		{ "청해생", 76 },
		{ "서광휘", 77 },
		{ "성홍년", 78 },
		{ "화염계란", 79 },
		{ "엽운주", 80 },
		{ "엽운상", 81 },
		{ "노적", 82 },
		{ "점창검성", 83 },
		{ "화룡선군", 84 },
		{ "금오상인", 85 },
		{ "단하자", 86 },
		{ "우소매", 87 },
		{ "안강", 88 },
		{ "공작", 89 },
		{ "추노호", 90 },
		{ "호리화", 91 },
		{ "하람", 92 },
		{ "뇌겸", 93 },
		{ "욱죽", 94 },
		{ "동대충", 95 },
		{ "적장로", 96 },
		{ "위국", 97 },
		{ "국동음", 98 },
		{ "황패화", 99 },
		{ "요부지명", 100 },
		{ "구혼수", 101 },
		{ "하후란", 102 },
		{ "여린", 103 },
		{ "왕오", 104 },
		{ "선대장파인", 105 },
		{ "등이", 106 },
		{ "맹진", 107 },
		{ "염라생", 108 },
		{ "호연국", 109 },
		{ "제삼향", 110 },
		{ "형홍", 111 },
		{ "왕이장", 112 },
		{ "이부귀", 113 },
		{ "장장로", 114 },
		{ "양타주", 115 },
		{ "화이", 116 },
		{ "번소천", 117 },
		{ "용연", 118 },
		{ "사장로", 119 },
		{ "아구", 120 },
		{ "증노개", 121 },
		{ "소장로", 122 },
		{ "이상공", 123 },
		{ "주오화", 124 },
		{ "차헌원", 125 },
		{ "수라도법왕", 126 },
		{ "인간도법왕", 127 },
		{ "우두마면", 128 },
		{ "축생도법왕", 129 },
		{ "유악", 130 },
		{ "석공원", 131 },
		{ "석부인", 132 },
		{ "황금룡", 133 },
		{ "하령서", 134 },
		{ "진서", 135 },
		{ "성계", 136 },
		{ "여자영", 137 },
		{ "연산랑", 138 },
		{ "주탁", 139 },
		{ "호숭", 140 },
		{ "양유시", 141 },
		{ "담패도", 142 },
		{ "우장수", 143 },
		{ "염관삼살", 144 },
		{ "만승", 145 },
		{ "제임", 146 },
		{ "방진천", 147 },
		{ "목선고", 148 },
		{ "정간", 149 },
		{ "뇌유정", 150 },
		{ "조건군", 151 },
		{ "전승리", 152 },
		{ "온부인", 153 },
		{ "화중선", 154 },
		{ "명옥", 155 },
		{ "성설", 156 },
		{ "용상", 157 },
		{ "비낭자", 158 },
		{ "이인우", 159 },
		{ "원무헌", 160 },
		{ "이자궁", 161 },
		{ "천면인마", 162 },
		{ "무상조사", 163 },
		{ "화선아", 164 },
		{ "양현기", 165 },
		{ "극락우사", 166 },
		{ "극락좌사", 167 },
		{ "나세만", 168 },
		{ "단순청", 169 },
		{ "철비룡", 170 },
		{ "철비응", 171 },
		{ "염첨예", 172 },
		{ "남계", 173 },
		{ "임지항", 174 },
		{ "진굴", 175 },
		{ "미구관", 176 },
		{ "원단", 177 },
		{ "청면천왕", 178 },
		{ "서행", 179 },
		{ "서생", 180 },
		{ "만리붕정", 181 },
		{ "무명", 182 },
		{ "방독약", 183 },
	};
	private static int WithinSectRank(Group g)
	{
		int v;
		return SectOrder.TryGetValue(NormName(g.Name), out v) ? v : 999;
	}

	private static int OfficialRank(Group g)
	{
		if (g.OfficialKey != null)
		{
			for (int i = 0; i < OfficialOrder.Length; i++)
			{
				if (OfficialOrder[i] == g.OfficialKey)
				{
					return i;
				}
			}
		}
		return 100;
	}

	// 사용자(플레이어) 지정 병합: id → 소속 기반 id. 규칙 판정 없이 강제 합류.
	private static readonly Dictionary<string, string> ForcedBases = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "sedan_talker_1", "girl1" },      // 가마 안의 인물 → 서행
		{ "parrot1", "mega_player" },       // 앵무새 → 백만 조활
		{ "special1_1", "special1" },       // 흑의 소년 → 유악
		{ "special3_1", "special3" },       // 삿갓 쓴 사람 → 엽운주
		// special402_3(소영향, 蘇迎香)은 온부인(소선아)과 별개 — SplitOnbuinByKeys에서 분리한다.
		{ "special999_0", "special999" },    // 0.59.4 — ???? → 서생: «저는 고운산파의 서생입니다»(self명) — 원래 있는 인물, 등록 아닌 병합(사용자 지시)
		{ "special803_0", "special803" },    // 0.59.4 — 상인 → 강 행로: «성은 강가이고… 행로를 맡고 있지요» — 같은 이유로 병합
		{ "special833", "special834" },      // 본명 단지수 = 남궁수: 남궁가문 사람인 척 잠깐 «남궁수»라 칭한 별칭(D_3_1_2_3_Break_01_006 «자기 스스로를 남궁수라고 칭했었다고») — 사용자 확정
		{ "trainee104", "special835" },      // 남궁가 하인 104 = 남궁기: 하인 행세로 나오는 배역이 본인(사용자 확정)
		{ "trainee335_1", "trainee335" },    // 숭산파 제자 335 = 335_1: 같은 사람(사용자 확정) — 대사·초상 합침
		{ "trainee323_1", "trainee323" },    // 아미파 제자 323 = 323_1: 같은 사람(사용자 확정) — 대사·초상 합침
		{ "trainee345_1", "trainee345" },    // 전진 제자 345 = 345_1: 같은 사람(사용자 확정) — 대사·초상 합침
		{ "trainee215_1", "trainee215" },    // 철권문 제자 215 = 215_1: 같은 사람(사용자 확정) — 대사·초상 합침
		{ "special841_1", "special841" },    // 소년(어린 욱성) = 욱성: «소년» 분리(split)보다 우선해 욱성 그룹에 합류
		{ "special999_1", "special999" },    // 백의소년 = 서생(백의의 소년 영웅): 같은 사람, 합류
		{ "dio1", "big_trainee_girl_1" },    // 적오 = 당교교: 같은 아미 제자(파동기공, 당문에 들어와 혼인) — 합류
		{ "daoshi313", "special212" },       // 청성파 장로 313 = 철관도인: 이름을 알기 전(청성 장로)·후(철관도인) 같은 인물(사용자 확정) — 합류
		{ "special805", "girl5" },           // 학수(아학협) = 우소매의 인격: 오른손에 깃든 학의 영혼, 몸 하나를 공유(«소매가 아니라 아학협이다»)
		{ "special805_0", "girl5" },         // 학수 변형(？？？) → 우소매 그룹 합류
		{ "special805_1", "girl5" },         // 학수 변형 → 우소매 그룹 합류
		{ "girl2_4", "girl2_3" }             // 엽운추의 다른 id(«그렇다, 바로 나, 엽운추다!» D_S0212_01_029) — 같은 얼굴(special2.png)
	};

	// 사용자 지정 표시 이름 변경 (id 기준 / 현재 그룹 이름 기준)
	private static readonly Dictionary<string, string> OverridesById = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "special213_0", "이원기(李元棄)" }  // 초상 폴더·enum 기준
	};

	private static readonly Dictionary<string, string> OverridesByName = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "시녀", "소훼(시녀)" }
		// 0.59.10 — «영남 여제자» 제거: 미구관(trainee371)이 RealNameById(0.59.7)로 실명 전환 → 해당 그룹명 더 이상 성립 안 함(죽은 매핑).
	};

	// 0.59.3 — «인명사전»: 대명사·배역 그룹이지만 «자기 이름·별호·별명»을 직접 밝힌 인물(대사 전수 스캔 근거).
	//   BuildGroups «전에» PersonaCard.Name을 교체한다 → 배역(분리·병합) 목록에서 이탈해 인명(ForceNamed)으로 옮겨지고,
	//   프롬프트·목록·단체방 표시명이 모두 실명으로 바뀐다. 근거 줄: flags\selfname_scan_out.txt.
	private static readonly Dictionary<string, string> RealNameById = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "artist2", "황금룡" },       // «제 성은 황이고, 이름은 금룡입니다» (무사·천무문)
		{ "trainee111", "주오화" },    // 본명은 주오화(朱五花): «성은 주(朱)이고, 창방 구분당의 형주(行主)입니다»(D_6_2_1_063). 별명은 화일학(花一鶴)
		{ "trainee311", "엽고진" },    // «그리고 나는 엽고진이라고 하오» (청성파 제자)
		{ "trainee363", "진굴" },      // «나 진굴(陳倔)이 망가뜨린 사람은…» (영남제자)
		{ "hero1", "방진천" },          // «나 방진천이» «내가 바로 방진천이다» (본명) · 별명 «엽진» («나는 엽진이라고 하오») — 0.59.14 사용자 «hero1은 방진천, 엽진 별명»
		{ "hero2", "제임" },           // «나 제임의 후궁으로…» (소협·제임)
		{ "blacksmith1", "단순청" },   // «화염산 검각의 대표, 총로단장 단순청이…»
		{ "blacksmith3", "내신자" },   // «화염산 검각의 제이(2)로단장, 사람들은 내신자라 부른다오»
		{ "oldbeggar1", "청사노괴" },  // «이 청사노괴 사 모는 안중에도 없다»(D_8_2_6_3_3_008) — 사 장로. 번소천의 아숙/아재비(열전: 아구(阿狗)의 보살핌으로 자랐음)
		{ "beggar1", "화이" },         // 조활과 친한 대의분타의 거지(사용자 확정, S9906 장면에서 조활과 친교) — 花二爺
		{ "trainee101", "남궁을" },    // 남궁가 하인 101 — 사용자 확정(당록 대본) — 南宮乙
		{ "trainee102", "남궁정" },    // 남궁가 하인 102 — 사용자 확정(당록 대본) — 南宮丁
		{ "trainee103", "남궁병" },    // 남궁가 하인 103 — 사용자 확정(당록 대본) — 南宮丙
		{ "trainee_girl1", "당민화" }, // 당문여제자 1 — 사용자 확정(당록 대본)
		{ "trainee_girl8", "당수수" }, // 당문여제자 8 — 사용자 확정(당록 대본)
		{ "trainee_girl6", "당선아" }, // 당문여제자 6 — 사용자 확정(당록 대본)
		{ "trainee010", "당우" },      // 당문제자 010 — 사용자 확정(당록 대본)
		{ "trainee011", "당익" },      // 당문제자 011 — 사용자 확정(당록 대본)
		{ "trainee012", "당호" },      // 당문제자 012 — 사용자 확정(당록 대본)
		{ "trainee1", "당천" },        // 당문제자 1 — 사용자 확정(당록 대본)
		{ "special410", "각혜" },     // 숭산파 방장 — «각혜 방장께선 속세를 떠나신 지 오래되셨고…»(T_6_5_3_012), «각혜 사형!»(석명, ch6_5_3)
		{ "daoshi311", "회소" },       // 청성파 장로 311 — «청성 삼로 중 한 분이신 회소장로셨구려!»(brother3)
		{ "trainee314", "청허자" },    // 청성파 제자 314 — «빈도는 청성파 제자로, 도호는 청허자라 합니다»(D_3_3_2_2_052)
		{ "trainee315", "벽파자" },    // 청성파 제자 315 — «빈도의 도호는 벽파자입니다»(D_3_3_2_2_053)
		{ "trainee304", "서광휘" },    // 점창파 제자 304(쌍존) — 사용자 확정(당록 대본)
		{ "trainee302", "성홍년" },    // 점창파 제자 302 — 사용자 확정(당록 대본)
		{ "trainee431", "공작" },      // 비천문 여제자 공작(孔鵲) — 사용자 확정
		{ "aunt2", "당소루" },         // «바로 나다! 너희들의 대사고 당소루!»(D_S0106_01_011) — 아줌마 2
		{ "trainee491", "요 씨" },     // «소녀는 요 씨라 하오며, 이쪽은 제 사매인 교 씨입니다» (금향궁 제자)
		{ "daoshi312", "불평" },        // «너는 나, 불평의 수제자이니…» (청성파 장로)
		// 0.59.7 — 위키(활협전) 인명 정리표 × 본편 대조: 자기확인 대사(1인칭 명명)로 배역명 → 실명 확정.
		{ "special827", "강란" },       // «저는 창방 방주, 강란( 江瀾)이라 합니다» (창방 방주)
		{ "special828", "여자영" },     // «소생은 『화성사소』 여자영이오» (여공자)
		{ "trainee202", "하람" },       // «다음은 나, 『서리( 暑吏)』 하람( 夏嵐)이 네놈을 상대해 주마» — 위키 «하란( 夏 leaks)»
		{ "trainee303", "노적" },       // «점창 제자 노적( 盧笛), 왕 방주께 검법 한 수…» (점창파 제자)
		{ "trainee361", "임지항" },     // «나 임지항( 林志恆)이 망가뜨린 사람은…» (영남 제자)
		{ "trainee362", "원단" },       // «이 원단( 阮蛋)이랑 상의도 안 한다고?» (영남 제자)
		{ "trainee371", "미구관" },     // «이 미구관이 널 가만두지 않을 테다!» (영남 여제자)
		// 0.59.14 — 위키 인명사전 사용자 확정(2026-12-15): 자기확인 대사로 표시명 전환 확정.
		{ "stranger1", "왕눈이" },      // «나 왕눈이가» «이 왕눈이를» «아버지가 밀가루 인형 파는 것도» (행인) — 위키 «대안추»
		{ "women4", "손목란" },        // «근육 여장군 목란»+«손씨» = 손목란 (부인) — 위키 «손씨 아주머니»
		// 당쟁(brother2)이 풀네임을 직접 부르는 대사 ch2_4_10_2_2: 018/020/022/024.
		{ "trainee345", "정간" },       // 「백사」정간 — 丁侃
		{ "trainee345_1", "정간" },
		{ "trainee323", "뇌유정" },     // 「시랑」뇌유정 — 赖裕廷
		{ "trainee323_1", "뇌유정" },
		{ "trainee335", "조건군" },     // 「규염저」조건군 — 曹建军
		{ "trainee335_1", "조건군" },
		{ "trainee215", "전승리" },     // 「대앵가」전승리 — 全胜利
		{ "trainee215_1", "전승리" },
		{ "elder101", "남궁위" },       // «나『철편』남궁위일세» (남궁가 노장로, D_5_3_1_063) — 남궁노인
		{ "waiter1", "양현기" },        // 3대 천면인마(양현기 절명 장면 ch8_2_5_9에 waiter1) — 점소이
		{ "trainee241", "적 장로" },    // 철권문 노제자: «我翟老漢»(D_5_6_8_2_050)·«要我老翟看»(D_5_6_8_1_134) — 翟老漢
		{ "trainee225", "왕오" },       // 탈백문 제자 225: «바로 나, 왕오야!»(D_S2800_03_06_016)·«탈백 왕노오(王老五)»(section_01_free_03_01_041)
		// trainee492는 비낭자(S0017_03)와 명옥(교 씨, 나머지) 두 사람 — SplitTrainee492ByKeys로 분리 등록(인명 승격)
		{ "ranger4", "진서" }           // 귀공자: 진서(陳序, 화성사소) — trainee492 D_S0017_03_010 «화성사소, 진서 진 공자께서»
	};

	// 0.59.2 — «번호별 개별 인물»로 분리할 배역 이름(공백 제거 비교). 근거: id별 대화 패턴 분석(어휘·말투·맥락이 서로 다른 서로 다른 인물).
	//   필독(사용자 지시): 당문제자·청성제자·청성장로·금향제자·공동파 4대문파(비천/철권/현공/탈백).
	//   같은 번호 체계의 타 문파 제자와 번호형 일반 배역도 분석 결과 전원이 «다른 인물» — 함께 분리한다.
	//   합칠 사람은 합침 유지: 공식 10인 변형(우소매·조활·엽운상·욱죽·하후란·위국·용상·당포의·당승·온부인·화중선), 가림(？？？·██), 짐승·복합 무리.
	private static readonly HashSet<string> SplitByIdNames = new HashSet<string>(StringComparer.Ordinal)
	{
		// ── 필독: 당문·청성·금향·4대문파 ──
		"당문제자", "당문여제자", "청성파제자", "청성파장로", "금향궁제자",
		"비천문제자", "철권문제자", "현공문제자", "탈백문제자",
		// ── 동일 번호 체계의 다른 문파 제자 ──
		"숭산파제자", "점창파제자", "아미파제자", "전진제자", "창방제자",
		// ── 번호형 일반 배역 (분석: id별 서로 다른 대사) ──
		"소년", // boy1(신문 아이)·boy2(진 형님 일행) 등 id마다 다른 인물 — 합치지 말고 각각 분리
		"남자아이", // child_boy1·2(놀이 장면의 아이들)·child_boy3(S2700 소죽 이웃) — id마다 다른 아이
		"여자아이", // child_girl1·child_girl2 — id마다 다른 아이
		"점소이", // waiter1(양현기)·waiter2·waiter3 — 장면마다 다른 점소이, 초상도 id마다 별개(Waiter_店小二 normal/normal_2/C_*)
		"늙은 거지", // oldbeggar1(청사노괴 사모)·oldbeggar2(아구) — 초상 공유지만 다른 인물
		"산적", "거지", "행인", "부인", "자객", "아줌마", "악인", "대장장이",
		"소년", "여자", "지옥졸개", "떠돌이협객", "비석방", "남궁가하인", "복면인",
		"해적", "하인", "관군", "금나라병사", "서하병사", "대리국병사", "토번국병사",
		"선비", "상인", "노승", "늙은거지", "이야기꾼", "여자아이", "무사", "소협", "점소이", "동인"
	};

	// 사용자 지정 분류: 일반 배역으로 볼 이름(공백 제거 비교) / 개별 인물로 볼 이름
	private static readonly HashSet<string> ForceGeneric = new HashSet<string>(StringComparer.Ordinal)
	{
		"개", "군의관", "귀공자", "기생", "나무꾼", "노인", "노장군", "늑대",
		"당문제자들", "당문제자", "말", "메아리", "멧돼지", "몽고씨름꾼", "무림맹군협",
		"무사들", "무사", "뱀", "비석방무리", "비천문여제자", "사람들", "선생",
		"설산파제자", "아미제자", "아주머니", "아버지", "어머니", "여협", "영남제자",
		"원숭이", "의원", "점주의아내", "주인장", "철권문노제자", "파계승", "포쾌"
	};

	private static readonly HashSet<string> ForceNamed = new HashSet<string>(StringComparer.Ordinal)
	{
		"금오상인", "남궁기", "남궁심", "당삼", "당수홍", "당승", "복온", "엽운주",
		"온부인", "욱성", "욱죽의아버지", "이자궁", "조화", "조활", "화중선",
		// 0.59.3 — 인명사전(RealNameById)으로 실명 전환된 인물
		"황금룡", "화일학", "엽고진", "진굴", "엽진", "제임", "단순청", "내신자", "나리", "요 씨", "불평", "방진천",
		// 0.59.7 — 위키(활협전) 인명 정리표 대조로 실명 전환된 인물
		"강란", "여자영", "하람", "노적", "임지항", "원단", "미구관",
		// 0.59.14 — 위키 인명사전 사용자 확정 표시명
		"왕눈이", "손목란",
		// 대명사→인명 승격(번호 배역 분리로 SplitBase가 Cat 2로 덮던 것 방지): 실명 전환된 4명 + 적 장로·왕오
		"정간", "뇌유정", "조건군", "전승리", "적 장로", "왕오", "비낭자", "진서"
	};

	private static string ForcedBase(string id)
	{
		string value;
		return (id != null && ForcedBases.TryGetValue(id, out value)) ? value : null;
	}

	private static string NormName(string name)
	{
		return (name ?? string.Empty).Replace(" ", string.Empty);
	}

	private Group _currentGroup;

	// 커피모드식 단체방: 참여한 인물들이 한 대화에 함께 있는 모드(현 인물 시스템 프롬프트에 합류).
	private readonly List<PersonaCard> _groupChat = new List<PersonaCard>();

	// 인물이 2명 이상이면 참: 화면·저장이 '단체 대화'로 동작한다(대화는 방 키로 함께 저장).
	private bool _groupMode;

	// 단체방 선택 창(새 방/기존 방) 열림 여부와 대기 중인 초대 대상.
	private bool _groupPicker;

	// 새 단체방 입장 선택 창: 선택된 인물 id 집합(최대 8명)과 스크롤 위치.
	private bool _newRoomPicker;
	private readonly HashSet<string> _newRoomSel = new HashSet<string>(StringComparer.Ordinal);
	private readonly HashSet<string> _badDrawLog = new HashSet<string>(StringComparer.Ordinal);
	private Vector2 _newRoomScroll;
	private string _newRoomSearch = string.Empty;

	// 단체 연기 규칙 문구(BuildSystem에서 생성 — Send의 프롬프트 재조립 시에도 붙인다).
	private string _lastGroupSuffix = string.Empty;

	// 저장된 단체방 키 목록 캐시(파일 읽기는 최초 1회).
	private List<string> _roomsCache;

	// 마지막 답변 '수정하기' 편집 대상 인덱스(-1=아니면).
	private int _editIdx = -1;

	private string _editText = string.Empty;

	// 단체 대화 말머리 옆 초상화 아이콘 캐시(인물 id → 텍스처, 없음도 캐시).
	private readonly Dictionary<string, Texture2D> _iconCache = new Dictionary<string, Texture2D>();

	private void BuildGroups()
	{
		_groups = new List<Group>();
		HashSet<string> allIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (PersonaCard person in _pack.People)
		{
			if (!string.IsNullOrEmpty(person.Id))
			{
				allIds.Add(person.Id);
			}
		}
		// 사전 통과: 조각별 수용된 기반 id(가문)와, 누가 기반으로 참조되는지.
		Dictionary<string, string> ebCache = new Dictionary<string, string>(StringComparer.Ordinal);
		HashSet<string> bases = new HashSet<string>(StringComparer.Ordinal);
		foreach (PersonaCard p0 in _pack.People)
		{
			if (string.IsNullOrEmpty(p0.Id) || p0.Id == "unknown") // unknown = 화자 미지정 잡탕(여러 인물이 섞임) — 채팅 상대에서 제외
			{
				continue;
			}
			string of0 = OfficialFamily(p0.Id);
			string forced0 = ForcedBase(p0.Id);
			string eb0 = forced0 ?? of0 ?? ExistingBase(p0.Id, allIds);
			if (eb0 != null && of0 == null && forced0 == null && !AcceptVariant(p0, eb0))
			{
				eb0 = null;
			}
			ebCache[p0.Id] = eb0 ?? string.Empty;
			if (eb0 != null)
			{
				bases.Add(eb0);
			}
		}
		Dictionary<string, Group> map = new Dictionary<string, Group>(StringComparer.Ordinal);
		foreach (PersonaCard person2 in _pack.People)
		{
			if (person2.Id == "unknown") // unknown = 화자 미지정 잡탕 — 채팅 상대에서 제외
			{
				continue;
			}
			// ① id 계보: 공식 10인은 접미 변형(brother1_0·girl7_young…)까지 그 사람.
			//    그 외에는 id의 뒷부분(_접미·숫자)을 덜어 팩에 실제로 존재하는 기반 id를 찾으면 같은 사람
			//    (brother2_young→brother2). 기반이 없으면 ②/③로 넘긴다 — trainee235·trainee371처럼
			//    숫자가 이름인 id는 절대 합쳐지지 않는다.
			string officialFamily = OfficialFamily(person2.Id);
			string existingBase = ebCache[person2.Id];
			// 기반 카드는 자기 가문의 대표로 같은 그룹에 속한다(player, 학수…).
			if (string.IsNullOrEmpty(existingBase) && bases.Contains(person2.Id))
			{
				existingBase = person2.Id;
			}
			string key;
			if (ForcedBase(person2.Id) == null && SplitByIdNames.Contains(NormName(person2.Name))) // 0.59.2 번호 배역 분리 — 0.59.4: ForcedBase(강제 병합)가 우선
			{
				key = "split:" + person2.Id;
			}
			else if (!string.IsNullOrEmpty(existingBase))
			{
				key = "id:" + existingBase;
			}
			else if (IsPronounName(person2.Name))
			{
				// ② 대명사·물음표만 쓰는 항목은 각각 별개 인물 (？？？끼리 합치지 않음)
				key = "solo:" + person2.Id;
			}
			else
			{
				// ③ 같은 한글 이름 = 같은 배역/인물 (무사 artist1~3, 아줌마 aunt1~3)
				key = "name:" + ((!string.IsNullOrEmpty(person2.Name)) ? person2.Name : person2.Id);
			}
			if (!map.TryGetValue(key, out var g))
			{
				g = new Group { Name = ((!string.IsNullOrEmpty(person2.Name)) ? person2.Name : person2.Id) };
				if (key.StartsWith("solo:", StringComparison.Ordinal))
				{
					g.Solo = true;
					g.BaseId = TailBase(person2.Id);
				}
				else if (key.StartsWith("split:", StringComparison.Ordinal)) // 0.59.2 — 번호 배역 분리 그룹
				{
					g.Solo = true;
					g.BaseId = TailBase(person2.Id);
					g.SplitBase = ((!string.IsNullOrEmpty(person2.Name)) ? person2.Name : person2.Id);
					g.SplitId = person2.Id;
				}
				map[key] = g;
				_groups.Add(g);
			}
			g.Members.Add(person2);
			g.LinesTotal += person2.LineCount;
			if (officialFamily != null)
			{
				g.OfficialKey = officialFamily;
				g.BaseId = officialFamily;
			}
			else if (!string.IsNullOrEmpty(existingBase) && g.BaseId == null)
			{
				g.BaseId = existingBase;
			}
		}
		// ②-b: 자리표시자 이름(？？？·소년 등)은 id 계보를 공유하는 이름 있는 조각 그룹에 합류.
		// special805_0(？？？)→special805_1(아학협), special841_1(소년)→special841_2(욱성).
		// 이름이 다른 형제(special402_3 소영향 vs 온 부인)는 그대로 별개.
		foreach (Group gg in _groups.ToList())
		{
			if (!gg.Solo && !IsGenericRole(gg.Name))
			{
				continue;
			}
			List<PersonaCard> movers = new List<PersonaCard>();
			foreach (PersonaCard m2 in gg.Members)
			{
				// TailBase가 실제로 존재하는 id일 때만 합류 — trainee_girl2의 «trainee_girl»처럼
				// 접두사만 같은 번호형 배역(당문여제자 전원)이 한 그룹에 쏠리는 것을 막는다.
				string tb = TailBase(m2.Id);
				if ((gg.Solo || IsGenericRole(m2.Name)) && tb != null && allIds.Contains(tb) && FindSiblingGroup(gg, tb) != null)
				{
					movers.Add(m2);
				}
			}
			foreach (PersonaCard mv in movers)
			{
				Group target = FindSiblingGroup(gg, TailBase(mv.Id));
				if (target != null && gg.Members.Remove(mv))
				{
					target.Members.Add(mv);
					target.LinesTotal += mv.LineCount;
					gg.LinesTotal -= mv.LineCount;
				}
			}
			if (gg.Members.Count == 0)
			{
				_groups.Remove(gg);
			}
		}
		foreach (Group g2 in _groups)
		{
			PersonaCard nameOwner = null;
			string ownerKey = g2.OfficialKey ?? g2.BaseId;
			if (ownerKey != null)
			{
				foreach (PersonaCard member in g2.Members)
				{
					if (member.Id == ownerKey)
					{
						nameOwner = member;
						break;
					}
				}
			}
			PersonaCard richest = g2.Members[0];
			foreach (PersonaCard member2 in g2.Members)
			{
				if (member2.LineCount > richest.LineCount)
				{
					richest = member2;
				}
			}
			g2.Rep = richest;
			PersonaCard namedRich = null;
			foreach (PersonaCard memberN in g2.Members)
			{
				if (!IsPronounName(memberN.Name) && !IsGenericRole(memberN.Name) && (namedRich == null || memberN.LineCount > namedRich.LineCount))
				{
					namedRich = memberN;
				}
			}
			// 표시 이름은 기반 id(공식 id 포함)의 이름을 우선(brother1_1이 "복면인"이어도 그룹 이름은 당포의)
			if (nameOwner != null && !string.IsNullOrEmpty(nameOwner.Name) && !IsPronounName(nameOwner.Name) && !IsGenericRole(nameOwner.Name))
			{
				g2.Name = nameOwner.Name;
			}
			else if (namedRich != null)
			{
				g2.Name = namedRich.Name;
			}
			else if (!string.IsNullOrEmpty(richest.Name))
			{
				g2.Name = richest.Name;
			}
		}
		// 0.59.2 — 번호 배역 표시 이름 «이름 (번호)»: 같은 이름 안에서 번호가 겹치면(예: 당문 제자 trainee1·big_trainee_1) 자동 풀(id)로 해소.
		Dictionary<string, Dictionary<string, int>> splitCount = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
		foreach (Group gs0 in _groups)
		{
			if (gs0.SplitBase == null)
			{
				continue;
			}
			string t0 = SplitTail(gs0.SplitId);
			if (!splitCount.TryGetValue(gs0.SplitBase, out var d0))
			{
				d0 = new Dictionary<string, int>(StringComparer.Ordinal);
				splitCount[gs0.SplitBase] = d0;
			}
			d0[t0] = d0.TryGetValue(t0, out var c0) ? (c0 + 1) : 1;
		}
		foreach (Group gs1 in _groups)
		{
			if (gs1.SplitBase == null)
			{
				continue;
			}
			string t1 = SplitTail(gs1.SplitId);
			int n1 = 0;
			if (splitCount.TryGetValue(gs1.SplitBase, out var d1))
			{
				d1.TryGetValue(t1, out n1);
			}
			gs1.Name = ((n1 > 1) ? (gs1.SplitBase + " (" + gs1.SplitId + ")") : (gs1.SplitBase + " (" + t1 + ")"));
		}
		// 사용자 지정 개명 + 분류 강제(최표 표시 이름 기준)
		foreach (Group g6 in _groups)
		{
			string overrideName = null;
			if (g6.Members.Count == 1)
			{
				OverridesById.TryGetValue(g6.Members[0].Id ?? string.Empty, out overrideName);
			}
			if (overrideName == null)
			{
				OverridesByName.TryGetValue(g6.Name ?? string.Empty, out overrideName);
			}
			if (overrideName != null)
			{
				g6.Name = overrideName;
			}
			bool sharedName = g6.Members.Count > 1;
			if (sharedName)
			{
				foreach (PersonaCard memberS in g6.Members)
				{
					if (memberS.Name != g6.Name)
					{
						sharedName = false;
						break;
					}
				}
			}
			g6.Cat = ((g6.OfficialKey != null) ? 0 : (sharedName ? 2 : 1));
			string norm = NormName(g6.Name);
			if (g6.OfficialKey == null && ForceNamed.Contains(norm))
			{
				g6.Cat = 1;
			}
			else if (g6.OfficialKey == null && ForceGeneric.Contains(norm))
			{
				g6.Cat = 2;
			}
			else if (g6.OfficialKey == null && g6.SplitBase != null) // 0.59.2 — 번호 배역 분리는 일반 배역(비인명) 탭
			{
				g6.Cat = 2;
			}
		}
		// 천면인마 — 각 인격은 분리 그룹으로 유지하되, 합친 그룹도 함께 둔다(사용자 확정).
		//   한 사람이 여러 인격을 연기하는 것이므로 합친 그룹은 한 인격의 초상만(첫 id, 겹쳐 표시 아님) 쓰고,
		//   대사문은 모든 인격이 같은 사람의 것으로 취급해 합친다.
		AddCombinedGroup("무상조사", "monk2", new string[4] { "special216", "daoshi313", "special212", "monk2" }, true); // 1대 천면인마 전체(어떤 인격으로 변장했든 통칭) — 대표(무념승)부터 4인격 순환
		AddCombinedGroup("화선아", "special813", new string[8] { "special813", "special813_1", "special813_2", "trainee_girl6", "special402", "special402_1", "special402_2", "special402_3" }, true); // 2대: 화중선·당문여제자(6)·온부인(남궁원 사망 이후)
		AddCombinedGroup("염관삼살", "badguy1", new string[3] { "badguy1", "badguy2", "badguy3" }); // «저희 셋은 염관삼살이라 하며»(badguy1, D_S0003_02_03_007) — 딱 그 장면에만 나오는 3인조
		AddCombinedGroup("호접쌍웅", "trainee5", new string[2] { "trainee5", "trainee9" }); // 호접방의 쌍웅(«우리 호접쌍웅은 약속은 반드시 지킨다» trainee9, D_S9905_01_018)
		SplitOldBeggarByKeys(); // oldbeggar1 한 태그 = 청사노괴 + 아구(번소천의 아숙) — 대사 키로 분리
		SplitBeggar1ByKeys(); // beggar1 한 태그 = 화이(S9906, 조활과 친교) + 일반 거지 — 대사 키로 분리
		SplitTrainee492ByKeys(); // trainee492 한 태그 = 비낭자(S0017_03, 용상과 함께 사망) + 명옥(나머지)
		SplitTrainee202ByKeys(); // trainee202 한 태그 = 호리화(허승, 비천문) + 하람(서리, 비천오걸 막내) — 대사 키로 분리
		// 한 사람이 여러 인격을 연기하는 경우: 본인 그룹은 그대로 두고 인격 그룹도 따로 둔다(연인 탭).
		SplitHahoomae(); // 하후매 = 어린 하후매(girl6_3, 부모님과) + 하후매(girl6_1 제삼향과 + girl6 본명 장면)
		// 전귀 우소매 = girl5_9(입마 형태의 화자 id) 전체(36줄). 학수 장면의 girl5 대사(162줄)는 본인 발언이 섞여 있어 쓰지 않는다.
		//   입마 표정(caught·kick 등)을 쓰는 화자는 Lua 전수에서 girl5_9뿐이다.
		AddPersonalityGroup("전귀 우소매", "girl5_9", null, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "전귀 우소매 — 5대 천면인마. 아학협(학수)이 오른손에 깃들어 몸 하나를 공유하는 우소매의 변신 형태. 입마 화자(girl5_9)의 대사 전체를 쓴다." },
			{ "zh_cn", "入魔吴小梅 — 第五代人魔。鹤侠(鹤守)附在右手，与吴小梅共用一身的变身形态。只用以鹤侠身份登场的场面大白。" },
			{ "zh_tw", "入魔吳小梅 — 第五代人魔。鶴俠(鶴守)附在右手，與吳小梅共用一身的變身形態。只用以鶴俠身份登場的場面大白。" },
			{ "ja", "入魔の呉小梅 — 第五代人魔。鶴俠(鶴守)が右手に憑り、呉小梅と一身を共にする変身形態。鶴俠として登場する場面の台詞だけを使う。" },
		}, null, "Girl5_小梅_入魔", null, false, "공동파"); // 전귀(입마) 전용 폴더 — 카탈로그 확인(caught·half·kick·no_weapon·normal)
		AddPersonalityGroup("아학협", "special805", null, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "아학협(학수) — 천 년을 수행한 신령한 학의 영혼. 우소매의 오른손에 깃들어 몸 하나를 공유하며, «소매가 아니라 아학협이다!»라고 말한다. 우소매의 인격으로 통합돼 있고, 학수(special805)의 대사 전체를 쓴다." },
			{ "zh_cn", "鹤侠(鹤守) — 修行千年的神鹤之魂。附在吴小梅的右手上，与她共用一身，自称「鹤侠」。已統合进吴小梅的人格，用鹤守(special805)的全部大白。" },
			{ "zh_tw", "鶴俠(鶴守) — 修行千年的神鶴之魂。附在吳小梅的右手上，與她共用一身，自稱「鶴俠」。已統合進吳小梅的人格，用鶴守(special805)的全部大白。" },
			{ "ja", "鶴俠(鶴守) — 千年修行した神鶴の魂。呉小梅の右手に憑り、一身を共にし、「鶴俠」と自称する。呉小梅の人格に統合済みで、鶴守(special805)の台詞全体を使う。" },
		}, new HashSet<string>(StringComparer.Ordinal) { "special1" }, "Girl5_小梅", null, true, "공동파"); // normal은 우소매 얼굴이므로 손 그림(special1→special2.png)만 유지 — 공유 아트 설정의 결합 키
		AddPersonalityGroup("엽운추", "girl2_3", null, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "엽운추 — 엽운주의 아우이자 엽운상의 오라비, 엽가의 둘째, 점창 제일의 괴검수. «엽가의 둘째이자 점창 제일의 괴검수, 엽운추다!»(D_S0208_01_008)라고 자칭한다. 우소매의 인격과는 별개이다." },
			{ "zh_cn", "叶云啾 — 叶云舟之弟、叶云裳之兄，叶家排行第二，点苍第一怪贱手。「叶家排行第二，点苍第一怪贱手，叶云啾！」(D_S0208_01_008)自称。与吴小梅的人格是分开的。" },
			{ "zh_tw", "葉雲啾 — 葉雲舟之弟、葉雲裳之兄，葉家排行第二，點蒼第一怪賤手。「葉家排行第二，點蒼第一怪賤手，葉雲啾！」(D_S0208_01_008)自稱。與吳小梅的人格是分開的。" },
			{ "ja", "葉雲啾 — 葉雲舟の弟で葉雲裳の兄、葉家の次男、点蒼第一の怪剣手。「葉家の老二、点蒼第一の怪剣手、葉雲啾！」(D_S0208_01_008)と自称する。呉小梅の人格とは別。" },
		}, new HashSet<string>(StringComparer.Ordinal) { "special2" }, "Girl2_葉雲裳", new string[] { "girl2_4" }, false, "점창파"); // girl2_3(4줄)+girl2_4(9줄)=13줄. 초상은 special2 하나만(girl2_3·girl2_4 둘 다 이 파일)
		// 위아래로 두 개로 갈라지던 엽운추(본체 그룹 girl2_3/girl2_4 단품) 제거 — 인격 그룹(×2 · 대사13) 하나만 남긴다.
		for (int gi = _groups.Count - 1; gi >= 0; gi--)
		{
			if (_groups[gi].Name == "엽운추" && _groups[gi].Members.Count == 1)
			{
				_groups.RemoveAt(gi);
			}
		}
		// 어린 시절 그룹 — 본인 그룹(성인)은 그대로 두고, 회상 장면(ch4_6_13·ch8_7_2_2)의 대사만 따로 떼어 연인 탭에 추가한다.
		//   초상은 같은 id의 폴더(대사에서 지목된 표정)를 그대로 쓴다 — 어린 전용 id·표정은 게임에 없다.
		AddPersonalityGroup("어린 엽운상", "girl2", new HashSet<string>(StringComparer.Ordinal) { "ch8_7_2_2", "ch8_7_2_2_3" }, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "어린 엽운상 — 어린 시절의 엽운상. 회상 장면(ch8_7_2_2)의 대사만 쓴다. 성인의 엽운상과는 별개 그룹이다." },
			{ "zh_cn", "幼年的叶云裳 — 叶云裳的童年。只用回忆场面(ch8_7_2_2)的大白。与成年的叶云裳是分开的组。" },
			{ "zh_tw", "幼年的葉雲裳 — 葉雲裳的童年。只用回憶場面(ch8_7_2_2)的大白。與成年的葉雲裳是分開的組。" },
			{ "ja", "幼い葉雲裳 — 葉雲裳の幼年期。回想場面(ch8_7_2_2)の台詞だけを使う。成人の葉雲裳とは別グループ。" },
		}, new HashSet<string>(StringComparer.Ordinal) { "nervous1", "nervous2", "nervous3", "normal", "sad2" }, "Girl2_葉雲裳_幼年", null, false, "점창파"); // 어린 엽운상 폴더(카탈로그 확인)
		AddPersonalityGroup("어린 우소매", "girl5", new HashSet<string>(StringComparer.Ordinal) { "ch4_6_13", "ch8_7_2_2", "ch8_7_2_2_3" }, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "어린 우소매 — 어린 시절의 우소매. 회상 장면(ch4_6_13·ch8_7_2_2)의 대사만 쓴다. 성인의 우소매·아학협과는 별개 그룹이다." },
			{ "zh_cn", "幼年的吴小梅 — 吴小梅的童年。只用回忆场面(ch4_6_13·ch8_7_2_2)的大白。与成年的吴小梅·鹤侠是分开的组。" },
			{ "zh_tw", "幼年的吳小梅 — 吳小梅的童年。只用回憶場面(ch4_6_13·ch8_7_2_2)的大白。與成年的吳小梅·鶴俠是分開的組。" },
			{ "ja", "幼い呉小梅 — 呉小梅の幼年期。回想場面(ch4_6_13・ch8_7_2_2)の台詞だけを使う。成人の呉小梅・鶴俠とは別グループ。" },
		}, new HashSet<string>(StringComparer.Ordinal) { "angry1", "angry2", "hurt2", "laugh1", "laugh2", "nervous1", "nervous2", "nervous3", "normal", "sad2", "special2" }, "Girl5_小梅_幼年", null, false, "공동파"); // 어린 우소매 폴더(카탈로그 확인)
		AddPersonalityGroup("어린 욱죽", "girl7", new HashSet<string>(StringComparer.Ordinal) { "ch3_10_2", "ch3_10_3" }, new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "어린 욱죽 — 어린 시절의 욱죽. 어린 시절 장면(ch3_10_2·ch3_10_3)의 대사만 쓴다. 성인의 욱죽과는 별개 그룹이다." },
			{ "zh_cn", "幼年的吴小竹 — 吴小竹的童年。只用童年场面(ch3_10_2·ch3_10_3)的大白。与成年的吴小竹是分开的组。" },
			{ "zh_tw", "幼年的吳小竹 — 吳小竹的童年。只用童年場面(ch3_10_2·ch3_10_3)的大白。與成年的吳小竹是分開的組。" },
			{ "ja", "幼い呉小竹 — 呉小竹の幼年期。幼年期の場面(ch3_10_2・ch3_10_3)の台詞だけを使う。成人の呉小竹とは別グループ。" },
		}, new HashSet<string>(StringComparer.Ordinal) { "angry1", "angry2", "laugh1", "nervous1", "nervous2", "nervous3", "normal" }, "Girl7_小竹_幼年", null, false, "공동파"); // 어린 욱죽 폴더(카탈로그 확인)
		SplitMonk2ByKeys(); // monk2 한 태그 = 각성(숭산파 각성선사) + 무상조사(천등루) — 대사 키로 분리
		SplitOnbuinByKeys(); // 온부인 = 소영향(진짜 궁주) + 소선아(2대 천면인마, 둔갑) — ch6_7_5에서 두 온부인이 마주하는 시점부터 분리
		SplitRanger4ByKeys(); // ranger4(귀공자) 한 태그 = 진서(폐사찰 S0017_02·03) + 성계(무림대회 파트)
		// 5대 천면인마 우소매(공식 girl5 그룹): 변장 형태(women2·brother1·special828 등) 멤버들을 표정처럼 순환 표시.
		foreach (Group cg in _groups)
		{
			if (cg.OfficialKey == "girl5" && cg.Members.Count > 1)
			{
				cg.CycleMembers = true;
			}
			// 화중선 그룹(special813·813_1·813_2): normal·normal_2·transparent_2 세 일러스트를 표정처럼 순환.
			if (cg.Name == "화중선" && cg.Members.Count > 1)
			{
				cg.CycleMembers = true;
			}
			// 온부인 그룹: special402_3(蘇迎香, 젊은 시절) 일러스트가 빠지지 않게 멤버 순환으로.
			if (cg.Name == "온부인" && cg.Members.Count > 1)
			{
				cg.CycleMembers = true;
			}
		}
		// 전체 대사가 0~3개인 사람은 목록에 표시하지 않는다 — 흉내 낼 말투 재료가 거의 없다.
		// 인물(그룹) 단위 판정: 조각을 합친 총 대사가 4줄 이상이면 남고, 통째로 비운 사람만 사라진다.
		int hiddenThin = 0;
		for (int gh = _groups.Count - 1; gh >= 0; gh--)
		{
			// 인격 그룹(Cat 0: 어린 하후매·엽운추 등)은 대사가 적어도 숨기지 않는다.
			if (_groups[gh].Cat != 0 && _groups[gh].LinesTotal <= 3)
			{
				_groups.RemoveAt(gh);
				hiddenThin++;
			}
		}
		if (hiddenThin > 0)
		{
			Log("[목록] 대사 3줄 이하 인물 " + hiddenThin + "명 숨김");
		}
		_groups = (from g3 in _groups
			orderby g3.Cat, (g3.Cat == 0) ? OfficialRank(g3) : SectRankOfGroup(g3), (g3.Cat == 0) ? g3.OfficialSub : WithinSectRank(g3), g3.Name
			select g3).ToList();
		_currentGroup = null;
		if (_current != null)
		{
			foreach (Group g4 in _groups)
			{
				foreach (PersonaCard member3 in g4.Members)
				{
					if (member3.Id == _current.Id)
					{
						_currentGroup = g4;
						break;
					}
				}
			}
		}
		for (int gf = 0; gf < _groupChat.Count; gf++)
		{
			if (_groupChat[gf] != null)
			{
				PersonaCard found = _pack.Find(_groupChat[gf].Id);
				if (found != null)
				{
					_groupChat[gf] = found;
				}
			}
		}
		_groupMode = _groupMode && _groupChat.Count > 1;
		_iconCache.Clear();
		_roomsCache = null;
	}

	private static string OfficialFamily(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		foreach (string officialId in OfficialIds)
		{
			if (id == officialId || id.StartsWith(officialId + "_", StringComparison.Ordinal))
			{
				return officialId;
			}
		}
		return null;
	}

	// oldbeggar1 한 태그는 두 인격이 섞여 있다: 번소천(special4)과 친하게 지내는 아구(아숙, 아재비)와
	//   번소천과 사이가 나쁜 청사노괴(사 장로). 대사 키(장면)로 나눈다.
	//   아구 키 = ch3_9_1(아구 복귀·아재비 호칭)·ch6_6_1·ch6_6_2_break_start_01(방주님·아가씨 중재)·D_6_8_3_253(«아구야»)
	private void SplitOldBeggarByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "oldbeggar1")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("oldbeggar1", 0);
		HashSet<string> agu = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			string script = (row.Length > 2) ? row[2] : string.Empty;
			if (script == "ch3_9_1" || script == "ch6_6_1" || script == "ch6_6_2_break_start_01" || row[0] == "D_6_8_3_253")
			{
				agu.Add(row[0]);
			}
		}
		if (agu.Count == 0 || agu.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group cheong = new Group { Name = "청사노괴", BaseId = "oldbeggar1", Cat = 1, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		cheong.Members.Add(card);
		Group aguG = new Group { Name = "아구", BaseId = "oldbeggar1", Cat = 1, KeyFilter = agu };
		aguG.Members.Add(card);
		aguG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "아구(아숙, 아재비) — 번소천(번소천)의 숙부인 늙은 거지. 번소천을 «아구(阿狗, 작은 강아지)»라고 부르며 사이가 좋다. 구파의 장로로, 방주님과 아가씨 사이를 중재하고 형제들을 챙기는 어른이다. 말투는 온화하고 «아구야», «방주님»이라 부른다. 청사노괴(사 장로)와 같은 초상·태그를 쓰지만 다른 인물이다." },
			{ "zh_cn", "阿狗(阿叔/阿爹辈) — 樊啸天的叔辈老乞丐，阿狗是他对樊啸天的爱称(小狗的意思)，两人关系好。旧派长老，调解舵主与小姐，照看兄弟们。语气和蔼，常唤「阿狗」「舵主」。与青蛇老怪共用一张脸和同一标签，但不是同一人。" },
			{ "zh_tw", "阿狗(阿叔/阿爹輩) — 樊嘯天的叔輩老乞丐，阿狗是他對樊嘯天的愛稱(小狗的意思)，兩人關係好。舊派長老，調解舵主與小姐，照看兄弟們。語氣和藹，常喚「阿狗」「舵主」。與青蛇老怪共用一張臉和同一標籤，但不是同一人。" },
			{ "ja", "阿狗(叔父) — 樊啸天(번소천)의 叔輩の老乞丐。阿狗は彼が樊啸天を呼ぶ愛称(子犬の意)で、二人の仲は良い。旧派の長老で、舵主と令嬢の仲を調停し、兄弟たちを気にかける。和やかな口調で「阿狗」「舵主」と呼ぶ。青蛇老怪と同じ顔・同じタグだが別人。" },
		};
		cheong.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "청사노괴(青蛇老怪, 사 장로) — 개방 구파의 장로로, 독사를 쓰며 번소천과 사이가 나쁘다. «이 청사노괴 사 모는 안중에도 없다»(D_8_2_6_3_3_008)처럼 독설로 대들고, 독사에 물려 마비시키는 수법으로 유명하다. 아구(번소천의 아숙)와 같은 초상·태그를 쓰지만 다른 인물이다." },
			{ "zh_cn", "青蛇老怪(沙长老) — 开放旧派长老，善用毒蛇，与樊啸天不对付。「这青蛇老怪沙某人」自称，毒蛇咬伤使人麻痹而闻名。虽与阿狗共用一张脸和同一标签，但不是同一人。" },
			{ "zh_tw", "青蛇老怪(沙長老) — 開放舊派長老，善用毒蛇，與樊嘯天不對付。「這青蛇老怪沙某人」自稱，毒蛇咬傷使人麻痹而聞名。雖與阿狗共用一張臉和同一標籤，但不是同一人。" },
			{ "ja", "青蛇老怪(沙長老) — 開放の旧派長老で毒蛇を使う。樊啸天とは仲が悪い。「この青蛇老怪・沙某人」と自称し、毒蛇で麻痺させる手腕で知られる。阿狗と同じ顔・同じタグだが別人。" },
		};
		foreach (string[] row in all)
		{
			if (agu.Contains(row[0]))
			{
				aguG.LinesTotal++;
			}
			else
			{
				cheong.KeyFilter.Add(row[0]);
				cheong.LinesTotal++;
			}
		}
		_groups.Add(cheong);
		_groups.Add(aguG);
	}

	// beggar1 한 태그는 조활과 친한 대의분타 거지 화이와, 그 외 장면의 일반 거지가 섞여 있다.
	//   화이 = S9906 장면(조활과 친교·대의분타) 대사 키만.
	private void SplitBeggar1ByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "beggar1")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("beggar1", 0);
		HashSet<string> huai = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			if (row.Length > 2 && row[2].StartsWith("S9906", StringComparison.Ordinal))
			{
				huai.Add(row[0]);
			}
		}
		if (huai.Count == 0 || huai.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group huaiG = new Group { Name = "화이", BaseId = "beggar1", Cat = 1, KeyFilter = huai };
		huaiG.Members.Add(card);
		huaiG.LinesTotal = huai.Count;
		huaiG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "화이(花二爺) — 대의분타의 거지. 조활과 안면이 있어 친교를 나누고, 조활에게 가슴 짓을 붙여 주며, 대의분타의 일을 조활에게 설명해 주는 등 조활 편에 서서 돕는 인물이다. 말투는 너그럽고 익살스럽다. 같은 태그(beggar1)의 다른 장면 거지와는 다른 사람이다." },
			{ "zh_cn", "花二爷 — 大义分舵的乞丐，与赵活相熟，亲近地交谈、给赵活起外号，替赵活解释大义分舵的事。语气宽厚风趣。虽与同一标签(beggar1)的其他场面乞丐共用标签，但不是同一人。" },
			{ "zh_tw", "花二爺 — 大義分舵的乞丐，與趙活相熟，親近地交談、給趙活起外號，替趙活解釋大義分舵的事。語氣寬厚風趣。雖與同一標籤(beggar1)的其他場面乞丐共用標籤，但不是同一人。" },
			{ "ja", "花二爺 — 大義分舵の乞丐。趙活と顔見知りで親しく交わり、趙活に渾名をつけてあげ、大義分舵のことを説明して助ける。語気は寛厚で陽気。同じタグ(beggar1)の他の場面の乞丐とは別人。" },
		};
		Group rest = new Group { Name = "거지 (1)", BaseId = "beggar1", Cat = 2, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		rest.Members.Add(card);
		foreach (string[] row in all)
		{
			if (!huai.Contains(row[0]))
			{
				rest.KeyFilter.Add(row[0]);
				rest.LinesTotal++;
			}
		}
		_groups.Add(huaiG);
		_groups.Add(rest);
	}

	// trainee492 한 태그 = 비낭자(費娘子, S0017_03에서 용상과 함께 사망)와 명옥(明玉, 나머지 대사).
	private void SplitTrainee492ByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "trainee492")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("trainee492", 0);
		HashSet<string> fei = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			if (row.Length > 2 && row[2] == "S0017_03")
			{
				fei.Add(row[0]);
			}
		}
		if (fei.Count == 0 || fei.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group feiG = new Group { Name = "비낭자", BaseId = "trainee492", Cat = 1, KeyFilter = fei };
		feiG.Members.Add(card);
		feiG.LinesTotal = fei.Count;
		feiG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "비낭자(費娘子) — 금향궁 제자. 용상과 함께 나오는 초반 장면(S0017_03)에서 사망하는 인물이다. 명옥과 같은 태그(trainee492)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "费娘子 — 金香宫弟子。只出现在与龙渊一同出场的早期场面(S0017_03)，随后身死。与明玉共用同一标签(trainee492)和同一张脸，但不是同一人。" },
			{ "zh_tw", "費娘子 — 金香宮弟子。只出現在與龍淵一同出場的早期場面(S0017_03)，隨後身死。與明玉共用同一標籤(trainee492)和同一張臉，但不是同一人。" },
			{ "ja", "費娘子 — 金香宮の弟子。龍淵と共に出場する初期の場面(S0017_03)で亡くなる人物。明玉と同じタグ(trainee492)・同じ顔を使うが別人。" },
		};
		Group ming = new Group { Name = "명옥", BaseId = "trainee492", Cat = 1, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		ming.Members.Add(card);
		foreach (string[] row in all)
		{
			if (!fei.Contains(row[0]))
			{
				ming.KeyFilter.Add(row[0]);
				ming.LinesTotal++;
			}
		}
		ming.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "명옥(明玉) — 금향궁 제자. 요 씨(trainee491)의 사매(교 씨)로 처음 소개됐고, 이후 온부인·성설 등과 함께 조활 일행을 모시는 등 금향궁의 일꾼으로 활동한다. 비낭자와 같은 태그(trainee492)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "明玉 — 金香宫弟子。初与姚氏同行时被称作其师妹(交氏)，其后与温夫人、圣雪等人一起接待赵活一行。虽与费娘子共用同一标签(trainee492)和同一张脸，但不是同一人。" },
			{ "zh_tw", "明玉 — 金香宮弟子。初與姚氏同行時被稱作其師妹(交氏)，其後與溫夫人、聖雪等人一起接待趙活一行。雖與費娘子共用同一標籤(trainee492)和同一張臉，但不是同一人。" },
			{ "ja", "明玉 — 金香宮の弟子。姚氏(요 씨)の師妹(交氏)として初登場し、其後は温夫人・聖雪らと共に趙活一行を接待する。費娘子と同じタグ(trainee492)・同じ顔だが別人。" },
		};
		_groups.Add(feiG);
		_groups.Add(ming);
	}

	// trainee202 한 태그 = 호리화(胡離火, 별명 불여우 화호리·비천열화신응 허승)와 하람(夏嵐, 별명 서리).
	//   호리화 키: ch2_5_1·ch2_5_2_4(허승 자기 소개)·ch3_11_2의 025·031·036·ch5_6_7_1·ch5_6_7_2. 나머지는 하람.
	private void SplitTrainee202ByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "trainee202")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("trainee202", 0);
		HashSet<string> huli = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			string script = (row.Length > 2) ? row[2] : string.Empty;
			if (script == "ch2_5_1" || script == "ch2_5_2_4" || script == "ch5_6_7_1" || script == "ch5_6_7_2"
				|| row[0] == "D_3_11_2_025" || row[0] == "D_3_11_2_031" || row[0] == "D_3_11_2_036")
			{
				huli.Add(row[0]);
			}
		}
		if (huli.Count == 0 || huli.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group huliG = new Group { Name = "호리화", BaseId = "trainee202", Cat = 1, KeyFilter = huli };
		huliG.Members.Add(card);
		huliG.LinesTotal = huli.Count;
		huliG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "호리화(胡離火) — 비천문의 제자, 강호에서 «불여우 화호리»라 불리고 «비천열화신응» 허승(許勝)이라 자칭한다. 하람(서리)과 같은 태그(trainee202)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "胡离火 — 飞天门弟子，江湖人称「火狐狸」，自称「飞天烈火神鹰」许胜。与夏岚共用同一标签(trainee202)和同一张脸，但不是同一人。" },
			{ "zh_tw", "胡離火 — 飛天門弟子，江湖人稱「火狐狸」，自稱「飛天烈火神鷹」許勝。與夏嵐共用同一標籤(trainee202)和同一張臉，但不是同一人。" },
			{ "ja", "胡離火 — 飛天門の弟子、江湖では「火狐狸」と呼ばれ、「飛天烈火神鷹」許勝と自称する。夏嵐と同じタグ(trainee202)・同じ顔だが別人。" },
		};
		Group haram = new Group { Name = "하람", BaseId = "trainee202", Cat = 1, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		haram.Members.Add(card);
		foreach (string[] row in all)
		{
			if (!huli.Contains(row[0]))
			{
				haram.KeyFilter.Add(row[0]);
				haram.LinesTotal++;
			}
		}
		haram.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "하람(夏嵐) — 비천오걸의 막내, 별명 «서리(暑吏)». 호리화와 같은 태그(trainee202)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "夏岚 — 飞天五杰的幺弟，别号「暑吏」。与胡离火共用同一标签(trainee202)和同一张脸，但不是同一人。" },
			{ "zh_tw", "夏嵐 — 飛天五傑的幺弟，別號「暑吏」。與胡離火共用同一標籤(trainee202)和同一張臉，但不是同一人。" },
			{ "ja", "夏嵐 — 飛天五傑の末弟、別名「暑吏」。胡離火と同じタグ(trainee202)・同じ顔だが別人。" },
		};
		_groups.Add(huliG);
		_groups.Add(haram);
	}

	// monk2 한 태그 = 각성(숭산파 각성선사, 노납)과 무상조사(천등루 살수 두목)가 섞여 있다.
	//   각성 키: ch3_3_1_1_break_start_01(노납)·travel_result_601_906(각성선사). 나머지는 무상조사.
	private void SplitMonk2ByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "monk2")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("monk2", 0);
		HashSet<string> gak = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			if (row.Length > 2 && (row[2] == "ch3_3_1_1_break_start_01" || row[2] == "travel_result_601_906"))
			{
				gak.Add(row[0]);
			}
		}
		if (gak.Count == 0 || gak.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group gakG = new Group { Name = "각성", BaseId = "monk2", Cat = 1, KeyFilter = gak };
		gakG.Members.Add(card);
		gakG.LinesTotal = gak.Count;
		gakG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "각성(覺醒) — 숭산파의 각성선사. 노납이라 자칭하며, 조활에게 불법을 권하고 숭산에 유학하라고 권한다. 무림대회를 가는 길과 무림대회에서 등장한다. 무념승(1대 천면인마, 각성대사로 변장)과 같은 태그(monk2)·초상을 쓰지만 다른 인물이다." },
			{ "zh_cn", "觉醒 — 嵩山派觉醒禅师。自称老衲，劝赵活学佛、来嵩山留学。出现在前往武林大会的路上与武林大会。与无念僧(初代人魔，化身觉醒大师)共用同一标签(monk2)和同一张脸，但不是同一人。" },
			{ "zh_tw", "覺醒 — 嵩山派覺醒禪師。自稱老衲，勸趙活學佛、來嵩山留學。出現在前往武林大會的路上與武林大會。與無念僧(初代人魔，化身覺醒大師)共用同一標籤(monk2)和同一張臉，但不是同一人。" },
			{ "ja", "覚醒 — 嵩山派の覚醒禅師。老衲と自称し、趙活に仏法を勧め嵩山に留学するよう勧める。武林大会への道中と武林大会に登場する。無念僧(初代人魔、覚醒大師に化け)と同一タグ(monk2)・同じ顔だが別人。" },
		};
		// ch8_7_2_2_2(14줄, 미산결전 이후 신도룡과 대화) = 무념승(1대 천면인마, 노승)이 각성대사로 변장한 것.
		//   «초대 천면인마 무념승이지, 맞나?»(당포의) — 무상조사가 아니다. 나머지는 각성(숭산파 각성선사).
		Group munyeom = new Group { Name = "무념승", BaseId = "monk2", Cat = 1, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		munyeom.Members.Add(card);
		foreach (string[] row in all)
		{
			if (row.Length > 2 && row[2] == "ch8_7_2_2_2")
			{
				munyeom.KeyFilter.Add(row[0]);
				munyeom.LinesTotal++;
			}
		}
		munyeom.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "무념승(無念僧) — 초대 천면인마(1대). 노승으로, 각성대사로 변장해 미산결전 이후 신도룡과 대화한다(당포의가 «초대 천면인마 무념승이지, 맞나?»라고 부른다). 각성(숭산파 각성선사)과 같은 태그(monk2)·초상을 쓰지만 다른 인물이다." },
			{ "zh_cn", "无念僧 — 初代人魔(第一代)。老僧打扮，化身觉醒大师，与弥山决战后与辛道龙对话(当逢的称「初代人魔无念僧」)。与觉醒(嵩山派觉醒禅师)共用同一标签(monk2)和同一张脸，但不是同一人。" },
			{ "zh_tw", "無念僧 — 初代人魔(第一代)。老僧打扮，化身覺醒大師，與彌山決戰後與辛道龍對話(當逢的稱「初代人魔無念僧」)。與覺醒(嵩山派覺醒禪師)共用同一標籤(monk2)和同一張臉，但不是同一人。" },
			{ "ja", "無念僧 — 初代人魔(第一代)。老僧の姿で覚醒大師に化け、弥山決戦後に辛道龍と会話する(当逢が「初代人魔・無念僧だな？」と呼ぶ)。覚醒(嵩山派の覚醒禅師)と同じタグ(monk2)・同じ顔だが別人。" },
		};
		_groups.Add(gakG);
		_groups.Add(munyeom);
	}

	// 온부인(special402 계열) = 소영향(본명, 금향궁주)과 소선아(2대 천면인마, 화중선·화선아·당선아)가 소영향인 척 하는 것.
	//   1) 최초 등장~무림대회 중간, 법왕으로서 독으로 지배하려는 온부인 = 소영향(special402, ch3_12~ch6_7_5).
	//   2) 중간에 «자기가 진짜 궁주»라고 나오는 온부인 = 소선아(special402_1).
	//   3) 소영향을 저주하고, 원랑(남궁원)에게 자기가 소영향이라고 하고, 남궁원과 함께 죽는 온부인 = 소영향(special402, ch6_7_5).
	//   4) 남궁원에게 속지 말라고 하는 온부인 = 소선아(special402_1).
	//   5) 남궁원과 함께 소영향이 죽고 나서 나오는 온부인 = 전부 소선아(special402, ch6_8~·ch8_2_6_*).
	//   402_2 = 소영향이 소선아에게 «이제부터는 네가 소영향이자 온 부인이며 금향궁주가 되거라» 하는 말.
	//   402_3 = 젊은 시절의 소영향(蘇迎香).
	private void SplitOnbuinByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			foreach (PersonaCard m in _groups[i].Members)
			{
				if (m.Id == "special402")
				{
					src = _groups[i];
					break;
				}
			}
			if (src != null)
			{
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		PersonaCard c402 = _pack.Find("special402");
		PersonaCard c401 = _pack.Find("special402_1");
		PersonaCard c4022 = _pack.Find("special402_2");
		PersonaCard c4023 = _pack.Find("special402_3");
		if (c402 == null || c401 == null)
		{
			return;
		}
		HashSet<string> youngyeongFilter = new HashSet<string>(StringComparer.Ordinal);
		HashSet<string> soseonaFilter = new HashSet<string>(StringComparer.Ordinal);
		// 소영향이 남궁원과 함께 죽은 뒤(ch6_7_5 이후) 나오는 온부인 = 전부 소선아.
		HashSet<string> soseonaScripts = new HashSet<string>(StringComparer.Ordinal)
		{
			"ch6_8_1", "ch6_8_2_break_start_01", "ch6_8_5",
			"ch8_2_6_2", "ch8_2_6_2_1", "ch8_2_6_2_6", "ch8_2_6_2_7", "ch8_2_6_3_2_part_2"
		};
		foreach (string[] row in _pack.Lines("special402", 0))
		{
			if (row.Length > 2 && soseonaScripts.Contains(row[2]))
			{
				soseonaFilter.Add(row[0]);
			}
			else
			{
				youngyeongFilter.Add(row[0]); // 소영향 본인(법왕~저주~남궁원과 함께 죽음)
			}
		}
		foreach (string[] row in _pack.Lines("special402_1", 0))
		{
			soseonaFilter.Add(row[0]); // 소영향인 척 «진짜 궁주»를 주장하는 소선아
		}
		if (c4022 != null)
		{
			foreach (string[] row in _pack.Lines("special402_2", 0))
			{
				youngyeongFilter.Add(row[0]); // 소영향이 소선아에게 하는 말(«이제부터는 네가 소영향이자…»)
			}
		}
		if (c4023 != null)
		{
			foreach (string[] row in _pack.Lines("special402_3", 0))
			{
				youngyeongFilter.Add(row[0]); // 젊은 시절 소영향(蘇迎香)
			}
		}
		_groups.Remove(src);
		Group youngyeong = new Group { Name = "온부인(소영향)", BaseId = "special402", Cat = 1, KeyFilter = youngyeongFilter, CycleMembers = true, SectLabel = "금향궁" };
		youngyeong.Members.Add(c402);
		if (c4023 != null)
		{
			youngyeong.Members.Add(c4023);
		}
		youngyeong.Rep = c402;
		youngyeong.LinesTotal = youngyeongFilter.Count;
		youngyeong.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "온부인(소영향) — 소영향(蘇迎香)의 본명. 금향궁주이며, 소선아(2대 천면인마)가 소영향인 척 둔갑해 그녀와 마주한다. 법왕(special402, ch3_12~ch6_7_5)·젊은 시절(special402_3)·소선아에게 «이제부터는 네가 소영향이자 온 부인이며 금향궁주가 되거라»(special402_2)의 대사를 쓴다." },
			{ "zh_cn", "温夫人(苏迎香) — 苏迎香的本名。锦香宫主,以解药·尸心丹操控宫人的法王(special402)与少女时代(special402_3)台词。苏仙儿(第二代人魔)假扮成苏迎香与她对峙。" },
			{ "zh_tw", "溫夫人(蘇迎香) — 蘇迎香的本名。錦香宮主,以解藥·屍心丹操控宮人的法王(special402)與少女時代(special402_3)台詞。蘇仙兒(第二代人魔)假扮成蘇迎香與她對峙。" },
			{ "ja", "温夫人(蘇迎香) — 蘇迎香の本名。錦香宮主で、解毒薬・屍心丹で宮人を操る法王(special402)と少女時代(special402_3)の台詞。蘇仙児(第二代人魔)が蘇迎香を騙って彼女と対峙する。" },
		};
		Group soseona = new Group { Name = "온부인(소선아)", BaseId = "special402_1", Cat = 1, KeyFilter = soseonaFilter, CycleMembers = true, SectLabel = "금향궁" };
		soseona.Members.Add(c401);
		if (c4022 != null)
		{
			soseona.Members.Add(c4022);
		}
		soseona.Rep = c401;
		soseona.LinesTotal = soseonaFilter.Count;
		soseona.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "온부인(소선아) — 소선아(蘇仙兒)의 본명. 2대 천면인마(화중선·화선아·당선아)의 본명이며, 소영향인 척 «진짜 궁주»를 주장하고 남궁원에게 속지 말라고 한다(special402_1). 소영향이 남궁원과 함께 죽은 뒤(ch6_8~·ch8_2_6_*)에 나오는 온부인(special402)은 전부 소선아이다." },
			{ "zh_cn", "温夫人(苏仙儿) — 苏仙儿的本名。第二代人魔(画中仙·花仙儿·唐仙儿)的本名,假扮苏迎香自称「真宫主」、劝南宫远别被骗(special402_1)。苏迎香与南宫远同死后(ch6_8~·ch8_2_6_*)出现的温夫人(special402)全是苏仙儿。" },
			{ "zh_tw", "溫夫人(蘇仙兒) — 蘇仙兒的本名。第二代人魔(畫中仙·花仙兒·唐仙兒)的本名,假扮蘇迎香自稱「真宮主」、勸南宮遠別被騙(special402_1)。蘇迎香與南宮遠同死後(ch6_8~·ch8_2_6_*)出現的溫夫人(special402)全是蘇仙兒。" },
			{ "ja", "温夫人(蘇仙児) — 蘇仙児の本名。第二代人魔(画中仙・花仙児・唐仙児)の本名で、蘇迎香を騙って「真の宮主」と主張し、南宮遠に騙されるなと言う(special402_1)。蘇迎香が南宮遠と共に死んだ後(ch6_8~・ch8_2_6_*)に出る温夫人(special402)は全て蘇仙児である。" },
		};
		_groups.Add(youngyeong);
		_groups.Add(soseona);
	}

	// 하후매(본명) = 어린 하후란(부모님과) + 제삼향과 있을 때의 하후란.
	//   어린 하후매: girl6_3(snow_01, 어머니·아버지와 어린 하후란, 2줄) + girl6_1(제삼향(special820)과 주고받는
	//     어린 하후란, S2504_02_01·02_06, 23줄 — «소매 사저» 장면) = 25줄. 초상은 幼年 폴더.
	//   하후매: girl6의 본명 장면(S2504_02_07_break_start_01, 29줄)만.
	private void SplitHahoomae()
	{
		PersonaCard c61 = _pack.Find("girl6_1");
		PersonaCard c63 = _pack.Find("girl6_3");
		PersonaCard c6 = _pack.Find("girl6");
		if (c61 == null || c63 == null || c6 == null)
		{
			return;
		}
		// 기존 본체 그룹(girl6_1·girl6_3 단품)과 예전 하후매 그룹 제거 — 두 그룹으로 합친다.
		for (int gi = _groups.Count - 1; gi >= 0; gi--)
		{
			// 단품 그룹(girl6_1·girl6_3만 있는 그룹)만 제거 — girl6 본체 그룹에 합류된 변형까지 지우면 하후란이 사라진다.
			if (_groups[gi].Members.Count == 1 && (_groups[gi].Members[0].Id == "girl6_1" || _groups[gi].Members[0].Id == "girl6_3"))
			{
				_groups.RemoveAt(gi);
			}
		}
		Group young = new Group { Name = "어린 하후매", BaseId = "girl6_3", Cat = 0, PortraitFolderOverride = "Girl6_小蘭_幼年", PortraitMoods = new HashSet<string>(StringComparer.Ordinal) { "angry1", "laugh1", "normal" }, SectLabel = "공동파", OfficialKey = "girl6", OfficialSub = 1 };
		young.Members.Add(c63);
		young.Members.Add(c61);
		young.Rep = c63;
		young.KeyFilter = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in _pack.Lines("girl6_3", 0))
		{
			young.KeyFilter.Add(row[0]);
			young.LinesTotal++;
		}
		foreach (string[] row in _pack.Lines("girl6_1", 0))
		{
			young.KeyFilter.Add(row[0]);
			young.LinesTotal++;
		}
		young.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "어린 하후매 — 하후란의 본명인 하후매의 어린 시절. 회상 장면 snow_01 전체(부모님과 함께 있는 어린 하후란)와 제삼향(special820, «소매 사저, 잘못 말씀하셨어요. 저, 저는 성이 제삼이고, 이름이 향이에요»)과의 장면(S2504_02_01·02_06, girl6_1)이 페르소나다. 어머니는 그녀를 «소매야»라 부르고, «우리 설산파의 귀한 외동딸이자 장차 대사저가 될 사람»이라 한다. 아버지는 «내 아내를 닮아 천하제일의 절세미인이 되겠지»라고 했다. 눈 오는 날 어머니에게 «싫어요, 조금만 더 놀래요! 진짜 조금만요»라 장난을 부리고, «우리처럼 작은 문파의 대사저는, 그래도 작은 대사저잖아요. 그러니까 제가 조금 더 장난쳐도 괜찮은 거죠»라 말한다. 장난스럽고 어리광이 많지만 부모에게 애틋하다. 성인의 하후란·하후매와 별개 그룹이다. 그 장면에서 나온 하후매만 연기한다." },
			{ "zh_cn", "幼年的何后梅 — 何后兰本名何后梅的童年。回忆场面 snow_01 整体(与父母在一起的幼年何后兰)与第三香(special820，「小梅师姐，误会了。鄙人姓第三，名香」)的场面(S2504_02_01·02_06, girl6_1)就是人设。母亲唤她「小梅呀」，说她是「我们崆峒派的宝贝独生女，将来要做大师姐的人」；父亲说她「随了内子，将来必成天下第一的绝世美人」。下雪天对母亲撒娇：「不要，稍微再玩一会儿！真的就一会儿」。又说：「像我们这样小门派的大师姐，虽说是小大师姐……所以我多调皮一点也是可以的吧」。好玩爱闹、爱撒娇，但对父母很依恋。与成年的何后兰·何后梅是分开的组。只演那个场面里出现的何后梅。" },
			{ "zh_tw", "幼年的何後梅 — 何後蘭本名何後梅的童年。回憶場面 snow_01 整體(與父母在一起的幼年何後蘭)與第三香(special820，「小梅師姐，誤會了。鄙人姓第三，名香」)的場面(S2504_02_01·02_06, girl6_1)就是人設。母親喚她「小梅呀」，說她是「我們崆峒派的寶貝獨生女，將來要做大師姐的人」；父親說她「隨了內子，將來必成天下第一的絕世美人」。下雪天對母親撒嬌：「不要，稍微再玩一會兒！真的就一會兒」。又說：「像我們這樣小門派的大師姐，雖說是小大師姐……所以我多調皮一點也是可以的吧」。好玩愛鬧、愛撒嬌，但對父母很依戀。與成年的何後蘭·何後梅是分開的組。只演那個場面裏出現的何後梅。" },
			{ "ja", "幼い何後梅 — 何後蘭の本名・何後梅の幼年期。回想場面 snow_01 全体(両親と一緒にいる幼い何後蘭)と第三香(special820、「小梅師姐、誤会でした。わたくしは姓が第三で、名が香です」)との場面(S2504_02_01・02_06, girl6_1)が人設である。母親は「小梅よ」と呼び、「我が崆峒派の大切なひとり娘で、将来は大師姐になる人」と言う。父親は「内子に似て、天下第一の絶世美人になるだろう」と言った。雪の日、母親に「嫌だ、少しだけもっと遊ばせて！本当に少しだけ」と駄々をこね、「我が小門派の大師姐は、せいぜい小さい大師姐だけれど……だから少しだけいたずらしてもいいはず」と言う。いたずら好きで甘えん坊だが、両親には愛着がある。成年の何後蘭・何後梅とは別グループ。その場面に出てくる何後梅だけを演じる。" },
		};
		Group hahoomae = new Group { Name = "하후매", BaseId = "girl6", Cat = 0, PortraitFolderOverride = "Girl6_小蘭", SectLabel = "공동파", OfficialKey = "girl6", OfficialSub = 1 };
		hahoomae.Members.Add(c6);
		hahoomae.Rep = c6;
		hahoomae.KeyFilter = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in _pack.Lines("girl6", 0))
		{
			if (row.Length > 2 && row[2] == "S2504_02_07_break_start_01")
			{
				hahoomae.KeyFilter.Add(row[0]);
				hahoomae.LinesTotal++;
			}
		}
		hahoomae.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "하후매 — 하후란의 본명. 대외용 이름인 하후란과 어휘가 다르다: 본명인 하후매는 따뜻하고 정 많으며, 대외용 하후란은 차갑고 권위적이다. 본명이 드러나는 장면(S2504_02_07_break_start_01)의 대사만 쓴다. 어린 시절(girl6_3·girl6_1)은 어린 하후매 그룹이다." },
			{ "zh_cn", "何后梅 — 何后兰的本名。与对外用的何后兰用词不同：本名何后梅温柔亲切，对外用的何后兰冷峻威严。只用本名被提及的场面(S2504_02_07_break_start_01)的大白。童年(girl6_3·girl6_1)是幼年的何后梅组。" },
			{ "zh_tw", "何後梅 — 何後蘭的本名。與對外用的何後蘭用詞不同：本名何後梅溫柔親切，對外用的何後蘭冷峻威嚴。只用本名被提及的場面(S2504_02_07_break_start_01)的大白。童年(girl6_3·girl6_1)是幼年的何後梅組。" },
			{ "ja", "何後梅 — 何後蘭の本名。対外用の何後蘭と語彙が異なる：本名の何後梅は温かく情深く、対外用の何後蘭は冷峻で威厳がある。本名が触れられる場面(S2504_02_07_break_start_01)の台詞だけを使う。幼年期(girl6_3・girl6_1)は幼い何後梅の組。" },
		};
		_groups.Add(young);
		_groups.Add(hahoomae);
	}

	// 귀공자(ranger4) 한 태그 = 폐사찰 이벤트의 진서와 무림대회 파트의 성계(양주 화성사소).
	private void SplitRanger4ByKeys()
	{
		Group src = null;
		for (int i = 0; i < _groups.Count; i++)
		{
			if (_groups[i].Members.Count == 1 && _groups[i].Members[0].Id == "ranger4")
			{
				src = _groups[i];
				break;
			}
		}
		if (src == null)
		{
			return;
		}
		List<string[]> all = _pack.Lines("ranger4", 0);
		HashSet<string> jin = new HashSet<string>(StringComparer.Ordinal);
		foreach (string[] row in all)
		{
			if (row.Length > 2 && (row[2] == "S0017_02" || row[2] == "S0017_03" || row[2] == "S0017_02_01" || row[2] == "S0017_02_02"))
			{
				jin.Add(row[0]);
			}
		}
		if (jin.Count == 0 || jin.Count == all.Count)
		{
			return;
		}
		_groups.Remove(src);
		PersonaCard card = src.Members[0];
		Group jinG = new Group { Name = "진서", BaseId = "ranger4", Cat = 1, KeyFilter = jin };
		jinG.Members.Add(card);
		jinG.LinesTotal = jin.Count;
		jinG.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "진서(陳序) — 귀공자. 폐사찰 이벤트(S0017_02·03)에서만 등장하는 인물로, «화성사소»의 본 공자이다. 성계(양주 화성사소)와 같은 태그(ranger4)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "陈序 — 贵公子。只在废寺事件(S0017_02·03)中登场，「花城四少」之一。与成溪共用同一标签(ranger4)和同一张脸，但不是同一人。" },
			{ "zh_tw", "陳序 — 貴公子。只在廢寺事件(S0017_02·03)中登場，「花城四少」之一。與成溪共用同一標籤(ranger4)和同一張臉，但不是同一人。" },
			{ "ja", "陳序 — 貴公子。廃寺イベント(S0017_02・03)にのみ登場する人物、「花城四少」の一人。成溪と同じタグ(ranger4)・同じ顔だが別人。" },
		};
		Group seng = new Group { Name = "성계", BaseId = "ranger4", Cat = 1, KeyFilter = new HashSet<string>(StringComparer.Ordinal) };
		seng.Members.Add(card);
		foreach (string[] row in all)
		{
			if (!jin.Contains(row[0]))
			{
				seng.KeyFilter.Add(row[0]);
				seng.LinesTotal++;
			}
		}
		seng.PersonaNotes = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "ko", "성계(成溪) — 양주의 «화성사소» 중 한 명. 무림대회 파트(ch6_*)에서만 등장하는 인물이다. 진서(폐사찰 이벤트)와 같은 태그(ranger4)·초상을 쓰지만 다른 사람이다." },
			{ "zh_cn", "成溪 — 扬州「花城四少」之一。只在武林大会篇(ch6_*)中登场。与陈序共用同一标签(ranger4)和同一张脸，但不是同一人。" },
			{ "zh_tw", "成溪 — 揚州「花城四少」之一。只在武林大會篇(ch6_*)中登場。與陳序共用同一標籤(ranger4)和同一張臉，但不是同一人。" },
			{ "ja", "成溪 — 揚州の「花城四少」の一人。武林大会パート(ch6_*)にのみ登場する人物。陳序と同じタグ(ranger4)・同じ顔だが別人。" },
		};
		_groups.Add(jinG);
		_groups.Add(seng);
	}

	// 한 사람의 다른 인격(하후매·아학협·엽운추 등)을 같은 id로 따로 둔다: 본인 그룹은 그대로 두고,
	//   인격 그룹은 같은 대사 풀을 쓰되 인격 전용 페르소나로만 대화한다(연인 탭).
	// scripts: 인격이 드러나는 장면(스크립트 이름)만 대사 풀로 쓴다. null이면 전체.
	private void AddPersonalityGroup(string name, string id, HashSet<string> scripts, Dictionary<string, string> personaNotes, HashSet<string> portraitMoods = null, string portraitFolderOverride = null, string[] extraIds = null, bool useSharedArt = false, string sectLabel = null)
	{
		PersonaCard card = _pack.Find(id);
		if (card == null)
		{
			return;
		}
		Group g = new Group { Name = name, BaseId = id, Cat = 0, PersonaNotes = personaNotes, PortraitMoods = portraitMoods, PortraitFolderOverride = portraitFolderOverride, PortraitUseShared = useSharedArt, SectLabel = sectLabel, OfficialSub = 1 };
		string ok = OfficialFamily(id);
		if (ok == null && id == "special805")
		{
			ok = "girl5"; // 아학협(학수)은 우소매의 인격 — 연인 탭에서 우소매(걸5) 아래에 둔다.
		}
		if (ok != null)
		{
			g.OfficialKey = ok; // 본체(걸1~9) 바로 아래에 정렬되게.
		}
		g.Members.Add(card);
		if (extraIds != null)
		{
			foreach (string eid in extraIds)
			{
				PersonaCard extra = _pack.Find(eid);
				if (extra != null && !g.Members.Contains(extra))
				{
					g.Members.Add(extra);
				}
			}
		}
		g.Rep = card; // Rep 루프 이후에 추가되므로 직접 지정 — 안 하면 선택 시 이전 인물이 그대로 남는다
		if (scripts != null)
		{
			g.KeyFilter = new HashSet<string>(StringComparer.Ordinal);
			foreach (string[] row in _pack.Lines(id, 0))
			{
				if (row.Length > 2 && scripts.Contains(row[2]))
				{
					g.KeyFilter.Add(row[0]);
					g.LinesTotal++;
				}
			}
			if (g.KeyFilter.Count == 0)
			{
				return;
			}
		}
		else
		{
			foreach (PersonaCard mc in g.Members)
			{
				g.LinesTotal += mc.LineCount;
			}
		}
		_groups.Add(g);
	}

	// 천면인마처럼 한 사람이 여러 인격으로 갈리는 경우: 분리 그룹은 그대로 두고 합친 그룹도 추가한다.
	private void AddCombinedGroup(string name, string baseId, string[] ids, bool singlePerson = false)
	{
		// singlePerson(천면인마): 겹쳐 표시하지 않고 대표(첫 id)부터 한 장씩 번갈아 보여준다(표정 변화처럼).
		Group g = new Group { Name = name, BaseId = baseId, Cat = 1, PortraitFirstId = true, Combined = !singlePerson, CycleMembers = singlePerson };
		foreach (string id in ids)
		{
			PersonaCard p = _pack.Find(id);
			if (p != null)
			{
				g.Members.Add(p);
				g.LinesTotal += p.LineCount;
			}
		}
		if (g.Members.Count > 0)
		{
			_groups.Add(g);
		}
	}

	private static string ExistingBase(string id, HashSet<string> allIds)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		string text = id;
		for (int i = 0; i < 3; i++)
		{
			int num = text.LastIndexOf('_');
			if (num <= 0)
			{
				break;
			}
			string text2 = text.Substring(0, num);
			if (text2.Length == 0 || text2 == id)
			{
				break;
			}
			if (allIds.Contains(text2))
			{
				return text2;
			}
			text = text2;
		}
		return null;
	}

	private bool AcceptVariant(PersonaCard p, string baseId)
	{
		// 조활 계열(player_hand=조활의 손…)이나 미공개 이름(？？？)은 기반 인물에 합류.
		// 이름이 무관하면(special402_3 소영향 vs special402 온 부인) 별개 유지.
		if (IsPronounName(p.Name) || IsGenericRole(p.Name))
		{
			return true;
		}
		PersonaCard baseCard = _pack.Find(baseId);
		string baseName = (baseCard != null) ? baseCard.Name : null;
		if (!string.IsNullOrEmpty(baseName) && !string.IsNullOrEmpty(p.Name) && p.Name.Contains(baseName))
		{
			return true;
		}
		return false;
	}

	// 0.59.2 — 분리 id에서 «번호» 추출: 앞 알파부(trainee·daoshi·…)를 덜어 남는 숫부("010"·"215_1"). 남는 게 없으면 id 전체.
	private static string SplitTail(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return id;
		}
		int i = 0;
		while (i < id.Length && ((id[i] >= 'a' && id[i] <= 'z') || id[i] == '_'))
		{
			i++;
		}
		string tail = id.Substring(i);
		return ((tail.Length > 0) ? tail : id);
	}

	private static string TailBase(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		int num = id.LastIndexOf('_');
		if (num <= 0)
		{
			return null;
		}
		string text = id.Substring(0, num);
		if (text.Length == 0 || text == id)
		{
			return null;
		}
		return text;
	}

	private static readonly string[] GenericRoleNames = new string[9] { "소년", "소녀", "노인", "노파", "아이", "사내", "부인", "청년", "장년" };

	private static bool IsGenericRole(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		string text = name.Trim();
		foreach (string genericRoleName in GenericRoleNames)
		{
			if (text == genericRoleName)
			{
				return true;
			}
		}
		return false;
	}

	private Group FindSiblingGroup(Group from, string baseId)
	{
		if (string.IsNullOrEmpty(baseId))
		{
			return null;
		}
		foreach (Group cand in _groups)
		{
			if (cand == from || cand.Solo)
			{
				continue;
			}
			bool named = false;
			foreach (PersonaCard c in cand.Members)
			{
				if (c.Id != null && (c.Id == baseId || c.Id.StartsWith(baseId + "_", StringComparison.Ordinal)) && !IsPronounName(c.Name) && !IsGenericRole(c.Name))
				{
					named = true;
					break;
				}
			}
			if (named)
			{
				return cand;
			}
		}
		return null;
	}

	private static readonly string[] PronounNames = new string[10] { "？？？", "???", "?", "？", "누군가", "아무개", "그 사람", "그녀", "나그네", "알 수 없음" };

	private static bool IsPronounName(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return true;
		}
		string text = name.Trim();
		foreach (string pronounName in PronounNames)
		{
			if (text == pronounName)
			{
				return true;
			}
		}
		foreach (char c in text)
		{
			if (c != '？' && c != '?' && c != '.' && c != '…' && c != '-' && c != '_' && !char.IsWhiteSpace(c))
			{
				return false;
			}
		}
		return true;
	}

	private static bool IsOfficial(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return false;
		}
		foreach (string officialId in OfficialIds)
		{
			if (id == officialId || id.StartsWith(officialId + "_", StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private List<Group> ShownGroups()
	{
		List<Group> list = new List<Group>();
		foreach (Group g in _groups)
		{
			if (_groupFilter != 0 && g.Cat != _groupFilter - 1)
			{
				continue;
			}
			if (!string.IsNullOrEmpty(_filter))
			{
				// 현재 언어 표시명(간체·정체·일본어)으로도 찾는다 — 예전에는 한국어 이름과 enum 이름(弟子甲 등)만 봐서 중국어 검색이 안 됐다.
				bool hit = g.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0
					|| GroupDisplayName(g).IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0;
				if (!hit)
				{
					foreach (PersonaCard m in g.Members)
					{
						if ((m.Id != null && m.Id.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0) || (m.Name != null && m.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0))
						{
							hit = true;
							break;
						}
						string cn;
						if (!string.IsNullOrEmpty(m.Id) && _pack.CnNames.TryGetValue(m.Id, out cn) && !string.IsNullOrEmpty(cn) && cn.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
							break;
						}
						string loc = NameBook.Name(m.Id, TextSource.LangKey(Lang.Cur), null);
						if (!string.IsNullOrEmpty(loc) && loc.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
							break;
						}
						string chName = TextSource.CharacterName(m.Id, string.Empty);
						if (!string.IsNullOrEmpty(chName) && chName.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) >= 0)
						{
							hit = true;
							break;
						}
					}
				}
				if (!hit)
				{
					continue;
				}
			}
			list.Add(g);
		}
		return list;
	}

	// 그룹의 표정 목록 — 전용 폴더 그룹은 PortraitMoods(그 장면에서 지목된 표정)만, 없으면 폴더 전체.
	private List<string> MoodsFor(Group g, string folder)
	{
		if (g != null && g.PortraitUseShared && !string.IsNullOrEmpty(g.PortraitFolderOverride))
		{
			// 학수(아학협): 표정 목록을 공유 아트 설정에서 직접 뽑는다 — 지목 지도 경유 시
			//   nervous2 같은 성인 얼굴 표정이 섞여 들어온다. PortraitMoods가 있으면 그 표정만 유지한다.
			List<string> shared = _portraits.SharedMoodsFor(g.BaseId);
			if (g.PortraitMoods != null && g.PortraitMoods.Count > 0)
			{
				shared = shared.FindAll((string m) => g.PortraitMoods.Contains(m));
			}
			return shared;
		}
		if (g != null && !string.IsNullOrEmpty(g.PortraitFolderOverride) && g.PortraitMoods != null && g.PortraitMoods.Count > 0)
		{
			// Moods()는 파일 이름을 돌려준다(special805|special1 → special2). 표정 이름과 파일 이름을 둘 다 허용한다.
			HashSet<string> allowed = new HashSet<string>(g.PortraitMoods, StringComparer.Ordinal);
			foreach (string pm in g.PortraitMoods)
			{
				allowed.Add(_portraits.SharedFileMood(g.BaseId, pm));
			}
			return _portraits.Moods(folder).FindAll((string m) => allowed.Contains(m));
		}
		if (g != null && !string.IsNullOrEmpty(g.PortraitFolderOverride))
		{
			return _portraits.Moods(folder);
		}
		List<string> moods = _portraits.Moods(folder);
		if (g != null && g.PortraitMoods != null && g.PortraitMoods.Count > 0)
		{
			moods = moods.FindAll((string m) => g.PortraitMoods.Contains(m));
		}
		return moods;
	}

	private string PortraitFor(Group g)
	{
		if (!_portraits.Scanned)
		{
			_portraits.PackRoot = (_pack != null) ? _pack.Root : null; // 0.59.17 — 지목 지도(portraits.txt)가 있는 팩 루트
			_portraits.Diag = delegate(string m)
			{
				Log(m);
				try
				{
					base.Logger.LogInfo((object)m);
				}
				catch
				{
				}
			};
			_portraits.Scan();
		}
		if (g == null || !_portraits.Scanned)
		{
			return null;
		}
		if (!string.IsNullOrEmpty(g.PortraitFolderOverride))
		{
			// 학수(아학협)만 결합 키(folder|id) — Moods/Get이 _sharedAddr(special805|normal → special.png)를 타게 한다.
			//   어린 전용 폴더(幼年)는 bare 폴더 키로: 결합 키면 공유 매핑이 성인 파일로 끌고 가 어린 초상이 사라진다.
			if (g.PortraitUseShared)
			{
				_portraits.LoadSharedArt();
				return g.PortraitFolderOverride + "|" + g.BaseId;
			}
			return g.PortraitFolderOverride;
		}
		if (!g.PortraitResolved || g.PortraitTruthVersion != _portraits.TruthVersion)
		{
			List<string> ids = new List<string>();
			if (g.OfficialKey != null && !ids.Contains(g.OfficialKey))
			{
				ids.Add(g.OfficialKey);
			}
			if (g.BaseId != null && !ids.Contains(g.BaseId))
			{
				ids.Add(g.BaseId);
			}
			List<PersonaCard> sorted = new List<PersonaCard>(g.Members);
			sorted.Sort(delegate(PersonaCard a, PersonaCard b)
			{
				return b.LineCount.CompareTo(a.LineCount);
			});
			foreach (PersonaCard member in sorted)
			{
				if (!ids.Contains(member.Id))
				{
					ids.Add(member.Id);
				}
			}
			g.PortraitFolder = g.PortraitFirstId ? _portraits.ResolveFirst(ids, _pack.CnNames) : _portraits.Resolve(ids, _pack.CnNames);
			g.PortraitResolved = true;
			g.PortraitTruthVersion = _portraits.TruthVersion;
		}
		return g.PortraitFolder;
	}

	private void SelectGroup(Group g)
	{
		if (g == _currentGroup && _current != null)
		{
			return;
		}
		_currentGroup = g;
		_moodFolder = null;
		PersonaCard rep = g.Rep;
		foreach (PersonaCard m in g.Members)
		{
			if (IsOfficial(m.Id))
			{
				rep = m;
				break;
			}
		}
		if (rep == null)
		{
			return; // 대표 카드가 없는 그룹(멤버 0명) — NullReference 방지
		}
		_current = rep;
		if (!_groupMode)
		{
			_history = _sessions.Load(rep.Id);
		}
		LoadNotes(rep);
		BuildSystem();
		_status = ((g.Members.Count > 1) ? L10n.F("st.lines_loaded_merge", _history.Count, g.Members.Count) : L10n.F("st.lines_loaded", _history.Count));
	}

	private static float TextWidth(string s)
	{
		return GUI.skin.label.CalcSize(new GUIContent(s)).x;
	}

	private static string Short(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		s = s.Replace("\r", " ").Replace("\n", " ");
		return (s.Length > 120) ? (s.Substring(0, 120) + "… (로그 참고)") : s;
	}

	private void Log(string s)
	{
		if (!string.IsNullOrEmpty(s))
		{
			_log.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
			if (_log.Count > 60)
			{
				_log.RemoveAt(0);
			}
			_logScroll.y = float.MaxValue;
			try
			{
				base.Logger.LogInfo((object)("· " + s)); // 0.53.5 — 창 로그를 파일(LogOutput.log)에도 미러링
			}
			catch
			{
			}
		}
	}
}
