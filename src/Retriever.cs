using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LOMChat;

internal static class Retriever
{
	// 0.60.19 — Stop·조사 배열·Regex를 정적으로 고정: Keywords는 질의마다 불리고 StripParticle은
	//   단어마다 배열을 새로 만들던 것(49원소 × 단어 수)을 없앤다. 대소문자 무시 비교는 HashSet으로 유지.
	private static readonly HashSet<string> StopSet = new HashSet<string>(new string[73]
	{
		"그리고", "그러나", "하지만", "그래서", "저는", "제가", "내가", "너는", "당신", "그것",
		"이것", "어떻게", "무엇", "뭐야", "뭔데", "알려줘", "가르쳐", "해줘", "할까", "인가",
		"이야", "거야", "있어", "없어", "하는", "있는", "것은", "수는", "때문", "대해서",
		"대해", "관해서", "관해", "어떻게", "어디", "언제", "누구", "왜", "좀", "정말",
		"제발", "그냥", "다시", "지금", "이거", "그거", "the", "and", "for", "with",
		"about", "tell", "what", "how", "please",
		"안녕", "잘지내", "지내", "어때", "그랬어", "고마워", "미안", "사랑해", "괜찮아", "보고싶어", "하하", "ㅋㅋ", "ㅎㅎ", "ㅇㅇ", "반가워", "만났어", "뭐하니", "어디야"
	}, StringComparer.OrdinalIgnoreCase);

	// StripParticle용 — 순서가 중요(긴 복합 조사 우선). 원래 로컬 배열과 동일 순서·중복 포함.
	private static readonly string[] Particles =
	{
		"에서는", "으로는", "에게도", "한테도", "부터는", "까지는", "로서는", "이랑은", "에게서", "에서요",
		"이라고", "라고도", "처럼은", "이란", "이나", "이고", "이자", "라도", "마저", "만큼",
		"에서", "에게", "한테", "부터", "까지", "으로", "로서", "에는", "처럼", "보다",
		"이다", "이랑", "에서", "에게", "으로", "와요", "는요", "이에요", "예요",
		"은", "는", "이", "가", "을", "를", "와", "과", "도", "만"
	};

	private static readonly Regex DdgLink = new Regex("<a[^>]*class=['\"]result-link['\"][^>]*href=['\"]([^'\"]+)['\"][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
	private static readonly Regex DdgSnippet = new Regex("<td[^>]*class=['\"]result-snippet['\"][^>]*>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
	private static readonly Regex TagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);
	private static readonly Regex SpaceRegex = new Regex("\\s+", RegexOptions.Compiled);

	static Retriever()
	{
		try
		{
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
		}
		catch
		{
		}
	}

	internal static List<string> Keywords(string text, int max)
	{
		List<string> list = new List<string>();
		if (string.IsNullOrEmpty(text))
		{
			return list;
		}
		StringBuilder stringBuilder = new StringBuilder();
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i <= text.Length; i++)
		{
			char c = ((i >= text.Length) ? ' ' : text[i]);
			if ((c >= '가' && c <= '힣') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || (c >= '一' && c <= '鿿') || c == '_')
			{
				stringBuilder.Append(c);
			}
			else
			{
				if (stringBuilder.Length == 0)
				{
					continue;
				}
				string w = stringBuilder.ToString();
				stringBuilder.Length = 0;
				w = StripParticle(w);
				if (w.Length < 2)
				{
					continue;
				}
				if (!StopSet.Contains(w) && seen.Add(w))
				{
					list.Add(w);
					if (list.Count >= max)
					{
						break;
					}
				}
			}
		}
		return list;
	}

	private static string StripParticle(string w)
	{
		if (string.IsNullOrEmpty(w))
		{
			return w;
		}
		// 0.57.4 — 긴 복합 조사 우선으로 최대 3번 벗긴다(«서생이랑은»→«서생», «결혼생활은»→«결혼생활»). 한 번에 하나씩이라 어미만 지워지고 stem(2자 이상)은 보존된다.
		for (int pass = 0; pass < 3; pass++)
		{
			string best = null;
			for (int i = 0; i < Particles.Length; i++)
			{
				if (w.Length - Particles[i].Length >= 2 && w.EndsWith(Particles[i], StringComparison.Ordinal))
				{
					best = Particles[i];
					break;
				}
			}
			if (best == null)
			{
				break;
			}
			w = w.Substring(0, w.Length - best.Length);
		}
		return w;
	}

