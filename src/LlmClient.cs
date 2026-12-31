using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LOMChat;

internal sealed class LlmClient
{
	internal string BaseUrl = "https://api.openai.com/v1";

	internal string ApiKey = string.Empty;

	internal string Model = "gpt-4o-mini";

	internal double Temperature = 0.8;

	internal int MaxTokens = 600;

	internal int TimeoutSeconds = 60;

	internal string ExtraJson = string.Empty;

	internal string LastNote = string.Empty;

	// 도구 호출(0.53.8) — OpenAI 호환 tools 배열(JSON 텍스트)과 사용 여부. 서버가 거부하면 SendWithTools가 자동으로 끈다.
	internal bool ToolsEnabled;

	internal string ToolsJson = string.Empty;

	internal string Endpoint => Normalize(BaseUrl) + "/chat/completions";

	// 0.60.19 — TLS 1.2는 프로세스 전역이라 요청마다 다시 설정할 필요가 없다(1회).
	static LlmClient()
	{
		try
		{
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
		}
		catch
		{
		}
	}

	internal static string Normalize(string baseUrl)
	{
		string text = (baseUrl ?? string.Empty).Trim();
		if (text.Length == 0)
		{
			text = "http://127.0.0.1:8888/v1";
		}
		if (text.IndexOf("://") < 0)
		{
			text = "http://" + text;
		}
		while (text.EndsWith("/"))
		{
			text = text.Substring(0, text.Length - 1);
		}
		if (text.EndsWith("/chat/completions"))
		{
			text = text.Substring(0, text.Length - "/chat/completions".Length);
		}
		int num = text.IndexOf("://");
		int num2 = text.IndexOf('/', num + 3);
		// 0.60.86 — 제미나이 호스트는 OpenAI 호환 경로가 /v1beta/openai 다. 호스트만 넣으면
		//          /v1 로 보냈다가 404가 난다 (실측). 접미사를 자동 보정한다.
		if (text.IndexOf("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			if (num2 < 0 || string.Equals(text.Substring(num2), "/v1", StringComparison.OrdinalIgnoreCase))
			{
				return text.Substring(0, num2 < 0 ? text.Length : num2) + "/v1beta/openai";
			}
		}
		if (num2 < 0)
		{
			return text + "/v1";
		}
		return text;
	}

	internal static bool IsLocal(string url)
	{
		string text = (url ?? string.Empty).ToLowerInvariant();
		return text.Contains("localhost") || text.Contains("127.0.0.1") || text.Contains("0.0.0.0") || text.Contains("192.168.") || text.Contains("10.0.") || text.Contains("::1");
	}

	// 0.58.15 — 일부 중계/서버가 «사용자가 생성을 멈춤»을 assistant 발화("[Response interrupted by user]")로 저장해 재전송한다.
	// 그건 대사가 아니라 모델이 흉내 내는 문맥 오염 원인이므로 수신·저장·전송 어느 쪽에서도 지운다(세션 json 실측: girl5__…577.json).
	internal static bool IsInterruptMarker(string content)
	{
		string s = (content ?? string.Empty).Trim();
		if (s.Length == 0 || s.Length > 90)
		{
			return false; // 긴 답변은 마커가 아니다(중간에 언급된 것까지 지울 필요는 없다 — CleanReply가 줄 단위로 처리)
		}
		if ((s.StartsWith("[") && s.EndsWith("]")) || (s.StartsWith("【") && s.EndsWith("】")))
		{
			s = s.Substring(1, s.Length - 2).Trim();
		}
		return s.IndexOf("interrupted by user", StringComparison.OrdinalIgnoreCase) >= 0
			|| s == "响应已被用户中断" || s == "響應已被用戶中斷" || s == "ユーザーにより応答が中断されました";
	}

	internal string BuildBody(List<ChatMsg> messages)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("{\"model\":").Append(Json.Str(Model));
		stringBuilder.Append(",\"temperature\":").Append(Temperature.ToString("0.##", CultureInfo.InvariantCulture));
		if (MaxTokens > 0)
		{
			stringBuilder.Append(",\"max_tokens\":").Append(MaxTokens);
		}
		stringBuilder.Append(",\"messages\":[");
		bool firstMsg = true; // 0.58.15 — 중단 마커 메시지를 빼므로 쉼표는 개수(i)가 아니라 실제 출력 여부로 판단
		for (int i = 0; i < messages.Count; i++)
		{
			if (IsInterruptMarker(messages[i].Content)) // 이미 저장된 세션에 마커가 남아 있어도 모델에게 절대 보내지 않는다
			{
				continue;
			}
			if (!firstMsg)
			{
				stringBuilder.Append(',');
			}
			firstMsg = false;
			stringBuilder.Append("{\"role\":").Append(Json.Str(messages[i].Role));
			stringBuilder.Append(",\"content\":").Append(Json.Str(messages[i].Content ?? string.Empty));
			if (!string.IsNullOrEmpty(messages[i].ToolCallsJson))
			{
				stringBuilder.Append(",\"tool_calls\":").Append(messages[i].ToolCallsJson);
			}
			if (!string.IsNullOrEmpty(messages[i].ToolCallId))
			{
				stringBuilder.Append(",\"tool_call_id\":").Append(Json.Str(messages[i].ToolCallId));
			}
			stringBuilder.Append('}');
		}
		stringBuilder.Append("]");
		if (ToolsEnabled && !string.IsNullOrEmpty(ToolsJson))
		{
			stringBuilder.Append(",\"tools\":").Append(ToolsJson);
		}
		string text = (ExtraJson ?? string.Empty).Trim();
		while (text.EndsWith(","))
		{
			text = text.Substring(0, text.Length - 1).TrimEnd();
		}
		if (text.Length >= 2 && text[0] == '{' && text[text.Length - 1] == '}')
		{
			text = text.Substring(1, text.Length - 2).Trim();
		}
		if (text.Length > 0)
		{
			stringBuilder.Append(',').Append(text);
		}
		stringBuilder.Append('}');
		return stringBuilder.ToString();
	}

