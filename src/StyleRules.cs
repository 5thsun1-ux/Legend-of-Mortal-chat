using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LOMChat;

// [말투] 규칙 블록(0.53.8) — 커피 애드온 StyleGuard.cs의 이식.
// 위 «말투 참고용 공식 대사»로 이미 그 언어로 깔린 예시에서 자칭·호칭·문장 끝을 통계로 뽑아
// «참고»가 아니라 «규칙»으로 못 박는다(예: 한국답지 않은 사극체 어미 방지).
// 커피판은 한국어 하드코딩이었지만 여기서는 지금 언어의 후보표만 쓴다 — 예시도 그 언어이므로 생성 문장도 그 언어.
internal static class StyleRules
{
	// 자칭 후보(언어별). 유효 조사가 붙은 형태를 우선 놓는다.
	// 0.60.12 — «본매»(우소매 자칭, 원문 전량에서 압도적) 후보표에 없어 자칭 규칙에서 빠져 채팅·교정 모두 어긋나던 것.
	private static readonly string[] SelvesKo = new string[7] { "본매", "소녀", "이 몸", "본좌", "저", "나", "짐" };

	private static readonly string[][] SelfSeenKo = new string[7][]
	{
		new string[4] { "본매는", "본매가", "본매의", "본매를" },
		new string[4] { "소녀는", "소녀가", "소녀의", "소녀를" },
		new string[4] { "이 몸은", "이 몸이", "이 몸의", "이 몸을" },
		new string[4] { "본좌는", "본좌가", "본좌의", "본좌를" },
		new string[4] { "저는", "제가", "저의", "저를" },
		new string[4] { "나는", "내가", "나의", "내 " },
		new string[4] { "짐은", "짐이", "짐의", "짐을" }
	};

	private static readonly string[] SelvesZhCn = new string[18] { "本宫", "臣妾", "灵丫", "本梅", "小梅", "本姑娘", "小女子", "本座", "为师", "侄女", "唐某", "本大侠", "本师兄", "妾身", "裳儿", "姊", "弟子", "我" };

	private static readonly string[] SelvesZhTw = new string[18] { "本宮", "臣妾", "靈丫", "本梅", "小梅", "本姑娘", "小女子", "本座", "為師", "姪女", "唐某", "本大俠", "本師兄", "妾身", "裳兒", "姊", "弟子", "我" };

	private static readonly string[] SelvesJa = new string[19] { "本宮", "臣妾", "霊丫", "本梅", "小梅", "本姑娘", "小女子", "本座", "為師", "唐某", "本大俠", "本師兄", "妾身", "裳児", "わたくし", "あたし", "姉", "弟子", "私" };

	// 조활(주인공)을 부르는 말 후보 — 런타임에 해결된 주인공 이름이 맨 앞에 추가된다.
	private static readonly string[] AddrKo = new string[12] { "조 사형", "조 사매", "사형", "사매", "조 랑", "조활", "이 녀석", "그대", "당신", "너", "소년", "공자" };

	private static readonly string[] AddrZhCn = new string[17] { "师兄", "师弟", "赵郎", "郎君", "夫君", "弟弟", "臭弟", "笨弟弟", "阿活", "掌派人", "赵公子", "赵兄弟", "赵少侠", "赵大侠", "哥哥", "赵哥哥", "你" };

	private static readonly string[] AddrZhTw = new string[17] { "師兄", "師弟", "趙郎", "郎君", "夫君", "弟弟", "臭弟", "笨弟弟", "阿活", "掌派人", "趙公子", "趙兄弟", "趙少俠", "趙大俠", "哥哥", "趙哥哥", "你" };

	private static readonly string[] AddrJa = new string[18] { "師兄", "師弟", "趙郎", "郎君", "夫君", "弟", "野郎", "阿活", "掌派人", "趙公子", "趙兄弟", "趙少侠", "趙大侠", "お兄様", "趙お兄様", "兄様", "あんた", "あなた" };

	// 예시에 없는 사극체 어미 금지 목록 — 한국어만(하오체/해라체는 이 게임 한국어 텍스트에 없다).
	private static readonly string[] BannedKo = new string[10] { "하오", "하구려", "하오니", "구려", "주마", "두어라", "하라", "느냐", "이었소", "셈이오" };

	// 예시(그 언어로 렌더된 대사 문자열) → [말투] 블록. 재료가 적으면 빈 문자열.
	internal static string Build(List<string> examples, string playerName)
	{
		if (examples == null || examples.Count < 5)
		{
			return string.Empty;
		}
		string haystack = string.Join(" ", examples.ToArray());
		StringBuilder sb = new StringBuilder();
		sb.Append(L10n.T("pb.style_hdr"));
		string self = PickSelf(haystack);
		if (!string.IsNullOrEmpty(self))
		{
			sb.Append(L10n.F("pb.style_self", self));
		}
		List<string> addrs = PickAddresses(haystack, playerName);
		if (addrs.Count > 0)
		{
			sb.Append(L10n.F("pb.style_addr", playerName ?? string.Empty, string.Join(", ", addrs.ToArray())));
		}
		List<string> ends = PickEndings(examples);
		if (ends.Count > 0)
		{
			sb.Append(L10n.F("pb.style_end", string.Join(" / ", ends.ToArray())));
			sb.Append(L10n.T("pb.style_end2"));
		}
		string ban = PickBanned(haystack);
		if (!string.IsNullOrEmpty(ban))
		{
			sb.Append(ban);
		}
		sb.Append(L10n.T("pb.style_use"));
		return sb.ToString();
	}

