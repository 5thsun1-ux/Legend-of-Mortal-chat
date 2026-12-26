using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LOMChat;

// 답변 맨 끝에 붙은 [mood: 코드]를 찾아 초상 표정 번호로 바꾸고 본문에서는 지운다(커피모드 ReplyGuard의 관용을 본받되 독립 모드 전용 구현).
// 코드 후보는 Portraits가 Addressables에서 자동 스캔한 «그 인물이 실제로 가진 전체 표정 파일명»이다. 목록 밖 코드는 버리지 않고 무시만 한다(현재 표정 유지).
// 형식이 조금 어긋난 것도 잡는다: [mood：x] [(mood: x)] 【mood: x】 [표정: x]. 겹친 괄호([( … )])도 한 덩어리로 제거한다.
internal static class MoodTags
{
	private static readonly Regex Tag = new Regex("[\\[（(【]{1,2}\\s*(?:mood|Mood|MOOD|표정)\\s*[:：]?\\s*(?<v>[^\\]）)】\\r\\n]{1,40})\\s*[\\]）)】]{1,2}", RegexOptions.Compiled);

	private static readonly Regex CodeToken = new Regex("[A-Za-z0-9_-]{2,}", RegexOptions.Compiled);

	// «표정 먼저» 모드: 표정 선택 호출의 출력(코드 한 개만 기대하지만 설명이 섞여도 허용)에서
	// 이 인물의 실제 표정 목록과 일치하는 첫 코드를 찾는다. 없으면 null.
	internal static string Pick(string output, List<string> moods)
	{
		if (string.IsNullOrEmpty(output) || moods == null || moods.Count == 0)
		{
			return null;
		}
		foreach (Match m in CodeToken.Matches(output))
		{
			int i = MatchIndex(m.Value, moods);
			if (i >= 0)
			{
				return moods[i];
			}
		}
		return null;
	}

	// 코드 → 이 인물 표정 목록에서의 번호(모르면 -1).
	internal static int Match(string code, List<string> moods)
	{
		return MatchIndex(code, moods);
	}

	// 답변에서 표정 태그를 모두 지우고, 마지막 태그가 전체 표정 목록과 일치하면 그 번호(0 이상)를 돌려준다.
	// 목록에 없거나 형식만 맞으면 index는 -1(지금 표정 유지).
	internal static string Strip(string reply, List<string> moods, out int index)
	{
		index = -1;
		if (string.IsNullOrEmpty(reply))
		{
			return reply ?? string.Empty;
		}
		MatchCollection matches = Tag.Matches(reply);
		if (matches.Count == 0)
		{
			return reply;
		}
		string code = matches[matches.Count - 1].Groups["v"].Value.Trim();
		index = MatchIndex(code, moods);
		string text = reply;
		for (int i = matches.Count - 1; i >= 0; i--)
		{
			text = text.Remove(matches[i].Index, matches[i].Length);
		}
		return text.TrimEnd(' ', '\t', '\n', '\r');
	}

	// 정확 일치 → 대소문자 무시 → 언더스코어·공백 제거 정규화 → 부분 포함 순(짧은 코드 오답 방지 위해 2자 이상).
	private static int MatchIndex(string code, List<string> moods)
	{
		if (moods == null || moods.Count == 0 || string.IsNullOrEmpty(code))
		{
			return -1;
		}
		for (int i = 0; i < moods.Count; i++)
		{
			if (string.Equals(moods[i], code, StringComparison.Ordinal))
			{
				return i;
			}
		}
		for (int j = 0; j < moods.Count; j++)
		{
			if (string.Equals(moods[j], code, StringComparison.OrdinalIgnoreCase))
			{
				return j;
			}
		}
		string flat = Flat(code);
		if (flat.Length == 0)
		{
			return -1;
		}
		for (int k = 0; k < moods.Count; k++)
		{
			if (Flat(moods[k]) == flat)
			{
				return k;
			}
		}
		if (flat.Length >= 2)
		{
			for (int l = 0; l < moods.Count; l++)
			{
				string other = Flat(moods[l]);
				if (other.Length >= 2 && (other.Contains(flat) || flat.Contains(other)))
				{
					return l;
				}
			}
		}
		return -1;
	}

	private static string Flat(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return string.Empty;
		}
		return s.Replace("_", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
	}
}
