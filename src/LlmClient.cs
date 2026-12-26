using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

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

	// 원본 응답 JSON을 그대로 돌려 준다 — 도구 호출 판정에 필요. Post(위의 래퍼)가 여기서 답만 뽑는다.
	internal static string PostRaw(string url, string apiKey, string body, int timeoutSec)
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
			string responseJson = streamReader.ReadToEnd();
			return responseJson;
		}
		catch (WebException ex)
		{
			string detail = ex.Message;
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
			if (ex.Response == null) // 0.59.9 — 서버 미실행·오타·시간초과 → 한국어 안내
			{
				throw new Exception(ConnFail(ex, url, timeoutSec) + " 원본: " + detail);
			}
			throw new Exception("API 오류: " + AuthHint(detail, apiKey));
		}
	}
}