	private static string PickSelf(string haystack)
	{
		if (Lang.Cur == Lang.Ko)
		{
			string best = null;
			int bestN = 0;
			for (int i = 0; i < SelvesKo.Length; i++)
			{
				int n = 0;
				for (int j = 0; j < SelfSeenKo[i].Length; j++)
				{
					n += CountBounded(haystack, SelfSeenKo[i][j]);
				}
				n += CountBounded(haystack, SelvesKo[i] + " ") / 2;
				// 0.60.12 — 보편 대명사(저/나)는 가중치 절반 — «내 …» 소유 관형이 «나»를 부풀려
				//          인물의 고유 자칭(우소매 «본매» 531회 — 나 307회)을 묻어버리던 것(사용자 지적).
				if (SelvesKo[i] == "저" || SelvesKo[i] == "나")
				{
					n /= 2;
				}
				if (n > bestN)
				{
					bestN = n;
					best = SelvesKo[i];
				}
			}
			return best;
		}
		string[] list = SelfList();
		string best2 = null;
		int bestN2 = 0;
		for (int i = 0; i < list.Length; i++)
		{
			int n = Count(haystack, list[i]);
			if (n > bestN2)
			{
				bestN2 = n;
				best2 = list[i];
			}
		}
		return bestN2 >= 2 ? best2 : null;
	}

	private static string[] SelfList()
	{
		switch (Lang.Cur)
		{
		case Lang.ZhCn:
			return SelvesZhCn;
		case Lang.ZhTw:
			return SelvesZhTw;
		case Lang.Ja:
			return SelvesJa;
		default:
			return new string[0];
		}
	}

	private static List<string> PickAddresses(string haystack, string playerName)
	{
		List<string> cands = new List<string>();
		if (!string.IsNullOrEmpty(playerName))
		{
			cands.Add(playerName);
		}
		switch (Lang.Cur)
		{
		case Lang.ZhCn:
			cands.AddRange(AddrZhCn);
			break;
		case Lang.ZhTw:
			cands.AddRange(AddrZhTw);
			break;
		case Lang.Ja:
			cands.AddRange(AddrJa);
			break;
		default:
			cands.AddRange(AddrKo);
			break;
		}
		List<string> found = new List<string>();
		for (int i = 0; i < cands.Count && found.Count < 5; i++)
		{
			if (!found.Contains(cands[i]) && Count(haystack, cands[i]) >= 1)
			{
				found.Add(cands[i]);
			}
		}
		return found;
	}

	private static List<string> PickEndings(List<string> examples)
	{
		Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
		for (int i = 0; i < examples.Count; i++)
		{
			string e = Ending(examples[i]);
			if (e != null)
			{
				counts[e] = (counts.ContainsKey(e) ? counts[e] : 0) + 1;
			}
		}
		return (from kv in counts
			orderby kv.Value descending
			select kv.Key).Take(4).ToList();
	}

	private static string Ending(string line)
	{
		string text = (line ?? string.Empty).Trim();
		if (text.Length < 3)
		{
			return null;
		}
		text = text.TrimEnd('”', '"', '\'', '」', '』', '”', '.', '!', '?', '…', ' ');
		int cut = text.LastIndexOfAny(new char[8] { '.', '!', '?', '。', '！', '？', '…', ' ' });
		if (cut >= 0 && cut + 1 < text.Length)
		{
			text = text.Substring(cut + 1);
		}
		if (text.Length < 2 || text.Length > 12)
		{
			return null;
		}
		return "…" + text;
	}

	private static string PickBanned(string haystack)
	{
		if (Lang.Cur != Lang.Ko)
		{
			return string.Empty; // 사극체 금지 판정은 한국어 텍스트 특유의 규칙(하오체·해라체는 이 게임 대사에 없음).
		}
		List<string> list = new List<string>();
		for (int i = 0; i < BannedKo.Length && list.Count < 4; i++)
		{
			string b = BannedKo[i];
			if ((b == "하오" || b == "주마" || b == "이었소" || b == "두어라") && Count(haystack, b) == 0)
			{
				list.Add(b);
			}
		}
		string inner = (list.Count > 0) ? L10n.F("pb.style_ban_inner", string.Join("·", list.Select((string b) => "…" + b).ToArray())) : string.Empty;
		return L10n.F("pb.style_ban", inner);
	}

	private static int Count(string haystack, string needle)
	{
		if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle))
		{
			return 0;
		}
		int n = 0;
		for (int p = haystack.IndexOf(needle, StringComparison.Ordinal); p >= 0; p = haystack.IndexOf(needle, p + needle.Length, StringComparison.Ordinal))
		{
			n++;
		}
		return n;
	}

	// 자칭 판정만 쓰는 경계 일치 — «사저는»이 «저는»으로 세어져 남의 호칭이 자칭으로 오인되던 것(0.53.8 스모크에서 발견).
	private static int CountBounded(string haystack, string needle)
	{
		if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle))
		{
			return 0;
		}
		int n = 0;
		for (int p = haystack.IndexOf(needle, StringComparison.Ordinal); p >= 0; p = haystack.IndexOf(needle, p + needle.Length, StringComparison.Ordinal))
		{
			if (p > 0 && IsHangul(haystack[p - 1]))
			{
				continue;
			}
			n++;
		}
		return n;
	}

	private static bool IsHangul(char c)
	{
		return (c >= '\u1100' && c <= '\u11ff') || (c >= '\u3130' && c <= '\u318f') || (c >= '\uac00' && c <= '\ud7af');
	}
}