	internal static List<string[]> SearchWeb(string query, int max)
	{
		List<string[]> list = null;
		try
		{
			list = Ddg(query, max);
		}
		catch
		{
		}
		if (list == null || list.Count == 0)
		{
			try
			{
				list = Wiki(query, max);
			}
			catch
			{
			}
		}
		return list ?? new List<string[]>();
	}

	private static string HttpGet(string url, int timeoutSec)
	{
		HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(url);
		httpWebRequest.Method = "GET";
		httpWebRequest.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) LOMChat";
		httpWebRequest.Accept = "*/*";
		httpWebRequest.Timeout = Math.Max(5, timeoutSec) * 1000;
		httpWebRequest.ReadWriteTimeout = Math.Max(5, timeoutSec) * 1000;
		using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
		using Stream stream = httpWebResponse.GetResponseStream();
		using StreamReader streamReader = new StreamReader(stream, Encoding.UTF8);
		return streamReader.ReadToEnd();
	}

	private static List<string[]> Ddg(string query, int max)
	{
		List<string[]> list = new List<string[]>();
		string input = HttpGet("https://lite.duckduckgo.com/lite/?q=" + Uri.EscapeDataString(query), 15);
		MatchCollection matchCollection = DdgLink.Matches(input);
		MatchCollection matchCollection2 = DdgSnippet.Matches(input);
		for (int i = 0; i < matchCollection.Count; i++)
		{
			if (list.Count >= max)
			{
				break;
			}
			string value = matchCollection[i].Groups[1].Value;
			string text = Clean(matchCollection[i].Groups[2].Value);
			string text2 = ((i >= matchCollection2.Count) ? string.Empty : Clean(matchCollection2[i].Groups[1].Value));
			if (text.Length != 0)
			{
				if (text2.Length > 220)
				{
					text2 = text2.Substring(0, 220) + "…";
				}
				list.Add(new string[3] { text, text2, value });
			}
		}
		return list;
	}

	private static List<string[]> Wiki(string query, int max)
	{
		List<string[]> list = new List<string[]>();
		string[] array = new string[2] { "ko", "zh" };
		for (int i = 0; i < array.Length; i++)
		{
			string url = "https://" + array[i] + ".wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=" + max + "&srsearch=" + Uri.EscapeDataString(query);
			string s = HttpGet(url, 15);
			object root = Json.Parse(s);
			if (!(Json.Get(root, "query/search") is List<object> list2))
			{
				continue;
			}
			for (int j = 0; j < list2.Count; j++)
			{
				if (list.Count >= max)
				{
					break;
				}
				string str = Json.GetStr(list2[j], "title");
				string text = Clean(Json.GetStr(list2[j], "snippet") ?? string.Empty);
				if (!string.IsNullOrEmpty(str))
				{
					if (text.Length > 220)
					{
						text = text.Substring(0, 220) + "…";
					}
					list.Add(new string[3]
					{
						str,
						text,
						"https://" + array[i] + ".wikipedia.org/wiki/" + Uri.EscapeDataString(str)
					});
				}
			}
			if (list.Count > 0)
			{
				break;
			}
		}
		return list;
	}

	private static string Clean(string html)
	{
		if (string.IsNullOrEmpty(html))
		{
			return string.Empty;
		}
		string text = TagRegex.Replace(html, string.Empty);
		text = text.Replace("&amp;", "&").Replace("&quot;", "\"").Replace("&#x27;", "'")
			.Replace("&#39;", "'")
			.Replace("&lt;", "<")
			.Replace("&gt;", ">")
			.Replace("&nbsp;", " ");
		return SpaceRegex.Replace(text, " ").Trim();
	}
}