	internal static string ExtractContent(string responseJson)
	{
		object root = Json.Parse(responseJson);
		string str = Json.GetStr(root, "choices/0/message/content");
		string str2 = Json.GetStr(root, "choices/0/finish_reason");
		if (!string.IsNullOrEmpty(str))
		{
			return str;
		}
		if (Json.Get(root, "choices/0/message/content") is List<object> list)
		{
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < list.Count; i++)
			{
				string text = Json.GetStr(list[i], "text");
				if (text == null)
				{
					text = list[i] as string;
				}
				if (!string.IsNullOrEmpty(text))
				{
					stringBuilder.Append(text);
				}
			}
			if (stringBuilder.Length > 0)
			{
				return stringBuilder.ToString();
			}
		}
		string str3 = Json.GetStr(root, "choices/0/message/reasoning_content");
		if (string.IsNullOrEmpty(str3))
		{
			str3 = Json.GetStr(root, "choices/0/message/reasoning");
		}
		if (!string.IsNullOrEmpty(str3))
		{
			throw new Exception("모델이 '생각'만 하고 답을 비웠습니다(추론 모드). MaxTokens 를 1200 이상으로 올리거나, ExtraJson 으로 추론을 끄세요 (예: \"chat_template_kwargs\": {\"enable_thinking\": false}). 생각 길이 " + str3.Length + "자");
		}
		if (str2 == "length")
		{
			throw new Exception("MaxTokens 한도에서 잘렸습니다(finish_reason=length). MaxTokens 를 올려 주세요.");
		}
		string text2 = Json.GetStr(root, "error/message");
		if (string.IsNullOrEmpty(text2))
		{
			text2 = Json.GetStr(root, "message");
		}
		if (string.IsNullOrEmpty(text2))
		{
			text2 = ((responseJson == null || responseJson.Length <= 400) ? responseJson : responseJson.Substring(0, 400));
		}
		throw new Exception("모델 응답에 답변이 없습니다: " + (text2 ?? "(빈 응답)"));
	}

	internal string Send(List<ChatMsg> messages)
	{
		string endpoint = Endpoint;
		if (string.IsNullOrEmpty(ApiKey) && !IsLocal(endpoint))
		{
			throw new Exception("API 키가 비었습니다. 로컬 서버가 아니면 [Api] ApiKey 를 채워주세요. (지금 대상: " + endpoint + ")");
		}
		string body = BuildBody(messages);
		try
		{
			return Post(endpoint, ApiKey, body, TimeoutSeconds);
		}
		catch (Exception ex)
		{
			if (string.IsNullOrEmpty(ExtraJson) || !LooksUnsupported(ex.Message))
			{
				throw;
			}
			string extraJson = ExtraJson;
			ExtraJson = string.Empty;
			LastNote = "서버가 추가 JSON 을 받지 않아 빼고 다시 보냈습니다";
			try
			{
				return Post(endpoint, ApiKey, BuildBody(messages), TimeoutSeconds);
			}
			finally
			{
				ExtraJson = extraJson;
			}
		}
	}

	internal static string[] ListModels(string baseUrl, string apiKey, int timeoutSec)
	{
		string requestUriString = Normalize(baseUrl) + "/models";
		HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(requestUriString);
		httpWebRequest.Method = "GET";
		httpWebRequest.Accept = "application/json";
		if (!string.IsNullOrEmpty(apiKey))
		{
			httpWebRequest.Headers["Authorization"] = "Bearer " + apiKey;
		}
		httpWebRequest.Timeout = Math.Max(5, timeoutSec) * 1000;
		httpWebRequest.ReadWriteTimeout = Math.Max(5, timeoutSec) * 1000;
		try
		{
			using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
			using Stream stream = httpWebResponse.GetResponseStream();
			using StreamReader streamReader = new StreamReader(stream, Encoding.UTF8);
			string text = streamReader.ReadToEnd();
			object root = Json.Parse(text);
			List<object> list = Json.Get(root, "data") as List<object>;
			List<string> list2 = new List<string>();
			if (list != null)
			{
				for (int i = 0; i < list.Count; i++)
				{
					string str = Json.GetStr(list[i], "id");
					if (!string.IsNullOrEmpty(str))
					{
						list2.Add(str);
					}
				}
			}
			if (list2.Count == 0 && Json.Get(root, "models") is List<object> list3)
			{
				for (int j = 0; j < list3.Count; j++)
				{
					string text2 = Json.GetStr(list3[j], "id") ?? Json.GetStr(list3[j], "name") ?? (list3[j] as string);
					if (!string.IsNullOrEmpty(text2))
					{
						list2.Add(text2);
					}
				}
			}
			if (list2.Count == 0)
			{
				throw new Exception("모델 목록이 비었습니다: " + ((text.Length <= 200) ? text : text.Substring(0, 200)));
			}
			return list2.ToArray();
		}
		catch (WebException ex)
		{
			string detail = ex.Message;
			try
			{
				if (ex.Response != null)
				{
					using Stream stream2 = ex.Response.GetResponseStream();
					using StreamReader streamReader2 = new StreamReader(stream2, Encoding.UTF8);
					string text3 = streamReader2.ReadToEnd();
					if (!string.IsNullOrEmpty(text3))
					{
						detail = ((text3.Length <= 200) ? text3 : text3.Substring(0, 200));
					}
				}
			}
			catch
			{
			}
			if (ex.Response == null) // 0.59.9 — 연결 실패·시간초과 → 한국어 안내
			{
				throw new Exception("/models 실패: " + ConnFail(ex, requestUriString, timeoutSec) + " 원본: " + detail);
			}
			throw new Exception("/models 실패: " + AuthHint(detail, apiKey));
		}
	}

	internal static bool LooksUnsupported(string msg)
	{
		string text = (msg ?? string.Empty).ToLowerInvariant();
		return text.Contains("unknown") || text.Contains("unsupported") || text.Contains("unrecognized") || text.Contains("invalid_request") || text.Contains("invalid request") || text.Contains("extra fields") || text.Contains("chat_template");
	}

	internal static string AuthHint(string detail, string apiKey)
	{
		string text = detail ?? string.Empty;
		string text2 = text.ToLowerInvariant();
		if (!text2.Contains("not authenticated") && !text2.Contains("authentication") && !text2.Contains("unauthorized") && !text2.Contains("invalid api key") && !text2.Contains("invalid_api_key") && !text2.Contains("401") && !text2.Contains("api key"))
		{
			return text;
		}
		if (string.IsNullOrEmpty(apiKey))
		{
			return text + " — 이 서버는 API 키를 요구합니다. Unsloth Studio 라면 [Settings → API] 의 sk-unsloth-… 키를 복사해 API Key 칸에 넣으세요(또는 Studio 설정에서 키 없는 접근을 허용).";
		}
		return text + " — 키가 서버가 기대하는 값과 다릅니다. Studio 의 [Settings → API] 키를 다시 복사해 보세요.";
	}

	// 0.59.9 — «연결 실패·시간초과» 한국어 안내: 누구나 자기 로컬 서버(llama.cpp·LM Studio·Ollama 등)나 API에
	//   쉽게 붙도록 — 상태바에는 앞부분만(Short 120자), 로그에는 전체가 남는다.
	private static string ConnFail(WebException ex, string url, int timeoutSec)
	{
		if (ex.Status == WebExceptionStatus.Timeout)
		{
			return "AI 서버 응답 시간 초과(" + timeoutSec + "초) — 서버가 바쁘거나 모델을 로딩 중일 수 있습니다. 잠시 후 다시 시도하세요. (" + url + ")";
		}
		return "AI 서버에 연결할 수 없습니다 (" + url + ") — ① AI 서버(llama.cpp·LM Studio·Ollama·koboldcpp 등)가 실행 중인지 ② [Api] BaseUrl·Model 이름이 서버가 서빙하는 것과 같은지 확인하세요. [연결 테스트] 버튼으로 진단할 수 있습니다.";
	}

	internal static string Post(string url, string apiKey, string body, int timeoutSec)
	{
		return ExtractContent(PostRaw(url, apiKey, body, timeoutSec));
	}

	// 도구 호출 루프(0.53.8) — 모델이 tool_calls를 반환하면 runner로 로컬에서 실행해 결과를 넘기고 답을 다시 받는다.
	// runner(도구 이름, arguments JSON) → 결과 텍스트. 서버가 tools 자체를 거부하면 조용히 일반 Send로 바꾼다.
	internal string SendWithTools(List<ChatMsg> messages, Func<string, string, string> runner)
	{
		if (!ToolsEnabled || string.IsNullOrEmpty(ToolsJson) || runner == null)
		{
			return Send(messages);
		}
		string endpoint = Endpoint;
		if (string.IsNullOrEmpty(ApiKey) && !IsLocal(endpoint))
		{
			throw new Exception("API 키가 비었습니다. 로컬 서버가 아니면 [Api] ApiKey 를 채워주세요. (지금 대상: " + endpoint + ")");
		}
		List<ChatMsg> msgs = new List<ChatMsg>(messages);
		for (int round = 0; round < 3; round++)
		{
			string responseJson;
			try
			{
				responseJson = PostRaw(endpoint, ApiKey, BuildBody(msgs), TimeoutSeconds);
			}
			catch (Exception ex)
			{
				string m = ex.Message ?? string.Empty;
				if (LooksUnsupported(m) || m.ToLowerInvariant().Contains("tool"))
				{
					ToolsEnabled = false;
					LastNote = "서버가 도구 호출(tools)을 받지 않아 빼고 일반 요청으로 다시 보냈습니다";
					return Send(messages);
				}
				throw;
			}
			List<object> calls = ExtractToolCalls(responseJson);
			if (calls == null || calls.Count == 0)
			{
				return ExtractContent(responseJson);
			}
			object root = Json.Parse(responseJson);
			string asstContent = Json.GetStr(root, "choices/0/message/content") ?? string.Empty;
			msgs.Add(new ChatMsg("assistant", asstContent)
			{
				ToolCallsJson = SerializeToolCalls(calls)
			});
			for (int i = 0; i < calls.Count && i < 4; i++)
			{
				string callId = Json.GetStr(calls[i], "id") ?? ("call_" + i);
				string name = Json.GetStr(calls[i], "function/name") ?? Json.GetStr(calls[i], "name") ?? string.Empty;
				string args = Json.GetStr(calls[i], "function/arguments") ?? "{}";
				string result;
				try
				{
					result = runner(name, args) ?? string.Empty;
				}
				catch (Exception rex)
				{
					result = "{\"error\":" + Json.Str(rex.Message) + "}";
				}
				msgs.Add(new ChatMsg("tool", result)
				{
					ToolCallId = callId
				});
			}
		}
		// 호출 한도 초과 — tools 없이 한 번 더 보내 최종 답을 받아 낸다(이 클라이언트는 요청마다 새로 만들어지므로 영구 오프 안전).
		ToolsEnabled = false;
		LastNote = "도구 호출 한도를 넘어 마지막 조회는 생략하고 답을 받았습니다";
		return ExtractContent(PostRaw(endpoint, ApiKey, BuildBody(msgs), TimeoutSeconds));
	}

	private static List<object> ExtractToolCalls(string responseJson)
	{
		object root = Json.Parse(responseJson);
		if (root == null)
		{
			return null;
		}
		return Json.Get(root, "choices/0/message/tool_calls") as List<object>;
	}

	// tool_calls 배열을 재직렬화 — 회신 메시지의 assistant.tool_calls에 그대로 넣어야 서버가 tool 결과를 받아 들인다.
	private static string SerializeToolCalls(List<object> calls)
	{
		StringBuilder sb = new StringBuilder("[");
		for (int i = 0; i < calls.Count && i < 4; i++)
		{
			if (i > 0)
			{
				sb.Append(',');
			}
			string callId = Json.GetStr(calls[i], "id") ?? ("call_" + i);
			string name = Json.GetStr(calls[i], "function/name") ?? Json.GetStr(calls[i], "name") ?? string.Empty;
			string args = Json.GetStr(calls[i], "function/arguments") ?? "{}";
			sb.Append("{\"id\":").Append(Json.Str(callId))
				.Append(",\"type\":\"function\",\"function\":{\"name\":").Append(Json.Str(name))
				.Append(",\"arguments\":").Append(Json.Str(args)).Append("}}");
		}
		sb.Append(']');
		return sb.ToString();
	}

	// ── 무료 티어 속도 제한(제미나이) — 분당 요청 수·입력 토큰 수를 클라이언트에서 먼저 맞춘다.
	//   서버가 429로 알려주기 전에 기다려 두면 끊김·복구 빈도가 준다. 429가 오면 서버 지정 대기 후 재시도한다.
	private struct RateHit
	{
		public string Model;
		public int Tokens;
	}

	private static readonly object _rateLock = new object();

	private static readonly List<KeyValuePair<DateTime, RateHit>> _rateHits = new List<KeyValuePair<DateTime, RateHit>>();

	// 일일 사용량(RPD) — 날짜별·모델별 요청 수. 재시작해도 유지되게 파일에 저장한다.
	private static readonly Dictionary<string, int> _dailyUsage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static bool _dailyUsageLoaded;

	private static string DailyUsagePath()
	{
		try
		{
			return Path.Combine(BepInEx.Paths.ConfigPath, "LOMChat", "gemini_usage.txt");
		}
		catch
		{
			return Path.Combine(Path.GetTempPath(), "LOMChat_gemini_usage.txt");
		}
	}

	private static void LoadDailyUsage()
	{
		if (_dailyUsageLoaded)
		{
			return;
		}
		_dailyUsageLoaded = true;
		try
		{
			string path = DailyUsagePath();
			if (!File.Exists(path))
			{
				return;
			}
			foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
			{
				string[] parts = line.Split('\t');
				int n;
				if (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
				{
					_dailyUsage[parts[0] + "|" + parts[1]] = n;
				}
			}
		}
		catch
		{
		}
	}

	private static void SaveDailyUsage()
	{
		try
		{
			string path = DailyUsagePath();
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			StringBuilder sb = new StringBuilder();
			foreach (KeyValuePair<string, int> kv in _dailyUsage)
			{
				sb.Append(kv.Key).Append('\t').Append(kv.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
			}
			File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
		}
		catch
		{
		}
	}

	private static void RecordDailyUse(string model)
	{
		if (string.IsNullOrEmpty(model))
		{
			return;
		}
		LoadDailyUsage();
		string key = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + model;
		int n;
		_dailyUsage.TryGetValue(key, out n);
		_dailyUsage[key] = n + 1;
		SaveDailyUsage();
	}

	private static int DailyUse(string model)
	{
		LoadDailyUsage();
		int n;
		return _dailyUsage.TryGetValue(DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + model, out n) ? n : 0;
	}

	// 헤더 표시용: 오늘 쓴 요청 수(제미나이 스로틀 기록 기준).
	internal static int DailyUseFor(string model)
	{
		return DailyUse(model);
	}

	// 모델 컨텍스트 한도(토큰). 제미나이 채팅 1M · Gemma 4 256K · 판정 262K.
	internal static int ContextLimitFor(string model)
	{
		string m = (model ?? string.Empty).ToLowerInvariant();
		if (m.Contains("gemma-4-") || m.Contains("decision"))
		{
			return 262144;
		}
		if (m.Contains("generativelanguage") || m.Contains("gemini") || m.Contains("gemma"))
		{
			return 1048576;
		}
		return 0;
	}

	internal struct ModelUsage
	{
		public string Model;
		public int RpmLimit;
		public int TpmLimit;
		public int RpdLimit;
		public int UsedThisMinute;
		public long TokensThisMinute;
		public int UsedToday;
	}

	// 무료 티어 채팅 모델(별칭 포함) — AI 설정 사용량 표시·복구·체크가 공유한다.
	// 채팅용 13개(free-gpu-api docs/GEMINI.ko.md 2026-12-31). 판정·전사 모델 제외.
	internal static readonly string[] GeminiChatModels = new string[]
	{
		"gemini-flash-lite-latest", "gemini-3.1-flash-lite", "gemini-3.1-flash-lite-preview",
		"gemini-2.5-flash", "gemini-3.5-flash-lite", "gemma-4-31b-it",
		"gemini-3-flash-preview", "gemini-3.5-flash", "gemma-4-26b-a4b-it",
		"gemini-3.8-flash", "gemini-3.6-flash", "gemini-helium", "gemini-4-hydrogen"
	};

	private static int GeminiRpdLimit(string model)
	{
		string m = (model ?? string.Empty).ToLowerInvariant();
		if (m.Contains("gemma-4-")) { return 14400; } // 31b·26b 모두 14,400
		if (m.Contains("decision")) { return 10000; }
		if (m.Contains("transcribe")) { return 300; }
		if (m.Contains("flash-lite")) { return 500; } // 계정 연동(별칭 포함)
		if (m.Contains("gemini-2.5-flash")) { return 20; }
		if (m.Contains("flash") || m.Contains("helium") || m.Contains("hydrogen")) { return 20; }
		return 20;
	}

	// 헤더 표시용: 모델 일일 한도(제미나이 무료 티어). 0 = 해당 없음.
	internal static int GeminiRpdLimitFor(string model)
	{
		return GeminiRpdLimit(model);
	}

	// 모델별 사용량 스냅샷(지난 1분·오늘) — AI 설정 탭 표시용.
	internal static List<ModelUsage> GeminiUsage()
	{
		List<ModelUsage> list = new List<ModelUsage>();
		foreach (string model in GeminiChatModels)
		{
			int rpm, tpm;
			GeminiLimits(model, out rpm, out tpm);
			ModelUsage u = new ModelUsage();
			u.Model = model;
			u.RpmLimit = rpm;
			u.TpmLimit = tpm;
			u.RpdLimit = GeminiRpdLimit(model);
			u.UsedToday = DailyUse(model);
			lock (_rateLock)
			{
				DateTime cutoff = DateTime.UtcNow.AddSeconds(-60);
				foreach (KeyValuePair<DateTime, RateHit> h in _rateHits)
				{
					if (h.Key >= cutoff && string.Equals(h.Value.Model, model, StringComparison.OrdinalIgnoreCase))
					{
						u.UsedThisMinute++;
						u.TokensThisMinute += h.Value.Tokens;
					}
				}
			}
			list.Add(u);
		}
		return list;
	}

	private static bool IsGeminiUrl(string url)
	{
		return !string.IsNullOrEmpty(url) && url.IndexOf("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) >= 0;
	}

	private static void GeminiLimits(string model, out int rpm, out int tpm)
	{
		// free-gpu-api docs/GEMINI.ko.md 2026-12-31 표(16개 등록: 채팅 13 + 판정 2 + 전사 1).
		string m = (model ?? string.Empty).ToLowerInvariant();
		if (m.Contains("gemma-4-"))
		{
			rpm = 30; tpm = 16000; return; // 31b·26b 모두(컨텍스트 256K, 입력 분당 16K뿐)
		}
		if (m.Contains("decision"))
		{
			rpm = 200; tpm = 50000; return;
		}
		if (m.Contains("transcribe"))
		{
			rpm = 30; tpm = 100000; return;
		}
		if (m.Contains("flash-lite"))
		{
			rpm = 15; tpm = 250000; return; // 계정 연동(별칭 포함)
		}
		if (m.Contains("gemini-2.5-flash"))
		{
			rpm = 5; tpm = 250000; return;
		}
		if (m.Contains("flash"))
		{
			rpm = 5; tpm = 250000; return; // gemini-3.8/3.6/3/3.5-flash · helium · hydrogen
		}
		rpm = 10; tpm = 250000;
	}

	private static string ModelFromBody(string body)
	{
		Match mm = Regex.Match(body ?? string.Empty, "\"model\"\\s*:\\s*\"([^\"]+)\"");
		return mm.Success ? mm.Groups[1].Value : string.Empty;
	}

	// 입력 토큰 추정 — 한자·한글은 문자당 토큰이 많아 보수적으로(문자×0.6) 잡는다. 429 재시도가 안전망이다.
	private static int EstimateInputTokens(string body)
	{
		return (int)Math.Ceiling((body ?? string.Empty).Length * 0.6) + 8;
	}

	private static void RateLimitWait(string url, string model, int estTokens)
	{
		if (!IsGeminiUrl(url))
		{
			return;
		}
		int rpm, tpm;
		GeminiLimits(model, out rpm, out tpm);
		DateTime deadline = DateTime.UtcNow.AddSeconds(65);
		while (true)
		{
			lock (_rateLock)
			{
				DateTime cutoff = DateTime.UtcNow.AddSeconds(-60);
				_rateHits.RemoveAll((KeyValuePair<DateTime, RateHit> h) => h.Key < cutoff);
				int count = 0;
				long toks = 0;
				foreach (KeyValuePair<DateTime, RateHit> h in _rateHits)
				{
					if (string.Equals(h.Value.Model, model, StringComparison.OrdinalIgnoreCase))
					{
						count++;
						toks += h.Value.Tokens;
					}
				}
				if (count < rpm && toks + estTokens <= tpm)
				{
					_rateHits.Add(new KeyValuePair<DateTime, RateHit>(DateTime.UtcNow, new RateHit { Model = model, Tokens = estTokens }));
					RecordDailyUse(model);
					return;
				}
			}
			if (DateTime.UtcNow > deadline)
			{
				return; // 한 분이 지나도 못 맞추면 서버 판정에 맡긴다(429 재시도가 처리).
			}
			Thread.Sleep(250);
		}
	}

	// 429 응답에서 "Please retry in X.XXXs" 대기 시간을 뽑는다. 없으면 Retry-After 헤더를 본다.
	private static double RetryDelaySeconds(WebException ex, string detail)
	{
		Match mm = Regex.Match(detail ?? string.Empty, "retry in\\s*([0-9.]+)\\s*s", RegexOptions.IgnoreCase);
		if (mm.Success)
		{
			double d;
			if (double.TryParse(mm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
			{
				return Math.Min(60.0, Math.Max(0.5, d + 0.3));
			}
		}
		try
		{
			string ra = ex.Response != null ? ex.Response.Headers["Retry-After"] : null;
			double s;
			if (!string.IsNullOrEmpty(ra) && double.TryParse(ra, NumberStyles.Float, CultureInfo.InvariantCulture, out s))
			{
				return Math.Min(60.0, Math.Max(0.5, s + 0.3));
			}
		}
		catch
		{
		}
		return 2.5; // 못 읽으면 짧게 대기 후 재시도
	}

	// 원본 응답 JSON을 그대로 돌려 준다 — 도구 호출 판정에 필요. Post(위의 래퍼)가 여기서 답만 뽑는다.
	internal static string PostRaw(string url, string apiKey, string body, int timeoutSec)
	{
		RateLimitWait(url, ModelFromBody(body), EstimateInputTokens(body));
		for (int attempt = 0; attempt < 3; attempt++)
		{
			HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(url);
			httpWebRequest.Method = "POST";
			httpWebRequest.ContentType = "application/json";
			httpWebRequest.Accept = "application/json";
			if (!string.IsNullOrEmpty(apiKey))
			{
				httpWebRequest.Headers["Authorization"] = "Bearer " + apiKey;
			}
			httpWebRequest.Timeout = Math.Max(5, timeoutSec) * 1000;
			httpWebRequest.ReadWriteTimeout = Math.Max(5, timeoutSec) * 1000;
			byte[] bytes = Encoding.UTF8.GetBytes(body);
			httpWebRequest.ContentLength = bytes.Length;
			using (Stream stream = httpWebRequest.GetRequestStream())
			{
				stream.Write(bytes, 0, bytes.Length);
			}
			try
			{
				using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
				using Stream stream2 = httpWebResponse.GetResponseStream();
				using StreamReader streamReader = new StreamReader(stream2, Encoding.UTF8);
				return streamReader.ReadToEnd();
			}
			catch (WebException ex)
			{
				string detail = ex.Message;
				HttpWebResponse resp = ex.Response as HttpWebResponse;
				try
				{
					if (ex.Response != null)
					{
						using Stream stream3 = ex.Response.GetResponseStream();
						using StreamReader streamReader2 = new StreamReader(stream3, Encoding.UTF8);
						string text = streamReader2.ReadToEnd();
						object root = Json.Parse(text);
						string str = Json.GetStr(root, "error/message");
						if (!string.IsNullOrEmpty(str))
						{
							detail = str;
						}
						else if (!string.IsNullOrEmpty(text))
						{
							detail = ((text.Length <= 300) ? text : text.Substring(0, 300));
						}
					}
				}
				catch
				{
				}
				// 429 속도 제한 — 서버가 알려준 대기 시간만큼 쉬고 다시 보낸다(최대 2회 재시도).
				if (resp != null && resp.StatusCode == (HttpStatusCode)429 && attempt < 2)
				{
					Thread.Sleep((int)(RetryDelaySeconds(ex, detail) * 1000));
					continue;
				}
				if (ex.Response == null) // 0.59.9 — 서버 미실행·오타·시간초과 → 한국어 안내
				{
					throw new Exception(ConnFail(ex, url, timeoutSec) + " 원본: " + detail);
				}
				if (resp != null && resp.StatusCode == (HttpStatusCode)429)
				{
					throw new Exception("무료 티어 속도 제한(429) — 분당 요청·입력 토큰 한도를 넘겼습니다. 잠시 후 다시 시도하세요. 원본: " + detail);
				}
				throw new Exception("API 오류: " + AuthHint(detail, apiKey));
			}
		}
		throw new Exception("API 오류: 재시도 횟수를 초과했습니다.");
	}
}
